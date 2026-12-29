using System.Drawing;
using System.Text;
using System.Windows.Forms;
using Ccz.ManagerUi;
using UiManager.App.Pages;
using UiManager.Core;
using UiManager.Core.Commit;
using UiManager.Core.Engine;

namespace UiManager.App;

public sealed class MainForm : Form
{
    private readonly ToolStripStatusLabel _dirtyLabel = new() { ForeColor = Color.FromArgb(0, 120, 80), Text = "无未保存修改" };
    private readonly ToolStripStatusLabel _statusLabel = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly TabControl _tabs = new();
    private readonly TextBox _filter = new() { Width = 220 };
    private readonly Label _versionLabel = new() { AutoSize = true, Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold) };
    private readonly Label _pathLabel = new() { AutoSize = true, ForeColor = Color.DimGray };
    private readonly Label _banner = new()
    {
        Dock = DockStyle.Top,
        Height = 24,
        BackColor = Color.FromArgb(255, 246, 214),
        ForeColor = Color.FromArgb(120, 90, 0),
        Padding = new Padding(8, 4, 8, 0),
        Visible = false
    };

    private readonly List<IUiPage> _pages = new();
    private UiWorkspace? _workspace;

    /// <summary>自检模式下抑制模态弹窗，把错误写入 LastError。</summary>
    public static bool SuppressDialogs { get; set; }

    public string? LastError { get; private set; }

    public MainForm(string? initialPath = null)
    {
        Text = "界面管理器 - 曹操传基底 UI 修改";
        ClientSize = new Size(1500, 900);
        MinimumSize = new Size(1100, 650);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 9f);

        BuildShell();

        Shown += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(initialPath) && Directory.Exists(initialPath))
                LoadWorkspace(initialPath);
            else
                PromptOpen();
        };
    }

    private void BuildShell()
    {
        var toolbar = ManagerUiStyle.CreateToolbar();
        toolbar.Controls.Add(ManagerUiStyle.CreateButton("打开基底", (_, _) => PromptOpen()));
        toolbar.Controls.Add(ManagerUiStyle.CreateButton("保存", (_, _) => SaveChanges()));
        toolbar.Controls.Add(ManagerUiStyle.CreateButton("撤回本页", (_, _) => DiscardCurrentPage()));
        toolbar.Controls.Add(ManagerUiStyle.CreateButton("备份界面文件", (_, _) => BackupUiFiles()));
        toolbar.Controls.Add(ManagerUiStyle.CreateButton("导出诊断", (_, _) => ExportDiagnostics()));
        toolbar.Controls.Add(ManagerUiStyle.CreateButton("重新载入", (_, _) => ReloadWorkspace()));

        var header = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 34,
            Padding = new Padding(8, 4, 8, 0),
            BackColor = ManagerUiStyle.ToolbarColor,
            WrapContents = false
        };
        header.Controls.Add(new Label { Text = "版本：", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(0, 6, 0, 0) });
        header.Controls.Add(_versionLabel);
        header.Controls.Add(new Label { Text = "   快速定位：", AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(0, 6, 4, 0) });
        header.Controls.Add(_filter);
        header.Controls.Add(_pathLabel);

        _filter.TextChanged += (_, _) => CurrentPage?.ApplyFilter(_filter.Text.Trim());

        ManagerUiStyle.ConfigureTabs(_tabs);

        var status = new StatusStrip { SizingGrip = false };
        status.Items.Add(_dirtyLabel);
        status.Items.Add(_statusLabel);

        Controls.Add(_tabs);
        Controls.Add(header);
        Controls.Add(_banner);
        Controls.Add(toolbar);
        Controls.Add(status);
    }

    private IUiPage? CurrentPage =>
        _tabs.SelectedTab?.Tag as IUiPage ?? _pages.FirstOrDefault();

    private void PromptOpen()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "选择基底根目录（含 Ekd5.exe / Data.e5），也可选择包含一层的上级目录",
            UseDescriptionForTitle = true
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            LoadWorkspace(dialog.SelectedPath);
    }

    private void LoadWorkspace(string path)
    {
        try
        {
            Cursor = Cursors.WaitCursor;
            var workspace = UiWorkspace.Open(path);
            _workspace = workspace;

            _tabs.TabPages.Clear();
            _pages.Clear();
            var scenePage = new ScenePage(workspace);
            var assetPage = new EmbeddedAssetPage(workspace);
            scenePage.EmbeddedAssetRequested = (file, typeId, id) =>
            {
                int assetIndex = _pages.IndexOf(assetPage);
                if (assetIndex < 0) return;
                _tabs.SelectedIndex = assetIndex;
                assetPage.SelectResource(file, typeId, id);
            };
            AddPage(scenePage);
            var textPage = new TextPage(workspace);
            scenePage.TitleRequested = text =>
            {
                int textIndex = _pages.IndexOf(textPage);
                if (textIndex < 0) return;
                _tabs.SelectedIndex = textIndex;
                textPage.ApplyFilter(text);
            };
            AddPage(textPage);
            AddPage(new EnginePage(workspace));
            AddPage(assetPage);

            _versionLabel.Text = $"曹操传 {workspace.Version}";
            _pathLabel.Text = $"   {workspace.Root}";
            _statusLabel.Text = workspace.SummaryText;

            var verified = workspace.Dialogs.VerifiedCount;
            bool unverified = verified < workspace.Dialogs.Dialogs.Count;
            _banner.Visible = unverified;
            if (unverified)
                _banner.Text = $"? 有 {workspace.Dialogs.Dialogs.Count - verified} 个对话框模板未校准，编辑区已灰显（只读）。";

            _tabs.SelectedIndex = 0;
            UpdateDirty();
        }
        catch (Exception ex)
        {
            LastError = ex.ToString();
            if (!SuppressDialogs)
                MessageBox.Show(this, $"打开基底失败：{ex.Message}", "界面管理器", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private void AddPage(IUiPage page)
    {
        _pages.Add(page);
        var tab = new TabPage(page.PageTitle) { Tag = page };
        page.View.Dock = DockStyle.Fill;
        tab.Controls.Add(page.View);
        _tabs.TabPages.Add(tab);
    }

    private void UpdateDirty()
    {
        var count = _pages.Sum(page => page.ChangeCount);
        _dirtyLabel.Text = count == 0 ? "无未保存修改" : $"有 {count} 处未保存修改";
        _dirtyLabel.ForeColor = count == 0 ? Color.FromArgb(0, 120, 80) : Color.DarkOrange;
    }

    private void DiscardCurrentPage()
    {
        CurrentPage?.DiscardChanges();
        UpdateDirty();
    }

    private void ReloadWorkspace()
    {
        if (_workspace == null) return;
        if (_pages.Any(page => page.HasChanges))
        {
            var answer = MessageBox.Show(this, "当前有未保存修改，重新载入将丢弃它们。继续？",
                "界面管理器", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (answer != DialogResult.Yes) return;
        }
        LoadWorkspace(_workspace.Root);
    }

    private void SaveChanges()
    {
        if (_workspace == null) return;
        var changes = _pages.SelectMany(page => page.BuildChanges()).ToArray();
        if (changes.Length == 0)
        {
            var layoutPages = _pages.OfType<Pages.ScenePage>().Where(p => p.HasLayoutChanges).ToArray();
            if (layoutPages.Length == 0)
            {
                MessageBox.Show(this, "没有待保存的修改。", "界面管理器");
                return;
            }
            MessageBox.Show(this, "布局修改已保存到工具配置的 layout JSON（游戏内不生效）。", "已保存");
            LoadWorkspace(_workspace.Root);
            return;
        }

        var merged = new List<FileChange>();
        foreach (var group in changes.GroupBy(change => change.RelativePath, StringComparer.OrdinalIgnoreCase))
        {
            var original = group.First().Before;
            if (!ByteMerge.TryMerge(original, group.Select(g => g.After).ToArray(), out var mergedBytes, out var conflict))
            {
                MessageBox.Show(this, conflict, "无法合并", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            merged.Add(new FileChange(group.Key, original, mergedBytes));
        }

        var list = string.Join("\n", merged.Select(change => $"· {change.RelativePath}（{change.After.Length:N0} B）"));
        var confirm = MessageBox.Show(this,
            $"将写入以下文件：\n{list}\n\n写入前会自动备份到「基底名_UI备份_时间戳」，失败自动回滚。继续？",
            "确认写入", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (confirm != DialogResult.Yes) return;

        Cursor = Cursors.WaitCursor;
        var result = UiCommitService.Apply(_workspace.Root, merged);
        Cursor = Cursors.Default;

        if (!result.Success)
        {
            MessageBox.Show(this, result.Message, "写入失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        MessageBox.Show(this, result.Message, "写入成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
        LoadWorkspace(_workspace.Root);
    }

    private void BackupUiFiles()
    {
        if (_workspace == null) return;
        var files = new List<FileChange>();
        void Add(string relative)
        {
            var path = Path.Combine(_workspace.Root, relative);
            if (!File.Exists(path)) return;
            var bytes = File.ReadAllBytes(path);
            files.Add(new FileChange(relative, bytes, bytes));
        }

        Add("Ekd5.exe");
        foreach (var group in _workspace.Assets.Groups.Where(g => g.Exists))
            Add(Path.GetRelativePath(_workspace.Root, group.FilePath!));

        try
        {
            var dir = UiBackupService.Create(_workspace.Root, files);
            MessageBox.Show(this, $"已备份 {files.Count} 个界面相关文件到：\n{dir}", "备份完成");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"备份失败：{ex.Message}", "界面管理器", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>自检用：切换页签。</summary>
    public void SelectTab(int index)
    {
        if (index >= 0 && index < _tabs.TabPages.Count) _tabs.SelectedIndex = index;
    }

    public IUiPage? FindPage(string title) => _pages.FirstOrDefault(p => p.PageTitle == title);

    public int FindPageIndex(string title) => _pages.FindIndex(p => p.PageTitle == title);

    private Panel? _immersiveHost;
    private Control? _immersiveView;
    private Control? _immersiveViewParent;
    private readonly Dictionary<Control, bool> _immersiveVisibility = new();

    /// <summary>F11 沉浸模式：画布独占整个窗口，Esc 还原。</summary>
    public void SetImmersive(bool enabled)
    {
        if (enabled && _immersiveHost == null)
        {
            var page = _tabs.SelectedTab?.Tag as IUiPage;
            if (page == null) return;
            _immersiveView = page.View;
            _immersiveViewParent = _immersiveView.Parent;
            _immersiveVisibility.Clear();
            foreach (Control control in Controls)
            {
                _immersiveVisibility[control] = control.Visible;
                control.Visible = false;
            }
            _immersiveHost = new Panel { Dock = DockStyle.Fill, BackColor = System.Drawing.Color.FromArgb(28, 28, 30) };
            Controls.Add(_immersiveHost);
            _immersiveHost.Controls.Add(_immersiveView);
            _immersiveHost.BringToFront();
            _immersiveView.Dock = DockStyle.Fill;
        }
        else if (!enabled && _immersiveHost != null)
        {
            if (_immersiveView != null && _immersiveViewParent != null)
            {
                _immersiveViewParent.Controls.Add(_immersiveView);
            }
            Controls.Remove(_immersiveHost);
            _immersiveHost.Dispose();
            _immersiveHost = null;
            foreach (var pair in _immersiveVisibility)
                pair.Key.Visible = pair.Value;
            _immersiveVisibility.Clear();
            _immersiveView = null;
            _immersiveViewParent = null;
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F11)
        {
            SetImmersive(_immersiveHost == null);
            return true;
        }
        if (keyData == Keys.Escape && _immersiveHost != null)
        {
            SetImmersive(false);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>自检用：把当前窗口绘制到位图并保存。</summary>
    public void CaptureTo(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        using var bitmap = new Bitmap(Width, Height);
        DrawToBitmap(bitmap, new Rectangle(0, 0, Width, Height));
        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    private void ExportDiagnostics()
    {
        if (_workspace == null) return;
        using var dialog = new SaveFileDialog
        {
            Title = "导出界面诊断",
            FileName = $"界面诊断_{_workspace.Version}_{DateTime.Now:yyyyMMdd-HHmmss}.md",
            Filter = "Markdown|*.md"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var builder = new StringBuilder();
        builder.AppendLine($"# 界面诊断：{_workspace.Version}");
        builder.AppendLine();
        builder.AppendLine($"- 基底：`{_workspace.Root}`");
        builder.AppendLine($"- {_workspace.SummaryText}");
        builder.AppendLine();
        builder.AppendLine("## 对话框");
        builder.AppendLine();
        builder.AppendLine("| 资源 | 名称 | 尺寸/控件 | 长度 | 状态 |");
        builder.AppendLine("| --- | --- | --- | --- | --- |");
        foreach (var item in _workspace.Dialogs.Dialogs)
            builder.AppendLine($"| {item.Key} | {item.DisplayName} | {item.Geometry} | {item.Size} B | {item.StatusText} |");

        builder.AppendLine();
        builder.AppendLine("## 素材");
        builder.AppendLine();
        builder.AppendLine("| 文件 | 说明 | 槽位 | 备注 |");
        builder.AppendLine("| --- | --- | --- | --- |");
        foreach (var group in _workspace.Assets.Groups)
            builder.AppendLine($"| {group.Key} | {group.DisplayName} | {(group.Exists ? group.Slots.Count.ToString() : "缺失")} | {group.Note} |");

        builder.AppendLine();
        builder.AppendLine("## 引擎诊断");
        builder.AppendLine();
        builder.AppendLine("| 分类 | 项目 | 当前值 | 可写性 | 说明 |");
        builder.AppendLine("| --- | --- | --- | --- | --- |");
        foreach (var item in UiEngineDiagnostics.Collect(_workspace.Project, _workspace.Dialogs))
            builder.AppendLine($"| {item.Category} | {item.Name} | {item.Value} | {item.Status} | {item.Note} |");

        File.WriteAllText(dialog.FileName, builder.ToString(), new UTF8Encoding(false));
        MessageBox.Show(this, $"诊断已导出：\n{dialog.FileName}", "完成");
    }
}
