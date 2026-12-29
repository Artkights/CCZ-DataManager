using System.Drawing;
using System.Windows.Forms;

namespace DataManager.App;

/// <summary>
/// 固定大小的更新说明对话框。说明正文在独立滚动区显示，按钮固定在底部，
/// 避免 Release 说明过长时把“是/否”按钮挤出屏幕。
/// </summary>
internal sealed class UpdateNotesDialog : Form
{
    private readonly TextBox _notes = new()
    {
        Multiline = true,
        ReadOnly = true,
        WordWrap = true,
        ScrollBars = ScrollBars.Vertical,
        Dock = DockStyle.Fill,
        BackColor = Color.White,
        BorderStyle = BorderStyle.FixedSingle,
        TabStop = false
    };

    private UpdateNotesDialog(string title, string heading, string notes, string yesText, string noText)
    {
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(680, 520);
        MinimumSize = Size;
        Font = new Font("Microsoft YaHei UI", 9F);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(14),
            BackColor = SystemColors.Control
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 62F));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52F));

        var headingLabel = new Label
        {
            Text = heading,
            Dock = DockStyle.Fill,
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font(Font, FontStyle.Bold),
            Padding = new Padding(0, 0, 0, 6)
        };
        root.Controls.Add(headingLabel, 0, 0);

        var notesHost = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(0, 0, 0, 8)
        };
        notesHost.Controls.Add(_notes);
        root.Controls.Add(notesHost, 0, 1);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = new Padding(0, 8, 0, 0)
        };
        var yes = new Button { Text = yesText, DialogResult = DialogResult.Yes, Width = 130, Height = 30 };
        var no = new Button { Text = noText, DialogResult = DialogResult.No, Width = 130, Height = 30 };
        buttons.Controls.Add(yes);
        buttons.Controls.Add(no);
        root.Controls.Add(buttons, 0, 2);

        Controls.Add(root);
        AcceptButton = yes;
        CancelButton = no;

        _notes.Text = string.IsNullOrWhiteSpace(notes) ? "（本次 Release 没有填写更新说明。）" : notes.Trim();
        _notes.SelectionStart = 0;
        _notes.SelectionLength = 0;
    }

    public static DialogResult Show(
        IWin32Window owner,
        string title,
        string heading,
        string notes,
        string yesText = "是，下载并更新",
        string noText = "否，稍后更新")
    {
        using var dialog = new UpdateNotesDialog(title, heading, notes, yesText, noText);
        return dialog.ShowDialog(owner);
    }
}
