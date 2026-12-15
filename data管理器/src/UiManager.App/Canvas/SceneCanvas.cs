using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using UiManager.Core.Dialogs;
using UiManager.Core.Editing;
using UiManager.Core.Hints;
using UiManager.Core.Scenes;

namespace UiManager.App.Canvas;

/// <summary>场景画布：合成图 + 选择/拖拽/缩放手柄/吸附/缩放平移。</summary>
public sealed class SceneCanvas : Control
{
    private Bitmap? _composed;
    private IReadOnlyList<LaidOutNode> _nodes = Array.Empty<LaidOutNode>();
    private UiScene? _scene;
    private DialogCatalog? _catalog;
    private CanvasMetrics _metrics = new(640, 480, 960, 720, 1.5,
        DialogBaseUnit.FromImageScale(1.5), "client");
    private SceneImageCache? _cache;
    private readonly DialogBitmapCache _dialogCache = new();
    private UiHintDocument? _hints;
    private Bitmap? _reference;
    private SceneReference? _referenceSpec;
    private bool _liveMode;
    private bool _referenceDragging;
    private Point _referenceDragStart;
    private int _referenceDragOriginX;
    private int _referenceDragOriginY;
    private bool _spaceHeld;

    private LaidOutNode? _selected;
    private LaidOutNode? _dragNode;
    private Rectangle _dragBounds;
    private HandleKind _dragHandle = HandleKind.None;
    private double _dragRotation;
    private Point _dragStartScene;
    private bool _panning;
    private Point _panStart;
    private Point _origin;
    private bool _snapEnabled = true;
    private int _grid = 4;
    private bool _dirty = true;

