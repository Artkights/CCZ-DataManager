namespace RangeManager.App;

/// <summary>
/// Read-only runtime diagnosis plus one-click repair from a snapshot, a
/// transaction backup or a user-selected reference EXE. The dialog never
/// writes E5 files and always goes through RangeSaveTransaction (automatic
/// backup of the damaged executable).
/// </summary>
public sealed class RangeRepairDialog : Form
{
    private readonly string _root;
    private readonly RangeRuntimeProbe _probe;
    private readonly Label _summary = new() { AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(0, 0, 0, 6) };
    private readonly TextBox _evidence = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        WordWrap = true,
        BackColor = SystemColors.Window
    };
    private readonly ListView _sources = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        MultiSelect = false,
        HideSelection = false
    };
    private readonly Button _repair = new() { Text = "修复", AutoSize = true, Enabled = false };
    private readonly Button _browse = new() { Text = "浏览参考 EXE…", AutoSize = true };
    private readonly Button _cancel = new() { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel };
    private readonly ListView _icons = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        MultiSelect = false,
        HideSelection = false
    };
    private readonly Button _iconRefresh = new() { Text = "刷新图标体检", AutoSize = true };
    private readonly Button _iconKey = new() { Text = "去底写24bpp键", AutoSize = true };
    private readonly Button _iconIndex = new() { Text = "转8bpp", AutoSize = true };
    private readonly Button _iconRestore = new() { Text = "恢复原图标…", AutoSize = true };

    public bool Repaired { get; private set; }

    public RangeRepairDialog(string root, RangeRuntimeProbe probe)
    {
        _root = Path.GetFullPath(root);
        _probe = probe;
        Text = "范围运行时体检与修复";
        StartPosition = FormStartPosition.CenterParent;
        Width = 940;
        Height = 780;
        MinimumSize = new Size(720, 560);

        _summary.Text =
            $"体检结果：{probe.Status}\r\n{probe.Summary}\r\nEXE：{Path.Combine(_root, "Ekd5.exe")}";
        _summary.ForeColor = probe.RequiresRepair ? Color.Firebrick : Color.ForestGreen;
        _evidence.Text = probe.Evidence.Count == 0
            ? "（无额外证据）"
            : string.Join("\r\n", probe.Evidence);

        _sources.Columns.Add("来源", 300);
        _sources.Columns.Add("时间", 160);
        _sources.Columns.Add("版本", 70);
        _sources.Columns.Add("范围数", 70);
        _sources.SelectedIndexChanged += (_, _) => _repair.Enabled = _probe.RequiresRepair && _sources.SelectedItems.Count == 1;

        _repair.Click += (_, _) => RepairSelected();
        _browse.Click += (_, _) => BrowseReference();
        _cancel.Click += (_, _) => Close();

        _icons.Columns.Add("资源", 70);
        _icons.Columns.Add("尺寸", 80);
        _icons.Columns.Add("位深", 60);
        _icons.Columns.Add("透明像素", 90);
        _icons.Columns.Add("状态", 520);
        _iconRefresh.Click += (_, _) => LoadIcons();
        _iconKey.Click += (_, _) => FixIcons(IconFixMode.Key24);
        _iconIndex.Click += (_, _) => FixIcons(IconFixMode.Index8);
        _iconRestore.Click += (_, _) => FixIcons(IconFixMode.Restore);
        var iconButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true,
            Padding = new Padding(0, 4, 0, 0)
        };
        iconButtons.Controls.AddRange([_iconRefresh, _iconKey, _iconIndex, _iconRestore]);
        var iconPanel = new GroupBox
        {
            Text = "图标兼容性（2/341、2/343、2/344）",
            Dock = DockStyle.Fill,
            Padding = new Padding(6)
        };
        iconPanel.Controls.Add(_icons);
        iconPanel.Controls.Add(iconButtons);

        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(0, 6, 0, 0)
        };
        bottom.Controls.AddRange([_cancel, _repair, _browse]);

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(10)
        };
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 20));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 24));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 56));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.Controls.Add(_summary, 0, 0);
        table.Controls.Add(_evidence, 0, 1);
        table.Controls.Add(iconPanel, 0, 2);
        table.Controls.Add(_sources, 0, 3);
        table.Controls.Add(bottom, 0, 4);
        Controls.Add(table);

        LoadSources();
    }

    private void LoadSources()
    {
        _sources.Items.Clear();
        IReadOnlyList<RangeRepairSourceInfo> found;
        try
        {
            found = RangeRuntimeHealth.FindRepairSources(_root);
        }
        catch (Exception ex)
        {
            _summary.Text += "\r\n读取修复源失败：" + ex.Message;
            found = [];
        }
        foreach (var info in found) AddSource(info);
        if (_sources.Items.Count > 0) _sources.Items[0].Selected = true;
        if (_probe.RequiresRepair && _sources.Items.Count == 0)
            _summary.Text += "\r\n未找到自快照或备份，请用“浏览参考 EXE…”选择一份含范围扩展区的 Ekd5.exe。";
        if (!_probe.RequiresRepair)
        {
            _repair.Enabled = false;
            _summary.Text += "\r\n运行时正常，无需修复。";
        }
        LoadIcons();
    }

    private void LoadIcons()
    {
        _icons.Items.Clear();
        IReadOnlyList<IconCompatibilityInfo> icons;
        try
        {
            icons = IconCompatibilityProbe.Probe(Path.Combine(_root, "Ekd5.exe"));
        }
        catch (Exception ex)
        {
            _icons.Items.Add(new ListViewItem(new[] { "体检失败", "", "", "", ex.Message }));
            return;
        }
        foreach (var icon in icons)
        {
            var item = new ListViewItem(icon.Id.ToString());
            item.SubItems.Add($"{icon.Width}x{icon.Height}");
            item.SubItems.Add($"{icon.BitCount}bpp");
            item.SubItems.Add(icon.BitCount == 8
                ? icon.TransparentIndexPixels.ToString()
                : icon.MagentaKeyPixels.ToString());
            item.SubItems.Add(icon.Summary);
            item.ForeColor = icon.Status switch
            {
                IconCompatibilityStatus.Unkeyed24bpp => Color.Firebrick,
                IconCompatibilityStatus.Native8bpp or IconCompatibilityStatus.Keyed24bpp => Color.ForestGreen,
                _ => SystemColors.ControlText
            };
            _icons.Items.Add(item);
        }
    }

    private void FixIcons(IconFixMode mode)
    {
        string exePath = Path.Combine(_root, "Ekd5.exe");
        byte[] baseline;
        try
        {
            baseline = File.ReadAllBytes(exePath);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "读取 EXE 失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        string? reference = null;
        if (mode == IconFixMode.Restore)
        {
            using var picker = new OpenFileDialog
            {
                Title = "选择含原图标的参考 EXE（例如改图标前的 Ekd5.exe）",
                Filter = "Ekd5.exe|Ekd5*.exe|可执行文件|*.exe"
            };
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            reference = picker.FileName;
        }
        var confirm = MessageBox.Show(this,
            $"将对 341/343/344 执行：{ModeText(mode)}。\r\n写入前会自动备份 Ekd5.exe，并重新复读范围扩展区。是否继续？",
            "确认图标修复", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (confirm != DialogResult.Yes) return;
        try
        {
            _iconRefresh.Enabled = _iconKey.Enabled = _iconIndex.Enabled = _iconRestore.Enabled = false;
            byte[]? candidate = IconRepairService.Apply(baseline, reference, mode, 24,
                out var iconReport, out string error);
            if (candidate == null) throw new InvalidDataException(error);
            using (var game = new GameBase(_root, candidate))
                _ = ManagedRangeRuntime.ReadState(game)
                    ?? throw new InvalidDataException("图标修改后范围扩展区无法复读");
            RangeSaveTransaction.Commit(_root,
                new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase) { [exePath] = candidate },
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [exePath] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(baseline))
                });
            LoadIcons();
            MessageBox.Show(this, "图标修复完成：\r\n" + string.Join("\r\n", iconReport!.Messages),
                "图标修复", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "图标修复失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _iconRefresh.Enabled = _iconKey.Enabled = _iconIndex.Enabled = _iconRestore.Enabled = true;
        }
    }

    private static string ModeText(IconFixMode mode) => mode switch
    {
        IconFixMode.Key24 => "去底并写 24bpp 洋红透明键",
        IconFixMode.Index8 => "去底并转为 8bpp 调色板图",
        IconFixMode.Restore => "从参考 EXE 恢复原图标",
        _ => "不修改图标"
    };

    private void AddSource(RangeRepairSourceInfo info)
    {
        var item = new ListViewItem(info.Label) { Tag = info };
        item.SubItems.Add(info.CreatedUtc?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "-");
        item.SubItems.Add(info.VersionText);
        item.SubItems.Add(info.BindingCount.ToString());
        _sources.Items.Add(item);
    }

    private void BrowseReference()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "选择含范围扩展区的参考 EXE（例如改图标前的 Ekd5.exe）",
            Filter = "Ekd5.exe|Ekd5*.exe|可执行文件|*.exe"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var state = RangeRepairService.LoadState(dialog.FileName, out string error);
        if (state == null)
        {
            MessageBox.Show(this, error, "参考 EXE 不可用", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var info = new RangeRepairSourceInfo(RangeRepairSourceKind.ReferenceFile,
            "参考 " + Path.GetFileName(dialog.FileName), dialog.FileName,
            File.GetLastWriteTime(dialog.FileName), RangeRuntimeHealth.VersionText(state.Version),
            state.Bindings.Count);
        AddSource(info);
        _sources.Items[^1].Selected = true;
    }

    private void RepairSelected()
    {
        if (!_probe.RequiresRepair) return;
        if (_sources.SelectedItems.Count != 1) return;
        var info = _sources.SelectedItems[0].Tag as RangeRepairSourceInfo;
        if (info == null) return;
        var state = RangeRepairService.LoadState(info.Path, out string error);
        if (state == null)
        {
            MessageBox.Show(this, error, "修复源不可用", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var confirm = MessageBox.Show(this,
            $"将从以下来源修复运行时：\r\n{info.Label}\r\n\r\n修复前会自动备份当前 Ekd5.exe。是否继续？",
            "确认修复", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (confirm != DialogResult.Yes) return;
        try
        {
            _repair.Enabled = false;
            _browse.Enabled = false;
            var report = RangeRepairService.RepairFromState(_root, state, info.Label);
            Repaired = true;
            MessageBox.Show(this,
                $"修复成功。\r\n扩展记录：{report.BindingCount}\r\n扩展块：0x{report.BlockStartVa:X8}\r\n" +
                $"备份：{Path.GetFileName(report.BackupPath)}\r\n新 EXE SHA256：{report.ExeSha256[..16]}…",
                "修复完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "修复失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _repair.Enabled = true;
            _browse.Enabled = true;
        }
    }
}
