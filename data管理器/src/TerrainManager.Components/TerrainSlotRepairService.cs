using TerrainMapManager.Core;

namespace TerrainMapManager.App;

/// <summary>
/// 「修复地形槽」联合事务：为孤儿底图在 Hexzmap 末尾追加一段按底图尺寸生成的全 0 地形，
/// 随后把底图重命名为新段号（M0NN.JPG）。两步都写前备份，任一步失败则整体回滚。
/// 顺序固定为「先 Hexzmap、后重命名」：新段号只能来自已落盘的目录。
/// </summary>
public sealed class TerrainSlotRepairService
{
    private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".bmp"];

    private readonly HexSegmentAppender _appender = new();

    public sealed record Request(
        string HexPath,
        byte[] OriginalHex,
        IReadOnlyList<HexDirectoryEntry> Entries,
        string OrphanImagePath,
        int GridWidth,
        int GridHeight,
        string MapDirectory);

    public sealed record Plan(
        byte[] OutputHex,
        int NewIndex,
        string NewMapId,
        string RenameFrom,
        string RenameTo,
        bool RenameRequired,
        int GridWidth,
        int GridHeight,
        int SegmentLength,
        int FileGrowth,
        bool DirectoryExpandedInPlace);

    public sealed record Result(string HexBackupPath, string ImageBackupPath, string NewMapId,
        string RenamedTo, int SegmentLength, int FileGrowth);

    public Plan Build(Request request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!File.Exists(request.OrphanImagePath))
            throw new FileNotFoundException("孤儿底图不存在。", request.OrphanImagePath);
        if (string.IsNullOrWhiteSpace(request.MapDirectory) || !Directory.Exists(request.MapDirectory))
            throw new DirectoryNotFoundException("map 目录不存在：" + request.MapDirectory);

        var append = _appender.Build(request.OriginalHex, request.Entries, request.GridWidth, request.GridHeight);

        var renameFrom = Path.GetFullPath(request.OrphanImagePath);
        var orphanNumber = TerrainSlotCatalog.ParseMapId(renameFrom);
        // 孤儿编号恰好等于新段号时（紧邻下一槽），底图无需改名。
        var renameRequired = orphanNumber != append.NewIndex;
        var renameTo = renameRequired
            ? Path.GetFullPath(Path.Combine(request.MapDirectory, append.NewMapId + ".JPG"))
            : renameFrom;

        if (renameRequired)
        {
            var conflict = Directory.EnumerateFiles(request.MapDirectory)
                .FirstOrDefault(file => Path.GetFileNameWithoutExtension(file)
                    .Equals(append.NewMapId, StringComparison.OrdinalIgnoreCase) &&
                    ImageExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase));
            if (conflict is not null)
                throw new InvalidOperationException(
                    $"目标编号 {append.NewMapId} 已存在底图（{Path.GetFileName(conflict)}），拒绝覆盖；请先处理该文件。");
        }

        return new Plan(append.Output, append.NewIndex, append.NewMapId,
            renameFrom, renameTo, renameRequired, append.GridWidth, append.GridHeight,
            append.SegmentLength, append.FileGrowth, append.DirectoryExpandedInPlace);
    }

    public Result Commit(Plan plan, string hexPath, byte[] originalHex, string? notesRoot)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(originalHex);
        var hex = Path.GetFullPath(hexPath);
        var backupRoot = string.IsNullOrWhiteSpace(notesRoot)
            ? Path.Combine(Path.GetDirectoryName(hex) ?? ".", "地形图管理器", "备份")
            : Path.Combine(notesRoot, "地形图管理器", "备份");
        Directory.CreateDirectory(backupRoot);

        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
        var hexBackup = Path.Combine(backupRoot, $"Hexzmap_{stamp}.e5");
        File.WriteAllBytes(hexBackup, originalHex);

        var imageBackupDir = Path.Combine(backupRoot, "底图");
        Directory.CreateDirectory(imageBackupDir);
        var imageBackup = Path.Combine(imageBackupDir, $"{Path.GetFileName(plan.RenameFrom)}_{stamp}.bak");
        File.Copy(plan.RenameFrom, imageBackup, overwrite: true);

        var temp = hex + ".append-stage." + Guid.NewGuid().ToString("N") + ".tmp";
        var renamed = false;
        try
        {
            if (!File.ReadAllBytes(hex).AsSpan().SequenceEqual(originalHex))
                throw new IOException("Hexzmap.e5 在准备写入前已被外部修改，请重新载入后再试。");

            File.WriteAllBytes(temp, plan.OutputHex);
            if (!File.ReadAllBytes(temp).AsSpan().SequenceEqual(plan.OutputHex))
                throw new IOException("追加段临时文件复读校验失败。");

            File.Move(temp, hex, overwrite: true);

            var written = File.ReadAllBytes(hex);
            var parsed = HexContainerReader.ParseDirectory(written);
            var added = parsed[^1];
            if (parsed.Count != plan.NewIndex + 1 ||
                added.SegmentLength != plan.SegmentLength ||
                added.FileOffset + added.SegmentLength != written.Length)
                throw new IOException("追加段写回后复读校验失败，已回滚。");

            Directory.CreateDirectory(Path.GetDirectoryName(plan.RenameTo)!);
            if (plan.RenameRequired)
            {
                File.Move(plan.RenameFrom, plan.RenameTo);
                renamed = true;

                if (!File.Exists(plan.RenameTo) || File.Exists(plan.RenameFrom))
                    throw new IOException("底图重命名复读校验失败，已回滚。");
            }
        }
        catch
        {
            if (renamed)
            {
                try { if (File.Exists(plan.RenameTo)) File.Move(plan.RenameTo, plan.RenameFrom); }
                catch { /* 回滚尽力而为 */ }
            }
            try { File.WriteAllBytes(hex, originalHex); } catch { /* ignore */ }
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* ignore */ }
            throw;
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* ignore */ }
        }

        return new Result(hexBackup, imageBackup, plan.NewMapId, plan.RenameTo, plan.SegmentLength, plan.FileGrowth);
    }
}
