using System.Drawing;
using System.Windows.Forms;
using Ccz.ManagerUi;
using UiManager.App.Controls;
using UiManager.Core;
using UiManager.Core.Commit;
using UiManager.Core.Dialogs;
using UiManager.Core.Text;

namespace UiManager.App.Pages;

/// <summary>
/// 标题与菜单页：
/// - EXE 内 GBK 串（标题/菜单）等长改写，可写 00 截短；
/// - 40 个 RT_DIALOG 的标题（UTF-16 模板字段）等长改写；
/// - 标题画面的四个书法标签是 U_select.e5#12 的图片行，不能文本改写，
///   但位置可在「场景 S01」里拖动并写回 Ekd5 标签位置表。
/// </summary>
public sealed class TextPage : UserControl, IUiPage
{
    private readonly UiWorkspace _workspace;
    private readonly ListBox _list = new();
    private readonly DataGridView _grid = new();
    private readonly TextBox _edit = new();
    private readonly Label _hint = new();
    private readonly Button _apply = new() { Text = "应用（等长）", AutoSize = true };
    private byte[]? _exeBytes;
    private object? _selected;

    public TextPage(UiWorkspace workspace)
    {
        _workspace = workspace;
        View = this;
        BuildLayout();
        LoadHits();
    }

    public string PageTitle => "标题与菜单";
    public Control View { get; }
    public bool HasChanges => _exeBytes != null;
    public int ChangeCount => _exeBytes == null ? 0 : 1;

    private void BuildLayout()
    {
        var split = new ManagerSplit();
        ManagerUiStyle.ConfigureEntityList(_list);
        _list.SelectedIndexChanged += (_, _) => SelectHit();
        split.Panel1.Controls.Add(_list);

        _hint.Dock = DockStyle.Top;
        _hint.Height = 62;
        _hint.Padding = new Padding(8, 4, 8, 0);
        _hint.ForeColor = Color.DimGray;
        _hint.Text = "标题来源：① EXE 内 GBK 串（标题/菜单）；② 40 个对话框模板标题（UTF-16，等长槽）；" +
                     "③ 标题画面的书法标签是 U_select.e5#12 的图片行，只能改位置（S01 拖动，写回 Ekd5 位置表）。" +
                     "所有文本改写均为等长/截短，不移动后续控件。";

        ConfigureGrid();
        _grid.Dock = DockStyle.Top;
        _grid.Height = 300;
        _grid.SelectionChanged += (_, _) => SelectHit();

        var editor = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 40,
            Padding = new Padding(8, 6, 8, 0),
            BackColor = Color.FromArgb(249, 250, 252),
            WrapContents = false
        };
        _edit.Width = 320;
        editor.Controls.Add(new Label { Text = "新文本：", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(0, 6, 4, 0) });
        editor.Controls.Add(_edit);
        editor.Controls.Add(_apply);
        _apply.Click += (_, _) => ApplyText();

