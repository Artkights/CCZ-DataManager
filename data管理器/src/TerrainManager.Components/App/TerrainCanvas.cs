using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using CCZModStudio.Core;
using CCZModStudio.Models;
using TerrainMapManager.Core;
using TerrainMapManager.Models;

namespace TerrainMapManager.App;

/// <summary>中央画布：滚轮缩放、拖动浏览、画笔填涂（一个笔划=一个撤销命令）。
/// 地形层常驻打底，底图按 0–100 不透明度叠加（只读，绝不写回）。</summary>
internal sealed class TerrainCanvas : Control
{
    private readonly ZoomPanController _view = new();
    private readonly TerrainGridEditService _edit = new();

    private TerrainMapInfo? _slot;
    private byte[] _cells = Array.Empty<byte>();
    private byte[] _baseline = Array.Empty<byte>();
    private Bitmap? _terrainLayer;
    private Bitmap? _baseMapLayer;
    private string? _baseMapPath;

    private int _baseMapOpacity = 100;
    private ColorMatrix _overlayMatrix = new() { Matrix33 = 1f };
    private readonly ImageAttributes _overlayAttrs = new();

    private bool _showGrid;
    private bool _brushMode;
    private byte _brushTerrain;
    private int _brushSize = 1;

    private bool _panning;
    private PointF _lastMouse;
    private bool _painting;
    private Point _lastCell;
    // 一次笔划内：index → 该格笔划开始前的旧值（用于生成一个命令）
    private readonly Dictionary<int, byte> _strokeOriginals = new();
    // 一次笔划内：index → 目标值（可能因反复覆盖变化）
    private readonly Dictionary<int, byte> _strokeValues = new();

    private UndoRedoStack? _undoStack;

    public event EventHandler? DocumentChanged;
    public event EventHandler<Point?>? HoverCellChanged;
    public event EventHandler? ViewChanged;

