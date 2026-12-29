using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace ImageManager.Core;

/// <summary>头像框合成策略。默认保留目标条目原格式；JPG 无 alpha，按 BMP24 键色透明输出。</summary>
public enum PortraitFrameOutputPolicy
{
    /// <summary>BMP→BMP、PNG→PNG、RAW8→RAW8；JPG 因无 alpha 自动转为 BMP24。</summary>
    PreserveWithFallback,
    /// <summary>标准图片统一输出 PNG32；RAW8 保持 RAW8。</summary>
    ForcePng32,
    /// <summary>标准图片统一输出 BMP24；RAW8 保持 RAW8。</summary>
    ForceBmp24
}

/// <summary>头像框套用选项。</summary>
public sealed record PortraitFrameApplyOptions(
    bool SyncTou = true,
    PortraitFrameOutputPolicy OutputPolicy = PortraitFrameOutputPolicy.PreserveWithFallback,
    bool ApplyToAllExpressionsForFaceZero = true);

/// <summary>单个头像条目的合成预览。Before/After 由调用方通过 Dispose 释放。</summary>
public sealed record PortraitFrameItemPreview(
    int LogicalId,
    string DisplayName,
    int FaceImageNumber,
    int FrameIndex,
    Size TargetSize,
    string OriginalFormat,
    string PlannedFormat,
    Bitmap Before,
    Bitmap After,
    int TouVariantCount,
    IReadOnlyList<string> Warnings) : IDisposable
{
    public void Dispose()
    {
        Before.Dispose();
        After.Dispose();
    }
}

/// <summary>头像框准备结果。Plan 为 null 表示没有可写入的变化。</summary>
public sealed record PortraitFramePrepareResult(
    string FramePath,
    IReadOnlyList<PortraitFrameItemPreview> Items,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> SkippedItems,
    MutationPlan? Plan) : IDisposable
{
    public bool CanWrite => Plan is { Files.Count: > 0 };

    public void Dispose()
    {
        foreach (var item in Items) item.Dispose();
    }
}

/// <summary>
/// 头像框合成服务：只生成候选字节与 MutationPlan，不落盘。
/// 复用 FacePayloadService / BmpPayloadService / DllBitmapMutation 的既有格式规则，
/// 由调用方通过 ImageMutationService 提交，从而获得快照校验与历史撤回能力。
/// </summary>
public sealed class PortraitFrameCompositionService
{
    private const int FaceZeroExpressionCount = 8;

