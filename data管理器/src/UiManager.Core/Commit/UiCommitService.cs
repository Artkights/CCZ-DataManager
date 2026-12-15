using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace UiManager.Core.Commit;

public sealed record FileChange(string RelativePath, byte[] Before, byte[] After)
{
    public string? AbsolutePath { get; init; }

    public string ShaBefore => Convert.ToHexString(SHA256.HashData(Before));
    public string ShaAfter => Convert.ToHexString(SHA256.HashData(After));
}

public sealed record CommitResult(
    bool Success,
    IReadOnlyList<string> WrittenFiles,
    string? BackupDirectory,
    string Message)
{
    public static CommitResult Fail(string message) => new(false, Array.Empty<string>(), null, message);
}

/// <summary>写前守卫：进程占用 / 只读属性 / 磁盘空间。</summary>
public static class UiWriteGuard
{
    private static readonly string[] GameProcesses = { "Ekd5" };

    public static string? Check(string root, IEnumerable<FileChange> changes)
    {
        foreach (var processName in GameProcesses)
        {
            var running = Process.GetProcessesByName(processName);
            if (running.Length > 0)
            {
                foreach (var process in running) process.Dispose();
                return $"检测到 {processName}.exe 正在运行，请先关闭游戏再写入。";
            }
        }

        foreach (var change in changes)
        {
            var path = change.AbsolutePath ?? Path.Combine(root, change.RelativePath);
            if (!File.Exists(path)) return $"文件不存在：{path}";
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReadOnly) != 0) return $"文件为只读：{path}";
        }

        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(root))!);
            long needed = changes.Sum(c => (long)c.After.Length) * 2;
            if (drive.AvailableFreeSpace < needed) return $"磁盘空间不足：需要约 {needed / 1024} KB。";
        }
        catch
        {
            // 无法获取磁盘信息时不阻塞写入
        }

        return null;
    }
}

/// <summary>选择性备份：只快照将被修改的文件，并写 SHA256 清单。</summary>
public static class UiBackupService
{
    public static string Create(string root, IEnumerable<FileChange> changes, DateTime? now = null)
    {
        string stamp = (now ?? DateTime.Now).ToString("yyyyMMdd-HHmmss");
        string parent = Path.GetDirectoryName(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)) ?? root;
        string name = Path.GetFileName(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar));
        string directory = Path.Combine(parent, $"{name}_UI备份_{stamp}");
        int suffix = 1;
        while (Directory.Exists(directory))
            directory = Path.Combine(parent, $"{name}_UI备份_{stamp}_{suffix++}");

        Directory.CreateDirectory(directory);
        var manifest = new List<object>();
        foreach (var change in changes)
        {
            var source = change.AbsolutePath ?? Path.Combine(root, change.RelativePath);
            var target = Path.Combine(directory, change.RelativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, overwrite: true);
            manifest.Add(new
            {
                path = change.RelativePath,
                length = change.Before.Length,
                sha256 = change.ShaBefore
            });
        }

        File.WriteAllText(Path.Combine(directory, "SHA256清单.json"),
            JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }),
            new UTF8Encoding(false));
        return directory;
    }
}

/// <summary>文件级事务：临时文件 → 校验 → 替换 → 复读；失败按逆序回滚。</summary>
public static class UiCommitService
{
    public static CommitResult Apply(string root, IReadOnlyList<FileChange> changes)
    {
        if (changes.Count == 0) return CommitResult.Fail("没有待写入的修改。");

        var guard = UiWriteGuard.Check(root, changes);
        if (guard != null) return CommitResult.Fail(guard);

        var targets = changes
            .Select(c => (Change: c, Path: c.AbsolutePath ?? System.IO.Path.Combine(root, c.RelativePath)))
            .ToArray();

        string backup;
        try
        {
            backup = UiBackupService.Create(root, changes);
        }
        catch (Exception ex)
        {
            return CommitResult.Fail($"备份失败，已中止：{ex.Message}");
        }

        var written = new List<string>();
        foreach (var (change, path) in targets)
        {
            string temp = path + ".uimanager.tmp";
            try
            {
                File.WriteAllBytes(temp, change.After);
                var verify = File.ReadAllBytes(temp);
                if (!verify.AsSpan().SequenceEqual(change.After))
                    throw new IOException("临时文件校验失败");

                File.Move(temp, path, overwrite: true);
                written.Add(change.RelativePath);

                var reread = File.ReadAllBytes(path);
                if (!reread.AsSpan().SequenceEqual(change.After))
                    throw new IOException("写后复读不一致");
            }
            catch (Exception ex)
            {
                SafeDelete(temp);
                RestoreFromBackup(root, backup, written);
                return CommitResult.Fail($"写入 {change.RelativePath} 失败：{ex.Message}（已回滚）");
            }
        }

        return new CommitResult(true, written, backup, $"已写入 {written.Count} 个文件，备份：{backup}");
    }

    private static void RestoreFromBackup(string root, string backup, IEnumerable<string> written)
    {
        foreach (var relative in written.Reverse())
        {
            var source = System.IO.Path.Combine(backup, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));
            var target = System.IO.Path.Combine(root, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));
            try
            {
                if (File.Exists(source)) File.Copy(source, target, overwrite: true);
            }
            catch
            {
                // 回滚尽力而为；失败信息由调用方报告
            }
        }
    }

    private static void SafeDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
