using System.Drawing;
using UiManager.Core.Dialogs;

namespace UiManager.Core.Scenes;

public sealed record LaidOutNode(UiNode Node, Rectangle Bounds, UiLayer Layer, int Z, int Order, bool IsControl)
{
    public string Key => Node.Key;
    public Affine Matrix { get; init; } = Affine.Identity;
    public Rectangle Aabb { get; init; }
    public int Frame { get; init; } = -1;
    public SceneRect? EffectiveSourceRect { get; init; }

    public bool IsTransformed => Node.HasTransform;
}

/// <summary>把节点（含父链、DS_CENTER、DLU、旋转/翻转）解析为场景设备像素矩形。</summary>
public static class SceneLayoutResolver
{
    public static IReadOnlyList<LaidOutNode> Resolve(UiScene scene, CanvasMetrics metrics, DialogCatalog? catalog,
        SceneNodeState state = SceneNodeState.Default)
    {
        var map = new Dictionary<string, Rectangle>(StringComparer.OrdinalIgnoreCase);
        var result = new List<LaidOutNode>();
        int order = 0;

        foreach (var node in scene.Nodes)
        {
            int frame = ResolveFrameIndex(node, state);
            if (frame < 0) continue;   // defaultFrame=-1：默认态不画这一帧

            var layer = scene.LayerOf(node);
            var bounds = ResolveNode(node, scene, metrics, catalog, map);
            map[node.Key] = bounds;
            var sourceRect = MergeFrameRect(node, frame);

            if (node.Kind is NodeKind.Dialog or NodeKind.ChildDialog)
            {
                var matrix = SceneGeometry.NodeMatrix(bounds, node);
                result.Add(new LaidOutNode(node, bounds, layer, layer.Z, order++, false)
                {
                    Matrix = matrix,
                    Aabb = SceneGeometry.Aabb(bounds, matrix),
                    Frame = frame,
                    EffectiveSourceRect = sourceRect
                });

                foreach (var control in scene.Controls.Where(c =>
                             string.Equals(c.ParentKey, node.Key, StringComparison.OrdinalIgnoreCase)))
                {
                    var controlBounds = ResolveControl(control, bounds, metrics.Unit);
                    map[control.Key] = controlBounds;
                    var controlMatrix = SceneGeometry.NodeMatrix(controlBounds, control);
                    result.Add(new LaidOutNode(control, controlBounds, layer, layer.Z, order++, true)
                    {
                        Matrix = controlMatrix,
                        Aabb = SceneGeometry.Aabb(controlBounds, controlMatrix)
                    });
                }
            }
            else
            {
                var matrix = SceneGeometry.NodeMatrix(bounds, node);
                result.Add(new LaidOutNode(node, bounds, layer, layer.Z, order++, false)
                {
                    Matrix = matrix,
                    Aabb = SceneGeometry.Aabb(bounds, matrix),
                    Frame = frame,
                    EffectiveSourceRect = sourceRect
                });
            }
        }

        return result.OrderBy(item => item.Z).ThenBy(item => item.Order).ToArray();
    }

    public static int ResolveFrameIndex(UiNode node, SceneNodeState state)
    {
        if (node.Frame == null || !node.Frame.IsValid) return 0;
        return node.Frame.Resolve(state, node.Source.Frame);
    }

    public static SceneRect? MergeFrameRect(UiNode node, int frame)
    {
        if (node.Frame == null || !node.Frame.IsValid) return node.SourceRect;
        var frameRect = node.Frame.RectOf(frame);
        if (node.SourceRect == null) return frameRect;
        int x = Math.Max(frameRect.X, node.SourceRect.Value.X);
        int y = Math.Max(frameRect.Y, node.SourceRect.Value.Y);
        int right = Math.Min(frameRect.Right, node.SourceRect.Value.Right);
        int bottom = Math.Min(frameRect.Bottom, node.SourceRect.Value.Bottom);
        return right <= x || bottom <= y ? null : new SceneRect(x, y, right - x, bottom - y);
    }

    public static Rectangle ResolveNode(UiNode node, UiScene scene, CanvasMetrics metrics,
        DialogCatalog? catalog, IReadOnlyDictionary<string, Rectangle> resolved)
    {
        var bounds = ResolveNodeCore(node, scene, metrics, catalog, resolved);
        return ApplyDisplayScale(node, bounds);
    }

    /// <summary>图片类节点只缩放显示尺寸，左上角坐标保持固定。</summary>
    public static Rectangle ApplyDisplayScale(UiNode node, Rectangle bounds)
    {
        if (node.Scale <= 0 || Math.Abs(node.Scale - 1.0) < 0.0001) return bounds;
        if (node.Grid != null) return bounds;
        if (node.Kind is not (NodeKind.BackgroundImage or NodeKind.Icon or NodeKind.Placeholder)) return bounds;
        return new Rectangle(bounds.X, bounds.Y,
            Math.Max(1, (int)Math.Round(bounds.Width * node.Scale)),
            Math.Max(1, (int)Math.Round(bounds.Height * node.Scale)));
    }

