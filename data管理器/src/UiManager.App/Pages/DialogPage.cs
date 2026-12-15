using System.Drawing;
using System.Windows.Forms;
using Ccz.ManagerUi;
using UiManager.App.Controls;
using UiManager.Core;
using UiManager.Core.Commit;
using UiManager.Core.Dialogs;

namespace UiManager.App.Pages;

/// <summary>对话框页：左侧资源列表，右侧控件表 + 属性编辑 + 真实建框预览。</summary>
public sealed class DialogPage : UserControl, IUiPage
{
    private readonly UiWorkspace _workspace;
    private readonly ListBox _list = new();
    private readonly DataGridView _grid = new();
    private readonly PictureBox _preview = new();
    private readonly Label _status = new();
    private readonly TextBox _text = new();
    private readonly NumericUpDown _x = new(), _y = new(), _cx = new(), _cy = new();
    private readonly Button _applyText = new() { Text = "应用文本", AutoSize = true };
    private readonly Button _applyRect = new() { Text = "应用矩形", AutoSize = true };
    private readonly Button _render = new() { Text = "渲染预览", AutoSize = true };

    private byte[]? _exeBytes;
    private DialogResource? _current;
    private DialogItem? _selectedItem;

    public DialogPage(UiWorkspace workspace)
    {
        _workspace = workspace;
        View = this;
        BuildLayout();
        LoadList();
    }

    public static bool AutoRender { get; set; }

    public string PageTitle => "对话框";

    public void SelectKey(string key)
    {
        for (int i = 0; i < _list.Items.Count; i++)
            if (_list.Items[i] is DialogItemWrapper wrapper && wrapper.Dialog.Key == key)
            {
                _list.SelectedIndex = i;
                return;
            }
    }
    public Control View { get; }
    public bool HasChanges => _exeBytes != null;
    public int ChangeCount => _exeBytes == null ? 0 : 1;

    private void BuildLayout()
    {
        var split = new ManagerSplit();
        ManagerUiStyle.ConfigureEntityList(_list);
        _list.SelectedIndexChanged += (_, _) => ShowDialog();
        split.Panel1.Controls.Add(_list);

        _status.Dock = DockStyle.Top;
        _status.Height = 24;
        _status.Padding = new Padding(8, 4, 8, 0);
        _status.ForeColor = Color.DimGray;

        ConfigureGrid();
        _grid.Dock = DockStyle.Fill;
        _grid.SelectionChanged += (_, _) => SelectItem();

        var editor = BuildEditor();

        var right = new Panel { Dock = DockStyle.Fill };
        _preview.Dock = DockStyle.Right;
        _preview.Width = 340;
        _preview.BackColor = Color.FromArgb(238, 240, 244);
        _preview.SizeMode = PictureBoxSizeMode.Zoom;
        right.Controls.Add(_grid);
        right.Controls.Add(_preview);
        right.Controls.Add(editor);
        right.Controls.Add(_status);
        split.Panel2.Controls.Add(right);

        Controls.Add(split);
    }

    private Control BuildEditor()
    {
        var host = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 78,
            Padding = new Padding(8, 4, 8, 4),
            BackColor = Color.FromArgb(249, 250, 252)
        };