    /// <summary>准备头像框合成预览与写入计划。</summary>
    public PortraitFramePrepareResult Prepare(
        ProjectProfile project,
        ImageResourceDescriptor faceResource,
        IReadOnlyList<LogicalImageAsset> assets,
        string framePath,
        PortraitFrameApplyOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(faceResource);
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(options);

        if (faceResource.Kind != ResourceKind.FaceComposite)
            throw new InvalidOperationException("头像框只能套用到 Face/Tou 头像资源。");
        if (string.IsNullOrWhiteSpace(framePath) || !File.Exists(framePath))
            throw new FileNotFoundException("头像框图片不存在。", framePath);
        if (assets.Count == 0)
            throw new InvalidOperationException("没有选中要套头像框的头像。");

        var facePath = faceResource.Paths.FirstOrDefault(path =>
            Path.GetFileName(path).Equals("Face.e5", StringComparison.OrdinalIgnoreCase))
            ?? throw new FileNotFoundException("头像资源缺少 Face.e5 路径。");
        var touPath = faceResource.Paths.FirstOrDefault(path =>
            Path.GetFileName(path).Equals("Tou.dll", StringComparison.OrdinalIgnoreCase));

        var warnings = new List<string>();
        var skipped = new List<string>();
        var items = new List<PortraitFrameItemPreview>();
        var faceReplacements = new Dictionary<int, byte[]>();
        var expectedImages = new List<MutationImageExpectation>();
        var touUpdates = new List<(int Id, int Language, Bitmap Bitmap, int Width, int Height)>();
        var touBitmaps = new List<Bitmap>();
        var seenFaceNumbers = new HashSet<int>();

        if (touPath == null)
            warnings.Add("项目没有 Tou.dll：本次只写 Face.e5 小头像（小头像降级模式）。");
        else if (!options.SyncTou)
            warnings.Add("已关闭 Tou.dll 同步：本次只写 Face.e5，真彩头像模式可能看不到变化。");

        try
        {
            using var frameSource = ImageImportRasterNormalization.Load(framePath, cancellationToken);
            var frame = frameSource.Bitmap;
            if (frame.Width <= 0 || frame.Height <= 0)
                throw new InvalidDataException("头像框尺寸无效。");

            var framePixels = ImageImportRasterNormalization.ReadArgbPixels(frame);
            var hasTransparent = false;
            var hasOpaque = false;
            for (var index = 3; index < framePixels.Length; index += 4)
            {
                if (framePixels[index] < 255) hasTransparent = true;
                if (framePixels[index] > 0) hasOpaque = true;
            }
            if (!hasOpaque) throw new InvalidDataException("头像框完全透明，没有可合成的像素。");
            if (!hasTransparent) warnings.Add("头像框未检测到透明区域，可能会遮住头像。");
            if (frame.Width != 120 || frame.Height != 120)
                warnings.Add($"头像框 {Path.GetFileName(framePath)} 为 {frame.Width}x{frame.Height}，将按每个目标头像的比例裁切缩放。");

            var touGroups = touPath == null
                ? new Dictionary<int, IReadOnlyList<DllBitmapEntry>>()
                : DllBitmapArchive.Read(touPath).GroupBy(entry => entry.Id)
                    .ToDictionary(group => group.Key, group => (IReadOnlyList<DllBitmapEntry>)group.ToArray());
            var archive = E5Archive.OpenFresh(facePath);

            foreach (var asset in assets)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var faceFrames = asset.Frames
                    .Where(frameDescriptor => frameDescriptor.SourceKey.Equals("Face.e5", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(frameDescriptor => frameDescriptor.FrameIndex)
                    .ToArray();
                if (faceFrames.Length == 0)
                {
                    skipped.Add($"{asset.DisplayName}：没有 Face.e5 条目。");
                    continue;
                }

                // 0 号头像默认处理 #1-#8 八个表情；关闭时只处理表情 0（#1）。
                var selectedFrames = asset.LogicalId == 0 && !options.ApplyToAllExpressionsForFaceZero
                    ? faceFrames.Where(frameDescriptor => frameDescriptor.FrameIndex == 0).ToArray()
                    : faceFrames;
                foreach (var faceFrame in selectedFrames)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!seenFaceNumbers.Add(faceFrame.ImageNumber)) continue;

                    var label = asset.LogicalId == 0
                        ? $"{asset.DisplayName} / 表情{faceFrame.FrameIndex}"
                        : asset.DisplayName;
                    Bitmap? before = null;
                    Bitmap? after = null;
                    try
                    {
                        var original = archive.ReadDecoded(faceFrame.ImageNumber);
                        var originalFormat = DescribeFormat(original);
                        var targetSize = new Size(faceFrame.Width, faceFrame.Height);
                        before = FacePayloadService.Decode(project, original);
                        using var fittedFrame = ImageImportRasterNormalization.Portrait(frame, targetSize);
                        after = Compose(before, fittedFrame, targetSize);

                        if (MutationImageExpectation.HashPixels(before) == MutationImageExpectation.HashPixels(after))
                        {
                            skipped.Add($"{label}：合成结果与原头像相同，已跳过（可能已套过同一头像框）。");
                            before.Dispose();
                            after.Dispose();
                            before = null;
                            after = null;
                            continue;
                        }

                        var (payload, plannedFormat, formatWarning) = Encode(project, original, after, options.OutputPolicy, cancellationToken);
                        faceReplacements[faceFrame.ImageNumber] = payload;
                        expectedImages.Add(BuildFaceExpectation(project, faceFrame, payload));

                        var itemWarnings = new List<string>();
                        if (!string.IsNullOrWhiteSpace(formatWarning)) itemWarnings.Add(formatWarning);
                        var touCount = 0;
                        if (options.SyncTou && touPath != null)
                        {
                            var touId = checked(faceFrame.ImageNumber + 300);
                            if (!touGroups.TryGetValue(touId, out var variants) || variants.Count == 0)
                            {
                                itemWarnings.Add($"Tou.dll 缺少 ID={touId}：该头像只写 Face.e5。");
                            }
                            else
                            {
                                foreach (var variant in variants)
                                {
                                    cancellationToken.ThrowIfCancellationRequested();
                                    if (variant.Width <= 0 || variant.Height <= 0)
                                    {
                                        itemWarnings.Add($"Tou.dll ID={touId} 语言 {variant.Language} 尺寸无效，已跳过该变体。");
                                        continue;
                                    }
                                    var touBitmap = RenderTouSource(after, variant.Width, variant.Height);
                                    touBitmaps.Add(touBitmap);
                                    touUpdates.Add((variant.Id, variant.Language, touBitmap, variant.Width, variant.Height));
                                    var touFrame = new FrameDescriptor("Tou.dll", touPath, variant.Id, faceFrame.FrameIndex, 1,
                                        "tou-large", "none", variant.Width, variant.Height, variant.Language);
                                    expectedImages.Add(MutationImageExpectation.FromBitmap(touFrame, ResourceKind.DllBitmap, touBitmap));
                                    touCount++;
                                }
                            }
                        }

                        items.Add(new PortraitFrameItemPreview(asset.LogicalId, label, faceFrame.ImageNumber,
                            faceFrame.FrameIndex, targetSize, originalFormat, plannedFormat, before, after, touCount, itemWarnings));
                        before = null;
                        after = null;
                    }
                    catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IOException or
                        UnauthorizedAccessException or ExternalException or InvalidOperationException)
                    {
                        skipped.Add($"{label}：{ex.Message}");
                        before?.Dispose();
                        after?.Dispose();
                    }
                }
            }

