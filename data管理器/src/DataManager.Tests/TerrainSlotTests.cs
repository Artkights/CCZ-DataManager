using System.Buffers.Binary;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using TerrainMapManager.App;
using TerrainMapManager.Core;
using TerrainMapManager.Models;

namespace DataManager.Tests;

/// <summary>
/// 「地形设定」集成自检：全量列出编号、孤儿识别、替换/新增底图、追加地形段与修复事务。
/// 全部在临时目录的合成基底上运行，不触碰真实工程。
/// </summary>
internal static class TerrainSlotTests
{
    private static int _passed;
    private static int _failed;

    public static int Run()
    {
        _passed = 0;
        _failed = 0;
        var root = Path.Combine(Path.GetTempPath(), "TerrainSlots_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            TestCatalogListsEverySlot(root);
            TestOrphanDetectionAndLabels(root);
            TestAppendInPlaceAndRebuild(root);
            TestAppendRejectsBrokenContainer(root);
            TestMapBaseAddAndReplace(root);
            TestRepairSlotTransaction(root);
            TestRepairRejectsConflict(root);
            TestHostShellConstructs();
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { /* ignore */ }
        }

        Console.WriteLine($"===== 地形设定：{_passed} 通过 / {_failed} 失败 =====");
        return _failed == 0 ? 0 : 1;
    }

    // ---- 用例 ----

    private static void TestCatalogListsEverySlot(string root)
    {
        var hex = BuildHex(4, 64, _ => (3, 2));
        var mapDir = NewDirectory(root, "cat/map");
        var owner = new ReadOnlyBaseMapSource();
        var entries = HexContainerReader.ParseDirectory(hex);
        var views = new TerrainSlotCatalog().Build(owner, mapDir, entries, hex);

        Check("目录解析条目数", entries.Count == 4);
        Check("全量列出含 M000", views.Count(v => !v.IsOrphan) == 4);
        Check("缺底图仍展示且状态为完整",
            views.All(v => v.State == TerrainSlotState.Complete && !v.HasBaseMap));
        Check("缺底图标签带 [缺底图]", views.All(v => TerrainListStyle.BuildLabel(v).Contains("[缺底图]")));
        Check("编号按目录索引排序",
            views.Select(v => v.SortKey).SequenceEqual([0, 1, 2, 3]));
    }

    private static void TestOrphanDetectionAndLabels(string root)
    {
        var hex = BuildHex(2, 64, _ => (3, 2));
        var mapDir = NewDirectory(root, "orphan/map");
        WriteJpeg(Path.Combine(mapDir, "M002.JPG"), 96, 96);          // 2×2 格，有底图无槽
        WriteJpeg(Path.Combine(mapDir, "M003.JPG"), 100, 96);         // 非 48 倍数
        var owner = new ReadOnlyBaseMapSource();
        var entries = HexContainerReader.ParseDirectory(hex);
        var views = new TerrainSlotCatalog().Build(owner, mapDir, entries, hex);

        var orphan = views.SingleOrDefault(v => v.MapId == "M002");
        var misaligned = views.SingleOrDefault(v => v.MapId == "M003");
        Check("孤儿 M002 出现", orphan is { IsOrphan: true, SortKey: 2 });
        Check("孤儿可修复地形槽", orphan?.CanAppendSlot == true);
        Check("孤儿标签含 [无地形槽]", orphan is not null && TerrainListStyle.BuildLabel(orphan).Contains("[无地形槽]"));
        Check("孤儿提示含改名说明", orphan is not null && TerrainListStyle.BuildTooltip(orphan).Contains("修复地形槽"));
        Check("非 48 倍数不可修复", misaligned is { CanAppendSlot: false });
        Check("非 48 倍数标签正确",
            misaligned is not null && TerrainListStyle.BuildLabel(misaligned).Contains("非48倍数"));
        Check("孤儿排在槽位之后", views.Last().IsOrphan);
    }

