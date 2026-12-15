using System.Security.Cryptography;
using TerrainMapManager.Models;

namespace TerrainMapManager.Core;

/// <summary>写回事务：唯一目标是 Hexzmap.e5 的地形格段。
/// 备份 → 等长写 → 复读 → 报告；prefix 与未改格原样保留；失败回滚。
/// 硬断言：任何目标落在只读底图集合内即拒绝写回。</summary>
public sealed class HexWriteTransaction
{
    private readonly ReadOnlyBaseMapSource _baseMaps;

    public HexWriteTransaction(ReadOnlyBaseMapSource baseMaps)
    {
        _baseMaps = baseMaps;
    }

    public sealed class SaveRequest
    {
        public required string HexFilePath { get; init; }
        public required TerrainMapInfo Slot { get; init; }
        public required byte[] NewCells { get; init; }
        public required TerrainBinding Binding { get; init; }
        public string NotesRoot { get; init; } = string.Empty;
        public string ProfileName { get; init; } = string.Empty;
    }

    public WriteReport Commit(SaveRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var hexPath = Path.GetFullPath(request.HexFilePath);
        var slot = request.Slot;
        var newCells = request.NewCells;

        // ---- 门禁 ----
        if (!File.Exists(hexPath))
            throw new InvalidOperationException("Hexzmap.e5 不存在，无法保存地形图。");

        // 只读硬断言：目标绝不能是地图底图或底图目录内文件
        if (_baseMaps.IsReadOnlyPath(hexPath))
            throw new InvalidOperationException("拒绝写入：目标落在只读地图底图集合内。本管理器只写地形图数据。");

        if (!slot.CanEdit)
            throw new InvalidOperationException($"地形图 {slot.MapId} 当前只读（{slot.State}），不能写回。");

        var binding = request.Binding;
        if (!binding.AuthorizesWrite ||
            !binding.MapId.Equals(slot.MapId, StringComparison.OrdinalIgnoreCase) ||
            binding.DirectoryEntryIndex != slot.DirectoryIndex ||
            binding.Width != slot.GridWidth || binding.Height != slot.GridHeight)
        {
            throw new InvalidOperationException("地形图缺少可信绑定（需精确编号绑定或用户确认的手动绑定），拒绝写回。");
        }

        var expected = checked(slot.GridWidth * slot.GridHeight);
        if (newCells.Length != expected)
            throw new InvalidOperationException($"地形格长度必须是 {slot.GridWidth}×{slot.GridHeight}={expected} 字节。");

        var offset = slot.DataOffset;
        var original = File.ReadAllBytes(hexPath);
        if (offset < 0 || (long)offset + newCells.Length > original.Length)
            throw new InvalidOperationException("Hexzmap 写入范围越界，已拒绝保存。");

        // 段边界校验：标准/行对齐段严格限制；旧版缺 2 字节段按用户要求允许覆盖下一段头（恰好 2 字节）。
        var overrun = slot.State == TerrainSlotState.LegacyTruncated ? 2 : 0;
        if (slot.FileOffset < 0 || slot.SegmentLength <= 0 ||
            (long)offset + newCells.Length > slot.SegmentEnd + overrun)
            throw new InvalidOperationException("地形格写回会越过当前段边界，已拒绝保存。");

        // ---- 预览/计划：只改变化的地形格字节 ----
        var output = (byte[])original.Clone();
        var changes = new List<WriteCellChange>();
        var changedBytes = 0;
        for (var i = 0; i < newCells.Length; i++)
        {
            var absolute = offset + i;
            if (output[absolute] == newCells[i]) continue;
            var oldValue = output[absolute];
            var newValue = newCells[i];
            output[absolute] = newValue;
            changedBytes++;
            changes.Add(new WriteCellChange
            {
                CellIndex = i,
                X = i % slot.GridWidth,
                Y = i / slot.GridWidth,
                AbsoluteOffset = absolute,
                OldValue = oldValue,
                NewValue = newValue,
                OldName = TerrainPalette.NameOf(oldValue),
                NewName = TerrainPalette.NameOf(newValue),
            });
        }

        if (changedBytes == 0)
            throw new InvalidOperationException("没有检测到地形格改动，无需保存。");

        if (output.Length != original.Length)
            throw new InvalidOperationException("写入前后文件长度不一致，已拒绝保存。");

        var report = new WriteReport
        {
            TargetPath = hexPath,
            BeforeSha256 = Sha256(original),
            AfterSha256 = Sha256(output),
            ChangedBytes = changedBytes,
            ChangedCells = changes.Count,
            Summary = $"保存地形图 {slot.MapId}（#{slot.DirectoryIndex}），{slot.GridWidth}×{slot.GridHeight}，改格 {changes.Count} 个，字节 {changedBytes}。",
            Changes = changes,
        };
        report.Metadata["MapId"] = slot.MapId;
        report.Metadata["BlockIndex"] = slot.DirectoryIndex.ToString();
        report.Metadata["DataOffset"] = $"0x{offset:X}";
        report.Metadata["Width"] = slot.GridWidth.ToString();
        report.Metadata["Height"] = slot.GridHeight.ToString();
        report.Metadata["SegmentLayout"] = slot.State.ToString();
        if (slot.State == TerrainSlotState.LegacyTruncated)
            report.Metadata["OverwritesNextHeader"] = "true";

        // ---- 备份 ----
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
        var backupPath = hexPath + $".bak_{stamp}";
        File.WriteAllBytes(backupPath, original);
        report.BackupPath = backupPath;

        // ---- 等长写 + 复读 + 失败回滚 ----
        var temp = hexPath + ".terrain-stage." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            // 写前复读：目标未被外部改动
            if (!File.ReadAllBytes(hexPath).AsSpan().SequenceEqual(original))
                throw new InvalidOperationException("写入预览后目标已被外部修改，请重新载入。");

            File.WriteAllBytes(temp, output);
            if (!Sha256(File.ReadAllBytes(temp)).Equals(report.AfterSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("临时文件哈希校验失败。");

            // 提交前再次确认未变
            if (!File.ReadAllBytes(hexPath).AsSpan().SequenceEqual(original))
                throw new InvalidOperationException("提交前目标已被外部修改，已取消写入。");

            File.Move(temp, hexPath, overwrite: true);

            // 复读校验：变化格区间与 newCells 一致，且整体哈希匹配
            var verify = File.ReadAllBytes(hexPath);
            if (!verify.AsSpan(offset, newCells.Length).SequenceEqual(newCells))
                throw new InvalidOperationException("地形图保存后地形格复读校验失败。");
            if (!Sha256(verify).Equals(report.AfterSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("写入后文件哈希校验失败。");
        }
        catch
        {
            // 回滚
            try
            {
                File.WriteAllBytes(temp, original);
                File.Move(temp, hexPath, overwrite: true);
                report.RollbackSucceeded = true;
            }
            catch
            {
                // 最后手段：直接写回备份字节
                File.WriteAllBytes(hexPath, original);
                report.RollbackSucceeded = true;
            }
            throw;
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* ignore */ }
        }

        // ---- 报告落盘（独立目录，不覆盖任何原始资源）----
        if (!string.IsNullOrWhiteSpace(request.NotesRoot) && !string.IsNullOrWhiteSpace(request.ProfileName))
        {
            var reportDir = Path.Combine(request.NotesRoot, "地形图管理器", Sanitize(request.ProfileName), "报告");
            Directory.CreateDirectory(reportDir);
            var reportPath = Path.Combine(reportDir, $"{slot.MapId}_{stamp}.json");
            File.WriteAllText(reportPath, System.Text.Json.JsonSerializer.Serialize(report, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        }

        return report;
    }

    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }
}
