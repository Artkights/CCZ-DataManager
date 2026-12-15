using System.Text.Json;
using System.Text.Json.Serialization;

namespace UiManager.Core.Scenes;

internal sealed class SceneDocumentDto
{
    public int SchemaVersion { get; set; } = 1;
    public string Profile { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public CanvasDto Canvas { get; set; } = new();
    public List<SceneDto> Scenes { get; set; } = new();
}

internal sealed class CanvasDto
{
    public int LogicalWidth { get; set; } = 640;
    public int LogicalHeight { get; set; } = 480;
    public int Width { get; set; } = 960;
    public int Height { get; set; } = 720;
    public double ImageScale { get; set; } = 1.5;
    public double DluScale { get; set; } = 2.25;
    public bool DluScaleDerived { get; set; } = true;
    /// <summary>显式 DLU→画布像素换算（横向）。同时给出 X/Y 时优先于 dluScale。</summary>
    public double DluUnitX { get; set; }
    /// <summary>显式 DLU→画布像素换算（纵向）。同时给出 X/Y 时优先于 dluScale。</summary>
    public double DluUnitY { get; set; }
    public double FontPoint { get; set; } = 9;
    public string Origin { get; set; } = "client";
    public WindowDto? Window { get; set; }
}

/// <summary>
/// 主窗口客户区声明。mode=fixed 直接给尺寸；mode=workarea 给工作区尺寸，
/// 由 <see cref="WindowModel.FromWorkArea"/> 按引擎算法（(n/16+1)*16，最小 640×480）推导。
/// </summary>
internal sealed class WindowDto
{
    public string Mode { get; set; } = "fixed";
    public int Width { get; set; }
    public int Height { get; set; }
    public int WorkAreaWidth { get; set; }
    public int WorkAreaHeight { get; set; }
}

internal sealed class SceneDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Group { get; set; } = "";
    public string Kind { get; set; } = "DialogScene";
    public int Width { get; set; } = 640;
    public int Height { get; set; } = 480;
    public string Notes { get; set; } = "";
    public int ClientWidth { get; set; }
    public int ClientHeight { get; set; }
    public int CanvasWidth { get; set; }
    public int CanvasHeight { get; set; }
    public string? FrameNode { get; set; }
public string CanvasSpace { get; set; } = "design";
      public double DluUnitX { get; set; }
      public double DluUnitY { get; set; }
      public int WindowWidth { get; set; }
    public int WindowHeight { get; set; }
    public List<LayerDto> Layers { get; set; } = new();
    public List<NodeDto> Nodes { get; set; } = new();
}

internal sealed class LayerDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "Dialog";
    public int Z { get; set; }
    public bool Visible { get; set; } = true;
    public double Opacity { get; set; } = 1.0;
}

internal sealed class NodeDto
{
    public string Key { get; set; } = "";
    public string Kind { get; set; } = "Dialog";
    public string Layer { get; set; } = "";
    public SourceDto Source { get; set; } = new();
    public RectDto Rect { get; set; } = new();
    public string Space { get; set; } = "scene";
    public string Edit { get; set; } = "ReferenceOnly";
    public string Coverage { get; set; } = "None";
    public string? Parent { get; set; }
    public string? Hint { get; set; }
    public string? Anchor { get; set; }
    public string Notes { get; set; } = "";
    public bool Visible { get; set; } = true;
    public double RotationDeg { get; set; }
    public bool FlipX { get; set; }
    public bool FlipY { get; set; }
    public double Scale { get; set; } = 1;
    public bool Movable { get; set; }
    public bool MoveOnly { get; set; }
    public string Fit { get; set; } = "stretch";
    public RectDto? Crop { get; set; }
    public double Opacity { get; set; } = 1.0;
    public bool Rasterize { get; set; }
    public PlacementDto? Placement { get; set; }
    public GridDto? Grid { get; set; }
    [JsonPropertyName("frameSpec")]
    public FrameDto? Frame { get; set; }
    public bool SuppressControls { get; set; }
}

internal sealed class FrameDto
{
    public int FrameCount { get; set; }
    public int FrameW { get; set; }
    public int FrameH { get; set; }
    public string Layout { get; set; } = "vertical";
    public int Columns { get; set; } = 1;
    public int DefaultFrame { get; set; }
    public Dictionary<string, int> StateFrames { get; set; } = new();
}

internal sealed class PlacementDto
{
    public string Mode { get; set; } = "center";
    public int X { get; set; }
    public int Y { get; set; }
    public string? Source { get; set; }
}

internal sealed class GridDto
{
    public int Cols { get; set; } = 5;
    public int Rows { get; set; } = 10;
    public int CellW { get; set; } = 32;
    public int CellH { get; set; } = 32;
    public int GapX { get; set; }
    public int GapY { get; set; }
    public int OriginX { get; set; } = 8;
    public int OriginY { get; set; }
      public int IconSize { get; set; } = 8;
    public string Space { get; set; } = "parent-dlu";
    public string IconFile { get; set; } = "Itemicon.dll";
    public string IconIndexExpr { get; set; } = "cell*2";
    public string Status { get; set; } = "preview";
    public string? Evidence { get; set; }
}

