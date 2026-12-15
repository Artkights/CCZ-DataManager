using System.Drawing;
using System.Windows.Forms;
using UiManager.Core;
using UiManager.Core.Commit;
using UiManager.Core.Engine;

namespace UiManager.App.Pages;

/// <summary>引擎诊断页：字体 / 字库 / 分辨率，全部只读并标注风险。</summary>
public sealed class EnginePage : UserControl, IUiPage
{
    private readonly UiWorkspace _workspace;
    private readonly DataGridView _grid = new();

    public EnginePage(UiWorkspace workspace)
    {
        _workspace = workspace;
        View = this;
        BuildLayout();
        Reload();
    }

    public string PageTitle => "引擎诊断";
    public Control View { get; }
    public bool HasChanges => false;
    public int ChangeCount => 0;

    private void BuildLayout()
    {
        var hint = new Label
        {
            Dock = DockStyle.Top,
            Height = 46,
            Padding = new Padding(8, 4, 8, 0),
            ForeColor = Color.DimGray,
            Text = "以下项仅诊断，不写入。依据知识库实测：全 exe 无 CreateFontA 调用、改 pointsize 只影响 DLU 换算、" +
                   "WM_SETFONT 无效；Font.e5 格式尚未解析；分辨率无已验证方案。"
        };

        ConfigureGrid();
        _grid.Dock = DockStyle.Fill;

        Controls.Add(_grid);
        Controls.Add(hint);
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
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "分类", FillWeight = 60 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "项目", FillWeight = 140 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "当前值", FillWeight = 200 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "可写性", FillWeight = 60 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "说明", FillWeight = 300 });
    }

    private void Reload()
    {
        _grid.Rows.Clear();
        foreach (var item in UiEngineDiagnostics.Collect(_workspace.Project, _workspace.Dialogs))
            _grid.Rows.Add(item.Category, item.Name, item.Value, item.Status, item.Note);
    }

    public IReadOnlyList<FileChange> BuildChanges() => Array.Empty<FileChange>();
    public void DiscardChanges() => Reload();
    public void ApplyFilter(string text)
    {
        // 诊断表不做过滤，保持全量可见
        if (text.Length == 0) Reload();
    }
}