    public TerrainCanvas()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable |
                 ControlStyles.ResizeRedraw, true);
        BackColor = ManagerUiStyle.CanvasBackColor;
        Dock = DockStyle.Fill;
        Font = ManagerUiStyle.UiFont;
    }

    public void BindUndoStack(UndoRedoStack stack) => _undoStack = stack;

    public void LoadMap(TerrainMapInfo slot, byte[] cells, byte[] baseline, string? baseMapPath, bool fit = true)
    {
        StopStroke();
        _slot = slot;
        // 克隆入参，避免与外部草稿表共享同一数组（基线被替换后语义失真）
        _cells = (byte[])cells.Clone();
        _baseline = (byte[])baseline.Clone();
        _baseMapPath = baseMapPath;
        RebuildTerrainLayer();
        _baseMapLayer?.Dispose();
        _baseMapLayer = string.IsNullOrEmpty(baseMapPath) ? null : ReadOnlyBaseMapSource.LoadBitmap(baseMapPath);
        if (fit) FitView();
        Invalidate();
    }

    /// <summary>底图不透明度：100=纯底图，0=纯地形图。仅影响显示。</summary>
    public void SetBaseMapOpacity(int percent)
    {
        _baseMapOpacity = Math.Clamp(percent, 0, 100);
        _overlayMatrix = new ColorMatrix { Matrix33 = _baseMapOpacity / 100f };
        _overlayAttrs.SetColorMatrix(_overlayMatrix, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
        Invalidate();
    }

    public void SetGridVisible(bool value) { _showGrid = value; Invalidate(); }
    public void SetBrushMode(bool value) { StopStroke(); _brushMode = value; UpdateCursor(); Invalidate(); }
    public void SetBrushTerrain(byte id) => _brushTerrain = id;
    public void SetBrushSize(int size) => _brushSize = size is 1 or 3 or 5 ? size : 1;

    public byte[] Cells => _cells;
    public byte[] Baseline => _baseline;
    public UndoRedoStack? Undo => _undoStack;
    public bool IsDirty => !_cells.AsSpan().SequenceEqual(_baseline);
    public TerrainMapInfo? Slot => _slot;
    public string ZoomPercentText => $"{_view.Zoom:P0}";

    public void FitView()
    {
        if (_slot is null) return;
        _view.Fit(ClientSize, _slot.GridWidth * HexTerrainPainter.CellPixels,
                  _slot.GridHeight * HexTerrainPainter.CellPixels);
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ZoomStep(float factor)
    {
        var mouse = new PointF(ClientSize.Width / 2f, ClientSize.Height / 2f);
        _view.ZoomAt(mouse, factor);
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    public IMapEditCommand? UndoLast()
    {
        var cmd = _undoStack?.Undo();
        if (cmd is not null) { ApplyCommandToLayer(cmd); DocumentChanged?.Invoke(this, EventArgs.Empty); }
        return cmd;
    }

    public IMapEditCommand? RedoLast()
    {
        var cmd = _undoStack?.Redo();
        if (cmd is not null) { ApplyCommandToLayer(cmd); DocumentChanged?.Invoke(this, EventArgs.Empty); }
        return cmd;
    }

    public void MarkSaved()
    {
        _baseline = (byte[])_cells.Clone();
        Invalidate();
    }

    /// <summary>清空画布（无地形槽/异常段时只显示空白，不再绘制上一张地图）。</summary>
    public void ClearSlot()
    {
        StopStroke();
        _slot = null;
        _cells = Array.Empty<byte>();
        _baseline = Array.Empty<byte>();
        _baseMapPath = null;
        _baseMapLayer?.Dispose();
        _baseMapLayer = null;
        RebuildTerrainLayer();
        LastHoverCell = null;
        Invalidate();
    }

    private void RebuildTerrainLayer()
    {
        _terrainLayer?.Dispose();
        _terrainLayer = null;
        if (_slot is null || _slot.GridWidth <= 0 || _slot.GridHeight <= 0 || _cells.Length < _slot.CellCount) return;
        _terrainLayer = HexTerrainPainter.RenderCells(_cells, _slot.GridWidth, _slot.GridHeight);
    }

    /// <summary>撤销/重做后按受影响格增量刷地形层（颜色取自当前 _cells）。</summary>
    private void ApplyCommandToLayer(IMapEditCommand cmd)
    {
        if (_terrainLayer is null || _slot is null ||
            _terrainLayer.Width != _slot.GridWidth * HexTerrainPainter.CellPixels ||
            _terrainLayer.Height != _slot.GridHeight * HexTerrainPainter.CellPixels)
        {
            RebuildTerrainLayer();
            Invalidate();
            return;
        }

        var indexes = cmd.AffectedCellIndexes as IReadOnlyList<int>
                      ?? cmd.AffectedCellIndexes.ToArray();
        TerrainLayerSurface.FillCells(_terrainLayer, _slot.GridWidth, indexes, _cells);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.Clear(BackColor);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.SmoothingMode = SmoothingMode.None;

        if (_slot is null || _slot.GridWidth <= 0 || _slot.GridHeight <= 0) return;

        var origin = _view.Origin;
        var drawW = _slot.GridWidth * HexTerrainPainter.CellPixels * _view.Zoom;
        var drawH = _slot.GridHeight * HexTerrainPainter.CellPixels * _view.Zoom;
        var rect = Rectangle.Round(new RectangleF(origin.X, origin.Y, drawW, drawH));

        // ① 地形层常驻打底：画笔改动实时可见
        if (_terrainLayer is not null)
            g.DrawImage(_terrainLayer, rect);

        // ② 底图按不透明度叠加（只读显示）
        if (_baseMapLayer is not null && _baseMapOpacity > 0)
        {
            if (_baseMapOpacity >= 100)
            {
                g.DrawImage(_baseMapLayer, rect);
            }
            else
            {
                g.DrawImage(_baseMapLayer, rect,
                    0f, 0f, _baseMapLayer.Width, _baseMapLayer.Height,
                    GraphicsUnit.Pixel, _overlayAttrs);
            }
        }

        // ③ 网格
        if (_showGrid)
            HexTerrainPainter.DrawGrid(g, _slot.GridWidth, _slot.GridHeight, _view.Zoom, origin);

        // ④ 悬停格描边（保留，作为画笔定位辅助）
        var hover = LastHoverCell;
        if (hover is { } h)
        {
            var cell = HexTerrainPainter.CellPixels * _view.Zoom;
            using var pen = new Pen(ManagerUiStyle.HighlightColor, 1.5f);
            g.DrawRectangle(pen, origin.X + h.X * cell, origin.Y + h.Y * cell, cell, cell);
        }
    }

    private Point? LastHoverCell { get; set; }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        _view.ZoomAt(e.Location, e.Delta > 0 ? 1.25f : 0.8f);
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        _lastMouse = e.Location;

        if (_brushMode && _slot is { CanEdit: true } && e.Button == MouseButtons.Left)
        {
            BeginStroke(e.Location);
        }
        else
        {
            _panning = true;
            Capture = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var cell = _slot is null ? null
            : _view.ScreenToCell(e.Location, _slot.GridWidth, _slot.GridHeight, HexTerrainPainter.CellPixels);
        if (cell != LastHoverCell)
        {
            LastHoverCell = cell;
            HoverCellChanged?.Invoke(this, cell);
            Invalidate();
        }

        if (_painting && cell is { } c)
        {
            PaintTo(c);
        }
        else if (_panning)
        {
            _view.PanBy(e.Location.X - _lastMouse.X, e.Location.Y - _lastMouse.Y);
            _lastMouse = e.Location;
            Invalidate();
            ViewChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        StopStroke();
        _panning = false;
        if (Capture) Capture = false;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        StopStroke();
        _panning = false;
        LastHoverCell = null;
        HoverCellChanged?.Invoke(this, null);
        Invalidate();
    }

    private void BeginStroke(Point location)
    {
        var cell = _view.ScreenToCell(location, _slot!.GridWidth, _slot.GridHeight, HexTerrainPainter.CellPixels);
        if (cell is null) return;
        _painting = true;
        _strokeOriginals.Clear();
        _strokeValues.Clear();
        _lastCell = cell.Value;
        PaintTo(cell.Value);
    }

    private void PaintTo(Point cell)
    {
        if (_slot is null) return;
        var indexes = _edit.BuildInterpolatedBrushIndexes(
            _slot.GridWidth, _slot.GridHeight, _lastCell, cell, _brushSize);
        _lastCell = cell;

        List<int>? changed = null;
        foreach (var index in indexes)
        {
            if ((uint)index >= (uint)_cells.Length) continue;
            if (!_strokeOriginals.ContainsKey(index))
                _strokeOriginals[index] = _cells[index];
            if (_cells[index] == _brushTerrain) continue;
            _cells[index] = _brushTerrain;
            _strokeValues[index] = _brushTerrain;
            (changed ??= new List<int>()).Add(index);
        }

        if (changed is not { Count: > 0 }) return;

        // 实时写入地形层：画笔拖动过程中立即显示改后的地形图
        if (_terrainLayer is not null &&
            _terrainLayer.Width == _slot.GridWidth * HexTerrainPainter.CellPixels &&
            _terrainLayer.Height == _slot.GridHeight * HexTerrainPainter.CellPixels)
        {
            TerrainLayerSurface.FillCells(_terrainLayer, _slot.GridWidth, changed, _cells);
        }
        else
        {
            RebuildTerrainLayer();
        }

        Invalidate();
    }

    private void StopStroke()
    {
        if (!_painting) return;
        _painting = false;

        if (_strokeValues.Count > 0 && _undoStack is not null)
        {
            var changes = new List<TerrainCellValueChange>();
            foreach (var kv in _strokeValues)
            {
                var before = _strokeOriginals.TryGetValue(kv.Key, out var old) ? old : kv.Value;
                if (before != kv.Value)
                    changes.Add(new TerrainCellValueChange(kv.Key, before, kv.Value));
            }
            if (changes.Count > 0)
            {
                var command = _edit.CreateChangeCommand(_cells, changes, $"设置地形 {TerrainPalette.NameOf(_brushTerrain)}（{changes.Count} 格）");
                if (command.ChangeCount > 0)
                {
                    // 值已在拖动中写入，Execute 幂等；压栈供撤销
                    _undoStack.Execute(command);
                    DocumentChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }
        _strokeOriginals.Clear();
        _strokeValues.Clear();
    }

    private void UpdateCursor()
        => Cursor = _brushMode && _slot is { CanEdit: true } ? Cursors.Cross : Cursors.Default;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _terrainLayer?.Dispose();
            _baseMapLayer?.Dispose();
            _overlayAttrs.Dispose();
        }
        base.Dispose(disposing);
    }
}
