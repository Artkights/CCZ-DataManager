using UiManager.Core.Binary;

namespace UiManager.Engine.Disassembly;

public sealed record Xref(ulong Rva, string Kind, string Detail, string Text);

/// <summary>
/// 统一 xref：把「立即数 / 绝对内存地址 / 调用目标」三类引用汇总，并标注目标含义
/// （导入函数、字符串、函数起点）。地址参数同时接受 VA 与 RVA。
/// </summary>
public sealed class XrefIndex
{
    private readonly InstructionIndex _index;
    private readonly PeImportTable _imports;
    private readonly StringIndex _strings;
    private readonly FunctionIndex _functions;

    private XrefIndex(InstructionIndex index, PeImportTable imports, StringIndex strings, FunctionIndex functions)
    {
        _index = index;
        _imports = imports;
        _strings = strings;
        _functions = functions;
    }

    public static XrefIndex Build(InstructionIndex index, PeImportTable imports, StringIndex strings,
        FunctionIndex functions) => new(index, imports, strings, functions);

    public IReadOnlyList<Xref> ToAddress(ulong address)
    {
        var image = _index.Image;
        ulong va = address >= image.ImageBase ? address : image.ImageBase + address;
        ulong rva = address >= image.ImageBase ? address - image.ImageBase : address;

        var results = new List<Xref>();
        var seen = new HashSet<ulong>();

        void Collect(IEnumerable<ulong> addresses, string kind)
        {
            foreach (var site in addresses)
            {
                if (!seen.Add(site)) continue;
                var item = _index.At(site);
                if (item == null) continue;
                results.Add(new Xref(site, kind, Describe(va, rva), item.Instruction.ToString()));
            }
        }

        Collect(_index.UsesOf((long)va), "imm");
        Collect(_index.UsesOf((long)rva), "imm-rva");
        Collect(_index.UsesOfDisplacement((long)va), "mem");
        Collect(_index.UsesOfDisplacement((long)rva), "mem-rva");
        Collect(_index.CallersOf(rva), "call");

        return results.OrderBy(r => r.Rva).ToArray();
    }

    public IReadOnlyList<Xref> ToImmediate(long value) =>
        _index.UsesOf(value)
              .Select(site => _index.At(site) is { } item
                  ? new Xref(site, "imm", "", item.Instruction.ToString())
                  : null)
              .Where(r => r != null)
              .Select(r => r!)
              .OrderBy(r => r.Rva)
              .ToArray();

    public IReadOnlyList<Xref> CallsTo(ulong rva) =>
        _index.CallersOf(rva)
              .Select(site => _index.At(site) is { } item
                  ? new Xref(site, "call", "", item.Instruction.ToString())
                  : null)
              .Where(r => r != null)
              .Select(r => r!)
              .OrderBy(r => r.Rva)
              .ToArray();

    private string Describe(ulong va, ulong rva)
    {
        if (_imports.TryGet((uint)va, out var import)) return import.Display;
        if (_strings.TryGet((uint)rva, out var text)) return $"\"{text.Text}\"";
        if (_functions.StartingAt(rva) != null) return $"fn_{rva:X6}";
        return string.Empty;
    }
}
