using UiManager.Engine.Disassembly;

namespace UiManager.Engine.Extraction;

public sealed record DialogInvocation(
    long? TemplateId,
    string? TemplateName,
    string? DlgProcVa,
    string? ParentVa,
    string? InitParam,
    bool Modal,
    string Api,
    ulong SiteRva,
    string HostFunction,
    string Resolution,
    IReadOnlyList<string> Evidence,
    IReadOnlyList<string> RawArgs);

/// <summary>
/// 枚举所有对话框创建点（DialogBoxParamA / CreateDialogParamA），并把实参语义化：
/// 模板 ID / 模板名、DlgProc 地址、父窗口、初始化参数、所在函数、是否模态。
/// 模板 ID 不在创建点直接出现时（通用「按 ID 打开对话框」辅助函数），向上回溯调用者；
/// 仍无法确定时，用「模板 ID 立即数 → 所在函数能否到达创建点」做可达性关联。
/// </summary>
public static class DialogSiteExtractor
{
    public static IReadOnlyList<DialogInvocation> Extract(EngineContext context)
    {
        var result = new List<DialogInvocation>();

        foreach (var site in context.ImportIndex.Sites)
        {
            bool modal = IsModal(site.Name);
            bool modeless = IsModeless(site.Name);
            if (!modal && !modeless) continue;

            var args = ArgumentTracker.Trace(context.Index, site.Rva, context.Strings, 6);
            var classified = Classify(context, args);

            if (classified.TemplateId != null || classified.TemplateName != null)
            {
                result.Add(new DialogInvocation(
                    classified.TemplateId, classified.TemplateName, classified.DlgProcVa,
                    classified.ParentVa, classified.InitParam, modal, site.Name,
                    site.Rva, context.DescribeFunction(site.Rva), "direct",
                    new[] { $"site 0x{site.Rva:X6}" }, args.Select(a => a.Display).ToArray()));
                continue;
            }

            // 通用辅助函数：向上看一层调用者传入的模板 ID
            var host = context.Functions.Containing(site.Rva);
            bool resolved = false;
            if (host != null)
            {
                foreach (var caller in context.Index.CallersOf(host.Start))
                {
                    var callerArgs = ArgumentTracker.Trace(context.Index, caller, context.Strings, 8);
                    var callerClassified = Classify(context, callerArgs);
                    if (callerClassified.TemplateId == null && callerClassified.TemplateName == null) continue;

                    result.Add(new DialogInvocation(
                        callerClassified.TemplateId, callerClassified.TemplateName,
                        classified.DlgProcVa ?? callerClassified.DlgProcVa,
                        classified.ParentVa ?? callerClassified.ParentVa,
                        classified.InitParam ?? callerClassified.InitParam,
                        modal, site.Name,
                        site.Rva, context.DescribeFunction(site.Rva), "caller-walk",
                        new[] { $"site 0x{site.Rva:X6}", $"caller 0x{caller:X6}" },
                        callerArgs.Select(a => a.Display).ToArray()));
                    resolved = true;
                }
            }

            if (!resolved)
            {
                result.Add(new DialogInvocation(
                    null, null, classified.DlgProcVa, classified.ParentVa, classified.InitParam, modal, site.Name,
                    site.Rva, context.DescribeFunction(site.Rva), "unresolved",
                    new[] { $"site 0x{site.Rva:X6}" }, args.Select(a => a.Display).ToArray()));
            }
        }

        return result;
    }

    /// <summary>模板 ID 立即数的使用点，若其所在函数（沿调用者向上）能到达某个创建点，则建立关联。</summary>
    public static IReadOnlyList<DialogInvocation> FindByTemplateId(EngineContext context, int templateId, int depth = 4)
    {
        var uses = context.Xrefs.ToImmediate(templateId);
        if (uses.Count == 0) return Array.Empty<DialogInvocation>();

        var sitesByHost = context.ImportIndex.Sites
            .Where(s => IsModal(s.Name) || IsModeless(s.Name))
            .GroupBy(s => context.Functions.Containing(s.Rva)?.Start ?? 0UL)
            .ToDictionary(g => g.Key, g => g.ToArray());

        var result = new List<DialogInvocation>();
        foreach (var use in uses)
        {
            var host = context.Functions.Containing(use.Rva);
            if (host == null) continue;

            foreach (var site in ReachableSites(context, host.Start, sitesByHost, depth))
            {
                var args = ArgumentTracker.Trace(context.Index, site.Rva, context.Strings, 6);
                var classified = Classify(context, args);
                result.Add(new DialogInvocation(
                    templateId, null, classified.DlgProcVa, classified.ParentVa, classified.InitParam,
                    IsModal(site.Name), site.Name,
                    site.Rva, context.DescribeFunction(site.Rva), "reachability",
                    new[] { $"imm 0x{templateId:X} @0x{use.Rva:X6}", $"site 0x{site.Rva:X6}" },
                    args.Select(a => a.Display).ToArray()));
            }
        }

        return result;
    }