    private static void TestAppendInPlaceAndRebuild(string root)
    {
        var inPlace = BuildHex(3, 64, _ => (4, 3));
        var entries = HexContainerReader.ParseDirectory(inPlace);
        var plan = new HexSegmentAppender().Build(inPlace, entries, 4, 3);
        Check("gap 足够时目录原地扩展", plan.DirectoryExpandedInPlace);
        Check("原地扩展只增长 段长", plan.FileGrowth == 2 + 4 * 3);
        Check("追加段长度正确", plan.SegmentLength == 2 + 4 * 3);
        Check("追加后编号为 M003", plan.NewMapId == "M003");
        Check("追加后目录项 = 原数量+1", HexContainerReader.ParseDirectory(plan.Output).Count == 4);

        var tight = BuildHex(3, 0, _ => (4, 3));
        var tightEntries = HexContainerReader.ParseDirectory(tight);
        var rebuilt = new HexSegmentAppender().Build(tight, tightEntries, 4, 3);
        Check("gap 不足时整容器重建", !rebuilt.DirectoryExpandedInPlace);
        Check("重建多移动 12 字节目录", rebuilt.FileGrowth == 12 + 2 + 4 * 3);
        Check("重建后旧段逐字节保留", OldSegmentsPreserved(tight, rebuilt.Output, tightEntries));
    }

    private static void TestAppendRejectsBrokenContainer(string root)
    {
        var hex = BuildHex(2, 64, _ => (3, 2));
        var damaged = (byte[])hex.Clone();
        // 把末段长度改大，使“末段结束于 EOF”不再成立
        BinaryPrimitives.WriteInt32BigEndian(damaged.AsSpan(HexContainerReader.DirectoryOffset + 12, 4), 9999);
        var entries = HexContainerReader.ParseDirectory(damaged);
        var threw = Throws(() => new HexSegmentAppender().Build(damaged, entries, 3, 2));
        Check("末段不到 EOF 时拒绝追加", threw);
    }

    private static void TestMapBaseAddAndReplace(string root)
    {
        var mapDir = NewDirectory(root, "base/map");
        var notes = NewDirectory(root, "base/notes");
        var source = Path.Combine(root, "base", "source.png");
        WritePng(source, 100, 80);

        var service = new MapBaseImageService();
        var addPlan = service.Build(mapDir, 5, 4, 3, source);
        Check("新增底图判定 Creates", addPlan.Creates);
        Check("新增底图画布 = 4×3 格", addPlan.OutputSize == new Size(192, 144));
        Check("新增目标命名 M005.JPG",
            Path.GetFileName(addPlan.TargetPath).Equals("M005.JPG", StringComparison.OrdinalIgnoreCase));

        var addResult = service.Commit(addPlan, notes);
        Check("新增底图落盘", File.Exists(addResult.TargetPath));
        Check("新增后尺寸正确", DecodeSize(addResult.TargetPath) == new Size(192, 144));
        Check("新增无备份文件", addResult.BackupPath is null);

        var replacePlan = service.Build(mapDir, 5, 4, 3, source);
        Check("再次构建判定为覆盖", !replacePlan.Creates);
        var replaceResult = service.Commit(replacePlan, notes);
        Check("覆盖写前生成备份", replaceResult.BackupPath is not null && File.Exists(replaceResult.BackupPath));
        Check("备份与原名同号", Path.GetFileName(replaceResult.BackupPath!).StartsWith("M005.JPG", StringComparison.OrdinalIgnoreCase));
        Check("覆盖后仍为 192×144", DecodeSize(replaceResult.TargetPath) == new Size(192, 144));
    }

    private static void TestRepairSlotTransaction(string root)
    {
        var work = NewDirectory(root, "repair");
        var mapDir = NewDirectory(root, "repair/map");
        var notes = NewDirectory(root, "repair/notes");
        var hexPath = Path.Combine(work, "hexzmap.e5");
        var hex = BuildHex(2, 64, _ => (4, 3));
        File.WriteAllBytes(hexPath, hex);
        var orphanPath = Path.Combine(mapDir, "M050.JPG");
        WriteJpeg(orphanPath, 96, 96);

        var entries = HexContainerReader.ParseDirectory(hex);
        var service = new TerrainSlotRepairService();
        var plan = service.Build(new TerrainSlotRepairService.Request(
            hexPath, hex, entries, orphanPath, 2, 2, mapDir));
        Check("修复计划编号为 M002", plan.NewMapId == "M002");
        Check("修复需要改名", plan.RenameRequired);

        var result = service.Commit(plan, hexPath, hex, notes);
        var after = File.ReadAllBytes(hexPath);
        Check("Hexzmap 只增长 段长", after.Length == hex.Length + 2 + 4);
        Check("追加后目录项 = 3", HexContainerReader.ParseDirectory(after).Count == 3);
        Check("底图改名为 M002.JPG", File.Exists(result.RenamedTo));
        Check("原孤儿底图已不存在", !File.Exists(orphanPath));
        Check("生成 Hexzmap 备份", File.Exists(result.HexBackupPath));
        Check("生成底图备份", File.Exists(result.ImageBackupPath));
    }

