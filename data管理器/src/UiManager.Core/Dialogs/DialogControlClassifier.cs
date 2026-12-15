namespace UiManager.Core.Dialogs;

/// <summary>对话框控件种类：覆盖 Win32 标准类 + 引擎自定义类。</summary>
public enum DialogControlKind
{
    Default,     // 空类名（等同 STATIC）
    Button,
    Edit,
    Static,
    ListBox,
    ComboBox,
    ScrollBar,
    ListView,
    TreeView,
    Tab,
    Trackbar,
    UpDown,
    Progress,
    RichEdit,
    Status,
    Header,
    Toolbar,
    Animation,
    Custom,
    Unknown
}

/// <summary>
/// 统一的控件分类与样式判定。审计（全量统计）与绘制共用同一套规则，
/// 避免「审计说支持、预览画不出来」的两套口径。
/// </summary>
public static class DialogControlClassifier
{
    // Button 样式（BS_*）
    public const uint BsTypeMask = 0x0000000F;
    public const uint BsPushButton = 0x00000000;
    public const uint BsDefPushButton = 0x00000001;
    public const uint BsCheckBox = 0x00000002;
    public const uint BsAutoCheckBox = 0x00000003;
    public const uint BsRadioButton = 0x00000004;
    public const uint Bs3State = 0x00000005;
    public const uint BsAuto3State = 0x00000006;
    public const uint BsGroupBox = 0x00000007;
    public const uint BsUserButton = 0x00000008;
    public const uint BsAutoRadioButton = 0x00000009;
    public const uint BsState3 = 0x0000000A;
    public const uint BsPushBox = 0x0000000B;
    public const uint BsOwnerDraw = 0x0000000B;

    // Static 样式（SS_*）
    public const uint SsTypeMask = 0x0000001F;
    public const uint SsLeft = 0x00000000;
    public const uint SsCenter = 0x00000001;
    public const uint SsRight = 0x00000002;
    public const uint SsIcon = 0x00000003;
    public const uint SsBlackRect = 0x00000004;
    public const uint SsGrayRect = 0x00000005;
    public const uint SsWhiteRect = 0x00000006;
    public const uint SsBlackFrame = 0x00000007;
    public const uint SsGrayFrame = 0x00000008;
    public const uint SsWhiteFrame = 0x00000009;
    public const uint SsUserItem = 0x0000000A;
    public const uint SsSimple = 0x0000000B;
    public const uint SsLeftNoWordWrap = 0x0000000C;
    public const uint SsBitmap = 0x0000000E;
    public const uint SsOwnerDraw = 0x0000000D;
    public const uint SsEtchedFrame = 0x00000010;
    public const uint SsEtchedHorz = 0x00000011;
    public const uint SsEtchedVert = 0x00000012;
    public const uint SsNotify = 0x00000020;
    public const uint SsCenterImage = 0x00000200;

    // ListBox / ComboBox owner-draw
    public const uint LbsOwnerDrawFixed = 0x00000010;
    public const uint LbsOwnerDrawVariable = 0x00000020;
    public const uint CbsOwnerDrawFixed = 0x00000010;
    public const uint CbsOwnerDrawVariable = 0x00000020;
    public const uint LvsOwnerDraw = 0x00000400;

