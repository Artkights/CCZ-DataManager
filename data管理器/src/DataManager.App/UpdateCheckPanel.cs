using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using DataManager.Core.Updates;

namespace DataManager.App;

/// <summary>更新检查页：显示当前/最新版本，手动或自动检查，下载并在用户确认后重启安装。</summary>
public sealed class UpdateCheckPanel : UserControl
{
    private readonly Label _header = new() { AutoSize = true, Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold) };
    private readonly Label _currentLabel = new() { AutoSize = true };
    private readonly Label _latestLabel = new() { AutoSize = true };
    private readonly CheckBox _autoCheck = new() { Text = "启动时自动检查更新", AutoSize = true };
    private readonly Button _checkButton = new() { Text = "立即检查", AutoSize = true, Width = 96, Height = 30 };
    private readonly Button _skipButton = new() { Text = "跳过此版本", AutoSize = true, Height = 30, Enabled = false };
    private readonly ProgressBar _progress = new() { Minimum = 0, Maximum = 1000, Height = 20, Visible = false, Dock = DockStyle.Fill };
    private readonly Label _status = new() { AutoSize = true, ForeColor = Color.DimGray };
    private readonly TextBox _notes = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill,
        BackColor = Color.FromArgb(250, 250, 250), WordWrap = true
    };

    private readonly UpdateSettings _settings = UpdateSettings.Load();
    private bool _busy;
    private UpdateCheckResult? _last;

    public event EventHandler<UpdateStatusEventArgs>? StatusChanged;

    /// <summary>下载并通过校验后请求主窗体安装（参数为已就绪的临时 exe 路径）。</summary>
    public event EventHandler<string>? ApplyRequested;

    public string CurrentVersion { get; private set; } = "0.0.0.0";

    /// <summary>弹窗父窗口：优先主窗体，避免面板隐藏时 MessageBox 没有归属。</summary>
    private IWin32Window OwnerWindow => (IWin32Window?)FindForm() ?? this;

    public UpdateCheckPanel()
    {
        Dock = DockStyle.Fill;
        Padding = new Padding(16);
        BuildLayout();
        _autoCheck.Checked = _settings.AutoCheck;
        _autoCheck.CheckedChanged += (_, _) => { _settings.AutoCheck = _autoCheck.Checked; _settings.Save(); };
        _checkButton.Click += async (_, _) => await CheckAndPromptAsync(auto: false);
        _skipButton.Click += (_, _) => SkipCurrentVersion();
    }

    private void BuildLayout()
    {
        _header.Text = "更新检查";
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(4) };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        root.Controls.Add(_header, 0, 0);

        var info = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 0) };
        info.Controls.Add(_currentLabel);
        info.Controls.Add(new Label { Text = "     |     ", AutoSize = true, ForeColor = Color.LightGray });
        info.Controls.Add(_latestLabel);
        root.Controls.Add(info, 0, 1);

        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 0) };
        buttons.Controls.Add(_checkButton);
        buttons.Controls.Add(_skipButton);
        buttons.Controls.Add(_autoCheck);
        root.Controls.Add(buttons, 0, 2);

        var progressHost = new Panel { Dock = DockStyle.Fill, Height = 22, Margin = new Padding(0, 4, 0, 4) };
        progressHost.Controls.Add(_progress);
        root.Controls.Add(progressHost, 0, 3);

        root.Controls.Add(_status, 0, 4);

        var notesHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 6, 0, 0), Margin = new Padding(0) };
        notesHost.Controls.Add(_notes);
        root.Controls.Add(notesHost, 0, 5);

        Controls.Add(root);
    }

    /// <summary>绑定当前版本；在标签页进入时调用。</summary>
    public void Bind(string currentVersion)
    {
        CurrentVersion = UpdateService.NormalizeVersion(currentVersion);
        _currentLabel.Text = $"当前版本：{CurrentVersion}";
        _latestLabel.Text = "最新版本：—";
        _notes.Text = string.Empty;
        if (_last != null) ApplyResultToUi(_last);
        else SetStatusAndRaise("尚未检查更新。", false);
        UpdateButtons();
    }

    /// <summary>启动时静默调用；仅在开启自动检查时执行，且沿用同一个“询问后再应用”流程。</summary>
    public async Task AutoCheckAsync()
    {
        if (!_settings.AutoCheck) return;
        await CheckAndPromptAsync(auto: true);
    }

    private async Task CheckAndPromptAsync(bool auto)
    {
        if (_busy) return;
        _busy = true;
        _checkButton.Enabled = false;
        _skipButton.Enabled = false;
        _progress.Visible = false;
        SetStatusAndRaise("正在检查更新…", false);
        try
        {
            var channel = DetectChannel();
            var result = await UpdateService.CheckAsync(CurrentVersion, channel, CancellationToken.None);
            _last = result;
            _settings.LastCheckUtc = DateTimeOffset.UtcNow;
            _settings.Save();
            ApplyResultToUi(result);

            if (!result.CheckSucceeded)
            {
                if (!auto) MessageBox.Show(OwnerWindow, result.Error ?? "检查更新失败。", "更新检查", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!result.UpdateAvailable) return;
            if (_settings.IsSkipped(result.LatestVersion))
            {
                SetStatusAndRaise($"新版本 {result.LatestVersion} 已被跳过。", false);
                UpdateButtons();
                return;
            }
            if (result.Asset == null)
            {
                MessageBox.Show(OwnerWindow, $"发现新版本 {result.LatestVersion}，但未提供适配当前通道的安装包。",
                    "更新检查", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var notes = NormalizeNotes(result.Release?.Body);
            var heading = $"发现新版本 {result.LatestVersion}（当前 {result.CurrentVersion}）。{Environment.NewLine}是否立即下载并更新？";
            if (UpdateNotesDialog.Show(OwnerWindow, "发现更新", heading, notes) != DialogResult.Yes)
            {
                SetStatusAndRaise("已选择稍后更新。", false);
                return;
            }
            await DownloadAndApplyAsync(result.Asset);
        }
        catch (Exception ex)
        {
            SetStatusAndRaise("更新检查失败：" + ex.Message, true);
        }
        finally
        {
            _busy = false;
            _checkButton.Enabled = true;
            UpdateButtons();
        }
    }

    private async Task DownloadAndApplyAsync(UpdateAsset asset)
    {
        var destination = Path.Combine(Path.GetTempPath(), "DataManager-update-" + Guid.NewGuid().ToString("N") + ".exe");
        _progress.Visible = true;
        _progress.Value = 0;
        var progress = new Progress<double>(value => _progress.Value = (int)Math.Clamp(value * _progress.Maximum, 0, _progress.Maximum));
        SetStatusAndRaise($"正在下载 {asset.Name}（{asset.Size / 1024 / 1024} MB）…", false);
        try
        {
            var path = await UpdateService.DownloadAsync(asset, destination, progress, CancellationToken.None);
            _progress.Value = _progress.Maximum;
            SetStatusAndRaise("下载完成并通过校验。", false);
            if (MessageBox.Show(OwnerWindow, "更新已就绪，是否立即重启并安装？", "更新就绪",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                ApplyRequested?.Invoke(this, path);
            }
            else
            {
                SetStatusAndRaise("更新已下载，稍后可重新检查并安装。", false);
            }
        }
        catch (Exception ex)
        {
            SetStatusAndRaise("下载或校验失败：" + ex.Message, true);
            MessageBox.Show(OwnerWindow, ex.Message, "更新下载", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _progress.Visible = false;
        }
    }

    private void SkipCurrentVersion()
    {
        if (_last?.LatestVersion is not { Length: > 0 } latest) return;
        _settings.SkippedVersion = latest;
        _settings.Save();
        SetStatusAndRaise($"已跳过版本 {latest}。", false);
        UpdateButtons();
    }

    private UpdateChannel DetectChannel()
    {
        long size = 0;
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path) && File.Exists(path)) size = new FileInfo(path).Length;
        }
        catch { /* 取体积失败按框架依赖处理 */ }
        return UpdateService.DetectChannel(size, _settings.ChannelOverride);
    }

    private void ApplyResultToUi(UpdateCheckResult result)
    {
        _latestLabel.Text = result.LatestVersion == null ? "最新版本：—" : $"最新版本：{result.LatestVersion}";
        _notes.Text = NormalizeNotes(result.Release?.Body);
        SetStatusAndRaise(result.CheckSucceeded ? result.Message : result.Error ?? "检查更新失败。", !result.CheckSucceeded);
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var hasUpdate = _last is { CheckSucceeded: true, UpdateAvailable: true };
        _skipButton.Enabled = hasUpdate && !_settings.IsSkipped(_last?.LatestVersion);
    }

    private void SetStatusAndRaise(string message, bool error)
    {
        _status.Text = message;
        _status.ForeColor = error ? Color.Firebrick : Color.DimGray;
        StatusChanged?.Invoke(this, new UpdateStatusEventArgs(message, error));
    }

    private static string NormalizeNotes(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return string.Empty;
        return body.Replace("\r\n", "\n").Trim();
    }

    internal UpdateCheckResult? LastResultForSmokeTest => _last;
}

/// <summary>更新页状态事件。</summary>
public sealed class UpdateStatusEventArgs(string message, bool error) : EventArgs
{
    public string Message { get; } = message;
    public bool Error { get; } = error;
}
