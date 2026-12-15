using System.Security.Cryptography;
using UiManager.Core.Dialogs;
using UiManager.Core.Engine;
using UiManager.Core.Editing;

namespace UiManager.Engine.Extraction;

/// <summary>
/// 生成 config/ui-engine/runtime-*.json：每个对话框模板的创建点 / DlgProc / 模态性 / 模板几何（DLU），
/// 每条都带证据地址与解析方式（direct / caller-walk / reachability / unresolved）。
/// </summary>
public static class RuntimeDocumentBuilder
{
    private const uint DsCenter = 0x0800;

    public static UiEngineDocument Build(string exePath, string profile)
    {
        var context = EngineContext.Load(exePath);
        var catalog = DialogCatalog.Load(context.Image);
        var invocations = DialogSiteExtractor.Extract(context);

        var byId = invocations.Where(i => i.TemplateId != null)
            .GroupBy(i => i.TemplateId!.Value)
            .ToDictionary(g => g.Key, g => g.ToArray());

        var byName = invocations.Where(i => i.TemplateName != null)
            .GroupBy(i => i.TemplateName!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);

        var bytes = File.ReadAllBytes(exePath);
        var document = new UiEngineDocument
        {
            Profile = profile,
            ExePath = exePath,
            ExeSha256 = Convert.ToHexString(SHA256.HashData(bytes)),
            BaselineSha256 = TitleLabelPatch.ExpectedSha256,
            ExePatched = TitleLabelPatch.IsPatched(bytes),
            ExeLength = bytes.LongLength,
            GeneratedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
        };

        foreach (var dialog in catalog.Dialogs)
        {
            var runtime = new UiDialogRuntime
            {
                Key = dialog.Key,
                Id = dialog.Id,
                Name = dialog.Name,
                DisplayName = dialog.DisplayName,
                TemplateVerified = dialog.Verified,
                TemplateDetail = dialog.Verified ? null : dialog.Detail,
                ControlCount = dialog.Template?.Items.Count ?? 0
            };

            var template = dialog.Template;
            if (template != null)
            {
                runtime.X = template.X;
                runtime.Y = template.Y;
                runtime.Cx = template.Cx;
                runtime.Cy = template.Cy;
                runtime.DsCenter = (template.Style & DsCenter) != 0;
            }

            List<DialogInvocation> found;
            if (dialog.Id is int id && byId.TryGetValue(id, out var direct))
            {
                found = direct.ToList();
            }
            else if (dialog.Name != null && byName.TryGetValue(dialog.Name, out var named))
            {
                found = named.ToList();
            }
            else if (dialog.Id is int templateId)
            {
                found = DialogSiteExtractor.FindByTemplateId(context, templateId).ToList();
            }
            else
            {
                found = new List<DialogInvocation>();
            }

            foreach (var invocation in found) runtime.Invocations.Add(ToDto(invocation));

            if (runtime.Invocations.Count == 0)
            {
                var attempts = new List<string>();
                if (dialog.Id is int missingId)
                    attempts.Add($"模板 ID 立即数使用点：{context.Xrefs.ToImmediate(missingId).Count} 处");
                attempts.Add($"创建点总数：{invocations.Count}");

                document.Unresolved.Add(new UiEngineUnresolved
                {
                    Id = $"dialog:{dialog.Key}",
                    Reason = "未找到创建点、调用者模板 ID 或可达性关联",
                    Attempts = attempts
                });
            }

            document.Dialogs.Add(runtime);
        }

        return document;
    }

    private static UiDialogInvocation ToDto(DialogInvocation invocation) => new()
    {
        Api = invocation.Api,
        Modal = invocation.Modal,
        SiteRva = $"0x{invocation.SiteRva:X6}",
        HostFunction = invocation.HostFunction,
        DlgProcVa = invocation.DlgProcVa,
        ParentVa = invocation.ParentVa,
        InitParam = invocation.InitParam,
        Resolution = invocation.Resolution,
        Evidence = invocation.Evidence.ToList(),
        RawArgs = invocation.RawArgs.ToList()
    };
}
