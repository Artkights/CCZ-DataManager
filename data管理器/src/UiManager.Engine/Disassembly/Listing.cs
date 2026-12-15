using UiManager.Core.Binary;

namespace UiManager.Engine.Disassembly;

/// <summary>带符号标注的反汇编清单：地址 / 字节 / 指令 / 注释（导入函数、字符串、函数起点）。</summary>
public static class Listing
{
    public static IEnumerable<string> Render(InstructionIndex index, ulong startRva, int count,
        PeImportTable? imports = null, StringIndex? strings = null, FunctionIndex? functions = null)
    {
        var ordered = index.Ordered;
        int position = index.IndexOf(startRva);
        if (position < 0)
        {
            position = ordered.Length;
            for (int i = 0; i < ordered.Length; i++)
            {
                if (ordered[i].Address >= startRva)
                {
                    position = i;
                    break;
                }
            }
            if (position >= ordered.Length) yield break;
        }

        for (int i = position; i < ordered.Length && i < position + count; i++)
        {
            var item = ordered[i];
            var bytes = index.BytesAt(item.Address, item.Instruction.Length);
            string hex = string.Join(' ', bytes.Select(b => b.ToString("X2")));
            string text = item.Instruction.ToString();
            string note = Annotate(item, index, imports, strings, functions);
            yield return $"{item.Address:X6}  {hex,-26} {text}{note}";
        }
    }

    private static string Annotate(IndexedInstruction item, InstructionIndex index, PeImportTable? imports,
        StringIndex? strings, FunctionIndex? functions)
    {
        var notes = new List<string>();
        var image = index.Image;

        if (item.HasAbsoluteMemory)
        {
            ulong va = item.AbsoluteMemory;
            ulong rva = va >= image.ImageBase ? va - image.ImageBase : va;
            if (imports != null && imports.TryGet((uint)va, out var import)) notes.Add(import.Display);
            else if (strings != null && strings.TryGet((uint)rva, out var text)) notes.Add($"\"{text.Text}\"");
        }

        var target = item.BranchTarget;
        if (target != null && functions != null)
        {
            var function = functions.StartingAt(target.Value);
            if (function != null) notes.Add(function.Display);
        }

        return notes.Count == 0 ? string.Empty : "    ; " + string.Join(" | ", notes);
    }
}
