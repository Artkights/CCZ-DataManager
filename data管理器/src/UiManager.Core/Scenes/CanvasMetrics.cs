using System.Drawing;
using UiManager.Core.Dialogs;

namespace UiManager.Core.Scenes;

/// <summary>画布比例的唯一定义处：设备像素 = 逻辑像素 × ImageScale = DLU × Unit.X。</summary>
public sealed record CanvasMetrics(
    int LogicalWidth,
    int LogicalHeight,
    int Width,
    int Height,
    double ImageScale,
    DialogBaseUnit Unit,
    string Origin)
{
    public const double BaseDluPerLogical = 1.5;   // 已废弃：DLU 换算各向异性，见 DialogBaseUnit.System96

    /// <summary>页框节点：画布即该对话框客户区，节点固定在 (0,0)。</summary>
    public string? FrameNodeKey { get; init; }

    /// <summary>canvasSpace=window 时的主窗口客户区模型。</summary>
    public WindowModel? Window { get; init; }

    public static CanvasMetrics From(UiSceneDocument document)
    {
        int logicalW = document.LogicalWidth;
        int logicalH = document.LogicalHeight;
        double scale = document.ImageScale > 0 ? document.ImageScale : 1.5;

        int width = document.CanvasWidth;
        int height = document.CanvasHeight;
        int expectedW = (int)Math.Round(logicalW * scale);
        int expectedH = (int)Math.Round(logicalH * scale);

        // 硬校验：写了 960×720 就必须自洽，避免"看起来能跑"的静默错误
        if (Math.Abs(width - expectedW) > 1 || Math.Abs(height - expectedH) > 1)
            throw new InvalidDataException(
                $"画布比例不自洽：{logicalW}×{logicalH} × {scale:0.##} 应为 {expectedW}×{expectedH}，实际 {width}×{height}。");

        // 优先级：显式 dluUnitX/Y > 旧 dluScale（各向同性，历史数据）> 系统基准 × 界面缩放。
        var unit = document.DluUnitX > 0 && document.DluUnitY > 0
            ? DialogBaseUnit.FromDluScale(document.DluUnitX, document.DluUnitY)
            : document.DluScaleDerived
                ? DialogBaseUnit.FromImageScale(scale, document.FontPoint)
                : DialogBaseUnit.FromDluScale(document.DluScale);

        return new CanvasMetrics(logicalW, logicalH, width, height, scale, unit, document.Origin);
    }

    /// <summary>场景可覆盖画布尺寸；声明了页框时画布 = 页框对话框客户区。</summary>
    public static CanvasMetrics ForScene(UiSceneDocument document, UiScene scene, DialogCatalog? catalog = null)
    {
        if (scene.IsWindowSpace)
        {
            var windowMetrics = ForWindow(document, scene);
            if (scene.DluUnitX > 0 && scene.DluUnitY > 0)
                windowMetrics = windowMetrics with { Unit = DialogBaseUnit.FromDluScale(scene.DluUnitX, scene.DluUnitY) };
            return windowMetrics;
        }

        var baseMetrics = From(document);
        if (scene.DluUnitX > 0 && scene.DluUnitY > 0)
            baseMetrics = baseMetrics with { Unit = DialogBaseUnit.FromDluScale(scene.DluUnitX, scene.DluUnitY) };

        var frame = FindFrameNode(scene);
        if (frame?.Source.DialogKey is { } dialogKey && catalog?.Find(dialogKey)?.Template is { } template)
        {
            int width = Math.Max(1, baseMetrics.Unit.ToPxX(template.Cx));
            int height = Math.Max(1, baseMetrics.Unit.ToPxY(template.Cy));
            return baseMetrics with { Width = width, Height = height, FrameNodeKey = frame.Key };
        }

        int sceneWidth = scene.CanvasWidth > 0 ? scene.CanvasWidth : baseMetrics.Width;
        int sceneHeight = scene.CanvasHeight > 0 ? scene.CanvasHeight : baseMetrics.Height;
        if (sceneWidth == baseMetrics.Width && sceneHeight == baseMetrics.Height) return baseMetrics;
        return baseMetrics with { Width = sceneWidth, Height = sceneHeight };
    }

    /// <summary>
    /// canvasSpace=window：画布 = 主窗口客户区（逻辑像素 × ImageScale），不钉页框。
    /// 对话框是主窗口（全局 [0x4B6A68]）的子窗口，实机一比一必须用这个空间；
    /// 引擎自绘整屏内容仍留在 design 空间（640×480），由 Koeicda.dll 负责缩放铺满。
    /// </summary>
    public static CanvasMetrics ForWindow(UiSceneDocument document, UiScene scene)
    {
        var baseMetrics = From(document);
        var window = scene.WindowWidth > 0 && scene.WindowHeight > 0
            ? WindowModel.Fixed(scene.WindowWidth, scene.WindowHeight, "scene-window")
            : document.Window ?? WindowModel.Minimum;

        return baseMetrics with
        {
            LogicalWidth = window.Width,
            LogicalHeight = window.Height,
            Width = Math.Max(1, (int)Math.Round(window.Width * baseMetrics.ImageScale, MidpointRounding.AwayFromZero)),
            Height = Math.Max(1, (int)Math.Round(window.Height * baseMetrics.ImageScale, MidpointRounding.AwayFromZero)),
            FrameNodeKey = null,
            Window = window
        };
    }

    public static UiNode? FindFrameNode(UiScene scene) =>
        string.IsNullOrWhiteSpace(scene.FrameNodeKey)
            ? null
            : scene.Nodes.FirstOrDefault(n =>
                string.Equals(n.Key, scene.FrameNodeKey, StringComparison.OrdinalIgnoreCase));

    public int Device(double logical) => (int)Math.Round(logical * ImageScale, MidpointRounding.AwayFromZero);
    public double Logical(int device) => device / ImageScale;
    public Rectangle DeviceRect(double x, double y, double cx, double cy) =>
        new(Device(x), Device(y), Math.Max(1, Device(cx)), Math.Max(1, Device(cy)));
    public Rectangle DluRect(int x, int y, int cx, int cy) =>
        new(Unit.ToPxX(x), Unit.ToPxY(y), Math.Max(1, Unit.ToPxX(cx)), Math.Max(1, Unit.ToPxY(cy)));

    public Rectangle Center(Rectangle size) =>
        new((Width - size.Width) / 2, (Height - size.Height) / 2, size.Width, size.Height);

    public Rectangle Center(Size size) =>
        new((Width - size.Width) / 2, (Height - size.Height) / 2, size.Width, size.Height);

    public double Aspect => Width / (double)Height;

    public override string ToString() =>
        $"{Width}×{Height}（逻辑 {LogicalWidth}×{LogicalHeight}，×{ImageScale:0.##}，DLU x{Unit.X:0.###}/y{Unit.Y:0.###}）";
}