    private static Rectangle ResolveNodeCore(UiNode node, UiScene scene, CanvasMetrics metrics,
        DialogCatalog? catalog, IReadOnlyDictionary<string, Rectangle> resolved)
    {
        var unit = metrics.Unit;

        if (node.Kind is NodeKind.Dialog or NodeKind.ChildDialog && node.Source.DialogKey != null &&
            catalog?.Find(node.Source.DialogKey)?.Template is { } template)
        {
            var size = DialogMetrics.ClientSize(template, unit);

            // 页框：画布就是该对话框的客户区，固定在 (0,0)，忽略模板 x/y 与居中规则。
            if (string.Equals(node.Key, metrics.FrameNodeKey, StringComparison.OrdinalIgnoreCase))
                return new Rectangle(0, 0, size.Width, size.Height);

            // 摆放口径（与本地知识库 mechanisms.md pixel-ratio 一致）：
            // 「模板 x/y 不是屏幕位置（166 的 x=360 DLU 在 2.25 下会跑出画布），工具默认居中」。
            // - Solved：仅显式实机校准坐标（placement.mode=solved）覆盖；
            // - Template：只在设计空间（无窗口模型）且显式声明时用于调试；
            // - ChildDialog：相对父对话框客户区原点（WS_CHILD 语义）；
            // - 其余（DS_CENTER 或默认）：以属主主窗口客户区居中，模板 x/y 被 Windows 忽略。
            bool templateCenter = DialogStyle.HasDsCenter(template.Style);
            var declared = node.Placement?.Mode;

            if (declared == PlacementMode.Solved && node.Placement != null)
                return new Rectangle(node.Placement.X, node.Placement.Y, size.Width, size.Height);

            if (node.Kind == NodeKind.ChildDialog && node.ParentKey != null &&
                resolved.TryGetValue(node.ParentKey, out var parentBounds))
                return new Rectangle(parentBounds.X + unit.ToPxX(node.Rect.X),
                    parentBounds.Y + unit.ToPxY(node.Rect.Y), size.Width, size.Height);

            if (declared == PlacementMode.Template && metrics.Window == null && !templateCenter && !node.DsCenter)
            {
                return new Rectangle(unit.ToPxX(node.Rect.X), unit.ToPxY(node.Rect.Y),
                    size.Width, size.Height);
            }

            // 居中时把系统标题栏计入窗口外部高度，避免标题栏被画布顶缘裁掉；
            // 客户区仍返回原始尺寸，绘制层照旧在 bounds 上方补标题栏。
            int caption = template.HasStyleFlag(0x00C00000) ? metrics.Device(24) : 0;
            var centered = metrics.Center(new Size(size.Width, size.Height + caption));
            return new Rectangle(centered.X, centered.Y + caption, size.Width, size.Height);
        }

        switch (node.Space)
        {
            case RectSpace.SceneDevice:
                return new Rectangle(node.Rect.X, node.Rect.Y,
                    Math.Max(1, node.Rect.Cx), Math.Max(1, node.Rect.Cy));

            case RectSpace.ParentDlu:
            {
                var origin = node.ParentKey != null && resolved.TryGetValue(node.ParentKey, out var parent)
                    ? parent.Location : Point.Empty;
                return new Rectangle(origin.X + unit.ToPxX(node.Rect.X), origin.Y + unit.ToPxY(node.Rect.Y),
                    Math.Max(1, unit.ToPxX(node.Rect.Cx)), Math.Max(1, unit.ToPxY(node.Rect.Cy)));
            }

            case RectSpace.DialogDlu:
                return new Rectangle(unit.ToPxX(node.Rect.X), unit.ToPxY(node.Rect.Y),
                    Math.Max(1, unit.ToPxX(node.Rect.Cx)), Math.Max(1, unit.ToPxY(node.Rect.Cy)));

            case RectSpace.DialogAbsolute:
                return new Rectangle(metrics.Device(node.Rect.X), metrics.Device(node.Rect.Y),
                    Math.Max(1, metrics.Device(node.Rect.Cx)), Math.Max(1, metrics.Device(node.Rect.Cy)));

            case RectSpace.AnchorPx:
            {
                var anchor = node.Anchor?.ToLowerInvariant() switch
                {
                    "topleft" => new Point(0, 0),
                    "bottomcenter" => new Point(metrics.Width / 2, metrics.Height),
                    _ => new Point(metrics.Width / 2, metrics.Height / 2)
                };
                return new Rectangle(anchor.X + metrics.Device(node.Rect.X), anchor.Y + metrics.Device(node.Rect.Y),
                    Math.Max(1, metrics.Device(node.Rect.Cx)), Math.Max(1, metrics.Device(node.Rect.Cy)));
            }

            default: // Scene 逻辑像素
                return new Rectangle(metrics.Device(node.Rect.X), metrics.Device(node.Rect.Y),
                    Math.Max(1, metrics.Device(node.Rect.Cx)), Math.Max(1, metrics.Device(node.Rect.Cy)));
        }
    }

    public static Rectangle ResolveControl(UiNode control, Rectangle parentBounds, DialogBaseUnit unit)
    {
        var rect = control.Item != null
            ? new SceneRect(control.Item.X, control.Item.Y, control.Item.Cx, control.Item.Cy)
            : control.Rect;
        return new Rectangle(parentBounds.X + unit.ToPxX(rect.X), parentBounds.Y + unit.ToPxY(rect.Y),
            Math.Max(1, unit.ToPxX(rect.Cx)), Math.Max(1, unit.ToPxY(rect.Cy)));
    }
}