    private static IEnumerable<ImportCallSite> ReachableSites(EngineContext context, ulong functionStart,
        Dictionary<ulong, ImportCallSite[]> sitesByHost, int depth)
    {
        var visited = new HashSet<ulong> { functionStart };
        var queue = new Queue<(ulong Function, int Depth)>();
        queue.Enqueue((functionStart, 0));

        while (queue.Count > 0)
        {
            var (function, level) = queue.Dequeue();
            if (sitesByHost.TryGetValue(function, out var sites))
            {
                foreach (var site in sites) yield return site;
            }

            if (level >= depth) continue;

            var info = context.Functions.StartingAt(function);
            if (info == null) continue;

            // 下行遍历：模板 ID 所在函数 → 它调用的函数 → … → 含创建点的函数
            foreach (var target in context.Index.CallTargetsIn(info.Start, info.End))
            {
                var callee = context.Functions.Containing(target);
                ulong next = callee?.Start ?? target;
                if (visited.Add(next)) queue.Enqueue((next, level + 1));
            }
        }
    }

    private static (long? TemplateId, string? TemplateName, string? DlgProcVa, string? ParentVa, string? InitParam)
        Classify(EngineContext context, IReadOnlyList<TracedArgument> args)
    {
        long? templateId = null;
        string? templateName = null;
        string? dlgProc = null;
        string? parent = null;
        string? init = null;

        foreach (var arg in args)
        {
            if (arg.Kind == "const" && arg.Value is >= 1 and <= 0xFFFF)
            {
                templateId ??= arg.Value;
                continue;
            }

            if (arg.Kind == "const" && arg.Value != null && IsCodeVa(context, (ulong)arg.Value.Value))
            {
                dlgProc ??= $"0x{arg.Value.Value:X}";
                continue;
            }

            // 立即数指向字符串（MAKEINTRESOURCE 之外的按名模板，如 "KANKYOU"）
            if (arg.Kind == "const" && arg.Value != null && templateName == null && templateId == null
                && TryGetString(context, (ulong)arg.Value.Value, out var text))
            {
                templateName = text;
                continue;
            }

            if (arg.Kind == "string" && templateName == null && templateId == null)
            {
                templateName = arg.Text;
                continue;
            }

            if (arg.Kind == "mem" && arg.Value != null)
            {
                if (parent == null) parent = $"[0x{arg.Value.Value:X}]";
                else init ??= $"[0x{arg.Value.Value:X}]";
            }
        }

        return (templateId, templateName, dlgProc, parent, init);
    }

    private static bool IsModal(string name) =>
        name.Equals("DialogBoxParamA", StringComparison.OrdinalIgnoreCase)
        || name.Equals("DialogBoxParamW", StringComparison.OrdinalIgnoreCase);

    private static bool IsModeless(string name) =>
        name.Equals("CreateDialogParamA", StringComparison.OrdinalIgnoreCase)
        || name.Equals("CreateDialogParamW", StringComparison.OrdinalIgnoreCase);

    private static bool IsCodeVa(EngineContext context, ulong value)
    {
        ulong rva = value >= context.Image.ImageBase ? value - context.Image.ImageBase : value;
        return FunctionIndex.IsCode(context.Image, rva);
    }

    private static bool TryGetString(EngineContext context, ulong value, out string text)
    {
        ulong rva = value >= context.Image.ImageBase ? value - context.Image.ImageBase : value;
        if (context.Strings.TryGet((uint)rva, out var entry))
        {
            text = entry.Text;
            return true;
        }

        text = string.Empty;
        return false;
    }
}
