using System.Text.Json;
using UiManager.Core.Scenes;

namespace UiManager.Core.Editing;

/// <summary>只保存预览布局（位置/变换），不写 exe；图片层不参与。</summary>
public static class SceneLayoutStore
{
    private sealed class Override
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int? Cx { get; set; }
        public int? Cy { get; set; }
        public double RotationDeg { get; set; }
        public bool FlipX { get; set; }
        public bool FlipY { get; set; }
        public double? Scale { get; set; }
        public string? Fit { get; set; }
        public double? Opacity { get; set; }
        public bool HasPlacement { get; set; }
        public bool HasRect { get; set; }
        public GridOverride? Grid { get; set; }
    }

    /// <summary>宝物图鉴网格超参数（列/行/单元/间距/原点），只写预览布局 JSON。</summary>
    public sealed class GridOverride
    {
        public int Cols { get; set; } = 5;
        public int Rows { get; set; } = 10;
        public int CellW { get; set; } = 32;
        public int CellH { get; set; } = 32;
        public int GapX { get; set; }
        public int GapY { get; set; }
        public int OriginX { get; set; }
        public int OriginY { get; set; }
    }

    private static readonly Dictionary<string, Override> Items = new(StringComparer.OrdinalIgnoreCase);
    private static string? _currentPath;

    public static string? ConfigDirectory => FindConfigDirectory();

    private static string Key(string sceneId, string nodeKey) => $"{sceneId}|{nodeKey}";

    public static void Load(string profile)
    {
        Items.Clear();
        var directory = FindConfigDirectory();
        _currentPath = directory == null ? null : Path.Combine(directory, $"layout-ccz-{profile}.json");
        if (_currentPath == null || !File.Exists(_currentPath)) return;

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(_currentPath));
            if (!document.RootElement.TryGetProperty("overrides", out var overrides)) return;
            foreach (var property in overrides.EnumerateObject())
                Items[property.Name] = property.Value.Deserialize<Override>() ?? new Override();
        }
        catch
        {
            Items.Clear();
        }
    }

    public static void ApplyTo(UiSceneDocument document)
    {
        foreach (var scene in document.Scenes)
        {
            foreach (var node in scene.Nodes)
            {
                if (!Items.TryGetValue(Key(scene.Id, node.Key), out var value)) continue;
                if (value.HasPlacement)
                    node.Placement = new PlacementSpec
                    {
                        Mode = PlacementMode.Solved,
                        X = value.X,
                        Y = value.Y,
                        Source = "layout-store"
                    };
                if (value.HasRect && value.Cx is > 0 && value.Cy is > 0)
                    node.Rect = new SceneRect(value.X, value.Y, value.Cx.Value, value.Cy.Value);
                node.RotationDeg = value.RotationDeg;
                node.FlipX = value.FlipX;
                node.FlipY = value.FlipY;
                if (value.Scale is > 0) node.Scale = value.Scale.Value;
                if (!string.IsNullOrEmpty(value.Fit)
                    && Enum.TryParse<FitMode>(value.Fit, true, out var fit)) node.Fit = fit;
                if (value.Opacity is >= 0 and <= 1) node.Opacity = value.Opacity.Value;
                if (value.Grid is { } grid && node.Grid != null)
                {
                    node.Grid.Cols = grid.Cols;
                    node.Grid.Rows = grid.Rows;
                    node.Grid.CellW = grid.CellW;
                    node.Grid.CellH = grid.CellH;
                    node.Grid.GapX = grid.GapX;
                    node.Grid.GapY = grid.GapY;
                    node.Grid.OriginX = grid.OriginX;
                    node.Grid.OriginY = grid.OriginY;
                }
            }
        }
    }

    public static void SetPlacement(string sceneId, string nodeKey, int x, int y, double rotation, bool flipX, bool flipY)
    {
        var key = Key(sceneId, nodeKey);
        if (!Items.TryGetValue(key, out var value)) Items[key] = value = new Override();
        value.X = x;
        value.Y = y;
        value.RotationDeg = rotation;
        value.FlipX = flipX;
        value.FlipY = flipY;
        value.HasPlacement = true;
    }

    public static void SetRect(string sceneId, string nodeKey, SceneRect rect, double rotation, bool flipX, bool flipY)
    {
        var key = Key(sceneId, nodeKey);
        if (!Items.TryGetValue(key, out var value)) Items[key] = value = new Override();
        value.X = rect.X;
        value.Y = rect.Y;
        value.Cx = rect.Cx;
        value.Cy = rect.Cy;
        value.RotationDeg = rotation;
        value.FlipX = flipX;
        value.FlipY = flipY;
        value.HasRect = true;
    }

    /// <summary>图片层：位置不变，只保存显示比例/适应方式/透明度（不写图片文件）。</summary>
    public static void SetImageDisplay(string sceneId, string nodeKey, double scale, FitMode fit, double opacity)
    {
        var key = Key(sceneId, nodeKey);
        if (!Items.TryGetValue(key, out var value)) Items[key] = value = new Override();
        value.Scale = scale > 0 ? scale : 1;
        value.Fit = fit.ToString().ToLowerInvariant();
        value.Opacity = Math.Clamp(opacity, 0, 1);
    }

    public static void SetGrid(string sceneId, string nodeKey, GridSpec grid)
    {
        var key = Key(sceneId, nodeKey);
        if (!Items.TryGetValue(key, out var value)) Items[key] = value = new Override();
        value.Grid = new GridOverride
        {
            Cols = grid.Cols,
            Rows = grid.Rows,
            CellW = grid.CellW,
            CellH = grid.CellH,
            GapX = grid.GapX,
            GapY = grid.GapY,
            OriginX = grid.OriginX,
            OriginY = grid.OriginY
        };
    }

    public static void Save()
    {
        if (_currentPath == null) return;
        var payload = new
        {
            schemaVersion = 2,
            note = "仅预览布局：对话框外框位置与变换、图鉴网格超参数；图片层不保存。",
            overrides = Items.ToDictionary(p => p.Key, p => new
            {
                x = p.Value.X, y = p.Value.Y,
                cx = p.Value.Cx, cy = p.Value.Cy,
                rotationDeg = p.Value.RotationDeg,
                flipX = p.Value.FlipX, flipY = p.Value.FlipY,
                scale = p.Value.Scale, fit = p.Value.Fit, opacity = p.Value.Opacity,
                hasPlacement = p.Value.HasPlacement, hasRect = p.Value.HasRect,
                grid = p.Value.Grid
            })
        };
        File.WriteAllText(_currentPath, JsonSerializer.Serialize(payload, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        }));
    }

    private static string? FindConfigDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 7 && directory != null; i++, directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "config", "ui-scenes");
            if (Directory.Exists(candidate)) return candidate;
        }
        return null;
    }
}