    public static DialogControlKind Classify(DialogString className, out string displayName)
    {
        displayName = className.IsEmpty ? "STATIC" : className.Display;

        if (className.IsEmpty) return DialogControlKind.Default;
        if (className.IsOrdinal)
        {
            return className.Ordinal switch
            {
                0x80 => DialogControlKind.Button,
                0x81 => DialogControlKind.Edit,
                0x82 => DialogControlKind.Static,
                0x83 => DialogControlKind.ListBox,
                0x84 => DialogControlKind.ScrollBar,
                0x85 => DialogControlKind.ComboBox,
                _ => DialogControlKind.Custom
            };
        }

        string text = className.Text;
        if (Contains(text, "SysListView32")) return DialogControlKind.ListView;
        if (Contains(text, "SysTreeView32")) return DialogControlKind.TreeView;
        if (Contains(text, "SysTabControl32")) return DialogControlKind.Tab;
        if (Contains(text, "msctls_trackbar32")) return DialogControlKind.Trackbar;
        if (Contains(text, "msctls_updown32")) return DialogControlKind.UpDown;
        if (Contains(text, "msctls_progress32")) return DialogControlKind.Progress;
        if (Contains(text, "msctls_statusbar32")) return DialogControlKind.Status;
        if (Contains(text, "SysHeader32")) return DialogControlKind.Header;
        if (Contains(text, "toolbarwindow32")) return DialogControlKind.Toolbar;
        if (Contains(text, "SysAnimate32")) return DialogControlKind.Animation;
        if (Contains(text, "RichEdit") || Contains(text, "RichEdit20")) return DialogControlKind.RichEdit;
        if (Contains(text, "Button")) return DialogControlKind.Button;
        if (Contains(text, "Static")) return DialogControlKind.Static;
        if (Contains(text, "Edit")) return DialogControlKind.Edit;
        if (Contains(text, "ListBox")) return DialogControlKind.ListBox;
        if (Contains(text, "ComboBox")) return DialogControlKind.ComboBox;
        if (Contains(text, "ScrollBar") || Contains(text, "Scrollbar")) return DialogControlKind.ScrollBar;
        return DialogControlKind.Custom;
    }

    public static bool IsOwnerDraw(DialogControlKind kind, uint style) => kind switch
    {
        DialogControlKind.Button => (style & BsTypeMask) == BsOwnerDraw,
        DialogControlKind.ListBox => (style & (LbsOwnerDrawFixed | LbsOwnerDrawVariable)) != 0,
        DialogControlKind.ComboBox => (style & (CbsOwnerDrawFixed | CbsOwnerDrawVariable)) != 0,
        DialogControlKind.Static => (style & SsTypeMask) == SsOwnerDraw,
        DialogControlKind.ListView => (style & LvsOwnerDraw) != 0,
        _ => false
    };

    /// <summary>按钮子类型的可读名称（BS_GROUPBOX/CHECKBOX/RADIO 等）。</summary>
    public static string ButtonKindText(uint style)
    {
        uint type = style & BsTypeMask;
        return type switch
        {
            BsPushButton => "PUSHBUTTON",
            BsDefPushButton => "DEFPUSHBUTTON",
            BsCheckBox or BsAutoCheckBox or Bs3State or BsAuto3State or BsState3 => "CHECKBOX",
            BsRadioButton or BsAutoRadioButton => "RADIOBUTTON",
            BsGroupBox => "GROUPBOX",
            BsUserButton => "USERBUTTON",
            BsOwnerDraw => "OWNERDRAW",
            _ => "BUTTON"
        };
    }

    /// <summary>静态控件子类型的可读名称（SS_*）。</summary>
    public static string StaticKindText(uint style)
    {
        uint type = style & SsTypeMask;
        return type switch
        {
            SsLeft or SsLeftNoWordWrap => "TEXT-LEFT",
            SsCenter => "TEXT-CENTER",
            SsRight => "TEXT-RIGHT",
            SsIcon => "ICON",
            SsBlackRect => "BLACKRECT",
            SsGrayRect => "GRAYRECT",
            SsWhiteRect => "WHITERECT",
            SsBlackFrame => "BLACKFRAME",
            SsGrayFrame => "GRAYFRAME",
            SsWhiteFrame => "WHITEFRAME",
            SsUserItem => "USERITEM",
            SsSimple => "TEXT-SIMPLE",
            SsOwnerDraw => "OWNERDRAW",
            SsBitmap => "BITMAP",
            SsEtchedFrame => "ETCHEDFRAME",
            SsEtchedHorz => "ETCHEDHORZ",
            SsEtchedVert => "ETCHEDVERT",
            _ => "STATIC"
        };
    }

    private static bool Contains(string text, string value) =>
        text.Contains(value, StringComparison.OrdinalIgnoreCase);
}