    private static void TestRepairRejectsConflict(string root)
    {
        var work = NewDirectory(root, "conflict");
        var mapDir = NewDirectory(root, "conflict/map");
        var hexPath = Path.Combine(work, "hexzmap.e5");
        var hex = BuildHex(2, 64, _ => (4, 3));
        File.WriteAllBytes(hexPath, hex);
        var orphanPath = Path.Combine(mapDir, "M050.JPG");
        WriteJpeg(orphanPath, 96, 96);
        WriteJpeg(Path.Combine(mapDir, "M002.JPG"), 96, 96);

        var entries = HexContainerReader.ParseDirectory(hex);
        var threw = Throws(() => new TerrainSlotRepairService().Build(
            new TerrainSlotRepairService.Request(hexPath, hex, entries, orphanPath, 2, 2, mapDir)));
        Check("目标编号已存在时拒绝修复", threw);
        Check("拒绝时未改动 Hexzmap", File.ReadAllBytes(hexPath).SequenceEqual(hex));
    }

    private static void TestHostShellConstructs()
    {
        var ok = true;
        try
        {
            using var form = new DataManager.App.MainForm(false);
            ok = form.Controls.Count > 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("      宿主构造异常：" + ex.GetType().Name + "：" + ex.Message);
            Console.WriteLine(ex.StackTrace);
            ok = false;
        }
        Check("宿主窗体可构造（含地形设定面板挂载）", ok);
    }

    // ---- 合成基底 ----

    private static byte[] BuildHex(int count, int gapBytes, Func<int, (int W, int H)> dimensions)
    {
        var segments = new List<byte[]>(count);
        for (var index = 0; index < count; index++)
        {
            var (width, height) = dimensions(index);
            segments.Add(HexSegmentCodec.BuildSegment(width, height, new byte[width * height]));
        }

        var directoryEnd = HexContainerReader.DirectoryOffset + count * HexContainerReader.DirectoryStride;
        var firstData = directoryEnd + gapBytes;
        var total = firstData + segments.Sum(segment => segment.Length);
        var bytes = new byte[total];
        Encoding.ASCII.GetBytes("Ls12").CopyTo(bytes, 0);

        var offset = firstData;
        for (var index = 0; index < count; index++)
        {
            var entryOffset = HexContainerReader.DirectoryOffset + index * HexContainerReader.DirectoryStride;
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(entryOffset, 4), segments[index].Length);
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(entryOffset + 4, 4), segments[index].Length);
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(entryOffset + 8, 4), offset);
            segments[index].CopyTo(bytes, offset);
            offset += segments[index].Length;
        }

        return bytes;
    }

    private static bool OldSegmentsPreserved(byte[] original, byte[] output, IReadOnlyList<HexDirectoryEntry> entries)
    {
        var parsed = HexContainerReader.ParseDirectory(output);
        for (var index = 0; index < entries.Count; index++)
        {
            var before = original.AsSpan(entries[index].FileOffset, entries[index].SegmentLength);
            var after = output.AsSpan(parsed[index].FileOffset, parsed[index].SegmentLength);
            if (!before.SequenceEqual(after)) return false;
        }
        return true;
    }

    private static string NewDirectory(string root, string relative)
    {
        var path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void WriteJpeg(string path, int width, int height)
    {
        using var bitmap = new Bitmap(width, height);
        using (var graphics = Graphics.FromImage(bitmap))
            graphics.Clear(Color.SeaGreen);
        bitmap.Save(path, ImageFormat.Jpeg);
    }

    private static void WritePng(string path, int width, int height)
    {
        using var bitmap = new Bitmap(width, height);
        using (var graphics = Graphics.FromImage(bitmap))
            graphics.Clear(Color.SteelBlue);
        bitmap.Save(path, ImageFormat.Png);
    }

    private static Size DecodeSize(string path)
    {
        using var stream = new MemoryStream(File.ReadAllBytes(path));
        using var image = Image.FromStream(stream);
        return image.Size;
    }

    private static bool Throws(Action action)
    {
        try { action(); return false; }
        catch { return true; }
    }

    private static void Check(string name, bool condition)
    {
        if (condition) { _passed++; Console.WriteLine("[PASS] " + name); }
        else { _failed++; Console.WriteLine("[FAIL] " + name); }
    }
}
