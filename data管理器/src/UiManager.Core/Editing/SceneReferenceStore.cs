using System.Text.Json;

namespace UiManager.Core.Editing;

/// <summary>实机截图校准：参考图相对画布页框的位移、缩放与透明度。只影响预览，不写 exe。</summary>
public sealed class SceneReference
{
    public string? Path { get; set; }
    public int OffsetX { get; set; }
    public int OffsetY { get; set; }
    public double Scale { get; set; } = 1.0;
    public double Opacity { get; set; } = 0.5;
    public bool Visible { get; set; } = true;
    public bool Live { get; set; }
}

/// <summary>按场景保存参考截图校准；独立文件，避免与 layout 的整文件重写互相覆盖。</summary>
public static class SceneReferenceStore
{
    private sealed class ReferenceDocument
    {
        public int SchemaVersion { get; set; } = 1;
        public string Note { get; set; } = "实机截图校准：offset/scale 为画布设备像素口径，仅预览，不写 exe。";
        public Dictionary<string, SceneReference> References { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static readonly Dictionary<string, SceneReference> Items = new(StringComparer.OrdinalIgnoreCase);
    private static string? _currentPath;

    public static void Load(string profile)
    {
        Items.Clear();
        var directory = SceneLayoutStore.ConfigDirectory;
        _currentPath = directory == null ? null : Path.Combine(directory, $"reference-ccz-{profile}.json");
        if (_currentPath == null || !File.Exists(_currentPath)) return;

        try
        {
            var document = JsonSerializer.Deserialize<ReferenceDocument>(File.ReadAllText(_currentPath), JsonOptions);
            if (document?.References == null) return;
            foreach (var pair in document.References) Items[pair.Key] = pair.Value;
        }
        catch
        {
            Items.Clear();
        }
    }

    public static SceneReference? Get(string sceneId) =>
        Items.TryGetValue(sceneId, out var value) ? value : null;

    public static void Set(string sceneId, SceneReference value) => Items[sceneId] = value;

    public static void Save()
    {
        if (_currentPath == null) return;
        var document = new ReferenceDocument();
        foreach (var pair in Items) document.References[pair.Key] = pair.Value;
        File.WriteAllText(_currentPath, JsonSerializer.Serialize(document, JsonOptions));
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
}
