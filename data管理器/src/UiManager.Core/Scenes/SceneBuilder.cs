using UiManager.Core.Dialogs;

namespace UiManager.Core.Scenes;

/// <summary>把场景定义与对话框模板合成为可渲染/可命中的节点集合。</summary>
public static class SceneBuilder
{
    private const uint DsCenter = 0x00000800;
    private const uint WsChild = 0x40000000;

    public static UiScene Build(UiScene definition, DialogCatalog catalog)
    {
        definition.Controls.Clear();

        foreach (var node in definition.Nodes)
        {
            if (node.Source.Kind != "dialog" || node.Source.DialogKey == null) continue;
            if (node.SuppressControls) continue;
            var resource = catalog.Find(node.Source.DialogKey);
            if (resource?.Template == null)
            {
                node.Edit = Editability.ReferenceOnly;
                node.Notes = string.IsNullOrEmpty(node.Notes)
                    ? "此基底缺少该对话框"
                    : node.Notes;
                continue;
            }

            var template = resource.Template;
            if (node.Rect.IsEmpty)
                node.Rect = new SceneRect(template.X, template.Y, template.Cx, template.Cy);
            node.DsCenter = node.DsCenter || (template.Style & DsCenter) != 0;
            node.WsChild = node.WsChild || (template.Style & WsChild) != 0;
            node.DialogKey = resource.Key;

            foreach (var item in template.Items)
            {
                definition.Controls.Add(new UiNode
                {
                    Key = $"{node.Key}.ctl.{item.Id}",
                    Kind = NodeKind.Control,
                    LayerId = node.LayerId,
                    ParentKey = node.Key,
                    DialogKey = resource.Key,
                    Item = item,
                    Rect = new SceneRect(item.X, item.Y, item.Cx, item.Cy),
                    Space = RectSpace.ParentDlu,
                    Visible = node.Visible,
                    Edit = node.Edit == Editability.Editable ? Editability.Editable : Editability.ReferenceOnly,
                    Coverage = node.Coverage,
                    Notes = item.ClassText
                });
            }
        }

        return definition;
    }

    /// <summary>场景是否包含可编辑控件；S14/S15/S16 这类引擎自绘/图片页为 false。</summary>
    public static bool HasEditableControls(UiScene scene) =>
        scene.Controls.Any(c => c.Edit == Editability.Editable)
        || scene.Nodes.Any(n => n.Kind is NodeKind.Dialog or NodeKind.ChildDialog && n.Edit == Editability.Editable);

    /// <summary>统计场景内各可编辑性节点数，供验收与 UI 展示。</summary>
    public static (int Dialogs, int Controls, int Assets, int References, int Missing) Summarize(UiScene scene)
    {
        int dialogs = scene.Nodes.Count(n => n.Kind is NodeKind.Dialog or NodeKind.ChildDialog && n.Edit == Editability.Editable);
        int controls = scene.Controls.Count;
        int assets = scene.Nodes.Count(n => n.Edit == Editability.AssetOnly);
        int refs = scene.Nodes.Count(n => n.Edit == Editability.ReferenceOnly);
        int missing = scene.Nodes.Count(n => n.Source.Kind == "dialog"
            && !string.IsNullOrEmpty(n.Notes) && n.Notes.Contains("缺少", StringComparison.Ordinal));
        return (dialogs, controls, assets, refs, missing);
    }
}