        var row1 = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 32,
            WrapContents = false,
            Padding = new Padding(0, 2, 0, 0)
        };
        row1.Controls.Add(NewLabel("文本："));
        _text.Width = 360;
        _text.Margin = new Padding(0, 2, 6, 0);
        row1.Controls.Add(_text);
        row1.Controls.Add(_applyText);

        var row2 = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 32,
            WrapContents = false
        };
        row2.Controls.Add(NewLabel("x / y / 宽 / 高："));
        foreach (var box in new[] { _x, _y, _cx, _cy })
        {
            box.Minimum = -32768;
            box.Maximum = 32767;
            box.Width = 62;
            box.Margin = new Padding(2, 2, 6, 0);
            row2.Controls.Add(box);
        }
        row2.Controls.Add(_applyRect);
        row2.Controls.Add(_render);

        host.Controls.Add(row2);
        host.Controls.Add(row1);

        _applyText.Click += (_, _) => ApplyText();
        _applyRect.Click += (_, _) => ApplyRect();
        _render.Click += (_, _) => RenderPreview();
        return host;
    }

    private static Label NewLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        ForeColor = Color.DimGray
    };

    private void ConfigureGrid()
    {
        _grid.ReadOnly = true;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.RowHeadersWidth = 44;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.MultiSelect = false;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _grid.BackgroundColor = Color.White;
        _grid.BorderStyle = BorderStyle.FixedSingle;
        _grid.Columns.Clear();
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "ID", FillWeight = 55 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "类", FillWeight = 90 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "文本", FillWeight = 200 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "x", FillWeight = 45 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "y", FillWeight = 45 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "宽", FillWeight = 45 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "高", FillWeight = 45 });
    }

    private void LoadList()
    {
        _list.Items.Clear();
        foreach (var dialog in _workspace.Dialogs.Dialogs)
            _list.Items.Add(new DialogItemWrapper(dialog));
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
    }

    private void ShowDialog()
    {
        if (_list.SelectedItem is not DialogItemWrapper wrapper) return;
        _current = wrapper.Dialog;
        _grid.Rows.Clear();
        var template = _current.Template;
        if (template == null)
        {
            _status.Text = $"{_current.Key}：{_current.StatusText}（禁止编辑）";
            _grid.Enabled = false;
            _preview.Image?.Dispose();
            _preview.Image = null;
            return;
        }

        _grid.Enabled = true;
        foreach (var item in template.Items)
        {
            int row = _grid.Rows.Add(item.Id, item.ClassText, item.TitleText, item.X, item.Y, item.Cx, item.Cy);
            _grid.Rows[row].Tag = item;
        }

        _status.Text = $"{_current.Key}：{_current.DisplayName} · {_current.Size} B · {_current.Geometry} · {_current.StatusText}";
        if (_grid.Rows.Count > 0) _grid.Rows[0].Selected = true;
        SelectItem();
        if (AutoRender) RenderPreview();
    }

    private void SelectItem()
    {
        _selectedItem = _grid.SelectedRows.Count > 0 ? _grid.SelectedRows[0].Tag as DialogItem : null;
        if (_selectedItem == null) return;
        _text.Text = _selectedItem.TitleText;
        _x.Value = _selectedItem.X;
        _y.Value = _selectedItem.Y;
        _cx.Value = _selectedItem.Cx;
        _cy.Value = _selectedItem.Cy;
    }

    private void ApplyText()
    {
        if (_current?.Template == null || _selectedItem == null || _current.Variant == null)
            return;
        try
        {
            int capacity = _selectedItem.Title.Raw.Length;
            var original = CurrentResourceBytes(_current);
            var bytes = DialogEditor.SetItemText(original, _current.Template, _current.Variant, _selectedItem, _text.Text);
            CommitResource(bytes, $"控件 {_selectedItem.Id} 文本");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "文本未应用", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void ApplyRect()
    {
        if (_current?.Template == null || _selectedItem == null || _current.Variant == null)
            return;
        try
        {
            var original = CurrentResourceBytes(_current);
            var bytes = DialogEditor.SetItemRect(original, _current.Template, _current.Variant, _selectedItem,
                (short)_x.Value, (short)_y.Value, (short)_cx.Value, (short)_cy.Value);
            CommitResource(bytes, $"控件 {_selectedItem.Id} 矩形");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "矩形未应用", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private byte[] CurrentResourceBytes(DialogResource dialog)
    {
        var exe = _exeBytes ?? _workspace.ExeBytes;
        return exe.AsSpan(dialog.FileOffset, (int)dialog.Size).ToArray();
    }

    private void CommitResource(byte[] resourceBytes, string what)
    {
        var exe = (_exeBytes ?? _workspace.ExeBytes).ToArray();
        Buffer.BlockCopy(resourceBytes, 0, exe, _current!.FileOffset, resourceBytes.Length);
        _exeBytes = exe;
        _status.Text = $"已排队：{_current.Key} {what}（等长 {resourceBytes.Length} B）";
        ShowDialogRowsOnly();
    }

    private void ShowDialogRowsOnly()
    {
        _grid.Rows.Clear();
        foreach (var item in _current!.Template!.Items)
        {
            int row = _grid.Rows.Add(item.Id, item.ClassText, item.TitleText, item.X, item.Y, item.Cx, item.Cy);
            _grid.Rows[row].Tag = item;
        }
        if (_grid.Rows.Count > 0) _grid.Rows[0].Selected = true;
    }

    private void RenderPreview()
    {
        if (_current?.Template == null || _current.Variant == null) return;
        try
        {
            Cursor = Cursors.WaitCursor;
            Bitmap? image = null;
            if (_current.Template != null)
            {
                using var assets = new UiManager.App.Canvas.DialogPaintAssets
                {
                    Unit = DialogBaseUnit.System96,
                    Catalog = _workspace.EmbeddedAssets
                };
                image = UiManager.App.Canvas.DialogTemplateRenderer.Render(_current.Template, assets);
            }
            // 模板渲染失败时回退真实建框（含非客户区），保证至少能看到对照图。
            if (image == null && _current.Variant != null)
            {
                var bytes = DialogTemplateWriter.Write(_current.Template!, _current.Variant);
                image = DialogRenderer.Render(bytes);
            }
            _preview.Image?.Dispose();
            _preview.Image = image;
            _preview.Invalidate();
            if (image != null)
                _status.Text += $" · 预览 {image.Width}×{image.Height}（{_preview.Width}×{_preview.Height} 区域）";
            if (image == null)
                _status.Text = $"{_current.Key}：渲染失败（该模板可能需要自定义窗口类或控件）";
        }
        catch (Exception ex)
        {
            _status.Text = $"{_current.Key}：渲染异常 {ex.Message}";
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    public IReadOnlyList<FileChange> BuildChanges() =>
        _exeBytes == null
            ? Array.Empty<FileChange>()
            : new[] { new FileChange("Ekd5.exe", _workspace.ExeBytes, _exeBytes) };

    public void DiscardChanges()
    {
        _exeBytes = null;
        var key = _current?.Key;
        _workspace.ReloadDialogs();
        LoadList();
        if (key != null)
        {
            var restored = _workspace.Dialogs.Find(key);
            if (restored != null)
            {
                var index = _list.Items.Cast<DialogItemWrapper>()
                    .Select((item, i) => (item, i))
                    .FirstOrDefault(pair => pair.item.Dialog.Key == key).i;
                if (index >= 0 && index < _list.Items.Count) _list.SelectedIndex = index;
            }
        }
    }

    public void ApplyFilter(string text)
    {
        _list.Items.Clear();
        foreach (var dialog in _workspace.Dialogs.Dialogs)
            if (text.Length == 0
                || dialog.Key.Contains(text, StringComparison.OrdinalIgnoreCase)
                || dialog.DisplayName.Contains(text, StringComparison.OrdinalIgnoreCase))
                _list.Items.Add(new DialogItemWrapper(dialog));
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
    }

    private sealed class DialogItemWrapper
    {
        public DialogItemWrapper(DialogResource dialog) => Dialog = dialog;
        public DialogResource Dialog { get; }
        public override string ToString() => $"{Dialog.Key}：{Dialog.DisplayName}";
    }
}
