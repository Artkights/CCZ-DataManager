using System.Drawing;
using ImageManager.Core;

namespace ImageManager.App;

/// <summary>头像框素材库、目标列表、前后对比预览。只返回 MutationPlan，实际写入由 ImageGridPage 统一提交。</summary>
public sealed class PortraitFrameDialog : Form
{
    private readonly ProjectProfile _project;
    private readonly ImageResourceDescriptor _resource;
    private readonly IReadOnlyList<LogicalImageAsset> _assets;
    private readonly PortraitFrameCompositionService _service = new();
    private readonly FlowLayoutPanel _assetPanel = new() { Dock = DockStyle.Fill, AutoScroll = true, WrapContents = true, Padding = new Padding(4) };
    private readonly DataGridView _targets = new() { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill };
    private readonly PictureBox _before = PreviewBox();
    private readonly PictureBox _after = PreviewBox();
    private readonly Label _status = new() { AutoSize = true, Padding = new Padding(2) };
    private readonly TextBox _warnings = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Height = 74 };
    private readonly CheckBox _syncTou = new() { Text = "同步 Tou.dll", AutoSize = true, Checked = true };
    private readonly ComboBox _policy = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
    private readonly CheckBox _allExpressions = new() { Text = "0号头像应用到全部8个表情", AutoSize = true, Checked = true };
    private readonly Button _confirm = new() { Text = "确认写入（可撤回）", AutoSize = true, Enabled = false };
    private readonly ToolTip _tip = new();
    private readonly List<Bitmap> _thumbnails = [];
    private readonly List<PictureBox> _assetBoxes = [];
    private string? _selectedFramePath;
    private PictureBox? _selectedAssetBox;
    private PortraitFramePrepareResult? _prepared;

    public PortraitFrameDialog(ProjectProfile project, ImageResourceDescriptor resource, IReadOnlyList<LogicalImageAsset> assets)
    {
        _project = project;
        _resource = resource;
        _assets = assets;
        Text = "套头像框 — " + resource.DisplayName;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Microsoft YaHei UI", 9F);
        ClientSize = new Size(1120, 760);
        MinimumSize = new Size(900, 620);
        BuildLayout();
        _policy.Items.AddRange(["保留原格式（JPG 转 BMP24）", "强制 PNG32", "强制 BMP24"]);
        _policy.SelectedIndex = 0;
        _syncTou.Checked = resource.Paths.Any(path => Path.GetFileName(path).Equals("Tou.dll", StringComparison.OrdinalIgnoreCase));
        _syncTou.Enabled = _syncTou.Checked;
        _allExpressions.Visible = assets.Any(asset => asset.LogicalId == 0);
        _syncTou.CheckedChanged += (_, _) => RefreshPreview();
        _policy.SelectedIndexChanged += (_, _) => RefreshPreview();
        _allExpressions.CheckedChanged += (_, _) => RefreshPreview();
        Shown += (_, _) => LoadAssetLibrary();
    }

    /// <summary>确认后的写入计划；取消或未确认时为 null。</summary>
    public MutationPlan? ResultPlan { get; private set; }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(8) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);

        var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 330));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(content, 0, 0);

        var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = new Padding(0, 0, 8, 0) };
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.Controls.Add(new Label { Text = "头像框素材（工作区 老版游戏制作工具\\头像框）", AutoSize = true, Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold) }, 0, 0);
        left.Controls.Add(_assetPanel, 0, 1);
        var browse = new Button { Text = "浏览本地文件…", AutoSize = true, Margin = new Padding(0, 4, 0, 0) };
        browse.Click += (_, _) => BrowseFrame();
        left.Controls.Add(browse, 0, 2);
        content.Controls.Add(left, 0, 0);

        var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 220));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _targets.Columns.Add(new DataGridViewTextBoxColumn { Name = "Name", HeaderText = "头像" });
        _targets.Columns.Add(new DataGridViewTextBoxColumn { Name = "Number", HeaderText = "图号", Width = 64 });
        _targets.Columns.Add(new DataGridViewTextBoxColumn { Name = "Size", HeaderText = "尺寸", Width = 80 });
        _targets.Columns.Add(new DataGridViewTextBoxColumn { Name = "From", HeaderText = "原格式", Width = 72 });
        _targets.Columns.Add(new DataGridViewTextBoxColumn { Name = "To", HeaderText = "输出格式", Width = 72 });
        _targets.Columns.Add(new DataGridViewTextBoxColumn { Name = "Tou", HeaderText = "Tou", Width = 52 });
        _targets.SelectionChanged += (_, _) => ShowSelectedPreview();
        right.Controls.Add(_targets, 0, 0);

        var preview = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = new Padding(0, 4, 0, 4) };
        preview.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        preview.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        preview.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        preview.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        preview.Controls.Add(new Label { Text = "原头像", AutoSize = true, TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Fill }, 0, 0);
        preview.Controls.Add(new Label { Text = "合成后", AutoSize = true, TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Fill }, 1, 0);
        preview.Controls.Add(_before, 0, 1);
        preview.Controls.Add(_after, 1, 1);
        right.Controls.Add(preview, 0, 1);

        var warnPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, AutoSize = true };
        warnPanel.Controls.Add(new Label { Text = "提示 / 跳过", AutoSize = true }, 0, 0);
        warnPanel.Controls.Add(_warnings, 0, 1);
        right.Controls.Add(warnPanel, 0, 2);
        content.Controls.Add(right, 1, 0);

        var options = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new Padding(0, 4, 0, 0) };
        options.Controls.Add(_syncTou);
        options.Controls.Add(new Label { Text = "输出格式", AutoSize = true, Margin = new Padding(12, 8, 2, 0) });
        options.Controls.Add(_policy);
        options.Controls.Add(_allExpressions);
        root.Controls.Add(options, 0, 1);
        root.Controls.Add(_status, 0, 2);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true };
        var cancel = new Button { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel };
        _confirm.Click += (_, _) => Confirm();
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(_confirm);
        root.Controls.Add(buttons, 0, 3);
    }

    private static PictureBox PreviewBox() => new()
    {
        Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(245, 245, 245),
        BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(4)
    };

    private void LoadAssetLibrary()
    {
        _assetPanel.SuspendLayout();
        foreach (var old in _assetBoxes) old.Dispose();
        _assetBoxes.Clear();
        foreach (var bitmap in _thumbnails) bitmap.Dispose();
        _thumbnails.Clear();
        try
        {
            var assets = PortraitFrameAssetDirectory.Enumerate(_project);
            if (assets.Count == 0)
            {
                _assetPanel.Controls.Add(new Label
                {
                    Text = "未找到工作区头像框素材。\r\n请把 120×120 PNG 放到：\r\n老版游戏制作工具\\头像框\r\n或点击下方“浏览本地文件…”。",
                    AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(6)
                });
                return;
            }
            foreach (var asset in assets)
            {
                var box = new PictureBox
                {
                    Width = 86, Height = 86, SizeMode = PictureBoxSizeMode.Zoom, BorderStyle = BorderStyle.None,
                    Margin = new Padding(3), Cursor = Cursors.Hand, BackColor = Color.FromArgb(235, 235, 235)
                };
                var path = asset.Path;
                box.Click += (_, _) => SelectFrame(path, box);
                _tip.SetToolTip(box, asset.DisplayName + "\r\n" + path);
                _assetPanel.Controls.Add(box);
                _assetBoxes.Add(box);
                _ = LoadThumbnailAsync(box, path);
            }
        }
        finally { _assetPanel.ResumeLayout(); }
    }

    private async Task LoadThumbnailAsync(PictureBox box, string path)
    {
        try
        {
            var bitmap = await Task.Run(() =>
            {
                using var source = ImageImportSourceDecoder.Decode(File.ReadAllBytes(path), CancellationToken.None);
                return new Bitmap(source, new Size(80, 80));
            });
            if (box.IsDisposed) { bitmap.Dispose(); return; }
            box.Image = bitmap;
            _thumbnails.Add(bitmap);
        }
        catch
        {
            if (!box.IsDisposed) box.BackColor = Color.MistyRose;
        }
    }

    private void SelectFrame(string path, PictureBox box)
    {
        if (_selectedAssetBox != null) _selectedAssetBox.BorderStyle = BorderStyle.None;
        _selectedAssetBox = box;
        box.BorderStyle = BorderStyle.Fixed3D;
        _selectedFramePath = path;
        RefreshPreview();
    }

    private void BrowseFrame()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "选择头像框图片",
            Filter = "头像框图片 (*.png;*.bmp;*.jpg;*.jpeg;*.webp)|*.png;*.bmp;*.jpg;*.jpeg;*.webp|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
            InitialDirectory = PortraitFrameAssetDirectory.ResolveInitialDirectory(_project)
        };
        if (dialog.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(dialog.FileName)) return;
        _selectedFramePath = dialog.FileName;
        if (_selectedAssetBox != null) _selectedAssetBox.BorderStyle = BorderStyle.None;
        _selectedAssetBox = null;
        RefreshPreview();
    }

    private void RefreshPreview()
    {
        _targets.Rows.Clear();
        _before.Image = null;
        _after.Image = null;
        _prepared?.Dispose();
        _prepared = null;
        _confirm.Enabled = false;
        if (_selectedFramePath == null) return;
        try
        {
            Cursor = Cursors.WaitCursor;
            var policy = _policy.SelectedIndex switch
            {
                1 => PortraitFrameOutputPolicy.ForcePng32,
                2 => PortraitFrameOutputPolicy.ForceBmp24,
                _ => PortraitFrameOutputPolicy.PreserveWithFallback
            };
            var prepared = _service.Prepare(_project, _resource, _assets, _selectedFramePath,
                new PortraitFrameApplyOptions(_syncTou.Checked, policy, _allExpressions.Checked));
            _prepared = prepared;
            foreach (var item in prepared.Items)
            {
                _targets.Rows.Add(item.DisplayName, item.FaceImageNumber, $"{item.TargetSize.Width}×{item.TargetSize.Height}",
                    item.OriginalFormat, item.PlannedFormat, item.TouVariantCount);
            }
            _warnings.Text = BuildWarnings(prepared);
            _confirm.Enabled = prepared.CanWrite;
            _status.Text = prepared.CanWrite
                ? $"可写入 {prepared.Items.Count} 个头像条目；将重建 Face.e5{(prepared.Items.Any(item => item.TouVariantCount > 0) ? " 并同步 Tou.dll" : "")}。"
                : "没有可写入的变化。";
            if (_targets.Rows.Count > 0) _targets.Rows[0].Selected = true;
        }
        catch (Exception ex)
        {
            _warnings.Text = ex.Message;
            _status.Text = "预览失败";
            _confirm.Enabled = false;
        }
        finally { Cursor = Cursors.Default; }
    }

    private static string BuildWarnings(PortraitFramePrepareResult prepared)
    {
        var lines = new List<string>();
        lines.AddRange(prepared.Warnings);
        lines.AddRange(prepared.SkippedItems.Select(item => "跳过：" + item));
        return string.Join(Environment.NewLine, lines.Distinct(StringComparer.Ordinal));
    }

    private void ShowSelectedPreview()
    {
        if (_prepared == null || _targets.SelectedRows.Count == 0) return;
        var index = _targets.SelectedRows[0].Index;
        if (index < 0 || index >= _prepared.Items.Count) return;
        var item = _prepared.Items[index];
        _before.Image = item.Before;
        _after.Image = item.After;
    }

    private void Confirm()
    {
        if (_prepared?.Plan is not { Files.Count: > 0 } plan) return;
        ResultPlan = plan;
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _prepared?.Dispose();
            foreach (var bitmap in _thumbnails) bitmap.Dispose();
            _tip.Dispose();
        }
        base.Dispose(disposing);
    }
}
