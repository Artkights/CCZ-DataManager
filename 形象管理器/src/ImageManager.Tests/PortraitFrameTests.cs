using System.Buffers.Binary;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using ImageManager.App;
using ImageManager.Core;

namespace ImageManager.Tests;

internal static class PortraitFrameTests
{
    internal static void Run()
    {
        var root = Path.Combine(Path.GetTempPath(), "ImageManager.PortraitFrame", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            BmpFaceKeepsBmpAndComposites(root);
            JpgFaceFallsBackToBmp24(root);
            PngFaceKeepsPng(root);
            Raw8FaceKeepsRaw8(root);
            TouSyncsVariants(root);
            FaceZeroExpandsEightExpressions(root);
            NoChangeAndHistoryUndo(root);
            UiButtonVisibility(root);
            DialogConstruction(root);
            Console.WriteLine("PORTRAIT_FRAME_OK bmp jpg->bmp24 png raw8 tou-sync eight-expressions no-change history-undo ui-button dialog");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>在真实 6.5 基底副本上验证头像 1（Face.e5 #9）的写入与撤回。</summary>
    internal static void RunReal(string basePath)
    {
        var sourceFace = Path.Combine(basePath, "E5", "Face.e5");
        if (!File.Exists(sourceFace)) sourceFace = Path.Combine(basePath, "Face.e5");
        Require(File.Exists(sourceFace), "真实基底缺少 Face.e5：" + sourceFace);
        var framePath = FindWorkspaceFrame(basePath);
        Require(File.Exists(framePath), "真实素材缺少 heiy01.png：" + framePath);
        var root = Path.Combine(Path.GetTempPath(), "ImageManager.PortraitFrameReal", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var facePath = Path.Combine(root, "Face.e5");
            File.Copy(sourceFace, facePath);
            var resources = new Dictionary<string, string> { ["Face.e5"] = facePath };
            var resourcePaths = new List<string> { facePath };
            var sourceTou = Path.Combine(basePath, "Tou.dll");
            var touPath = Path.Combine(root, "Tou.dll");
            if (File.Exists(sourceTou)) { File.Copy(sourceTou, touPath); resources["Tou.dll"] = touPath; resourcePaths.Add(touPath); }
            var sourcePalette = Path.Combine(basePath, "Spalet.e5");
            if (File.Exists(sourcePalette)) { File.Copy(sourcePalette, Path.Combine(root, "Spalet.e5")); resources["Spalet.e5"] = Path.Combine(root, "Spalet.e5"); }
            var project = new ProjectProfile(root, "portrait-frame", ProjectVersion.Ccz65, false, resources, []);
            var resource = new ImageResourceDescriptor("Face", "人物头像", ImageCategory.Portrait, ResourceKind.FaceComposite,
                resourcePaths, 9, true, true, false, "", "");
            var archive = E5Archive.OpenFresh(facePath);
            var targetSize = FacePayloadService.GetSize(archive.ReadDecoded(9));
            var asset = Asset(resource, [Frame(facePath, 9, targetSize.Width, targetSize.Height)], 1);
            var original = File.ReadAllBytes(facePath);
            var originalTou = File.Exists(touPath) ? File.ReadAllBytes(touPath) : null;
            var service = new PortraitFrameCompositionService();
            using (var prepared = service.Prepare(project, resource, [asset], framePath, new()))
            {
                Require(prepared.CanWrite, "真实 6.5 基底头像框准备失败：" + string.Join("；", prepared.SkippedItems));
                Require(prepared.Items.Count == 1 && prepared.Items[0].OriginalFormat is "BMP24" or "JPG" or "PNG32" or "RAW8",
                    "真实 6.5 基底头像格式异常。");
                var history = new HistoryService(Path.Combine(root, "history"));
                var result = new ImageMutationService(history).Commit(project, prepared.Plan!);
                Require(result.Success, "真实 6.5 基底提交失败：" + string.Join("；", result.Diagnostics));
                Require(!File.ReadAllBytes(facePath).SequenceEqual(original), "真实 6.5 基底写入后文件未变化。");
                if (originalTou != null) Require(!File.ReadAllBytes(touPath).SequenceEqual(originalTou), "真实 Tou 写入后文件未变化。");
                Require(history.Undo(project, result.HistoryId!).Success, "真实 6.5 基底撤回失败。");
                Require(File.ReadAllBytes(facePath).SequenceEqual(original), "真实 6.5 基底撤回未恢复 SHA。");
                if (originalTou != null) Require(File.ReadAllBytes(touPath).SequenceEqual(originalTou), "真实 Tou 撤回未恢复 SHA。");
            }
            Console.WriteLine("PORTRAIT_FRAME_REAL_OK " + Path.GetFileName(sourceFace) + " " + (originalTou == null ? "face-only" : "face+tou"));
        }
        finally { Directory.Delete(root, true); }
    }

    private static string FindWorkspaceFrame(string basePath)
    {
        for (var current = new DirectoryInfo(Path.GetFullPath(basePath)); current != null; current = current.Parent)
        {
            var candidate = Path.Combine(current.FullName, "老版游戏制作工具", "头像框", "heiy01.png");
            if (File.Exists(candidate)) return candidate;
        }
        return Path.Combine(basePath, "老版游戏制作工具", "头像框", "heiy01.png");
    }

    private static void BmpFaceKeepsBmpAndComposites(string root)
    {
        var folder = NewFolder(root, "bmp");
        var facePath = Path.Combine(folder, "Face.e5");
        File.WriteAllBytes(facePath, Archive(Bmp24(120, 120, Color.Blue)));
        var project = Project(folder, facePath);
        var resource = Resource(facePath);
        var asset = Asset(resource, [Frame(facePath, 1, 120, 120)]);
        var framePath = Save(folder, "frame.png", FramePng(120, 120));

        using var prepared = new PortraitFrameCompositionService().Prepare(project, resource, [asset], framePath, new());
        Require(prepared.CanWrite, "BMP 头像框没有生成写入计划：" + string.Join("；", prepared.SkippedItems) + " | " + string.Join("；", prepared.Warnings));
        Require(prepared.Items.Count == 1 && prepared.Items[0].OriginalFormat == "BMP24" && prepared.Items[0].PlannedFormat == "BMP24",
            "BMP 头像未保持 BMP24。");
        var file = prepared.Plan!.Files.Single(item => item.TargetPath == facePath);
        var output = E5Archive.Parse(facePath, file.CandidateBytes).ReadDecoded(1);
        Require(output.Length >= 2 && output[0] == 'B' && output[1] == 'M', "BMP 头像框输出不是 BMP。");
        using var decoded = BmpPayloadService.Decode(output);
        Require(decoded.Width == 120 && decoded.Height == 120, "BMP 头像框输出尺寸错误。");
        Require(decoded.GetPixel(60, 60).ToArgb() == Color.Blue.ToArgb(), "BMP 头像框透明中心未透出原头像。");
        Require(decoded.GetPixel(2, 2).R > 200 && decoded.GetPixel(2, 2).G < 40, "BMP 头像框边框未合成。");
    }

    private static void JpgFaceFallsBackToBmp24(string root)
    {
        var folder = NewFolder(root, "jpg");
        var facePath = Path.Combine(folder, "Face.e5");
        File.WriteAllBytes(facePath, Archive(Jpg(120, 120, Color.Blue)));
        var project = Project(folder, facePath);
        var resource = Resource(facePath);
        var asset = Asset(resource, [Frame(facePath, 1, 120, 120)]);
        var framePath = Save(folder, "frame.png", FramePng(120, 120));

        using var prepared = new PortraitFrameCompositionService().Prepare(project, resource, [asset], framePath, new());
        Require(prepared.CanWrite, "JPG 头像框没有生成写入计划：" + string.Join("；", prepared.SkippedItems) + " | " + string.Join("；", prepared.Warnings));
        Require(prepared.Items[0].OriginalFormat == "JPG" && prepared.Items[0].PlannedFormat == "BMP24",
            "JPG 头像未按默认策略转 BMP24。");
        Require(prepared.Warnings.Any(message => message.Contains("JPG", StringComparison.Ordinal) && message.Contains("BMP24", StringComparison.Ordinal)),
            "JPG 转 BMP24 缺少警告。");
        var output = E5Archive.Parse(facePath, prepared.Plan!.Files.Single().CandidateBytes).ReadDecoded(1);
        Require(output.Length >= 2 && output[0] == 'B' && output[1] == 'M', "JPG 头像框输出不是 BMP24。");
    }

    private static void PngFaceKeepsPng(string root)
    {
        var folder = NewFolder(root, "png");
        var facePath = Path.Combine(folder, "Face.e5");
        File.WriteAllBytes(facePath, Archive(Png(120, 120, Color.Blue)));
        var project = Project(folder, facePath);
        var resource = Resource(facePath);
        var asset = Asset(resource, [Frame(facePath, 1, 120, 120)]);
        var framePath = Save(folder, "frame.png", FramePng(120, 120));

        using var prepared = new PortraitFrameCompositionService().Prepare(project, resource, [asset], framePath, new());
        Require(prepared.Items[0].PlannedFormat == "PNG32", "PNG 头像未保持 PNG32。");
        var output = E5Archive.Parse(facePath, prepared.Plan!.Files.Single().CandidateBytes).ReadDecoded(1);
        Require(output.Length >= 8 && output[0] == 0x89 && output[1] == 0x50, "PNG 头像框输出不是 PNG。");
        using var decoded = BmpPayloadService.Decode(output);
        Require(decoded.GetPixel(60, 60).ToArgb() == Color.Blue.ToArgb(), "PNG 头像框透明中心未透出原头像。");
    }

    private static void Raw8FaceKeepsRaw8(string root)
    {
        var folder = NewFolder(root, "raw8");
        WritePalette(folder);
        var facePath = Path.Combine(folder, "Face.e5");
        var raw = new byte[64 * 80 + 2];
        Array.Fill(raw, (byte)1);
        raw[^2] = 0xA3; raw[^1] = 0x5C;
        File.WriteAllBytes(facePath, Archive(raw));
        var project = Project(folder, facePath);
        var resource = Resource(facePath);
        var asset = Asset(resource, [Frame(facePath, 1, 64, 80)]);
        var framePath = Save(folder, "frame.png", FramePng(120, 120));

        using var prepared = new PortraitFrameCompositionService().Prepare(project, resource, [asset], framePath, new());
        Require(prepared.CanWrite, "RAW8 头像框没有生成写入计划：" + string.Join("；", prepared.SkippedItems) + " | " + string.Join("；", prepared.Warnings));
        Require(prepared.Items[0].OriginalFormat == "RAW8" && prepared.Items[0].PlannedFormat == "RAW8",
            "RAW8 头像未保持 RAW8。");
        var output = E5Archive.Parse(facePath, prepared.Plan!.Files.Single().CandidateBytes).ReadDecoded(1);
        Require(output.Length == raw.Length, "RAW8 头像长度/尾部未保留。");
        Require(output[^2] == 0xA3 && output[^1] == 0x5C, "RAW8 尾部被改写。");
        using var decoded = FacePayloadService.Decode(project, output);
        Require(decoded.Width == 64 && decoded.Height == 80, "RAW8 头像尺寸错误。");
    }

    private static void TouSyncsVariants(string root)
    {
        var folder = NewFolder(root, "tou");
        var facePath = Path.Combine(folder, "Face.e5");
        var payloads = Enumerable.Range(1, 9).Select(_ => Bmp24(120, 120, Color.Blue)).ToArray();
        File.WriteAllBytes(facePath, Archive(payloads));
        var touPath = Path.Combine(folder, "Tou.dll");
        FixtureDll(touPath, [(309, 2052, Dib24(60, 60, Color.Red, []))]);
        var originalFace = File.ReadAllBytes(facePath);
        var originalTou = File.ReadAllBytes(touPath);
        var project = new ProjectProfile(folder, "portrait-frame-tou", ProjectVersion.Ccz65, false,
            new Dictionary<string, string> { ["Face.e5"] = facePath, ["Tou.dll"] = touPath }, []);
        var resource = new ImageResourceDescriptor("Face", "人物头像", ImageCategory.Portrait, ResourceKind.FaceComposite,
            [facePath, touPath], 9, true, true, false, "", "");
        var asset = Asset(resource, [Frame(facePath, 9, 120, 120)], 1);
        var framePath = Save(folder, "frame.png", FramePng(120, 120));

        using var prepared = new PortraitFrameCompositionService().Prepare(project, resource, [asset], framePath, new());
        Require(prepared.CanWrite, "Tou 头像框没有生成写入计划：" + string.Join("；", prepared.SkippedItems) + " | " + string.Join("；", prepared.Warnings));
        Require(prepared.Items[0].TouVariantCount == 1, "Tou 变体数量错误。");
        Require(prepared.Plan!.Files.Count >= 2, "Tou 同步没有包含 Tou.dll 文件。");
        var touFile = prepared.Plan.Files.Single(file => file.TargetPath == touPath);
        var temp = Path.Combine(folder, "candidate.dll");
        File.WriteAllBytes(temp, touFile.CandidateBytes);
        var records = DllBitmapArchive.Read(temp);
        Require(records.Any(record => record.Id == 309 && record.Language == 2052), "Tou 候选缺少 ID=309。");

        var history = new HistoryService(Path.Combine(folder, "history"));
        var result = new ImageMutationService(history).Commit(project, prepared.Plan);
        Require(result.Success, "Tou 头像框提交失败：" + string.Join("；", result.Diagnostics));
        Require(!File.ReadAllBytes(facePath).SequenceEqual(originalFace) && !File.ReadAllBytes(touPath).SequenceEqual(originalTou),
            "Tou 头像框提交后 Face/Tou 未同时变化。");
        Require(history.Undo(project, result.HistoryId!).Success, "Tou 头像框撤回失败。");
        Require(File.ReadAllBytes(facePath).SequenceEqual(originalFace) && File.ReadAllBytes(touPath).SequenceEqual(originalTou),
            "Tou 头像框撤回未同时恢复 Face/Tou。");
    }

    private static void FaceZeroExpandsEightExpressions(string root)
    {
        var folder = NewFolder(root, "face-zero");
        var facePath = Path.Combine(folder, "Face.e5");
        var payloads = Enumerable.Range(1, 8).Select(index => Bmp24(120, 120, index % 2 == 0 ? Color.Blue : Color.Green)).ToArray();
        File.WriteAllBytes(facePath, Archive(payloads));
        var project = Project(folder, facePath);
        var resource = Resource(facePath);
        var frames = Enumerable.Range(1, 8).Select(number => new FrameDescriptor("Face.e5", facePath, number, number - 1, 1,
            "face-small", "none", 120, 120)).ToArray();
        var asset = Asset(resource, frames, 0);
        var framePath = Save(folder, "frame.png", FramePng(120, 120));

        using var prepared = new PortraitFrameCompositionService().Prepare(project, resource, [asset], framePath, new());
        Require(prepared.Items.Count == 8, "0 号头像没有展开 8 个表情。");
        Require(prepared.Items.Select(item => item.FaceImageNumber).OrderBy(number => number).SequenceEqual(Enumerable.Range(1, 8)),
            "0 号头像物理图号不正确。");
        var output = E5Archive.Parse(facePath, prepared.Plan!.Files.Single().CandidateBytes);
        Require(output.Entries.Count == 8, "0 号头像重建条目数错误。");
    }

    private static void NoChangeAndHistoryUndo(string root)
    {
        var folder = NewFolder(root, "history");
        var facePath = Path.Combine(folder, "Face.e5");
        var original = Archive(Bmp24(120, 120, Color.Blue));
        File.WriteAllBytes(facePath, original);
        var project = Project(folder, facePath);
        var resource = Resource(facePath);
        var asset = Asset(resource, [Frame(facePath, 1, 120, 120)]);
        var framePath = Save(folder, "frame.png", FramePng(120, 120));
        var service = new PortraitFrameCompositionService();

        using (var prepared = service.Prepare(project, resource, [asset], framePath, new()))
        {
            Require(prepared.CanWrite, "历史用例首次准备失败：" + string.Join("；", prepared.SkippedItems));
            var history = new HistoryService(Path.Combine(folder, "history"));
            var result = new ImageMutationService(history).Commit(project, prepared.Plan!);
            Require(result.Success, "头像框提交失败：" + string.Join("；", result.Diagnostics));
            Require(!File.ReadAllBytes(facePath).SequenceEqual(original), "头像框提交后 Face.e5 未变化。");

            using (var second = service.Prepare(project, resource, [asset], framePath, new()))
            {
                Require(!second.CanWrite && second.Items.Count == 0, "重复套同一头像框没有识别为无变化。");
                Require(second.SkippedItems.Any(message => message.Contains("合成结果与原头像相同", StringComparison.Ordinal)),
                    "无变化没有给出跳过说明。");
            }

            Require(history.Undo(project, result.HistoryId!).Success, "头像框历史撤回失败。");
            Require(File.ReadAllBytes(facePath).SequenceEqual(original), "头像框历史撤回未恢复原文件。");
        }
    }

    private static ProjectProfile Project(string folder, string facePath)
        => new(folder, "portrait-frame", ProjectVersion.Ccz65, false,
            new Dictionary<string, string> { ["Face.e5"] = facePath }, []);

    private static ImageResourceDescriptor Resource(string facePath)
        => new("Face", "人物头像", ImageCategory.Portrait, ResourceKind.FaceComposite, [facePath], 1, true, true, false, "", "");

    private static void UiButtonVisibility(string root)
    {
        var history = new HistoryService(Path.Combine(root, "ui-history"));
        var mutations = new ImageMutationService(history);
        using var page = new ImageGridPage("头像", new ImageCatalogService(), mutations, new ReferenceAtlasService(),
            new RsImportService(), new BatchRenameService(history), new ImagePreviewService(),
            ImagePageCapabilities.Standard | ImagePageCapabilities.PortraitFrame);
        Require(Descendants(page).OfType<Button>().Any(button => button.Text == "套头像框"),
            "启用 PortraitFrame 能力的页面没有套头像框按钮。");
        using var standard = new ImageGridPage("头像", new ImageCatalogService(), mutations, new ReferenceAtlasService(),
            new RsImportService(), new BatchRenameService(history), new ImagePreviewService(), ImagePageCapabilities.Standard);
        Require(!Descendants(standard).OfType<Button>().Any(button => button.Text == "套头像框"),
            "未启用 PortraitFrame 能力的页面仍显示套头像框按钮。");
    }

    private static void DialogConstruction(string root)
    {
        var folder = NewFolder(root, "dialog");
        var facePath = Path.Combine(folder, "Face.e5");
        File.WriteAllBytes(facePath, Archive(Bmp24(120, 120, Color.Blue)));
        var project = Project(folder, facePath);
        var resource = Resource(facePath);
        var asset = Asset(resource, [Frame(facePath, 1, 120, 120)]);
        using var dialog = new PortraitFrameDialog(project, resource, [asset]);
        dialog.CreateControl();
        Require(dialog.Text.Contains("套头像框", StringComparison.Ordinal), "头像框对话框标题错误。");
    }

    private static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

    private static LogicalImageAsset Asset(ImageResourceDescriptor resource, IReadOnlyList<FrameDescriptor> frames, int logicalId = 1)
        => new(resource.Key, logicalId, logicalId == 0 ? "头像 000" : $"头像 {logicalId:000}", ImageCategory.Portrait,
            resource.Kind, frames, [], false, false, "");

    private static FrameDescriptor Frame(string facePath, int number, int width, int height)
        => new("Face.e5", facePath, number, 0, 1, "face-small", "none", width, height);

    private static string NewFolder(string root, string name)
    {
        var folder = Path.Combine(root, name);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static string Save(string folder, string name, byte[] bytes)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static void WritePalette(string folder)
    {
        var palette = new byte[1024];
        for (var index = 0; index < 256; index++)
        {
            palette[index * 4] = (byte)index;
            palette[index * 4 + 1] = 0;
            palette[index * 4 + 2] = (byte)(index == 1 ? 255 : 0);
        }
        File.WriteAllBytes(Path.Combine(folder, "tsb"), palette);
    }

    private static byte[] FramePng(int width, int height)
    {
        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.Transparent);
            using var brush = new SolidBrush(Color.FromArgb(255, 255, 0, 0));
            graphics.FillRectangle(brush, 0, 0, width, 12);
            graphics.FillRectangle(brush, 0, height - 12, width, 12);
            graphics.FillRectangle(brush, 0, 0, 12, height);
            graphics.FillRectangle(brush, width - 12, 0, 12, height);
        }
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }

    private static byte[] Bmp24(int width, int height, Color color) => Solid(width, height, color, ImageFormat.Bmp, PixelFormat.Format24bppRgb);
    private static byte[] Jpg(int width, int height, Color color) => Solid(width, height, color, ImageFormat.Jpeg, PixelFormat.Format24bppRgb);
    private static byte[] Png(int width, int height, Color color) => Solid(width, height, color, ImageFormat.Png, PixelFormat.Format32bppArgb);

    private static byte[] Solid(int width, int height, Color color, ImageFormat format, PixelFormat pixelFormat)
    {
        using var bitmap = new Bitmap(width, height, pixelFormat);
        using (var graphics = Graphics.FromImage(bitmap)) graphics.Clear(color);
        using var stream = new MemoryStream();
        bitmap.Save(stream, format);
        return stream.ToArray();
    }

    private static byte[] Archive(params byte[][] payloads)
    {
        var offset = E5Archive.IndexOffset + payloads.Length * E5Archive.EntrySize + 4;
        var result = new byte[offset + payloads.Sum(payload => payload.Length)];
        "Ls11"u8.CopyTo(result);
        for (var index = 0; index < 256; index++) result[16 + index] = (byte)index;
        for (var index = 0; index < payloads.Length; index++)
        {
            var at = E5Archive.IndexOffset + index * 12;
            BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(at), payloads[index].Length);
            BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(at + 4), payloads[index].Length);
            BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(at + 8), offset);
            payloads[index].CopyTo(result, offset);
            offset += payloads[index].Length;
        }
        return result;
    }

    private static byte[] Dib24(int width, int height, Color color, byte[] tail)
    {
        var stride = (width * 3 + 3) / 4 * 4;
        var result = new byte[40 + stride * height + tail.Length];
        BinaryPrimitives.WriteInt32LittleEndian(result, 40);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(4), width);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8), height);
        BinaryPrimitives.WriteInt16LittleEndian(result.AsSpan(12), 1);
        BinaryPrimitives.WriteInt16LittleEndian(result.AsSpan(14), 24);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(20), stride * height);
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var at = 40 + y * stride + x * 3;
            result[at] = color.B; result[at + 1] = color.G; result[at + 2] = color.R;
        }
        tail.CopyTo(result, result.Length - tail.Length);
        return result;
    }

    private static void FixtureDll(string path, IReadOnlyList<(int Id, int Language, byte[] Dib)> resources)
    {
        File.Copy(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "version.dll"), path);
        var handle = BeginUpdateResourceW(path, false);
        Require(handle != IntPtr.Zero, "无法建立 DLL 测试载荷。");
        var completed = false;
        try
        {
            foreach (var resource in resources)
                Require(UpdateResourceW(handle, (IntPtr)2, (IntPtr)resource.Id, (ushort)resource.Language, resource.Dib, resource.Dib.Length),
                    "无法添加测试位图。");
            Require(EndUpdateResourceW(handle, false), "无法保存 DLL 测试载荷。");
            completed = true;
        }
        finally { if (!completed) EndUpdateResourceW(handle, true); }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr BeginUpdateResourceW(string path, bool deleteExisting);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateResourceW(IntPtr handle, IntPtr type, IntPtr name, ushort language, byte[] data, int length);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EndUpdateResourceW(IntPtr handle, bool discard);
}