            warnings.AddRange(items.SelectMany(item => item.Warnings).Where(message => !string.IsNullOrWhiteSpace(message)));
            MutationPlan? plan = null;
            if (faceReplacements.Count > 0 || touUpdates.Count > 0)
            {
                var files = new List<MutationFile>();
                if (faceReplacements.Count > 0)
                {
                    files.Add(new MutationFile(facePath, archive.Rebuild(replacementDecoded: faceReplacements),
                        $"套头像框：重建 Face.e5（{faceReplacements.Count} 条）"));
                }
                if (touUpdates.Count > 0)
                {
                    files.Add(new MutationFile(touPath!, DllBitmapMutation.BuildReplacementCandidate(touPath!, touUpdates),
                        $"套头像框：同步 Tou.dll（{touUpdates.Count} 个变体）"));
                }

                var metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["PortraitFrame"] = "true",
                    ["FramePath"] = Path.GetFullPath(framePath),
                    ["FrameSha256"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(framePath)))
                };
                plan = new MutationPlan(Guid.NewGuid().ToString("N"), MutationKind.PixelEdit,
                    $"套头像框：{items.Count} 个头像条目（Face {faceReplacements.Count} 条 / Tou {touUpdates.Count} 个变体）",
                    files, warnings.Distinct(StringComparer.Ordinal).ToArray(), true, metadata)
                {
                    ExpectedImages = expectedImages
                };
            }

            return new PortraitFramePrepareResult(Path.GetFullPath(framePath), items,
                warnings.Distinct(StringComparer.Ordinal).ToArray(), skipped, plan);
        }
        finally
        {
            foreach (var bitmap in touBitmaps) bitmap.Dispose();
        }
    }

    private static Bitmap Compose(Bitmap before, Bitmap frame, Size targetSize)
    {
        var after = new Bitmap(targetSize.Width, targetSize.Height, PixelFormat.Format32bppArgb);
        try
        {
            using var graphics = Graphics.FromImage(after);
            graphics.CompositingMode = CompositingMode.SourceOver;
            graphics.CompositingQuality = CompositingQuality.HighQuality;
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.SmoothingMode = SmoothingMode.HighQuality;
            graphics.Clear(Color.Transparent);
            graphics.DrawImage(before, new Rectangle(0, 0, targetSize.Width, targetSize.Height));
            graphics.DrawImage(frame, new Rectangle(0, 0, targetSize.Width, targetSize.Height));
            return after;
        }
        catch
        {
            after.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 生成与 DllBitmapMutation.EncodeDib 一致的 Tou 候选源：蓝底绘制并使用最近邻/半像素偏移。
    /// 这样 ExpectedImages 的像素 SHA 与写入候选的 DIB 解码结果一致。
    /// </summary>
    private static Bitmap RenderTouSource(Bitmap composed, int width, int height)
    {
        var result = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        try
        {
            using var graphics = Graphics.FromImage(result);
            graphics.Clear(Color.Blue);
            graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            graphics.DrawImage(composed, new Rectangle(0, 0, width, height));
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 期望像素必须来自实际编码后的载荷：RAW8 会按项目调色板量化，编码前后颜色可能不同。
    /// RAW8 的 0 号调色板索引按既有规则视为透明。
    /// </summary>
    private static MutationImageExpectation BuildFaceExpectation(ProjectProfile project, FrameDescriptor frame, byte[] payload)
    {
        if (ImageRendering.IsStandardImage(payload))
        {
            using var image = BmpPayloadService.Decode(payload);
            return MutationImageExpectation.FromBitmap(frame, ResourceKind.FaceComposite, image);
        }

        var width = frame.Width;
        var height = frame.Height;
        var palette = new PaletteService().RequireWritePalette(project);
        using var raw = ImageRendering.DecodeIndexed(payload, width, height, palette);
        var pixels = ImageImportRasterNormalization.ReadArgbPixels(raw);
        for (var index = 0; index < checked(width * height); index++)
            if (payload[index] == 0) pixels.AsSpan(index * 4, 4).Clear();

        using var adjusted = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var data = adjusted.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[checked(width * 4)];
            for (var y = 0; y < height; y++)
            {
                Buffer.BlockCopy(pixels, y * width * 4, row, 0, row.Length);
                Marshal.Copy(row, 0, IntPtr.Add(data.Scan0, y * data.Stride), row.Length);
            }
        }
        finally { adjusted.UnlockBits(data); }
        return MutationImageExpectation.FromBitmap(frame, ResourceKind.FaceComposite, adjusted);
    }

    private static (byte[] Payload, string PlannedFormat, string? Warning) Encode(
        ProjectProfile project, byte[] original, Bitmap composed, PortraitFrameOutputPolicy policy, CancellationToken token)
    {
        if (!ImageRendering.IsStandardImage(original))
        {
            // 旧版 64×80 RAW8：按项目调色板量化，保留原长度与尾部。
            var rawWarning = policy == PortraitFrameOutputPolicy.PreserveWithFallback ? null : "RAW8 旧头像不支持强制格式转换，已保持 RAW8。";
            return (FacePayloadService.Rebuild(project, original, composed), "RAW8", rawWarning);
        }

        var isBmp = original.Length >= 2 && original[0] == 'B' && original[1] == 'M';
        var isPng = original.Length >= 8 && original[0] == 0x89 && original[1] == 0x50;
        var isJpg = original.Length >= 2 && original[0] == 0xFF && original[1] == 0xD8;

        if (policy == PortraitFrameOutputPolicy.ForcePng32)
        {
            if (isPng) return (FacePayloadService.Rebuild(project, original, composed), "PNG32", null);
            return (ImageImportTargetEncoding.Selected(original, composed, ImageImportOutputFormat.Png, token), "PNG32", null);
        }
        if (policy == PortraitFrameOutputPolicy.ForceBmp24)
        {
            if (isBmp) return (FacePayloadService.Rebuild(project, original, composed), DescribeFormat(original), null);
            return (ImageImportTargetEncoding.Selected(original, composed, ImageImportOutputFormat.Bmp, token), "BMP24", null);
        }

        if (isBmp) return (FacePayloadService.Rebuild(project, original, composed), DescribeFormat(original), null);
        if (isPng) return (FacePayloadService.Rebuild(project, original, composed), "PNG32", null);
        if (isJpg)
        {
            // JPG 没有 alpha 通道：透明头像框必须改用 BMP24 的洋红键色，否则透明区会被编码为黑色。
            return (ImageImportTargetEncoding.Selected(original, composed, ImageImportOutputFormat.Bmp, token), "BMP24",
                "原头像为 JPG（无 alpha），已转为 BMP24（洋红键色透明）。");
        }

        throw new InvalidDataException("目标头像条目的图片格式无法识别，已跳过。");
    }

    private static string DescribeFormat(byte[] payload)
    {
        if (payload.Length >= 2 && payload[0] == 'B' && payload[1] == 'M')
        {
            var bits = payload.Length >= 30 ? BitConverter.ToUInt16(payload, 28) : 0;
            return bits > 0 ? $"BMP{bits}" : "BMP";
        }
        if (payload.Length >= 8 && payload[0] == 0x89 && payload[1] == 0x50) return "PNG32";
        if (payload.Length >= 2 && payload[0] == 0xFF && payload[1] == 0xD8) return "JPG";
        if (payload.Length is 64 * 80 or 64 * 80 + 2) return "RAW8";
        return "未知";
    }
}
