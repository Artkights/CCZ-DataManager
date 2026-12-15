namespace TerrainMapManager.Models;

/// <summary>离线/未提交编辑草稿。只保存地形格，不含任何地图底图数据。</summary>
public sealed class TerrainDraft
{
    public int SchemaVersion { get; set; } = 1;
    public required string MapId { get; set; }
    public int GridWidth { get; set; }
    public int GridHeight { get; set; }
    public byte PrefixW { get; set; }
    public byte PrefixH { get; set; }
    public byte[] OriginalCells { get; set; } = Array.Empty<byte>();
    public byte[] Cells { get; set; } = Array.Empty<byte>();
    public TerrainBinding Binding { get; set; } = new();
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    public bool IsDirty => !OriginalCells.AsSpan().SequenceEqual(Cells);
}

public sealed class TerrainBinding
{
    public string MapId { get; set; } = string.Empty;
    public int DirectoryEntryIndex { get; set; } = -1;
    public int Width { get; set; }
    public int Height { get; set; }
    public TerrainBindingSource Source { get; set; } = TerrainBindingSource.Unresolved;
    public string Evidence { get; set; } = string.Empty;

    public bool AuthorizesWrite
        => DirectoryEntryIndex >= 0 &&
           (Source == TerrainBindingSource.ExactMapNumber ||
            (Source == TerrainBindingSource.Manual && UserConfirmed));

    public bool UserConfirmed { get; set; }
}

public enum TerrainBindingSource
{
    Unresolved,
    ExactMapNumber,
    Manual,
    SizeSuggestion,
}
