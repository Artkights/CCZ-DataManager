using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TerrainMapManager.Core;

namespace TerrainMapManager.App;

/// <summary>
/// 战场底图（Map/Mxxx.JPG）的替换与新增。
/// 画布尺寸由 Hexzmap 段推导（gw×48 与 gh×48），源图拉伸铺满并编码 JPG；
/// 直写目标文件，写前按需备份，失败回滚。此路径刻意不复用 HexWriteTransaction —— 它把底图目录视为只读。
/// </summary>
public sealed class MapBaseImageService
{
    private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".bmp"];

    public sealed record Plan(
        string TargetPath,
        bool Creates,
        byte[] JpegBytes,
        string JpegSha256,
        Size OutputSize,
        Size SourceSize,
        int GridWidth,
        int GridHeight);

    public sealed record Result(string TargetPath, string? BackupPath, string ReportPath, Size OutputSize, long Bytes);

    public Plan Build(string mapDirectory, int mapNumber, int gridWidth, int gridHeight, string sourceImagePath)
    {
        if (string.IsNullOrWhiteSpace(mapDirectory))
            throw new InvalidOperationException("缺少 map 目录，无法写入底图。");
        if (!Directory.Exists(mapDirectory))
            throw new DirectoryNotFoundException("map 目录不存在：" + mapDirectory);
        if (!File.Exists(sourceImagePath))
            throw new FileNotFoundException("源图片不存在。", sourceImagePath);

        if (gridWidth < 1 || gridHeight < 1 || gridWidth > 85 || gridHeight > 85 ||
            (long)gridWidth * gridHeight > HexSegmentCodec.MaxCellCount)
            throw new InvalidOperationException(
                $"地形网格 {gridWidth}×{gridHeight} 非法（单边 1–85，总格数不超过 {HexSegmentCodec.MaxCellCount}），无法推导底图画布。");

        var output = new Size(checked(gridWidth * 48), checked(gridHeight * 48));

        using var source = LoadBitmap(sourceImagePath);
        var sourceSize = source.Size;
        using var normalized = FitToCanvas(source, output);
        var jpeg = EncodeJpeg(normalized);

        var target = ResolveTargetPath(mapDirectory, mapNumber);
        return new Plan(target, !File.Exists(target), jpeg, Convert.ToHexString(SHA256.HashData(jpeg)), output, sourceSize, gridWidth, gridHeight);
    }

    public Result Commit(Plan plan, string? notesRoot)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var target = Path.GetFullPath(plan.TargetPath);
        var directory = Path.GetDirectoryName(target)
                        ?? throw new InvalidOperationException("底图目标路径缺少目录。");
        Directory.CreateDirectory(directory);

        byte[]? original = null;
        string? backup = null;
        if (File.Exists(target))
        {
            original = File.ReadAllBytes(target);
            backup = WriteBackup(notesRoot, directory, target, original);
        }

        var temp = target + ".img-stage." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, plan.JpegBytes);
            VerifyJpeg(temp, plan.OutputSize);
            if (!string.Equals(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(temp))), plan.JpegSha256, StringComparison.OrdinalIgnoreCase))
                throw new IOException("底图临时文件 SHA256 复读校验失败。");

            if (original is not null && !File.ReadAllBytes(target).AsSpan().SequenceEqual(original))
                throw new IOException("底图在写入前被外部修改，已中止。请重新载入后重试。");

            File.Move(temp, target, overwrite: true);
            VerifyJpeg(target, plan.OutputSize);
            if (!string.Equals(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(target))), plan.JpegSha256, StringComparison.OrdinalIgnoreCase))
                throw new IOException("底图写入后 SHA256 复读校验失败，已回滚。");
        }
        catch
        {
            try
            {
                if (original is not null) File.WriteAllBytes(target, original);
                else if (File.Exists(target)) File.Delete(target);
            }
            catch { /* 回滚尽力而为 */ }
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* ignore */ }
            throw;
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* ignore */ }
        }

        var beforeSha = original is null ? string.Empty : Convert.ToHexString(SHA256.HashData(original));
        var reportPath = WriteReport(notesRoot, directory, plan, backup, beforeSha);
        return new Result(target, backup, reportPath, plan.OutputSize, new FileInfo(target).Length);
    }

    /// <summary>目标文件名：已有同号 .jpg/.jpeg 则覆盖原名；只有 png/bmp 时另建 .JPG 且保留原文件；否则新建 .JPG。</summary>
    public static string ResolveTargetPath(string mapDirectory, int mapNumber)
    {
        var stem = $"M{mapNumber:000}";
        var existing = Directory.EnumerateFiles(mapDirectory)
            .Where(path => Path.GetFileNameWithoutExtension(path).Equals(stem, StringComparison.OrdinalIgnoreCase))
            .Where(path => ImageExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .ToArray();

        var jpeg = existing.FirstOrDefault(path =>
            Path.GetExtension(path).Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
            Path.GetExtension(path).Equals(".jpeg", StringComparison.OrdinalIgnoreCase));
        if (jpeg is not null) return jpeg;

        return Path.Combine(mapDirectory, stem + ".JPG");
    }

    private static string WriteBackup(string? notesRoot, string directory, string target, byte[] bytes)
    {
        var root = string.IsNullOrWhiteSpace(notesRoot) ? directory : notesRoot;
        var backupDirectory = Path.Combine(root, "地形图管理器", "备份", "底图");
        Directory.CreateDirectory(backupDirectory);
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
        var path = Path.Combine(backupDirectory, $"{Path.GetFileName(target)}_{stamp}.bak");
        var suffix = 1;
        while (File.Exists(path))
            path = Path.Combine(backupDirectory, $"{Path.GetFileName(target)}_{stamp}_{suffix++}.bak");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static Bitmap LoadBitmap(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        memory.Position = 0;
        return new Bitmap(Image.FromStream(memory));
    }

    /// <summary>与形象管理器 FitMap 同口径：24bpp、黑底、高质量双三次、拉伸铺满。</summary>
    private static Bitmap FitToCanvas(Bitmap source, Size target)
    {
        var bitmap = new Bitmap(target.Width, target.Height, PixelFormat.Format24bppRgb);
        try
        {
            using var graphics = Graphics.FromImage(bitmap);
            graphics.Clear(Color.Black);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.DrawImage(source, new Rectangle(Point.Empty, target));
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private static byte[] EncodeJpeg(Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Jpeg);
        return stream.ToArray();
    }

    private static void VerifyJpeg(string path, Size expected)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length < 2 || bytes[0] != 0xFF || bytes[1] != 0xD8)
            throw new InvalidDataException("写出的底图不是合法 JPEG（缺少 SOI 标记）。");
        using var stream = new MemoryStream(bytes);
        using var image = Image.FromStream(stream);
        if (image.Width != expected.Width || image.Height != expected.Height)
            throw new InvalidDataException(
                $"写出底图尺寸 {image.Width}×{image.Height} 与目标画布 {expected.Width}×{expected.Height} 不一致。");
    }

    /// <summary>底图写回结构化报告：写前备份、前后 SHA256、画布尺寸与风险说明。</summary>
    private static string WriteReport(string? notesRoot, string directory, Plan plan, string? backup, string beforeSha)
    {
        var root = string.IsNullOrWhiteSpace(notesRoot) ? directory : notesRoot;
        var reportDirectory = Path.Combine(root, "地形图管理器", "报告");
        Directory.CreateDirectory(reportDirectory);
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
        var kind = plan.Creates ? "地图底图新增" : "地图底图替换";
        var path = Path.Combine(reportDirectory, $"底图{(plan.Creates ? "新增" : "替换")}_{stamp}.json");
        var report = new
        {
            OperationKind = kind,
            TargetPath = plan.TargetPath,
            BackupPath = string.IsNullOrEmpty(backup) ? null : backup,
            BeforeSha256 = beforeSha,
            AfterSha256 = plan.JpegSha256,
            Width = plan.OutputSize.Width,
            Height = plan.OutputSize.Height,
            SourceWidth = plan.SourceSize.Width,
            SourceHeight = plan.SourceSize.Height,
            GridWidth = plan.GridWidth,
            GridHeight = plan.GridHeight,
            CreatedAt = DateTime.Now,
            Summary = $"{kind} {Path.GetFileName(plan.TargetPath)}，画布 {plan.OutputSize.Width}×{plan.OutputSize.Height}（{plan.GridWidth}×{plan.GridHeight} 格），源图 {plan.SourceSize.Width}×{plan.SourceSize.Height} 拉伸铺满并编码 JPG。",
            RiskNotes = "底图尺寸严格按地形网格×48 对齐；替换前已备份，写入后已做 JPEG 尺寸与 SHA256 复读。Hexzmap 地形层不被本操作修改。"
        };
        var json = JsonSerializer.Serialize(report, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
        File.WriteAllText(path, json, new UTF8Encoding(false));
        return path;
    }
}