    public SceneCanvas()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(28, 28, 30);
        TabStop = true;
        Zoom = 1.0;
    }

    public enum ZoomModes { Fit, Manual }

    public double Zoom { get; private set; }
    public ZoomModes ZoomMode { get; private set; } = ZoomModes.Fit;
    public bool ShowHints { get; set; }
    public SceneNodeState NodeState { get; set; } = SceneNodeState.Default;
    public bool ReferenceEditMode { get; set; }
    public bool LiveMode => _liveMode;

    public Action<int, int>? ReferenceMoved { get; set; }
    public Action<double>? ReferenceScaled { get; set; }
    public Action<string>? StatusChanged { get; set; }

    public void SetNodeState(SceneNodeState state)
    {
        NodeState = state;
        InvalidateCompose();
    }
    public bool ShowGrid { get; set; }
    public bool SnapEnabled
    {
        get => _snapEnabled;
        set => _snapEnabled = value;
    }
    public int GridSize
    {
        get => _grid;
        set { _grid = Math.Max(1, value); Invalidate(); }
    }

    public Func<LaidOutNode, Rectangle, bool>? RectCommitted { get; set; }
    public Func<LaidOutNode, Rectangle, double, bool, bool, bool>? TransformCommitted { get; set; }
    public Action<UiNode>? NodeActivated { get; set; }
    public Action<LaidOutNode?>? SelectionChanged { get; set; }
    public Action<Point>? CursorMoved { get; set; }
    public LaidOutNode? Selected => _selected;

    public Rectangle SceneFrame => new Rectangle(0, 0, _metrics.Width, _metrics.Height);
    public CanvasMetrics Metrics => _metrics;

    public void Load(UiScene scene, DialogCatalog catalog, CanvasMetrics metrics, SceneImageCache cache,
        UiHintDocument? hints, Bitmap? reference = null)
    {
        _scene = scene;
        _catalog = catalog;
        _metrics = metrics;
        _cache = cache;
        _hints = hints;
        _reference = reference;
        _selected = null;
        _nodes = SceneLayoutResolver.Resolve(scene, metrics, catalog, NodeState);
        ZoomToFit();
        InvalidateCompose();
    }

    public void SetReference(Bitmap? bitmap, SceneReference? spec)
    {
        _reference = bitmap;
        _referenceSpec = spec;
        _liveMode = spec?.Live ?? false;
        Invalidate();
    }

    public void SetLiveMode(bool live)
    {
        _liveMode = live;
        if (_referenceSpec != null) _referenceSpec.Live = live;
        Invalidate();
    }

    public void SetReferenceVisible(bool visible)
    {
        if (_referenceSpec != null) _referenceSpec.Visible = visible;
        Invalidate();
    }

    public void InvalidateDialog(string? dialogKey)
    {
        if (string.IsNullOrEmpty(dialogKey)) return;
        _dialogCache.Invalidate(dialogKey);
        InvalidateCompose();
    }

    public void InvalidateDialogs()
    {
        _dialogCache.InvalidateAll();
        InvalidateCompose();
    }

    /// <summary>提交后重解析节点并按 Key 重新选中，避免选中框/属性面板停留在旧对象。</summary>
    public void RefreshAfterCommit(string? key)
    {
        if (_scene == null || _catalog == null)
        {
            Invalidate();
            return;
        }

        _nodes = SceneLayoutResolver.Resolve(_scene, _metrics, _catalog, NodeState);
        _selected = string.IsNullOrEmpty(key)
            ? null
            : _nodes.FirstOrDefault(n => string.Equals(n.Key, key, StringComparison.OrdinalIgnoreCase));
        SelectionChanged?.Invoke(_selected);
        _dirty = true;
        Invalidate();
    }

    public void SetHints(UiHintDocument? hints)
    {
        _hints = hints;
        InvalidateCompose();
    }

    public void InvalidateCompose()
    {
        _dirty = true;
        if (_scene != null && _catalog != null && _cache != null)
        {
            var selectedKey = _selected?.Key;
            _nodes = SceneLayoutResolver.Resolve(_scene, _metrics, _catalog, NodeState);
            if (!string.IsNullOrEmpty(selectedKey))
            {
                var next = _nodes.FirstOrDefault(n =>
                    string.Equals(n.Key, selectedKey, StringComparison.OrdinalIgnoreCase));
                if (!ReferenceEquals(next, _selected))
                {
                    _selected = next;
                    SelectionChanged?.Invoke(next);
                }
            }
        }
        Invalidate();
    }

    public IReadOnlyList<LaidOutNode> Nodes => _nodes;

    public void Select(LaidOutNode? node)
    {
        if (ReferenceEquals(_selected, node)) return;
        _selected = node;
        SelectionChanged?.Invoke(node);
        Invalidate();
    }

    public void SelectByKey(string? key)
    {
        if (string.IsNullOrEmpty(key)) { Select(null); return; }
        Select(_nodes.FirstOrDefault(n => string.Equals(n.Key, key, StringComparison.OrdinalIgnoreCase)));
    }

    public void ZoomTo(double scale, Point? anchor = null)
    {
        scale = Math.Clamp(scale, 0.5, 4.0);
        var center = anchor ?? new Point(Width / 2, Height / 2);
        PointF scenePoint = new((center.X - _origin.X) / (float)Zoom, (center.Y - _origin.Y) / (float)Zoom);
        Zoom = scale;
        _origin = new Point((int)(center.X - scenePoint.X * scale), (int)(center.Y - scenePoint.Y * scale));
        Invalidate();
    }

    public void ZoomToFit()
    {
        if (_scene == null || Width <= 8 || Height <= 8) return;
        double sx = (Width - 24.0) / _metrics.Width;
        double sy = (Height - 24.0) / _metrics.Height;
        Zoom = Math.Clamp(Math.Min(sx, sy), 0.25, 2.0);
        ZoomMode = ZoomModes.Fit;
        _origin = new Point((int)((Width - _metrics.Width * Zoom) / 2), (int)((Height - _metrics.Height * Zoom) / 2));
        Invalidate();
    }

    public Point ToScene(Point screen) =>
        new((int)((screen.X - _origin.X) / Zoom), (int)((screen.Y - _origin.Y) / Zoom));

    public Point ToScreen(Point scene) =>
        new((int)(scene.X * Zoom + _origin.X), (int)(scene.Y * Zoom + _origin.Y));

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_scene == null) return;

        if (_dirty && !_liveMode)
        {
            _composed?.Dispose();
            var options = new SceneRenderOptions
            {
                ShowHints = false,
                ShowScreenFrame = false,
                State = NodeState,
                Hints = _hints
            };
            _composed = SceneComposer.Render(_scene, _catalog!, _metrics, _cache!, _dialogCache, options).Bitmap;
            _dirty = false;
        }

        var g = e.Graphics;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        var destination = new Rectangle(_origin.X, _origin.Y,
            (int)(_metrics.Width * Zoom), (int)(_metrics.Height * Zoom));

        if (_liveMode)
        {
            using var background = new SolidBrush(Color.FromArgb(28, 28, 30));
            g.FillRectangle(background, destination);
        }
        else if (_composed != null)
        {
            g.DrawImage(_composed, destination);
        }

        if (_reference != null) DrawReference(g, destination);

        if (!_liveMode)
        {
            if (ShowHints && _hints != null) DrawHints(g);
            if (ShowGrid) DrawGrid(g);
            DrawSelection(g);
            DrawDragPreview(g);
        }

        DrawFrame(g, destination);

        if (_liveMode)
        {
            using var font = new Font("Microsoft YaHei UI", 9f, GraphicsUnit.Pixel);
            TextRenderer.DrawText(g, "实机演示", font, new Point(destination.X + 6, destination.Y + 6),
                Color.FromArgb(220, 255, 210, 120));
        }
    }

    private void DrawReference(Graphics g, Rectangle destination)
    {
        if (_reference == null) return;
        var spec = _referenceSpec;
        int offsetX = spec?.OffsetX ?? 0;
        int offsetY = spec?.OffsetY ?? 0;
        double scale = spec?.Scale ?? 1.0;
        double opacity = _liveMode ? 1.0 : Math.Clamp(spec?.Opacity ?? 0.35, 0, 1);
        if (!_liveMode && spec != null && !spec.Visible) return;

        var target = new Rectangle(
            destination.X + (int)Math.Round(offsetX * Zoom),
            destination.Y + (int)Math.Round(offsetY * Zoom),
            Math.Max(1, (int)Math.Round(_reference.Width * scale * Zoom)),
            Math.Max(1, (int)Math.Round(_reference.Height * scale * Zoom)));

        var state = g.Save();
        g.SetClip(destination);
        g.InterpolationMode = target.Width == _reference.Width && target.Height == _reference.Height
            ? InterpolationMode.NearestNeighbor
            : InterpolationMode.HighQualityBilinear;
        if (opacity >= 0.999)
        {
            g.DrawImage(_reference, target);
        }
        else
        {
            using var attributes = new ImageAttributes();
            attributes.SetColorMatrix(new ColorMatrix { Matrix33 = (float)opacity });
            g.DrawImage(_reference, target, 0, 0, _reference.Width, _reference.Height, GraphicsUnit.Pixel, attributes);
        }
        g.Restore(state);
    }

    private void DrawFrame(Graphics g, Rectangle destination)
    {
        using var pen = new Pen(Color.FromArgb(140, 255, 255, 255)) { DashStyle = DashStyle.Dash };
        g.DrawRectangle(pen, destination);
    }

    private void DrawGrid(Graphics g)
    {
        using var pen = new Pen(Color.FromArgb(35, 255, 255, 255));
        for (int x = 0; x <= _metrics.Width; x += _grid * 4)
        {
            var p1 = ToScreen(new Point(x, 0));
            var p2 = ToScreen(new Point(x, _metrics.Height));
            g.DrawLine(pen, p1, p2);
        }
        for (int y = 0; y <= _metrics.Height; y += _grid * 4)
        {
            var p1 = ToScreen(new Point(0, y));
            var p2 = ToScreen(new Point(_metrics.Width, y));
            g.DrawLine(pen, p1, p2);
        }
    }

    private void DrawHints(Graphics g)
    {
        using var hitPen = new Pen(Color.FromArgb(230, 60, 60), 1.5f) { DashStyle = DashStyle.Dash };
        using var textPen = new Pen(Color.FromArgb(60, 120, 230), 1.5f) { DashStyle = DashStyle.Dot };
        using var font = new Font("Microsoft YaHei UI", 8f, GraphicsUnit.Pixel);

        foreach (var hint in _hints!.Hints.Where(h => h.Scene == _scene!.Id))
        {
            var rect = hint.Rect.ToRectangle();
            if (rect.Width <= 0 || rect.Height <= 0) continue;
            var screen = new Rectangle(ToScreen(rect.Location), new Size(
                (int)(rect.Width * Zoom), (int)(rect.Height * Zoom)));
            g.DrawRectangle(hint.Kind == HintKind.Hit ? hitPen : textPen, screen);
            TextRenderer.DrawText(g, hint.Label, font, new Point(screen.X + 1, screen.Y - font.Height - 1),
                hint.Kind == HintKind.Hit ? Color.FromArgb(255, 170, 170) : Color.FromArgb(170, 205, 255));
        }
    }

    private void DrawSelection(Graphics g)
    {
        if (_selected == null) return;
        var screen = new Rectangle(ToScreen(_selected.Bounds.Location), new Size(
            (int)(_selected.Bounds.Width * Zoom), (int)(_selected.Bounds.Height * Zoom)));

        using var white = new Pen(Color.White) { DashStyle = DashStyle.Dash };
        using var black = new Pen(Color.Black) { DashStyle = DashStyle.Dash };
        g.DrawRectangle(black, screen);
        g.DrawRectangle(white, screen);

        if (!CanTransform(_selected.Node))
        {
            TextRenderer.DrawText(g, "只读", Font, new Point(screen.X, screen.Bottom + 2), Color.SlateGray);
            return;
        }

        if (_selected.Node.MoveOnly)
        {
            TextRenderer.DrawText(g, "移动", Font, new Point(screen.X, screen.Bottom + 2), Color.Orange);
            return;
        }

        foreach (var (_, handle) in SceneHitTester.Handles(screen))
        {
            g.FillRectangle(Brushes.White, handle);
            g.DrawRectangle(Pens.Black, handle);
        }
    }

    private void DrawDragPreview(Graphics g)
    {
        if (_dragNode == null) return;
        var screen = new Rectangle(ToScreen(_dragBounds.Location), new Size(
            (int)(_dragBounds.Width * Zoom), (int)(_dragBounds.Height * Zoom)));
        using var pen = new Pen(Color.Orange, 1.5f) { DashStyle = DashStyle.Dash };
        if (Math.Abs(_dragRotation) > 0.01)
        {
            var center = new PointF(screen.X + screen.Width / 2f, screen.Y + screen.Height / 2f);
            var matrix = SceneGeometry.NodeMatrix(_dragBounds, new UiNode
            {
                RotationDeg = _dragRotation,
                FlipX = _dragNode.Node.FlipX,
                FlipY = _dragNode.Node.FlipY
            }).Then(Affine.Translate(_origin.X, _origin.Y));
            var state = g.Save();
            g.Transform = new System.Drawing.Drawing2D.Matrix(
                (float)matrix.M11, (float)matrix.M12, (float)matrix.M21, (float)matrix.M22,
                (float)matrix.DX, (float)matrix.DY);
            g.DrawRectangle(pen, new Rectangle(0, 0, (int)(_dragBounds.Width * Zoom), (int)(_dragBounds.Height * Zoom)));
            g.Restore(state);
            TextRenderer.DrawText(g, $"旋转 {_dragRotation:0.0}°", Font,
                new Point(screen.X, screen.Bottom + 2), Color.Orange);
        }
        else
        {
            g.DrawRectangle(pen, screen);
            TextRenderer.DrawText(g, $"{_dragBounds.X},{_dragBounds.Y}  {_dragBounds.Width}×{_dragBounds.Height}",
                Font, new Point(screen.X, screen.Bottom + 2), Color.Orange);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();

        if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && _spaceHeld))
        {
            _panning = true;
            _panStart = e.Location;
            Cursor = Cursors.Hand;
            Capture = true;
            return;
        }

        if (e.Button != MouseButtons.Left) return;
        if (_liveMode) return;   // 实机演示只看画面，不选中/不拖动控件

        if (ReferenceEditMode && _reference != null)
        {
            _referenceDragging = true;
            _referenceDragStart = e.Location;
            _referenceDragOriginX = _referenceSpec?.OffsetX ?? 0;
            _referenceDragOriginY = _referenceSpec?.OffsetY ?? 0;
            Capture = true;
            Cursor = Cursors.Hand;
            return;
        }

        if (_selected != null && !_selected.Node.MoveOnly)
        {
            var screen = new Rectangle(ToScreen(_selected.Bounds.Location), new Size(
                (int)(_selected.Bounds.Width * Zoom), (int)(_selected.Bounds.Height * Zoom)));
            foreach (var (kind, handle) in SceneHitTester.Handles(screen))
            {
                if (handle.Contains(e.Location))
                {
                    BeginDrag(_selected, kind, e.Location);
                    return;
                }
            }
        }

        var scenePoint = ToScene(e.Location);
        bool penetrate = (ModifierKeys & Keys.Alt) != 0;
        var hit = SceneHitTester.Hit(_nodes, scenePoint, penetrate, penetrate ? _selected?.Key : null);
        Select(hit);
        if (hit != null) BeginDrag(hit, HandleKind.Move, e.Location);
    }

    public bool CanTransform(UiNode node)
    {
        if (node.Edit == Editability.Locked) return false;
        if (!string.IsNullOrEmpty(_metrics.FrameNodeKey)
            && string.Equals(node.Key, _metrics.FrameNodeKey, StringComparison.OrdinalIgnoreCase)) return false;   // 页框锁定
        if (node.Movable && node.Kind is NodeKind.Icon or NodeKind.Placeholder) return true;   // 控件素材
        if (node.Kind is NodeKind.BackgroundImage or NodeKind.Icon or NodeKind.Placeholder
            or NodeKind.Region or NodeKind.Anchor) return false;   // 图片层只读
        return node.Kind is NodeKind.Dialog or NodeKind.ChildDialog or NodeKind.Control;
    }

    private void BeginDrag(LaidOutNode node, HandleKind handle, Point location)
    {
        if (!CanTransform(node.Node)) return;
        if (node.Node.MoveOnly && handle != HandleKind.Move) return;
        _dragNode = node;
        _dragHandle = handle;
        _dragBounds = node.Bounds;
        _dragRotation = node.Node.RotationDeg;
        _dragStartScene = ToScene(location);
        Capture = true;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var scenePoint = ToScene(e.Location);
        CursorMoved?.Invoke(scenePoint);

        if (_referenceDragging && _referenceSpec != null)
        {
            _referenceSpec.OffsetX = _referenceDragOriginX + (int)Math.Round((e.X - _referenceDragStart.X) / Zoom);
            _referenceSpec.OffsetY = _referenceDragOriginY + (int)Math.Round((e.Y - _referenceDragStart.Y) / Zoom);
            ReferenceMoved?.Invoke(_referenceSpec.OffsetX, _referenceSpec.OffsetY);
            Invalidate();
            return;
        }

        if (_panning)
        {
            _origin = new Point(_origin.X + e.X - _panStart.X, _origin.Y + e.Y - _panStart.Y);
            _panStart = e.Location;
            Invalidate();
            return;
        }

        if (_liveMode)
        {
            Cursor = _spaceHeld ? Cursors.Hand : Cursors.Default;
            return;
        }

        if (_dragNode == null || e.Button != MouseButtons.Left)
        {
            UpdateCursor(e.Location);
            return;
        }

        int dx = scenePoint.X - _dragStartScene.X;
        int dy = scenePoint.Y - _dragStartScene.Y;
        var bounds = _dragNode.Bounds;

        if (_dragHandle == HandleKind.Rotate)
        {
            var center = new PointF(bounds.X + bounds.Width / 2f, bounds.Y + bounds.Height / 2f);
            var here = ToScene(e.Location);
            _dragRotation = Math.Round(Math.Atan2(here.Y - center.Y, here.X - center.X) * 180.0 / Math.PI, 1);
            Invalidate();
            return;
        }

        var next = _dragHandle switch
        {
            HandleKind.Move => new Rectangle(bounds.X + dx, bounds.Y + dy, bounds.Width, bounds.Height),
            HandleKind.Left => new Rectangle(bounds.X + dx, bounds.Y, Math.Max(2, bounds.Width - dx), bounds.Height),
            HandleKind.Right => new Rectangle(bounds.X, bounds.Y, Math.Max(2, bounds.Width + dx), bounds.Height),
            HandleKind.Top => new Rectangle(bounds.X, bounds.Y + dy, bounds.Width, Math.Max(2, bounds.Height - dy)),
            HandleKind.Bottom => new Rectangle(bounds.X, bounds.Y, bounds.Width, Math.Max(2, bounds.Height + dy)),
            HandleKind.TopLeft => new Rectangle(bounds.X + dx, bounds.Y + dy,
                Math.Max(2, bounds.Width - dx), Math.Max(2, bounds.Height - dy)),
            HandleKind.TopRight => new Rectangle(bounds.X, bounds.Y + dy,
                Math.Max(2, bounds.Width + dx), Math.Max(2, bounds.Height - dy)),
            HandleKind.BottomLeft => new Rectangle(bounds.X + dx, bounds.Y,
                Math.Max(2, bounds.Width - dx), Math.Max(2, bounds.Height + dy)),
            HandleKind.BottomRight => new Rectangle(bounds.X, bounds.Y,
                Math.Max(2, bounds.Width + dx), Math.Max(2, bounds.Height + dy)),
            _ => bounds
        };

        if (_snapEnabled && _dragHandle == HandleKind.Move)
            next = ApplySnap(next, _dragNode);

        // 模板控件按 DLU 取整，保证拖动预览与释放后的落地值一致。
        if (_dragNode.Node.Item != null && _dragHandle != HandleKind.Rotate)
            next = RoundControlRect(next, _dragNode);

        _dragBounds = next;
        Invalidate();
    }

    /// <summary>把设备像素矩形按父客户区原点换算成 DLU 再换算回来。</summary>
    private Rectangle RoundControlRect(Rectangle rect, LaidOutNode node)
    {
        var parent = _nodes.FirstOrDefault(n =>
            string.Equals(n.Key, node.Node.ParentKey, StringComparison.OrdinalIgnoreCase));
        var origin = parent?.Bounds.Location ?? Point.Empty;
        var unit = _metrics.Unit;
        int x = origin.X + unit.ToPxX(unit.FromPxX(rect.X - origin.X));
        int y = origin.Y + unit.ToPxY(unit.FromPxY(rect.Y - origin.Y));
        int cx = Math.Max(1, unit.ToPxX(Math.Max(1, (int)unit.FromPxX(rect.Width))));
        int cy = Math.Max(1, unit.ToPxY(Math.Max(1, (int)unit.FromPxY(rect.Height))));
        return new Rectangle(x, y, cx, cy);
    }

    private Rectangle ApplySnap(Rectangle candidate, LaidOutNode dragged)
    {
        const int threshold = 4;
        int bestDx = 0, bestDy = 0;
        int bestX = threshold + 1, bestY = threshold + 1;

        var targetsX = new List<int> { 0, _metrics.Width / 2, _metrics.Width };
        var targetsY = new List<int> { 0, _metrics.Height / 2, _metrics.Height };
        foreach (var node in _nodes)
        {
            if (ReferenceEquals(node, dragged)) continue;
            targetsX.Add(node.Bounds.Left);
            targetsX.Add(node.Bounds.Right);
            targetsY.Add(node.Bounds.Top);
            targetsY.Add(node.Bounds.Bottom);
        }

        foreach (var target in targetsX)
        {
            foreach (var edge in new[] { candidate.Left, candidate.Right })
            {
                int delta = target - edge;
                if (Math.Abs(delta) < bestX)
                {
                    bestX = Math.Abs(delta);
                    bestDx = delta;
                }
            }
        }

        foreach (var target in targetsY)
        {
            foreach (var edge in new[] { candidate.Top, candidate.Bottom })
            {
                int delta = target - edge;
                if (Math.Abs(delta) < bestY)
                {
                    bestY = Math.Abs(delta);
                    bestDy = delta;
                }
            }
        }

        if (bestX <= threshold) candidate = new Rectangle(candidate.X + bestDx, candidate.Y, candidate.Width, candidate.Height);
        if (bestY <= threshold) candidate = new Rectangle(candidate.X, candidate.Y + bestDy, candidate.Width, candidate.Height);
        return candidate;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_panning)
        {
            _panning = false;
            if (Capture) Capture = false;
            Cursor = Cursors.Default;
            return;
        }
        if (e.Button == MouseButtons.Middle) { Cursor = Cursors.Default; return; }

        if (_referenceDragging)
        {
            _referenceDragging = false;
            if (Capture) Capture = false;
            Cursor = Cursors.Default;
            if (_referenceSpec != null) ReferenceMoved?.Invoke(_referenceSpec.OffsetX, _referenceSpec.OffsetY);
            return;
        }

        if (_dragNode == null) return;

        var node = _dragNode;
        var target = _dragBounds;
        var handle = _dragHandle;
        var rotation = _dragRotation;
        var key = node.Key;
        _dragNode = null;
        _dragHandle = HandleKind.None;
        if (Capture) Capture = false;

        bool applied = false;
        if (handle == HandleKind.Rotate)
            applied = TransformCommitted?.Invoke(node, target, rotation, node.Node.FlipX, node.Node.FlipY) ?? false;
        else if (target != node.Bounds)
        {
            applied = RectCommitted?.Invoke(node, target) ?? false;
            // 模板控件不再回退到布局层，避免“只改预览”的假成功。
            if (!applied && node.Node.Item == null)
                applied = TransformCommitted?.Invoke(node, target, node.Node.RotationDeg,
                    node.Node.FlipX, node.Node.FlipY) ?? false;
        }

        if (applied)
            RefreshAfterCommit(key);
        else
        {
            if (target != node.Bounds)
                StatusChanged?.Invoke("位置未应用：控件模板不可校准或坐标未变化。");
            Invalidate();
        }
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && _dragNode != null)
        {
            _dragNode = null;
            _dragHandle = HandleKind.None;
            Invalidate();
        }
        if (!Capture && _referenceDragging) _referenceDragging = false;
        if (!Capture && _panning) _panning = false;
    }

    private void UpdateCursor(Point location)
    {
        if (_selected == null || !CanTransform(_selected.Node)) { Cursor = Cursors.Default; return; }
        var screen = new Rectangle(ToScreen(_selected.Bounds.Location), new Size(
            (int)(_selected.Bounds.Width * Zoom), (int)(_selected.Bounds.Height * Zoom)));
        if (_selected.Node.MoveOnly)
        {
            Cursor = screen.Contains(location) ? Cursors.SizeAll : Cursors.Default;
            return;
        }
        foreach (var (kind, handle) in SceneHitTester.Handles(screen))
        {
            if (!handle.Contains(location)) continue;
            Cursor = kind switch
            {
                HandleKind.TopLeft or HandleKind.BottomRight => Cursors.SizeNWSE,
                HandleKind.TopRight or HandleKind.BottomLeft => Cursors.SizeNESW,
                HandleKind.Top or HandleKind.Bottom => Cursors.SizeNS,
                HandleKind.Left or HandleKind.Right => Cursors.SizeWE,
                _ => Cursors.Default
            };
            return;
        }

        Cursor = screen.Contains(location) ? Cursors.SizeAll : Cursors.Default;
    }

    protected override void OnDoubleClick(EventArgs e)
    {
        base.OnDoubleClick(e);
        if (_liveMode) return;
        if (_selected != null) NodeActivated?.Invoke(_selected.Node);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        _spaceHeld = false;
    }

    protected override bool IsInputKey(Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        return key is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Space or Keys.Escape
            || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Space)
        {
            _spaceHeld = true;
            Cursor = Cursors.Hand;
            e.Handled = true;
            return;
        }

        if (e.KeyCode == Keys.Escape)
        {
            if (_dragNode != null)
            {
                _dragNode = null;
                _dragHandle = HandleKind.None;
                if (Capture) Capture = false;
                StatusChanged?.Invoke("已取消本次拖动");
                Invalidate();
                e.Handled = true;
            }
            else if (_referenceDragging)
            {
                _referenceDragging = false;
                if (Capture) Capture = false;
                Invalidate();
                e.Handled = true;
            }
            return;
        }

        int dx = 0, dy = 0;
        switch (e.KeyCode)
        {
            case Keys.Left: dx = -1; break;
            case Keys.Right: dx = 1; break;
            case Keys.Up: dy = -1; break;
            case Keys.Down: dy = 1; break;
            default: return;
        }

        int stepDlu = (e.Modifiers & Keys.Shift) != 0 ? 4 : 1;
        int stepX = _metrics.Unit.ToPxX(stepDlu) * dx;
        int stepY = _metrics.Unit.ToPxY(stepDlu) * dy;

        if (ReferenceEditMode && _referenceSpec != null)
        {
            _referenceSpec.OffsetX += stepX;
            _referenceSpec.OffsetY += stepY;
            ReferenceMoved?.Invoke(_referenceSpec.OffsetX, _referenceSpec.OffsetY);
            Invalidate();
            e.Handled = true;
            return;
        }

        if (_liveMode || _selected == null || !CanTransform(_selected.Node)) return;

        var target = new Rectangle(_selected.Bounds.X + stepX, _selected.Bounds.Y + stepY,
            _selected.Bounds.Width, _selected.Bounds.Height);
        var key = _selected.Key;
        if (RectCommitted?.Invoke(_selected, target) == true)
        {
            RefreshAfterCommit(key);
            StatusChanged?.Invoke($"{key} → {stepDlu} DLU");
        }
        else
        {
            Invalidate();
        }
        e.Handled = true;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.KeyCode == Keys.Space)
        {
            _spaceHeld = false;
            if (!_panning && !_referenceDragging) Cursor = Cursors.Default;
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_scene != null && Width > 8 && Height > 8 && ZoomMode == ZoomModes.Fit) ZoomToFit();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if ((ModifierKeys & Keys.Control) == 0) return;

        if (ReferenceEditMode && _referenceSpec != null)
        {
            double factor = e.Delta > 0 ? 1.05 : 1 / 1.05;
            _referenceSpec.Scale = Math.Clamp(_referenceSpec.Scale * factor, 0.1, 4.0);
            ReferenceScaled?.Invoke(_referenceSpec.Scale);
            Invalidate();
            return;
        }

        double zoomFactor = e.Delta > 0 ? 1.15 : 1 / 1.15;
        ZoomTo(Zoom * zoomFactor, e.Location);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _dialogCache.Dispose();
            _composed?.Dispose();
            _reference = null;
        }
        base.Dispose(disposing);
    }
}
