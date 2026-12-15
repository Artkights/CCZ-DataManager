using System.Drawing;
using System.Text;
using System.Windows.Forms;
using Ccz.ManagerUi;
using UiManager.App.Canvas;
using UiManager.Core;
using UiManager.Core.Assets;
using UiManager.Core.Commit;

namespace UiManager.App.Pages;

/// <summary>
/// 内嵌图标素材：只读枚举 Ekd5.exe / DLL 的 RT_BITMAP / RT_ICON / RT_CURSOR，
/// 支持预览、导出与 RT_BITMAP 受控写回（写前备份、写后复读）。
/// </summary>
public sealed class EmbeddedAssetPage : UserControl, IUiPage
{
    private readonly UiWorkspace _workspace;
    private readonly ListView _list = new();
    private readonly PictureBox _preview = new();
    private readonly Label _detail = new();
    private readonly Label _status = new();
    private readonly ComboBox _container = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly ComboBox _type = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    private readonly ComboBox _zoom = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 78 };
    private readonly TextBox _search = new() { Width = 180 };
    private readonly CheckBox _onlyWritable = new() { Text = "只看可写", AutoSize = true };
    private readonly Button _exportPng = new() { Text = "导出 PNG…", AutoSize = true };
    private readonly Button _exportBmp = new() { Text = "导出 BMP…", AutoSize = true };
    private readonly Button _exportIco = new() { Text = "导出 ICO…", AutoSize = true };
    private readonly Button _exportRes = new() { Text = "导出 RES…", AutoSize = true };
    private readonly Button _exportRc = new() { Text = "导出 RC…", AutoSize = true };
    private readonly Button _exportRaw = new() { Text = "导出原始…", AutoSize = true };
    private readonly Button _replace = new() { Text = "替换…", AutoSize = true };
    private readonly Button _restore = new() { Text = "恢复原样", AutoSize = true };
    private readonly Button _refresh = new() { Text = "刷新", AutoSize = true };
    private readonly Button _copyList = new() { Text = "复制资源清单", AutoSize = true };

    private readonly Dictionary<int, PendingReplace> _pending = new();

    private EmbeddedAssetSlot? _selected;

    private sealed record PendingReplace(EmbeddedAssetSlot Slot, byte[] Dib, Bitmap Preview,
        int Width, int Height, int BitCount);

    public EmbeddedAssetPage(UiWorkspace workspace)
    {
        _workspace = workspace;
        View = this;
        BuildLayout();
        FillContainers();
        FillTypes();
        RefreshList();
        UpdateButtons();
    }

    public string PageTitle => "图标素材";
    public Control View { get; }
    public bool HasChanges => _pending.Count > 0;
    public int ChangeCount => _pending.Count;

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(6)
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));

        var bar = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = ManagerUiStyle.ToolbarColor };
        bar.Controls.Add(new Label { Text = "容器：", AutoSize = true, Margin = new Padding(0, 8, 0, 0) });
        bar.Controls.Add(_container);
        bar.Controls.Add(new Label { Text = "类型：", AutoSize = true, Margin = new Padding(8, 8, 0, 0) });
        bar.Controls.Add(_type);
        bar.Controls.Add(new Label { Text = "搜索：", AutoSize = true, Margin = new Padding(8, 8, 0, 0) });
        bar.Controls.Add(_search);
        bar.Controls.Add(_onlyWritable);
        bar.Controls.Add(_refresh);
        _container.SelectedIndexChanged += (_, _) => RefreshList();
        _type.SelectedIndexChanged += (_, _) => RefreshList();
        _search.TextChanged += (_, _) => RefreshList();
        _onlyWritable.CheckedChanged += (_, _) => RefreshList();
        _refresh.Click += (_, _) =>
        {
            _workspace.ReloadEmbedded();
            RefreshList();
        };
        root.Controls.Add(bar, 0, 0);

        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 58));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 42));

        _list.Dock = DockStyle.Fill;
        _list.View = System.Windows.Forms.View.Details;
        _list.FullRowSelect = true;
        _list.MultiSelect = false;
        _list.HideSelection = false;
        _list.Columns.Add("类型", 170);
        _list.Columns.Add("ID", 60);
        _list.Columns.Add("语言", 72);
        _list.Columns.Add("尺寸", 96);
        _list.Columns.Add("位深", 70);
        _list.Columns.Add("字节", 80);
        _list.Columns.Add("角色", 260);
        _list.Columns.Add("状态", 110);
        _list.SelectedIndexChanged += (_, _) => OnSelected();
        _list.Resize += (_, _) => AdjustColumns();
        body.Controls.Add(_list, 0, 0);

        var previewHost = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        previewHost.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        previewHost.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        previewHost.RowStyles.Add(new RowStyle(SizeType.Absolute, 132));

        var zoomBar = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        zoomBar.Controls.Add(new Label { Text = "预览倍率：", AutoSize = true, Margin = new Padding(0, 8, 0, 0) });
        zoomBar.Controls.Add(_zoom);
        _zoom.Items.AddRange(new object[] { "1×", "2×", "4×", "8×" });
        _zoom.SelectedIndex = 0;
        _zoom.SelectedIndexChanged += (_, _) => _preview.Invalidate();
        previewHost.Controls.Add(zoomBar, 0, 0);

        _preview.Dock = DockStyle.Fill;
        _preview.BackColor = Color.FromArgb(40, 40, 44);
        _preview.Paint += PaintPreview;
        previewHost.Controls.Add(_preview, 0, 1);

        _detail.Dock = DockStyle.Fill;
        _detail.AutoSize = false;
        _detail.Padding = new Padding(4);
        _detail.ForeColor = Color.FromArgb(60, 60, 60);
        previewHost.Controls.Add(_detail, 0, 2);
        body.Controls.Add(previewHost, 0, 1);
        root.Controls.Add(body, 0, 1);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = ManagerUiStyle.ToolbarColor };
        foreach (var button in new[] { _exportPng, _exportBmp, _exportIco, _exportRes, _exportRc, _exportRaw,
                     _replace, _restore, _copyList })
            actions.Controls.Add(button);
        _exportPng.Click += (_, _) => ExportPng();
        _exportBmp.Click += (_, _) => ExportBmp();
        _exportIco.Click += (_, _) => ExportIco();
        _exportRes.Click += (_, _) => ExportRes();
        _exportRc.Click += (_, _) => ExportRc();
        _exportRaw.Click += (_, _) => ExportRaw();
        _replace.Click += (_, _) => ReplaceSelected();
        _restore.Click += (_, _) => RestoreSelected();
        _copyList.Click += (_, _) => CopyInventory();
        root.Controls.Add(actions, 0, 2);

        _status.Dock = DockStyle.Fill;
        _status.Padding = new Padding(6, 4, 0, 0);
        _status.ForeColor = Color.DimGray;
        root.Controls.Add(_status, 0, 3);

        Controls.Add(root);
    }

    private void FillContainers()
    {
        _container.Items.Add("全部容器");
        foreach (var file in _workspace.EmbeddedAssets.Files) _container.Items.Add(file);
        // 默认先看 Ekd5.exe 内嵌条带/快捷按钮/应用图标，而不是字母序第一的 Cmdicon。
        _container.SelectedIndex = _container.Items.Count > 1 ? 1 : 0;
    }

    private void FillTypes()
    {
        _type.Items.AddRange(new object[] { "全部类型", "RT_BITMAP", "RT_ICON", "RT_GROUP_ICON", "RT_CURSOR", "RT_GROUP_CURSOR" });
        _type.SelectedIndex = 0;
    }

    private void RefreshList()
    {
        if (_list.Columns.Count == 0) return;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var slot in _workspace.EmbeddedAssets.Slots)
        {
            if (_container.SelectedIndex > 0 &&
                !string.Equals(slot.FileName, _container.Text, StringComparison.OrdinalIgnoreCase)) continue;
            if (_type.SelectedIndex > 0 && slot.TypeName != _type.Text) continue;
            if (_onlyWritable.Checked && !slot.Editable) continue;
            if (!MatchesSearch(slot)) continue;

            var item = new ListViewItem(slot.TypeName) { Tag = slot };
            item.SubItems.Add(slot.NameId.ToString());
            item.SubItems.Add(slot.LangId.ToString());
            item.SubItems.Add(slot.SizeText);
            item.SubItems.Add(slot.BitCount > 0 ? $"{slot.BitCount}bpp" : "—");
            item.SubItems.Add(slot.ByteLength.ToString("N0"));
            item.SubItems.Add(slot.Role);
            item.SubItems.Add(StatusOf(slot));
            _list.Items.Add(item);
        }
        _list.EndUpdate();
        AdjustColumns();
        _status.Text = $"共 {_list.Items.Count} 项 · {_workspace.EmbeddedAssets.Slots.Count} 项总资源 · 待写入 {_pending.Count} 项";
        if (_list.Items.Count > 0)
        {
            _list.Items[0].Selected = true;
            _list.Select();
            OnSelected();
        }
        else
        {
            _selected = null;
            _preview.Invalidate();
            _detail.Text = "没有匹配的资源。";
            UpdateButtons();
        }
    }

    /// <summary>角色列吸收右侧剩余宽度，避免 548 项资源出现无谓的省略号。</summary>
    private void AdjustColumns()
    {
        if (_list.Columns.Count < 8) return;
        int fixedWidth = 170 + 60 + 72 + 96 + 70 + 80 + 110;
        int available = _list.Width - fixedWidth - SystemInformation.VerticalScrollBarWidth - 8;
        _list.Columns[6].Width = Math.Max(180, available);
    }

    private bool MatchesSearch(EmbeddedAssetSlot slot)
    {
        var text = _search.Text.Trim();
        if (text.Length == 0) return true;
        return slot.Role.Contains(text, StringComparison.OrdinalIgnoreCase)
               || slot.NameId.ToString().Contains(text, StringComparison.Ordinal)
               || slot.TypeName.Contains(text, StringComparison.OrdinalIgnoreCase)
               || slot.FileName.Contains(text, StringComparison.OrdinalIgnoreCase);
    }

    private string StatusOf(EmbeddedAssetSlot slot) =>
        _pending.ContainsKey(KeyOf(slot)) ? "待写入"
        : slot.Editable ? "可写"
        : slot.DecodeState == EmbeddedDecodeState.CursorOnly ? "只读(指针)"
        : slot.Kind is EmbeddedResourceKind.IconGroup or EmbeddedResourceKind.CursorGroup ? "只读(组)"
        : "只读";

    private static int KeyOf(EmbeddedAssetSlot slot) =>
        HashCode.Combine(slot.FileName.ToLowerInvariant(), slot.TypeId, slot.NameId, slot.LangId);

    private void OnSelected()
    {
        if (_list.SelectedItems.Count == 0) return;
        _selected = _list.SelectedItems[0].Tag as EmbeddedAssetSlot;
        UpdatePreview();
        UpdateDetail();
        UpdateButtons();
    }

    private void UpdatePreview() => _preview.Invalidate();

    private void UpdateDetail()
    {
        if (_selected == null) { _detail.Text = ""; return; }
        var slot = _selected;
        var builder = new StringBuilder();
        builder.AppendLine($"{slot.FileName} · {slot.TypeName} {slot.NameId}（语言 {slot.LangId}）");
        builder.AppendLine($"尺寸 {slot.SizeText} · 位深 {(slot.BitCount > 0 ? slot.BitCount + "bpp" : "—")} · {slot.ByteLength:N0} B");
        if (slot.IsPng) builder.AppendLine("格式：PNG 压缩图标（RT_ICON）");
        if (slot.Kind == EmbeddedResourceKind.Cursor)
            builder.AppendLine($"热点：({slot.HotspotX}, {slot.HotspotY})（替换时原样保留）");
        if (slot.Kind is EmbeddedResourceKind.IconGroup or EmbeddedResourceKind.CursorGroup)
        {
            var entries = _workspace.EmbeddedAssets.ReadGroupEntries(slot);
            builder.AppendLine($"组内条目：{entries.Count} 个");
            foreach (var entry in entries)
                builder.AppendLine($"  · {entry.SizeText} · {entry.BitCount}bpp · {entry.BytesInRes:N0} B · 图像 {entry.ImageId}");
        }
        builder.AppendLine($"角色：{slot.Role}");
        if (!string.IsNullOrEmpty(slot.Note)) builder.AppendLine($"证据：{slot.Note}");
        builder.AppendLine(slot.Editable
            ? slot.Kind switch
            {
                EmbeddedResourceKind.Cursor => "可写：RT_CURSOR（同尺寸，重编码 32bpp，热点保留）",
                EmbeddedResourceKind.Icon => "可写：RT_ICON（同/改尺寸，写回时同步组目录）",
                _ => "可写：RT_BITMAP（8/24/32bpp，同尺寸优先）"
            }
            : $"只读：{slot.DecodeState}");
        _detail.Text = builder.ToString();
    }

    private void UpdateButtons()
    {
        bool has = _selected != null;
        bool bitmap = has && _selected!.Kind == EmbeddedResourceKind.Bitmap;
        bool icon = has && _selected!.Kind is EmbeddedResourceKind.Icon or EmbeddedResourceKind.IconGroup;
        _exportPng.Enabled = has;
        _exportBmp.Enabled = bitmap;
        _exportIco.Enabled = icon;
        _exportRes.Enabled = has;
        _exportRc.Enabled = _list.Items.Count > 0;
        _exportRaw.Enabled = has;
        _replace.Enabled = has && _selected!.Editable;
        _restore.Enabled = has && _pending.ContainsKey(KeyOf(_selected!));
    }

    private void PaintPreview(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(_preview.BackColor);
        if (_selected == null) return;

        var target = _selected;
        PendingReplace? pending = _pending.TryGetValue(KeyOf(target), out var p) ? p : null;
        var image = pending?.Preview ?? Decode(target);
        if (image == null)
        {
            TextRenderer.DrawText(g, "无法解码（可能是不支持的 DIB 变体）",
                new Font("Microsoft YaHei UI", 9f), _preview.ClientRectangle, Color.Gray,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }

        float zoom = _zoom.SelectedIndex switch { 0 => 1f, 1 => 2f, 2 => 4f, _ => 8f };
        int availW = Math.Max(1, _preview.ClientSize.Width - 12);
        int availH = Math.Max(1, _preview.ClientSize.Height - 12);
        // 倍率是上限：图像超出预览区时自动缩到刚好完整，避免条带被左右裁切。
        zoom = Math.Min(zoom, Math.Min(availW / (float)image.Width, availH / (float)image.Height));
        if (zoom <= 0.02f) zoom = 0.02f;
        int w = Math.Max(1, (int)Math.Round(image.Width * zoom));
        int h = Math.Max(1, (int)Math.Round(image.Height * zoom));
        int x = (Math.Max(1, _preview.ClientSize.Width) - w) / 2;
        int y = (Math.Max(1, _preview.ClientSize.Height) - h) / 2;

        for (int row = 0; row * 16 < h; row++)
        for (int col = 0; col * 16 < w; col++)
        {
            int cw = Math.Min(16, w - col * 16);
            int ch = Math.Min(16, h - row * 16);
            using var brush = new SolidBrush((row + col) % 2 == 0
                ? Color.FromArgb(62, 62, 68) : Color.FromArgb(48, 48, 52));
            g.FillRectangle(brush, x + col * 16, y + row * 16, cw, ch);
        }

        var old = g.InterpolationMode;
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
        g.DrawImage(image, new Rectangle(x, y, w, h));
        g.InterpolationMode = old;
        using var pen = new Pen(Color.FromArgb(120, 255, 255, 255));
        g.DrawRectangle(pen, x - 1, y - 1, w + 1, h + 1);
    }

    private Bitmap? Decode(EmbeddedAssetSlot slot)
    {
        var raw = _workspace.EmbeddedAssets.ReadRaw(slot);
        if (raw.Length == 0) return null;
        if (slot.Kind is EmbeddedResourceKind.IconGroup or EmbeddedResourceKind.CursorGroup)
        {
            int type = slot.Kind == EmbeddedResourceKind.IconGroup ? 3 : 1;
            return _workspace.EmbeddedAssets.Find(slot.FileName, type, slot.GroupImageId) is { } child
                ? PeBitmapDecoder.Decode(_workspace.EmbeddedAssets.ReadRaw(child), child.TypeId)
                : null;
        }
        return PeBitmapDecoder.Decode(raw, slot.TypeId);
    }

    private void ExportPng()
    {
        if (_selected == null) return;
        using var bitmap = Decode(_selected);
        if (bitmap == null) { Warn("该资源无法解码为图片。"); return; }
        using var dialog = new SaveFileDialog
        {
            Title = "导出 PNG",
            FileName = $"{Path.GetFileNameWithoutExtension(_selected.FileName)}_{_selected.TypeId}_{_selected.NameId}.png",
            Filter = "PNG|*.png"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        bitmap.Save(dialog.FileName, System.Drawing.Imaging.ImageFormat.Png);
        _status.Text = $"已导出 {dialog.FileName}";
    }

    private void ExportBmp()
    {
        if (_selected == null) return;
        var raw = _workspace.EmbeddedAssets.ReadRaw(_selected);
        if (raw.Length < 40) { Warn("不是有效的 DIB。"); return; }
        using var dialog = new SaveFileDialog
        {
            Title = "导出 BMP",
            FileName = $"{Path.GetFileNameWithoutExtension(_selected.FileName)}_{_selected.NameId}.bmp",
            Filter = "BMP|*.bmp"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        int palette = (int)BitConverter.ToUInt32(raw, 32);
        if (palette == 0)
        {
            int bpp = BitConverter.ToUInt16(raw, 14);
            if (bpp <= 8) palette = 1 << bpp;
        }
        int offset = 14 + 40 + palette * 4;
        var file = new byte[raw.Length + 14];
        file[0] = (byte)'B';
        file[1] = (byte)'M';
        BitConverter.TryWriteBytes(file.AsSpan(2), file.Length);
        BitConverter.TryWriteBytes(file.AsSpan(10), offset);
        raw.CopyTo(file, 14);
        File.WriteAllBytes(dialog.FileName, file);
        _status.Text = $"已导出 {dialog.FileName}";
    }

    private void ExportIco()
    {
        if (_selected == null) return;
        var raw = _workspace.EmbeddedAssets.ReadRaw(_selected);
        if (raw.Length == 0) return;
        using var dialog = new SaveFileDialog
        {
            Title = "导出 ICO",
            FileName = $"{Path.GetFileNameWithoutExtension(_selected.FileName)}_{_selected.NameId}.ico",
            Filter = "ICO|*.ico"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var file = BuildIco(_selected, raw);
        File.WriteAllBytes(dialog.FileName, file);
        _status.Text = $"已导出 {dialog.FileName}";
    }

    /// <summary>导出标准 .res（Resource Hacker「Save as .res」等价物），可直接 rc/link 复用。</summary>
    private void ExportRes()
    {
        if (_selected == null) return;
        var raw = _workspace.EmbeddedAssets.ReadRaw(_selected);
        if (raw.Length == 0) { Warn("资源数据为空。"); return; }
        using var dialog = new SaveFileDialog
        {
            Title = "导出 RES",
            FileName = $"{Path.GetFileNameWithoutExtension(_selected.FileName)}_{_selected.TypeId}_{_selected.NameId}.res",
            Filter = "RES|*.res"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var bytes = ResFileWriter.Build(new[] { new ResFileWriter.Item(_selected.TypeId, _selected.NameId, raw) });
        File.WriteAllBytes(dialog.FileName, bytes);
        _status.Text = $"已导出 {dialog.FileName}（{bytes.Length:N0} B）";
    }

    /// <summary>导出当前列表为 .rc 脚本 + 同名 .bin（Resource Hacker「Save as .rc」风格）。</summary>
    private void ExportRc()
    {
        var slots = new List<(EmbeddedAssetSlot Slot, byte[] Data)>();
        foreach (ListViewItem item in _list.Items)
        {
            if (item.Tag is not EmbeddedAssetSlot slot) continue;
            var raw = _workspace.EmbeddedAssets.ReadRaw(slot);
            if (raw.Length > 0) slots.Add((slot, raw));
        }
        if (slots.Count == 0) { Warn("当前列表没有可导出的资源。"); return; }

        using var dialog = new SaveFileDialog
        {
            Title = "导出 RC",
            FileName = "界面资源.rc",
            Filter = "资源脚本|*.rc"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        string prefix = Path.GetFileNameWithoutExtension(dialog.FileName);
        string text = ResourceScriptWriter.Build(slots, prefix, out var binaries);
        File.WriteAllText(dialog.FileName, text, new UTF8Encoding(false));
        string directory = Path.GetDirectoryName(dialog.FileName) ?? ".";
        foreach (var (fileName, data) in binaries)
            File.WriteAllBytes(Path.Combine(directory, fileName), data);
        _status.Text = $"已导出 {slots.Count} 项到 {dialog.FileName}，并写出 {binaries.Count} 个 .bin。";
    }

    private void ExportRaw()
    {
        if (_selected == null) return;
        var raw = _workspace.EmbeddedAssets.ReadRaw(_selected);
        if (raw.Length == 0) { Warn("资源数据为空。"); return; }
        using var dialog = new SaveFileDialog
        {
            Title = "导出原始资源",
            FileName = $"{Path.GetFileNameWithoutExtension(_selected.FileName)}_{_selected.TypeId}_{_selected.NameId}.bin",
            Filter = "二进制|*.bin|所有文件|*.*"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllBytes(dialog.FileName, raw);
        _status.Text = $"已导出 {dialog.FileName}（{raw.Length:N0} B）";
    }

    private static byte[] BuildIco(EmbeddedAssetSlot slot, byte[] raw)
    {
        var file = new byte[6 + 16 + raw.Length];
        BitConverter.TryWriteBytes(file.AsSpan(0), (short)0);
        BitConverter.TryWriteBytes(file.AsSpan(2), (short)1);
        BitConverter.TryWriteBytes(file.AsSpan(4), (short)1);
        file[6] = (byte)(slot.Width >= 256 ? 0 : slot.Width);
        file[7] = (byte)(slot.Height >= 256 ? 0 : slot.Height);
        file[8] = 0;
        file[9] = 0;
        BitConverter.TryWriteBytes(file.AsSpan(10), (short)1);
        BitConverter.TryWriteBytes(file.AsSpan(12), (short)slot.BitCount);
        BitConverter.TryWriteBytes(file.AsSpan(14), raw.Length);
        BitConverter.TryWriteBytes(file.AsSpan(18), 22);
        raw.CopyTo(file, 22);
        return file;
    }

    private void ReplaceSelected()
    {
        if (_selected is not { } slot || !slot.Editable) return;
        using var dialog = new OpenFileDialog
        {
            Title = $"替换 {slot.FileName} · {slot.TypeName} {slot.NameId}（{slot.SizeText}）",
            Filter = "图片|*.png;*.bmp;*.jpg;*.jpeg|所有文件|*.*"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        Bitmap source;
        try
        {
            // 先经 Image.FromStream 解出，再由 Bitmap 拷贝：GDI+ 直接 new Bitmap(path)
            // 对 1bpp 单色 PNG（如从旧指针导出的图）会抛「Parameter is not valid」。
            using var stream = File.OpenRead(dialog.FileName);
            using var image = Image.FromStream(stream, useEmbeddedColorManagement: false,
                validateImageData: false);
            source = new Bitmap(image);
        }
        catch (Exception ex) { Warn($"无法读取图片：{ex.Message}"); return; }

        bool isIcon = slot.Kind == EmbeddedResourceKind.Icon;
        bool isCursor = slot.Kind == EmbeddedResourceKind.Cursor;
        int newWidth = slot.Width;
        int newHeight = slot.Height;

        if (source.Width != slot.Width || source.Height != slot.Height)
        {
            if (isIcon)
            {
                // RT_ICON 允许改尺寸：写回时同步组目录（w/h/bpp/bytes），Windows 与引擎均按组选图。
                if (source.Width is < 1 or > 256 || source.Height is < 1 or > 256)
                {
                    Warn("图标尺寸必须在 1..256 之间。");
                    source.Dispose();
                    return;
                }
                var answer = MessageBox.Show(this,
                    $"将把图标 {slot.SizeText} 改为 {source.Width}×{source.Height}，并同步组目录。\n" +
                    "组目录更新属同长原位写回；图像数据变化会追加到资源节尾，现有资源 RVA 不变。继续？",
                    "图标改尺寸", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer != DialogResult.Yes) { source.Dispose(); return; }
                newWidth = source.Width;
                newHeight = source.Height;
            }
            else
            {
                var answer = MessageBox.Show(this,
                    $"源图 {source.Width}×{source.Height} 与目标 {slot.SizeText} 不一致。\n" +
                    (isCursor
                        ? "鼠标指针必须保持原尺寸，将按最近邻缩放到目标尺寸。继续？"
                        : "将按最近邻缩放到目标尺寸，可能改变像素风格。继续？"),
                    "尺寸不一致", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer != DialogResult.Yes) { source.Dispose(); return; }
            }
        }

        int bpp = ChooseBitDepth(slot);
        if (bpp == 0) { source.Dispose(); return; }

        try
        {
            byte[] dib;
            if (isCursor)
            {
                dib = PeBitmapDecoder.EncodeCursor(source, newWidth, newHeight,
                    slot.HotspotX, slot.HotspotY);
            }
            else if (isIcon)
            {
                dib = PeBitmapDecoder.EncodeIcon(source, newWidth, newHeight);
            }
            else
            {
                dib = PeBitmapDecoder.EncodeDib(source, bpp, newWidth, newHeight);
                // 保持原位深时，补齐资源尾部对齐 pad，仍走零移动的原位同长路径。
                if (slot.BitCount == bpp && dib.Length < slot.ByteLength)
                    Array.Resize(ref dib, slot.ByteLength);
            }

            var preview = PeBitmapDecoder.Decode(dib, slot.TypeId) ?? new Bitmap(source);
            _pending[KeyOf(slot)] = new PendingReplace(slot, dib, preview, newWidth, newHeight,
                isIcon || isCursor ? 32 : bpp);

            string groupNote = "";
            if (isIcon || isCursor)
            {
                groupNote = _workspace.EmbeddedAssets.FindGroupForImage(slot.FileName, slot.TypeId, slot.NameId) != null
                    ? "；保存时同步组目录（同长原位）"
                    : "；该图像不属于任何组目录";
            }
            if (dib.Length != slot.ByteLength)
                _status.Text = $"已暂存替换（长度变化）：新 {dib.Length:N0} B / 原 {slot.ByteLength:N0} B，" +
                               "保存时追加到资源节尾，现有资源 RVA 不变" + groupNote + "。";
            else
                _status.Text = $"已暂存替换：{slot.TypeName} {slot.NameId} → " +
                               $"{(isIcon || isCursor ? 32 : bpp)}bpp {newWidth}×{newHeight}（保存时写入）" + groupNote + "。";
        }
        finally
        {
            source.Dispose();
        }

        RefreshList();
        Reselect(slot);
    }

    private int ChooseBitDepth(EmbeddedAssetSlot slot)
    {
        using var form = new Form
        {
            Text = "写回位深",
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(320, 150),
            MaximizeBox = false,
            MinimizeBox = false
        };
        var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Left = 100, Top = 20, Width = 200 };
        if (slot.Kind is EmbeddedResourceKind.Icon or EmbeddedResourceKind.Cursor)
        {
            combo.Items.Add(slot.Kind == EmbeddedResourceKind.Cursor
                ? "32bpp（RT_CURSOR 固定，热点保留；长度变化走段尾追加）"
                : "32bpp（RT_ICON 固定；尺寸变化同步组目录）");
            combo.SelectedIndex = 0;
            form.Controls.Add(new Label { Text = "图标位深：", Left = 16, Top = 24, AutoSize = true });
            form.Controls.Add(combo);
            var okIcon = new Button { Text = "确定", DialogResult = DialogResult.OK, Left = 180, Top = 100, Width = 80 };
            var cancelIcon = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Left = 60, Top = 100, Width = 80 };
            form.Controls.Add(okIcon);
            form.Controls.Add(cancelIcon);
            form.AcceptButton = okIcon;
            form.CancelButton = cancelIcon;
            return form.ShowDialog(this) == DialogResult.OK ? 32 : 0;
        }

        int sourceDepth = slot.BitCount is 8 or 24 or 32 ? slot.BitCount : 8;
        combo.Items.AddRange(new object[]
        {
            "8bpp 调色板（同长原位；透明键索引 0）",
            "24bpp（同尺寸，占用段尾余量追加）",
            "32bpp（同尺寸，占用段尾余量追加）"
        });
        combo.SelectedIndex = sourceDepth switch { 8 => 0, 24 => 1, _ => 2 };
        form.Controls.Add(new Label { Text = "目标位深：", Left = 16, Top = 24, AutoSize = true });
        form.Controls.Add(combo);
        var ok = new Button { Text = "确定", DialogResult = DialogResult.OK, Left = 180, Top = 100, Width = 80 };
        var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Left = 60, Top = 100, Width = 80 };
        form.Controls.Add(ok);
        form.Controls.Add(cancel);
        form.AcceptButton = ok;
        form.CancelButton = cancel;
        if (form.ShowDialog(this) != DialogResult.OK) return 0;
        return combo.SelectedIndex switch { 0 => 8, 1 => 24, _ => 32 };
    }

    private void RestoreSelected()
    {
        if (_selected == null) return;
        if (!_pending.Remove(KeyOf(_selected))) return;
        RefreshList();
        Reselect(_selected);
        _status.Text = "已取消该资源的待写入替换。";
    }

    private void Reselect(EmbeddedAssetSlot slot)
    {
        foreach (ListViewItem item in _list.Items)
        {
            if (item.Tag is EmbeddedAssetSlot candidate && KeyOf(candidate) == KeyOf(slot))
            {
                item.Selected = true;
                item.Focused = true;
                _list.EnsureVisible(item.Index);
                break;
            }
        }
    }

    private void CopyInventory()
    {
        var builder = new StringBuilder();
        builder.AppendLine("| 文件 | 类型 | ID | 语言 | 尺寸 | 位深 | 字节 | 角色 | 可写 |");
        builder.AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- | --- |");
        foreach (var slot in _workspace.EmbeddedAssets.Slots)
        {
            builder.AppendLine($"| {slot.FileName} | {slot.TypeName} | {slot.NameId} | {slot.LangId} | {slot.SizeText} | " +
                               $"{(slot.BitCount > 0 ? slot.BitCount + "bpp" : "—")} | {slot.ByteLength} | {slot.Role} | " +
                               $"{(slot.Editable ? "是" : "否")} |");
        }
        Clipboard.SetText(builder.ToString());
        _status.Text = $"已复制 {_workspace.EmbeddedAssets.Slots.Count} 项资源清单到剪贴板。";
    }

    public IReadOnlyList<FileChange> BuildChanges()
    {
        var changes = new List<FileChange>();
        foreach (var group in _pending.Values.GroupBy(p => p.Slot.FileName))
        {
            var source = group.First().Slot.FilePath;
            if (!File.Exists(source)) continue;

            var replacements = new List<PeResourceWriter.Replacement>();
            var groupSeeds = new Dictionary<(int Type, int Name, uint Lang), byte[]>();
            foreach (var pending in group)
            {
                replacements.Add(new PeResourceWriter.Replacement(
                    pending.Slot.TypeId, pending.Slot.NameId, (ushort)pending.Slot.LangId, pending.Dib));

                // RT_ICON / RT_CURSOR 的尺寸或字节数变化必须同步组目录，否则 Windows/引擎
                // 仍按组目录的旧 w/h/dwBytesInRes 选图（这是“改完不生效/花屏”的经典原因）。
                if (pending.Slot.TypeId is 1 or 3 &&
                    _workspace.EmbeddedAssets.FindGroupForImage(pending.Slot.FileName,
                        pending.Slot.TypeId, pending.Slot.NameId) is { } groupSlot)
                {
                    var key = (groupSlot.TypeId, groupSlot.NameId, groupSlot.LangId);
                    var seed = groupSeeds.TryGetValue(key, out var existing)
                        ? existing
                        : _workspace.EmbeddedAssets.ReadRaw(groupSlot);
                    var updated = PeIconGroupDirectory.UpdateEntry(seed, pending.Slot.NameId,
                        pending.Width, pending.Height, pending.BitCount, pending.Dib.Length);
                    if (updated != null) groupSeeds[key] = updated;
                }
            }
            foreach (var pair in groupSeeds)
                replacements.Add(new PeResourceWriter.Replacement(
                    pair.Key.Type, pair.Key.Name, (ushort)pair.Key.Lang, pair.Value));

            if (!PeResourceWriter.TryApplySmart(source, replacements, out var after, out var error) || after == null)
                throw new InvalidOperationException($"生成 {group.Key} 写入字节失败：{error}");

            var verify = PeResourceWriter.Verify(after, replacements);
            if (verify != null)
                throw new InvalidOperationException($"生成 {group.Key} 写入字节后校验失败：{verify}");

            changes.Add(new FileChange(Path.GetRelativePath(_workspace.Root, source),
                File.ReadAllBytes(source), after));
        }
        return changes;
    }

    public void ApplyFilter(string text)
    {
        _search.Text = text;
    }

    public void DiscardChanges()
    {
        foreach (var pending in _pending.Values)
            pending.Preview.Dispose();
        _pending.Clear();
        RefreshList();
        _preview.Invalidate();
        _status.Text = "已放弃本页未保存的替换。";
    }

    private void Warn(string message) =>
        MessageBox.Show(this, message, "图标素材", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    public void SelectResource(string fileName, int typeId, int nameId)
    {
        _container.SelectedIndex = 0;
        _type.SelectedIndex = 0;
        _search.Text = "";
        RefreshList();
        foreach (ListViewItem item in _list.Items)
        {
            if (item.Tag is EmbeddedAssetSlot slot && slot.NameId == nameId &&
                (typeId <= 0 || slot.TypeId == typeId) &&
                string.Equals(slot.FileName, fileName, StringComparison.OrdinalIgnoreCase))
            {
                item.Selected = true;
                _list.EnsureVisible(item.Index);
                break;
            }
        }
    }
}