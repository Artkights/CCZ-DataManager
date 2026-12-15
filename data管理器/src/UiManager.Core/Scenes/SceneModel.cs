using UiManager.Core.Dialogs;

namespace UiManager.Core.Scenes;

public enum SceneKind { Title, Image, DialogScene, BattleHud }

public enum LayerKind { EngineBackground, Dialog, SubPanel, EngineIcon, EngineText, Hint, Reference }

public enum NodeKind { BackgroundImage, Dialog, ChildDialog, Control, Text, Icon, Region, Anchor, Placeholder }

public enum Editability { Editable, AssetOnly, ReferenceOnly, Locked }

public enum RuntimeCoverage { None, MovedByCode, RebuiltByCode, HiddenByCode, CreatedByCode, Unknown }

/// <summary>坐标空间：场景像素 / 对话框 DLU / 父客户区 DLU / 单位锚点像素。</summary>
public enum RectSpace { Scene, SceneDevice, DialogDlu, ParentDlu, AnchorPx, DialogAbsolute }

public enum FitMode { Stretch, Contain, Cover, Native }

public enum FrameLayout { Horizontal, Vertical, Grid }

public enum SceneNodeState { Default, Hover, Pressed }

/// <summary>同一素材里的多帧：默认只画 default/-1，避免所有帧叠在一起。</summary>
public sealed class FrameSpec
{
    public int FrameCount { get; set; }
    public int FrameW { get; set; }
    public int FrameH { get; set; }
    public FrameLayout Layout { get; set; } = FrameLayout.Vertical;
    public int Columns { get; set; } = 1;
    public int DefaultFrame { get; set; }
    public Dictionary<SceneNodeState, int> StateFrames { get; set; } = new();

    public bool IsValid => FrameCount > 0 && FrameW > 0 && FrameH > 0;

    public int Resolve(SceneNodeState state, int? explicitFrame)
    {
        if (!IsValid) return -1;
        int frame = explicitFrame ?? (StateFrames.TryGetValue(state, out int value) ? value : DefaultFrame);
        if (frame < 0 || frame >= FrameCount)
        {
            if (DefaultFrame == -1) return -1;   // 明确隐藏该节点
            frame = DefaultFrame >= 0 && DefaultFrame < FrameCount ? DefaultFrame : 0;
        }
        return frame;
    }

    public SceneRect RectOf(int frame)
    {
        int x = Layout switch
        {
            FrameLayout.Horizontal => frame * FrameW,
            FrameLayout.Grid => (frame % Math.Max(1, Columns)) * FrameW,
            _ => 0
        };
        int y = Layout switch
        {
            FrameLayout.Vertical => frame * FrameH,
            FrameLayout.Grid => (frame / Math.Max(1, Columns)) * FrameH,
            _ => 0
        };
        return new SceneRect(x, y, FrameW, FrameH);
    }
}

/// <summary>对话框在屏幕上的定位方式：居中 / 按模板 / 截图实测。</summary>
public enum PlacementMode { Center, Template, Solved }

public sealed class PlacementSpec
{
    public PlacementMode Mode { get; set; } = PlacementMode.Center;
    public int X { get; set; }
    public int Y { get; set; }
    public string? Source { get; set; }
}

/// <summary>自绘网格（宝物图鉴）：行列为可配置项，未验证前只预览。</summary>
public sealed class GridSpec
{
    public int Cols { get; set; } = 5;
    public int Rows { get; set; } = 10;
    public int CellW { get; set; } = 32;
    public int CellH { get; set; } = 32;
    public int GapX { get; set; }
    public int GapY { get; set; }
    public int OriginX { get; set; } = 8;
    public int OriginY { get; set; } = 8;
    /// <summary>单元格内图标边长（px）；0 表示自适应。</summary>
    public int IconSize { get; set; } = 60;
    public string Space { get; set; } = "parent-dlu";
    public string IconFile { get; set; } = "Itemicon.dll";
    public string IconIndexExpr { get; set; } = "cell*2";
    public string Status { get; set; } = "preview";
    public string? Evidence { get; set; }

    public int CellCount => Math.Max(0, Cols) * Math.Max(0, Rows);

    public int IndexOf(int col, int row) => row * Cols + col;
}

public readonly record struct SceneRect(int X, int Y, int Cx, int Cy)
{
    public int Right => X + Cx;
    public int Bottom => Y + Cy;
    public bool IsEmpty => Cx <= 0 || Cy <= 0;
    public override string ToString() => $"({X},{Y},{Cx},{Cy})";
}

public sealed class UiLayer
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public LayerKind Kind { get; set; }
    public int Z { get; set; }
    public bool Visible { get; set; } = true;
    public bool Locked { get; set; }
    public double Opacity { get; set; } = 1.0;
}

