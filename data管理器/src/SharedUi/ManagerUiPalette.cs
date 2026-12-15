// AI生成
using System.Drawing;
using System.Windows.Forms;

namespace Ccz.ManagerUi;

/// <summary>
/// Data 管理器的语义色与间距令牌。
/// </summary>
/// <remarks>
/// 说明：本文件已回退为「原生/中性」配色（对齐 GitHub 版的原生 WinForms 外观）。
/// 保留全部令牌名与 <see cref="Scale"/>，因此所有引用方无需改动即可编译；
/// 仅把色值从粉白主题改回系统/中性色，用于“回退本地换肤”而不丢失任何功能接线。
/// <see cref="RangeCanvas"/> 仍是功能性深色网格画布，不参与浅色主题。
/// </remarks>
internal static class ManagerUiPalette
{
    // —— 表面 ——
    /// <summary>工具条、页眉、对话框底栏、分区标题的底色。</summary>
    public static Color Chrome => Color.FromArgb(245, 247, 250);

    /// <summary>普通内容区与表格背景。</summary>
    public static Color Surface => Color.White;

    /// <summary>条带式说明区底色。</summary>
    public static Color SectionBandFill => SystemColors.Control;

    // P2/P3 设计令牌（只增不改）：页面骨架、卡片、行高与字段间距。
    public const int RowHeight = 28;
    public const int RowHeightCompact = 24;
    public const int SectionHeader = 28;
    public const int CardRadius = 6;
    public const int CardPadding = 12;
    public const int FieldGap = 6;
    public const int BlockGap = 8;

    public static Color FieldSuffixInk => TextMuted;

    // —— 只读与诊断文本区 ——
    /// <summary>只读多行文本区底色。</summary>
    public static Color ReadOnlyFill => SystemColors.Window;

    /// <summary>诊断与证据文本区底色。</summary>
    public static Color DiagnosticFill => Color.FromArgb(250, 250, 250);

    /// <summary>右侧资源预览位图底色。</summary>
    public static Color ResourcePreviewFill => Color.FromArgb(248, 248, 248);

    // —— 图片与预览画布 ——
    /// <summary>人物/图标预览图片区底色。</summary>
    public static Color PreviewCanvas => Color.FromArgb(248, 248, 248);

    /// <summary>范围预览网格画布，功能性深色，不参与浅色主题。</summary>
    public static Color RangeCanvas => Color.FromArgb(42, 31, 36);

    // —— 表格 ——
    /// <summary>冻结 ID 列底色。</summary>
    public static Color IdColumnFill => Color.FromArgb(242, 245, 248);

    /// <summary>下拉候选失焦时的选中底色。</summary>
    public static Color InactiveSelectionFill => SystemColors.Control;

    /// <summary>可编辑常量单元格底色。</summary>
    public static Color EditableCellFill => SystemColors.Window;

    /// <summary>不可编辑常量单元格底色。</summary>
    public static Color ReadOnlyCellFill => SystemColors.Control;

    // —— 文字 ——
    /// <summary>按钮与正文主文字。</summary>
    public static Color TextPrimary => SystemColors.ControlText;

    /// <summary>表头等次要文字。</summary>
    public static Color TextSecondary => Color.DimGray;

    /// <summary>面板顶部提示文字。</summary>
    public static Color TextHint => Color.DimGray;

    /// <summary>说明、计数、空状态等弱化文字。</summary>
    public static Color TextMuted => Color.DimGray;

    /// <summary>不可选行、失效项文字。</summary>
    public static Color TextDisabled => Color.Gray;

    // —— 语义状态 ——
    /// <summary>已保存、成功、可用。</summary>
    public static Color SuccessText => Color.SeaGreen;

    /// <summary>有未保存草稿、接近上限、需要留意。</summary>
    public static Color WarningText => Color.DarkOrange;

    /// <summary>错误、不可用、超限。</summary>
    public static Color ErrorText => Color.Firebrick;

    /// <summary>错误提示块底色。</summary>
    public static Color ErrorFill => Color.FromArgb(253, 236, 236);

    /// <summary>警告提示块底色（导入前提醒等）。</summary>
    public static Color WarningFill => SystemColors.Info;

    // —— 按钮与描边 ——
    /// <summary>主按钮填充色。</summary>
    public static Color Accent => SystemColors.Highlight;

    /// <summary>主按钮文字色。</summary>
    public static Color AccentText => SystemColors.HighlightText;

    /// <summary>主按钮悬停填充色。</summary>
    public static Color AccentHover => SystemColors.Highlight;

    /// <summary>主按钮按下填充色。</summary>
    public static Color AccentPressed => SystemColors.Highlight;

