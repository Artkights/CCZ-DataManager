namespace TerrainMapManager.Models;

/// <summary>写回报告：SHA256、变更统计、备份路径、元数据。可通过 JSON 落盘审计。</summary>
public sealed class WriteReport
{
    public string OperationKind { get; set; } = "地形图地形格写入";
    public string TargetPath { get; set; } = string.Empty;
    public string BackupPath { get; set; } = string.Empty;
    public string BeforeSha256 { get; set; } = string.Empty;
    public string AfterSha256 { get; set; } = string.Empty;
    public int ChangedBytes { get; set; }
    public int ChangedCells { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public string Summary { get; set; } = string.Empty;
    public bool RollbackSucceeded { get; set; }
    public Dictionary<string, string> Metadata { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<WriteCellChange> Changes { get; set; } = new();
}

public sealed class WriteCellChange
{
    public int CellIndex { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int AbsoluteOffset { get; set; }
    public byte OldValue { get; set; }
    public byte NewValue { get; set; }
    public string OldName { get; set; } = string.Empty;
    public string NewName { get; set; } = string.Empty;
}