public sealed class SceneSource
{
    public string Kind { get; set; } = "";     // dialog / e5 / dll / avi / engine / hint / literal
    public string? DialogKey { get; set; }
    public uint? ItemId { get; set; }
    public string? File { get; set; }
    public int? Index { get; set; }
    public int? Frame { get; set; }
    public string? Literal { get; set; }
}

public sealed class UiNode
{
    public string Key { get; set; } = "";
    public NodeKind Kind { get; set; }
    public string LayerId { get; set; } = "";
    public SceneSource Source { get; set; } = new();
    public SceneRect Rect { get; set; }
    public RectSpace Space { get; set; } = RectSpace.Scene;
    public Editability Edit { get; set; } = Editability.ReferenceOnly;
    public RuntimeCoverage Coverage { get; set; }
    public string? ParentKey { get; set; }
    public string? HintId { get; set; }
    public string? Anchor { get; set; }
    public bool DsCenter { get; set; }
    public bool WsChild { get; set; }
    public bool OwnerDraw { get; set; }
    public string Notes { get; set; } = "";
    public bool Visible { get; set; } = true;
    public double RotationDeg { get; set; }
    public bool FlipX { get; set; }
    public bool FlipY { get; set; }
    /// <summary>图片类节点的显示比例；位置固定，仅以左上角为锚等比缩放。</summary>
    public double Scale { get; set; } = 1.0;

    /// <summary>作为控件使用的艺术素材：允许在布局层移动。</summary>
    public bool Movable { get; set; }

    /// <summary>仅允许移动，不允许缩放/旋转（实机只同步位置）。</summary>
    public bool MoveOnly { get; set; }
    public FitMode Fit { get; set; } = FitMode.Stretch;
    public SceneRect? SourceRect { get; set; }
    public double Opacity { get; set; } = 1.0;
    public bool Rasterize { get; set; }
    public PlacementSpec? Placement { get; set; }
    public GridSpec? Grid { get; set; }
    public FrameSpec? Frame { get; set; }

    /// <summary>为 true 时只画该对话框的成图，不再单独展开/绘制其控件节点（用于按截图整体缩放的菜单）。</summary>
    public bool SuppressControls { get; set; }

    public bool HasTransform => Math.Abs(RotationDeg) > 0.001 || FlipX || FlipY || Fit != FitMode.Stretch
                                || SourceRect != null || Opacity < 0.999;

    /// <summary>由 SceneBuilder 填充：节点当前对应的对话框（控件节点才有）。</summary>
    public string? DialogKey { get; set; }

    /// <summary>控件节点对应的模板项（仅 Control 节点）。</summary>
    public DialogItem? Item { get; set; }

    public override string ToString() => $"{Key} {Kind} {Rect}";
}

public sealed class UiScene
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Group { get; set; } = "";
    public SceneKind Kind { get; set; }
    public int Width { get; set; } = 640;
    public int Height { get; set; } = 480;
    public string Notes { get; set; } = "";
    public List<UiLayer> Layers { get; set; } = new();
    public List<UiNode> Nodes { get; set; } = new();

    /// <summary>展开后的控件节点（不写进 JSON）。</summary>
    public List<UiNode> Controls { get; } = new();

    public IEnumerable<UiNode> AllNodes => Nodes.Concat(Controls);

    public int ClientWidth { get; set; } = 640;
    public int ClientHeight { get; set; } = 480;
    public int CanvasWidth { get; set; }
    public int CanvasHeight { get; set; }

    /// <summary>页框节点：画布尺寸取该对话框的客户区，节点固定在 (0,0)。</summary>
    public string? FrameNodeKey { get; set; }

    /// <summary>
    /// 画布坐标空间：<c>design</c>（默认，640×480 引擎设计空间）或 <c>window</c>
    /// （主窗口客户区，见 <see cref="WindowModel"/>）。对话框是主窗口的子窗口，
    /// 与实机一比一必须用 <c>window</c>；引擎自绘整屏内容（S01 标题等）仍用 <c>design</c>。
    /// </summary>
    public string CanvasSpace { get; set; } = "design";

    /// <summary>本场景的 DLU 换算覆盖（px/DLU）；0 表示沿用文档/系统基准。用于按实机截图校准页框。</summary>
    public double DluUnitX { get; set; }
    public double DluUnitY { get; set; }

    /// <summary>canvasSpace=window 时的主窗口客户区尺寸；为空则用引擎最小值 640×480。</summary>
    public int WindowWidth { get; set; }
    public int WindowHeight { get; set; }

    public bool IsWindowSpace =>
        string.Equals(CanvasSpace, "window", StringComparison.OrdinalIgnoreCase);

    public UiLayer LayerOf(UiNode node) =>
        Layers.FirstOrDefault(l => string.Equals(l.Id, node.LayerId, StringComparison.OrdinalIgnoreCase))
        ?? Layers.FirstOrDefault()
        ?? new UiLayer { Id = "default", Name = "默认", Z = 0 };

    public override string ToString() => $"{Id}：{Name}";
}