internal sealed class SourceDto
{
    public string Kind { get; set; } = "";
    public string? DialogKey { get; set; }
    public uint? ItemId { get; set; }
    public string? File { get; set; }
    public int? Index { get; set; }
    public int? Frame { get; set; }
    public string? Literal { get; set; }
}

internal sealed class RectDto
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Cx { get; set; }
    public int Cy { get; set; }
}

public sealed class UiSceneDocument
{
    public string Profile { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public int LogicalWidth { get; init; } = 640;
    public int LogicalHeight { get; init; } = 480;
    public int CanvasWidth { get; init; } = 960;
    public int CanvasHeight { get; init; } = 720;
    public double ImageScale { get; init; } = 1.5;
    public double DluScale { get; init; } = 2.25;
    public bool DluScaleDerived { get; init; } = true;
    /// <summary>显式 DLU→画布像素换算（横向，0=未指定）。</summary>
    public double DluUnitX { get; init; }
    /// <summary>显式 DLU→画布像素换算（纵向，0=未指定）。</summary>
    public double DluUnitY { get; init; }
    public double FontPoint { get; init; } = 9;
    public string Origin { get; init; } = "client";
    /// <summary>主窗口客户区模型（对话框场景的画布基准）。</summary>
    public WindowModel? Window { get; init; }
    public IReadOnlyList<UiScene> Scenes { get; init; } = Array.Empty<UiScene>();

    public UiScene? Find(string id) =>
        Scenes.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));

    internal static UiSceneDocument FromDto(SceneDocumentDto dto)
    {
        var scenes = dto.Scenes.Select(scene => new UiScene
        {
            Id = scene.Id,
            Name = scene.Name,
            Group = scene.Group,
            Kind = Enum.TryParse<SceneKind>(scene.Kind, true, out var kind) ? kind : SceneKind.DialogScene,
            Width = scene.Width > 0 ? scene.Width : dto.Canvas.LogicalWidth,
            Height = scene.Height > 0 ? scene.Height : dto.Canvas.LogicalHeight,
            ClientWidth = scene.ClientWidth > 0 ? scene.ClientWidth : dto.Canvas.LogicalWidth,
            ClientHeight = scene.ClientHeight > 0 ? scene.ClientHeight : dto.Canvas.LogicalHeight,
            CanvasWidth = scene.CanvasWidth,
            CanvasHeight = scene.CanvasHeight,
            FrameNodeKey = string.IsNullOrWhiteSpace(scene.FrameNode) ? null : scene.FrameNode,
            CanvasSpace = string.IsNullOrWhiteSpace(scene.CanvasSpace) ? "design" : scene.CanvasSpace,
            DluUnitX = scene.DluUnitX,
            DluUnitY = scene.DluUnitY,
            WindowWidth = scene.WindowWidth,
            WindowHeight = scene.WindowHeight,
            Notes = scene.Notes,
            Layers = scene.Layers.Select(layer => new UiLayer
            {
                Id = layer.Id,
                Name = layer.Name,
                Kind = Enum.TryParse<LayerKind>(layer.Kind, true, out var lk) ? lk : LayerKind.Dialog,
                Z = layer.Z,
                Visible = layer.Visible,
                Opacity = layer.Opacity
            }).ToList(),
            Nodes = scene.Nodes.Select(node => new UiNode
            {
                Key = node.Key,
                Kind = Enum.TryParse<NodeKind>(node.Kind, true, out var nk) ? nk : NodeKind.Dialog,
                LayerId = node.Layer,
                Source = new SceneSource
                {
                    Kind = node.Source.Kind,
                    DialogKey = node.Source.DialogKey,
                    ItemId = node.Source.ItemId,
                    File = node.Source.File,
                    Index = node.Source.Index,
                    Frame = node.Source.Frame,
                    Literal = node.Source.Literal
                },
                Rect = new SceneRect(node.Rect.X, node.Rect.Y, node.Rect.Cx, node.Rect.Cy),
                Space = ParseSpace(node.Space),
                Edit = Enum.TryParse<Editability>(node.Edit, true, out var edit) ? edit : Editability.ReferenceOnly,
                Coverage = Enum.TryParse<RuntimeCoverage>(node.Coverage, true, out var cov) ? cov : RuntimeCoverage.None,
                ParentKey = node.Parent,
                HintId = node.Hint,
                Anchor = node.Anchor,
                Notes = node.Notes,
                Visible = node.Visible,
                RotationDeg = node.RotationDeg,
                FlipX = node.FlipX,
                FlipY = node.FlipY,
                Scale = node.Scale > 0 ? node.Scale : 1.0,
                Movable = node.Movable,
                MoveOnly = node.MoveOnly,
                Fit = Enum.TryParse<FitMode>(node.Fit, true, out var fit) ? fit : FitMode.Stretch,
                SourceRect = node.Crop == null ? null : new SceneRect(node.Crop.X, node.Crop.Y, node.Crop.Cx, node.Crop.Cy),
                Opacity = node.Opacity <= 0 ? 1.0 : node.Opacity,
                Rasterize = node.Rasterize,
                Placement = node.Placement == null ? null : new PlacementSpec
                {
                    Mode = Enum.TryParse<PlacementMode>(node.Placement.Mode, true, out var mode) ? mode : PlacementMode.Center,
                    X = node.Placement.X,
                    Y = node.Placement.Y,
                    Source = node.Placement.Source
                },
                Grid = node.Grid == null ? null : new GridSpec
                {
                    Cols = node.Grid.Cols, Rows = node.Grid.Rows,
                    CellW = node.Grid.CellW, CellH = node.Grid.CellH,
                    GapX = node.Grid.GapX, GapY = node.Grid.GapY,
                    OriginX = node.Grid.OriginX, OriginY = node.Grid.OriginY, IconSize = node.Grid.IconSize > 0 ? node.Grid.IconSize : 60,
                    Space = node.Grid.Space, IconFile = node.Grid.IconFile,
                    IconIndexExpr = node.Grid.IconIndexExpr, Status = node.Grid.Status,
                    Evidence = node.Grid.Evidence
                },
                Frame = node.Frame == null || node.Frame.FrameCount <= 0
                    ? null
                    : new FrameSpec
                    {
                        FrameCount = node.Frame.FrameCount,
                        FrameW = node.Frame.FrameW,
                        FrameH = node.Frame.FrameH,
                        Layout = Enum.TryParse<FrameLayout>(node.Frame.Layout, true, out var layout) ? layout : FrameLayout.Vertical,
                        Columns = Math.Max(1, node.Frame.Columns),
                        DefaultFrame = node.Frame.DefaultFrame,
                        StateFrames = ParseStateFrames(node.Frame.StateFrames)
                    },
                SuppressControls = node.SuppressControls
            }).ToList()
        }).ToList();

        return new UiSceneDocument
        {
            Profile = dto.Profile,
            DisplayName = dto.DisplayName,
            LogicalWidth = dto.Canvas.LogicalWidth > 0 ? dto.Canvas.LogicalWidth : 640,
            LogicalHeight = dto.Canvas.LogicalHeight > 0 ? dto.Canvas.LogicalHeight : 480,
            CanvasWidth = dto.Canvas.Width,
            CanvasHeight = dto.Canvas.Height,
            ImageScale = dto.Canvas.ImageScale > 0 ? dto.Canvas.ImageScale : 1.5,
            DluScale = dto.Canvas.DluScale > 0 ? dto.Canvas.DluScale : 2.25,
            DluScaleDerived = dto.Canvas.DluScaleDerived,
            DluUnitX = dto.Canvas.DluUnitX,
            DluUnitY = dto.Canvas.DluUnitY,
            FontPoint = dto.Canvas.FontPoint > 0 ? dto.Canvas.FontPoint : 9,
            Origin = string.IsNullOrEmpty(dto.Canvas.Origin) ? "client" : dto.Canvas.Origin,
            Window = ParseWindow(dto.Canvas.Window),
            Scenes = scenes
        };
    }

    private static WindowModel? ParseWindow(WindowDto? dto)
    {
        if (dto == null) return null;
        if (string.Equals(dto.Mode, "workarea", StringComparison.OrdinalIgnoreCase)
            && dto.WorkAreaWidth > 0 && dto.WorkAreaHeight > 0)
            return WindowModel.FromWorkArea(dto.WorkAreaWidth, dto.WorkAreaHeight, "workarea");
        if (dto.Width > 0 && dto.Height > 0)
            return WindowModel.Fixed(dto.Width, dto.Height, dto.Mode);
        return null;
    }

    private static Dictionary<SceneNodeState, int> ParseStateFrames(Dictionary<string, int> source)
    {
        var result = new Dictionary<SceneNodeState, int>();
        foreach (var pair in source)
        {
            var state = Enum.TryParse<SceneNodeState>(pair.Key, true, out var parsed)
                ? parsed : SceneNodeState.Default;
            result[state] = pair.Value;
        }
        return result;
    }

    private static RectSpace ParseSpace(string text) => text.ToLowerInvariant() switch
    {
        "scene-device" or "scenedevice" => RectSpace.SceneDevice,
        "dialog-dlu" or "dialogdlu" => RectSpace.DialogDlu,
        "parent-dlu" or "parentdlu" => RectSpace.ParentDlu,
        "anchor-px" or "anchorpx" => RectSpace.AnchorPx,
        "dialog-absolute" or "dialogabsolute" => RectSpace.DialogAbsolute,
        _ => RectSpace.Scene
    };

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true
    };

    public static UiSceneDocument Parse(string json) =>
        FromDto(JsonSerializer.Deserialize<SceneDocumentDto>(json, JsonOptions)
                ?? throw new InvalidDataException("场景 JSON 解析为空。"));
}
