using System.Reflection;
using UiManager.Core.Editing;

namespace UiManager.Core.Scenes;

/// <summary>场景定义加载：优先内嵌 JSON，其次 exe 同级 ui-scenes 目录（便于用户自定义）。</summary>
public static class UiSceneRegistry
{
    private static readonly Dictionary<string, UiSceneDocument> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static UiSceneDocument Load(string profileId)
    {
        if (Cache.TryGetValue(profileId, out var cached)) return cached;

        var json = ReadDisk(profileId) ?? ReadEmbedded(profileId) ?? ReadBesideExe(profileId);
        if (json == null)
            throw new FileNotFoundException($"未找到场景配置 ui-scenes/ccz-{profileId}.json。");

        var document = UiSceneDocument.Parse(json);
        SceneLayoutStore.Load(profileId);
        SceneLayoutStore.ApplyTo(document);
        SceneReferenceStore.Load(profileId);
        Cache[profileId] = document;
        return document;
    }

    public static UiSceneDocument? TryLoad(string profileId)
    {
        try { return Load(profileId); }
        catch { return null; }
    }

    public static string DetectProfile(string exePath, int dialogCount)
    {
        long length = 0;
        try { length = new FileInfo(exePath).Length; } catch { }

        return length switch
        {
            1162240 => "6.4",
            1213440 => "6.5",
            1145856 => "6.4",
            1153024 => "6.6",
            _ => dialogCount >= 41 ? "6.6" : "6.5"
        };
    }

    /// <summary>磁盘配置优先：用户改的 FrameSpec/layout 不必重新编译 Core。</summary>
    private static string? ReadDisk(string profileId)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 7 && directory != null; i++, directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "config", "ui-scenes", $"ccz-{profileId}.json");
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }
        return null;
    }

    private static string? ReadEmbedded(string profileId)
    {
        var assembly = Assembly.GetExecutingAssembly();
        string suffix = $"ccz-{profileId}.json";
        var name = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
        if (name == null) return null;

        using var stream = assembly.GetManifestResourceStream(name);
        if (stream == null) return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string? ReadBesideExe(string profileId)
    {
        var baseDirectory = AppContext.BaseDirectory;
        foreach (var candidate in new[]
                 {
                     Path.Combine(baseDirectory, "ui-scenes", $"ccz-{profileId}.json"),
                     Path.Combine(baseDirectory, "config", "ui-scenes", $"ccz-{profileId}.json")
                 })
        {
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }
        return null;
    }
}
