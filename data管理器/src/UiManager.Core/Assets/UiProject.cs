namespace UiManager.Core.Assets;

/// <summary>基底（游戏根目录）定位与路径解析。</summary>
public sealed class UiProject
{
    private static readonly string[] Anchors = { "Ekd5.exe", "Data.e5", "Imsg.e5" };

    private UiProject(string root)
    {
        Root = root;
    }

    public string Root { get; }

    public string ExePath => Path.Combine(Root, "Ekd5.exe");

    public string? Resolve(params string[] relativeCandidates)
    {
        foreach (var candidate in relativeCandidates)
        {
            var path = Path.Combine(Root, candidate.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(path)) return path;
        }
        return null;
    }

    public string? FindFile(string fileName, params string[] subDirectories)
    {
        var direct = Resolve(fileName);
        if (direct != null) return direct;
        foreach (var sub in subDirectories.DefaultIfEmpty(string.Empty))
        {
            var path = Resolve(Path.Combine(sub, fileName));
            if (path != null) return path;
        }
        return null;
    }

    public static UiProject Open(string path)
    {
        var root = DetectRoot(path) ?? throw new DirectoryNotFoundException(
            $"未在 {path} 找到 Ekd5.exe / Data.e5，无法识别为基底目录。");
        return new UiProject(root);
    }

    public static bool TryOpen(string path, out UiProject? project, out string error)
    {
        try
        {
            project = Open(path);
            error = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            project = null;
            error = ex.Message;
            return false;
        }
    }

    public static string? DetectRoot(string path)
    {
        if (!Directory.Exists(path)) return null;
        if (LooksLikeRoot(path)) return Path.GetFullPath(path);

        // 允许一层包装目录（本工作区 基底\x\x\ 即此结构），最多下探 3 层
        var queue = new Queue<(string Dir, int Depth)>();
        queue.Enqueue((path, 0));
        while (queue.Count > 0)
        {
            var (dir, depth) = queue.Dequeue();
            if (depth >= 3) continue;
            foreach (var child in SafeDirectories(dir))
            {
                if (LooksLikeRoot(child)) return Path.GetFullPath(child);
                queue.Enqueue((child, depth + 1));
            }
        }
        return null;
    }

    private static bool LooksLikeRoot(string dir)
    {
        int hits = Anchors.Count(anchor => File.Exists(Path.Combine(dir, anchor)));
        return hits >= 2;
    }

    private static IEnumerable<string> SafeDirectories(string dir)
    {
        try
        {
            return Directory.EnumerateDirectories(dir)
                .Where(d => !Path.GetFileName(d).StartsWith(".", StringComparison.Ordinal))
                .ToArray();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }
}
