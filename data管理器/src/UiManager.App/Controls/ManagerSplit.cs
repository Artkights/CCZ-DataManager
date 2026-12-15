using System.Windows.Forms;

namespace UiManager.App.Controls;

/// <summary>尺寸安全的左右分栏：按比例分配，窗口变化后重新计算；用户手动拖过则保留其比例。</summary>
public sealed class ManagerSplit : SplitContainer
{
    private bool _userAdjusted;
    private bool _applying;

    public ManagerSplit()
    {
        Dock = DockStyle.Fill;
        FixedPanel = FixedPanel.None;
        PreferredDistance = 246;
        LeftRatio = 0.18;
        SplitterMoved += (_, _) => { if (!_applying) _userAdjusted = true; };
    }

    public int PreferredDistance { get; set; }
    public int LeftMinimum { get; set; } = 180;
    public int RightMinimum { get; set; } = 480;

    /// <summary>Panel1 占总宽度的比例（0–1）。</summary>
    public double LeftRatio { get; set; }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        Apply();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Apply();
    }

    public void ResetRatio()
    {
        _userAdjusted = false;
        Apply();
    }

    private void Apply()
    {
        if (Width < LeftMinimum + RightMinimum + SplitterWidth + 4) return;

        Panel1MinSize = LeftMinimum;
        Panel2MinSize = RightMinimum;
        int max = Math.Max(Panel1MinSize, Width - Panel2MinSize - SplitterWidth);

        int value = LeftRatio > 0
            ? (int)Math.Round(Width * LeftRatio)
            : _userAdjusted ? SplitterDistance : PreferredDistance;

        _applying = true;
        SplitterDistance = Math.Clamp(value, Panel1MinSize, max);
        _applying = false;
    }
}