    /// <summary>主按钮悬停 / 输入控件焦点的外光环（原生外观下不绘制）。</summary>
    public static Color AccentRing => Color.Transparent;

    /// <summary>次要按钮描边色。</summary>
    public static Color Border => SystemColors.ControlDark;

    /// <summary>次要按钮悬停填充色。</summary>
    public static Color HoverFill => SystemColors.ControlLight;

    /// <summary>次要按钮按下填充色。</summary>
    public static Color PressedFill => SystemColors.ControlDark;

    /// <summary>需谨慎动作的文字色。</summary>
    public static Color CautionText => Color.DarkOrange;

    /// <summary>需谨慎动作的描边色。</summary>
    public static Color CautionBorder => SystemColors.ControlDark;

    /// <summary>需谨慎动作的悬停填充色。</summary>
    public static Color CautionHover => SystemColors.ControlLight;

    // —— 输入控件、列表与网格 ——
    /// <summary>编辑区主画布底色。</summary>
    public static Color Canvas => SystemColors.Control;

    /// <summary>左侧条目列表底色。</summary>
    public static Color SidebarFill => SystemColors.Window;

    /// <summary>下拉框、数值框、文本框的底色。</summary>
    public static Color FieldFill => SystemColors.Window;

    /// <summary>输入控件默认 1px 描边。</summary>
    public static Color FieldBorder => SystemColors.ControlDark;

    /// <summary>输入控件悬停描边。</summary>
    public static Color FieldBorderHover => SystemColors.ControlDark;

    /// <summary>输入控件焦点描边。</summary>
    public static Color FieldBorderFocus => SystemColors.Highlight;

    /// <summary>输入控件禁用描边。</summary>
    public static Color FieldBorderDisabled => SystemColors.Control;

    /// <summary>输入控件文字色。</summary>
    public static Color FieldInk => SystemColors.WindowText;

    /// <summary>下拉弹层悬停行底色。</summary>
    public static Color FieldHoverFill => SystemColors.Window;

    /// <summary>输入控件获得焦点时的底色。</summary>
    public static Color FieldFocusFill => SystemColors.Window;

    /// <summary>输入控件禁用时的底色。</summary>
    public static Color FieldDisabledFill => SystemColors.Control;

    /// <summary>字节容量进度条的轨道底色。</summary>
    public static Color CapacityTrackFill => SystemColors.Control;

    /// <summary>字节容量进度条的已用部分（正常）。</summary>
    public static Color CapacityFillOk => Color.SeaGreen;

    /// <summary>字节容量进度条的已用部分（接近上限）。</summary>
    public static Color CapacityFillWarn => Color.DarkOrange;

    /// <summary>字节容量进度条的已用部分（超限或原文异常）。</summary>
    public static Color CapacityFillOver => Color.Firebrick;

    /// <summary>列表与网格选中行底色。</summary>
    public static Color SelectedRowFill => SystemColors.Highlight;

    /// <summary>列表与网格选中行文字色。</summary>
    public static Color SelectedRowInk => SystemColors.HighlightText;

    /// <summary>网格交替行底色。</summary>
    public static Color AltRowFill => Color.White;

    /// <summary>网格线与分隔线。</summary>
    public static Color GridLine => SystemColors.ControlDark;

    /// <summary>表单行与设置条标签文字色。</summary>
    public static Color CaptionInk => SystemColors.ControlText;

    /// <summary>把表格套用为原生外观：网格线、表头、行头与交替行；选中色仍由 SelectionAppearance 管理。</summary>
    public static void ApplyGrid(DataGridView grid)
    {
        grid.GridColor = GridLine;
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersDefaultCellStyle.BackColor = Chrome;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = CaptionInk;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Chrome;
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = CaptionInk;
        grid.RowHeadersDefaultCellStyle.BackColor = SectionBandFill;
        grid.RowHeadersDefaultCellStyle.ForeColor = CaptionInk;
        grid.AlternatingRowsDefaultCellStyle.BackColor = AltRowFill;
    }

    // —— 间距（逻辑像素；调用方用 Scale 换算）——
    public const int GapXs = 4;
    public const int GapSm = 8;
    public const int GapMd = 12;

    /// <summary>输入控件圆角半径（逻辑像素）。</summary>
    public const int FieldRadius = 4;

    /// <summary>输入控件文本左右内边距（逻辑像素）。</summary>
    public const int FieldInsetX = 6;

    /// <summary>输入控件焦点描边宽度（逻辑像素）。</summary>
    public const int FieldFocusWidth = 2;

    /// <summary>把逻辑像素换算为当前控件的实际像素，至少为 1。</summary>
    public static int Scale(Control owner, int logical)
        => Math.Max(1, (int)Math.Round(logical * owner.DeviceDpi / 96d));
}