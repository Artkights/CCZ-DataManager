using UiManager.Engine.Disassembly;

namespace UiManager.Engine;

/// <summary>静态反汇编查询命令：导入表、函数边界、API 调用点（含实参回溯）、xref、带注释清单。</summary>
public static class EngineQueryCommand
{
    public static int Imports(string exePath, TextWriter output)
    {
        var context = EngineContext.Load(exePath);
        var counts = context.ImportIndex.Sites
            .GroupBy(s => s.IatVa)
            .ToDictionary(g => g.Key, g => g.Count());

        output.WriteLine($"EXE：{exePath}");
        output.WriteLine($"ImageBase=0x{context.Image.ImageBase:X}  导入项 {context.Imports.Entries.Count}  " +
                         $"调用/引用点 {context.ImportIndex.Sites.Count}");

        foreach (var group in context.Imports.Entries.GroupBy(e => e.Dll).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            output.WriteLine($"[{group.Key}] {group.Count()}");
            foreach (var entry in group.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
            {
                int calls = counts.TryGetValue(entry.IatVa, out int value) ? value : 0;
                output.WriteLine($"  0x{entry.IatVa:X8}  {entry.Name,-32} 引用 {calls}");
            }
        }

        return 0;
    }

    public static int Functions(string exePath, TextWriter output, int top = 40)
    {
        var context = EngineContext.Load(exePath);
        var functions = context.Functions.Functions;

        output.WriteLine($"指令 {context.Index.Count}，函数 {functions.Count}，" +
                         $"无调用者 {functions.Count(f => f.CallerCount == 0)}");

        foreach (var function in functions.OrderByDescending(f => f.Size).Take(Math.Max(1, top)))
        {
            output.WriteLine($"  {function.Display}  size=0x{function.Size:X}  insns={function.InstructionCount}  " +
                             $"callers={function.CallerCount}");
        }

        return 0;
    }

    public static int Api(string exePath, string api, TextWriter output)
    {
        var context = EngineContext.Load(exePath);
        var sites = context.ImportIndex.Find(api);
        if (sites.Count == 0)
        {
            output.WriteLine($"未找到导入：{api}");
            return 1;
        }

        output.WriteLine($"{api}：{sites.Count} 个调用/引用点");
        foreach (var site in sites)
        {
            string function = context.DescribeFunction(site.Rva);
            string args = string.Empty;
            if (site.Kind.StartsWith("call", StringComparison.Ordinal) || site.Kind == "jmp")
            {
                var traced = ArgumentTracker.Trace(context.Index, site.Rva, context.Strings);
                args = "  args: " + string.Join(", ", traced.Select(a => a.Display));
            }

            output.WriteLine($"  0x{site.Rva:X6}  {function,-14} {site.Display,-28} {site.Kind}{args}");
        }

        return 0;
    }

    public static int Xref(string exePath, string address, TextWriter output)
    {
        var context = EngineContext.Load(exePath);
        ulong rva = context.ParseAddress(address);
        var refs = context.Xrefs.ToAddress(rva);

        output.WriteLine($"目标 RVA 0x{rva:X6} / VA 0x{context.Image.ImageBase + rva:X8}：{refs.Count} 处引用");
        foreach (var xref in refs)
        {
            output.WriteLine($"  0x{xref.Rva:X6}  {xref.Kind,-8} {context.DescribeFunction(xref.Rva),-14} " +
                             $"{xref.Text}{(string.IsNullOrEmpty(xref.Detail) ? string.Empty : "    ; " + xref.Detail)}");
        }

        return 0;
    }

    public static int ListingAt(string exePath, string address, int count, TextWriter output)
    {
        var context = EngineContext.Load(exePath);
        ulong rva = context.ParseAddress(address);
        output.WriteLine($"清单 @ RVA 0x{rva:X6}（{context.DescribeFunction(rva)}），{count} 条：");
        foreach (var line in Listing.Render(context.Index, rva, Math.Max(1, count),
                     context.Imports, context.Strings, context.Functions))
        {
            output.WriteLine("  " + line);
        }

        return 0;
    }

    public static int Function(string exePath, string address, TextWriter output)
    {
        var context = EngineContext.Load(exePath);
        ulong rva = context.ParseAddress(address);
        var function = context.Functions.StartingAt(rva) ?? context.Functions.Containing(rva);
        if (function == null)
        {
            output.WriteLine($"未找到函数：0x{rva:X6}");
            return 1;
        }

        output.WriteLine($"{function.Display}  RVA 0x{function.Start:X6}..0x{function.End:X6}  " +
                         $"size=0x{function.Size:X}  insns={function.InstructionCount}  callers={function.CallerCount}");
        foreach (var line in Listing.Render(context.Index, function.Start, function.InstructionCount,
                     context.Imports, context.Strings, context.Functions))
        {
            output.WriteLine("  " + line);
        }

        return 0;
    }

    public static int Bytes(string exePath, string address, int length, TextWriter output)
    {
        var context = EngineContext.Load(exePath);
        ulong rva = context.ParseAddress(address);
        var bytes = context.Index.BytesAt(rva, Math.Max(1, length));

        output.WriteLine($"RVA 0x{rva:X6} / VA 0x{context.Image.ImageBase + rva:X8}（{bytes.Length} 字节）：");
        for (int i = 0; i < bytes.Length; i += 16)
        {
            var chunk = bytes.Skip(i).Take(16).ToArray();
            string hex = string.Join(' ', chunk.Select(b => b.ToString("X2")));
            output.WriteLine($"  {rva + (ulong)i:X6}  {hex}");
        }

        return 0;
    }

    public static int Immediate(string exePath, string value, TextWriter output)
    {
        var context = EngineContext.Load(exePath);
        long parsed = (long)context.ParseAddress(value);
        var refs = context.Xrefs.ToImmediate(parsed);

        output.WriteLine($"立即数 0x{parsed:X}（{parsed}）的使用点 {refs.Count} 个：");
        foreach (var xref in refs)
        {
            output.WriteLine($"  0x{xref.Rva:X6}  {context.DescribeFunction(xref.Rva),-14} {xref.Text}");
        }

        return 0;
    }

    public static int Callers(string exePath, string address, TextWriter output)
    {
        var context = EngineContext.Load(exePath);
        ulong rva = context.ParseAddress(address);
        var callers = context.Xrefs.CallsTo(rva);

        output.WriteLine($"0x{rva:X6}（{context.DescribeFunction(rva)}）的调用点 {callers.Count} 个：");
        foreach (var xref in callers)
        {
            var args = ArgumentTracker.Trace(context.Index, xref.Rva, context.Strings, 8);
            output.WriteLine($"  0x{xref.Rva:X6}  {context.DescribeFunction(xref.Rva),-14} " +
                             $"实参: {string.Join(", ", args.Select(a => a.Display))}");
        }

        return 0;
    }

    public static int Dialogs(string exePath, TextWriter output)
    {
        var context = EngineContext.Load(exePath);
        var invocations = Extraction.DialogSiteExtractor.Extract(context);

        output.WriteLine($"对话框创建调用 {invocations.Count} 条（含调用者回溯展开）：");
        foreach (var item in invocations.OrderBy(i => i.TemplateId ?? int.MaxValue).ThenBy(i => i.SiteRva))
        {
            string template = item.TemplateId != null ? $"#{item.TemplateId}" : (item.TemplateName ?? "?");
            output.WriteLine($"  {template,-8} {(item.Modal ? "模态" : "非模态"),-5} proc={item.DlgProcVa ?? "?",-10} " +
                             $"宿主={item.HostFunction,-14} @0x{item.SiteRva:X6} [{item.Resolution}]");
            if (item.RawArgs.Count > 0)
                output.WriteLine($"           实参: {string.Join(", ", item.RawArgs)}");
        }

        return 0;
    }

    public static int Runtime(string exePath, string profile, string? outputPath, TextWriter output)
    {
        var document = Extraction.RuntimeDocumentBuilder.Build(exePath, profile);
        string json = document.ToJson();

        if (!string.IsNullOrEmpty(outputPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
            File.WriteAllText(outputPath, json);
            output.WriteLine($"已写入 {outputPath}");
        }

        output.WriteLine($"EXE SHA256 {document.ExeSha256}（基线 {document.BaselineSha256}，" +
                         $"已打标题补丁={document.ExePatched}）");
        output.WriteLine($"对话框 {document.Dialogs.Count} 个，已解析创建点 " +
                         $"{document.Dialogs.Count(d => d.Invocations.Count > 0)} 个，未解析 {document.Unresolved.Count} 个");

        foreach (var dialog in document.Dialogs.OrderBy(d => d.Id ?? int.MaxValue))
        {
            string resolutions = string.Join(",", dialog.Invocations.Select(i => i.Resolution).Distinct());
            output.WriteLine($"  {dialog.Key,-8} {dialog.DisplayName,-12} {dialog.Cx}×{dialog.Cy} @({dialog.X},{dialog.Y}) " +
                             $"dsCenter={dialog.DsCenter,-5} proc={dialog.PrimaryDlgProcVa ?? "-",-10} " +
                             $"调用={dialog.Invocations.Count} [{resolutions}]");
        }

        foreach (var unresolved in document.Unresolved)
        {
            output.WriteLine($"  未解析 {unresolved.Id}：{unresolved.Reason}（{string.Join("；", unresolved.Attempts)}）");
        }

        return 0;
    }
}