        var right = new Panel { Dock = DockStyle.Fill };
        right.Controls.Add(_grid);
        right.Controls.Add(editor);
        right.Controls.Add(_hint);
        split.Panel2.Controls.Add(right);
        Controls.Add(split);
    }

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
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "类型", FillWeight = 60 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "位置/ID", FillWeight = 80 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "当前标题", FillWeight = 220 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "可用字节", FillWeight = 80 });
    }

    private void LoadHits()
    {
        _list.Items.Clear();
        foreach (var hit in _workspace.TitleHits)
            _list.Items.Add(new HitItem("GBK 标题", hit));
        foreach (var hit in _workspace.MenuHits)
            _list.Items.Add(new HitItem("GBK 菜单", hit));
        foreach (var dialog in _workspace.Dialogs.Dialogs)
        {
            if (dialog.Template == null) continue;
            _list.Items.Add(new HitItem("对话框标题", dialog));
        }
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;

        RefreshGrid();
    }

    private void RefreshGrid()
    {
        _grid.Rows.Clear();
        foreach (HitItem item in _list.Items)
        {
            int row = _grid.Rows.Add(item.Kind, item.Location, item.CurrentText, item.Capacity);
            _grid.Rows[row].Tag = item;
        }
    }

    private void SelectHit()
    {
        HitItem? item = _list.SelectedItem as HitItem;
        if (item == null && _grid.SelectedRows.Count > 0)
            item = _grid.SelectedRows[0].Tag as HitItem;
        if (item == null) return;

        _selected = item.Gbk ?? (object?)item.Dialog;
        _edit.Text = item.CurrentText;
        _hint.Text = item.Note;
    }

    private void ApplyText()
    {
        if (_selected == null) return;
        try
        {
            if (_selected is GbkString gbk)
            {
                var bytes = GbkTextTable.Replace(_exeBytes ?? _workspace.ExeBytes, gbk, _edit.Text);
                _exeBytes = bytes;
                _hint.Text = $"已排队：{gbk.OffsetText} “{gbk.Text}” → “{_edit.Text}”（GBK 等长）";
            }
            else if (_selected is DialogResource dialog)
            {
                if (dialog.Template == null || dialog.Variant == null)
                    throw new InvalidOperationException("该对话框未校准，不能改写标题。");
                if (!DialogTitlePatch.CanEdit(dialog.Template))
                    throw new InvalidOperationException("该对话框标题槽为空，无法等长写入；请先确认实机是否需要标题。");

                int size = (int)dialog.Size;
                var resourceBytes = DialogTitlePatch.BuildResource(dialog.Template, dialog.Variant,
                    _edit.Text, size);
                var exe = (_exeBytes ?? _workspace.ExeBytes).ToArray();
                Buffer.BlockCopy(resourceBytes, 0, exe, dialog.FileOffset, resourceBytes.Length);
                _exeBytes = exe;
                _hint.Text = $"已排队：对话框 {dialog.Key} “{DialogTitlePatch.Read(dialog.Template)}” → " +
                             $"“{_edit.Text}”（UTF-16 等长 {size} B）";
            }
            RefreshGrid();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "未应用", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    public IReadOnlyList<FileChange> BuildChanges() =>
        _exeBytes == null
            ? Array.Empty<FileChange>()
            : new[] { new FileChange("Ekd5.exe", _workspace.ExeBytes, _exeBytes) };

    public void DiscardChanges()
    {
        _exeBytes = null;
        _hint.Text = "改动已撤回。";
        LoadHits();
    }

    public void ApplyFilter(string text)
    {
        _list.Items.Clear();
        foreach (var hit in _workspace.TitleHits)
            if (Matches(text, hit.Text))
                _list.Items.Add(new HitItem("GBK 标题", hit));
        foreach (var hit in _workspace.MenuHits)
            if (Matches(text, hit.Text))
                _list.Items.Add(new HitItem("GBK 菜单", hit));
        foreach (var dialog in _workspace.Dialogs.Dialogs)
        {
            if (dialog.Template == null) continue;
            if (Matches(text, dialog.DisplayName) || Matches(text, DialogTitlePatch.Read(dialog.Template)) ||
                Matches(text, dialog.Key))
                _list.Items.Add(new HitItem("对话框标题", dialog));
        }
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
    }

    private static bool Matches(string filter, string value) =>
        filter.Length == 0 || value.Contains(filter, StringComparison.OrdinalIgnoreCase);

    private sealed class HitItem
    {
        public HitItem(string kind, GbkString hit)
        {
            Kind = kind;
            Gbk = hit;
        }

        public HitItem(string kind, DialogResource dialog)
        {
            Kind = kind;
            Dialog = dialog;
        }

        public string Kind { get; }
        public GbkString? Gbk { get; }
        public DialogResource? Dialog { get; }

        public string Location => Gbk != null
            ? Gbk.OffsetText
            : $"#{Dialog!.Key}";

        public string CurrentText => Gbk != null
            ? Gbk.Text
            : Dialog!.Template == null ? "（未校准）" : DialogTitlePatch.Read(Dialog.Template);

        public int Capacity => Gbk != null
            ? Gbk.ByteLength
            : Dialog!.Template == null ? 0 : DialogTitlePatch.CapacityBytes(Dialog.Template);

        public string Note => Gbk != null
            ? $"GBK 串 {Gbk.OffsetText}，可用 {Gbk.ByteLength} B；只支持等长或写 00 截短。"
            : Dialog!.Template != null && DialogTitlePatch.CanEdit(Dialog.Template)
                ? $"对话框 {Dialog.Key} {Dialog.DisplayName}：UTF-16 标题，可用 {Capacity} B；模板长度保持 {Dialog.Size} B。"
                : $"对话框 {Dialog.Key}：标题槽为空/序数，不能等长写标题。";

        public override string ToString() => $"{Kind}：{Location} “{CurrentText}”";
    }
}