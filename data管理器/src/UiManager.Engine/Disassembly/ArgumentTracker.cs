using Iced.Intel;

namespace UiManager.Engine.Disassembly;

public sealed record TracedArgument(string Kind, long? Value, string? Text, string Raw)
{
    public string Display => Kind switch
    {
        "const" => $"0x{Value:X}",
        "string" => $"\"{Text}\"",
        "mem" => $"[0x{Value:X}]",
        _ => Raw
    };
}

/// <summary>
/// 调用点实参回溯：从 call 向前收集 push 序列，并把寄存器实参回溯到最近的 mov/lea 常量。
/// 用于还原 GetDlgItem(hDlg, id) 的控件 ID、MoveWindow 的坐标、BitBlt 的矩形等。
/// 结果是「最佳努力」：遇到 ret / jmp / 另一个 call 即停止，寄存器被改写后不再回溯。
/// </summary>
public static class ArgumentTracker
{
    public static IReadOnlyList<TracedArgument> Trace(InstructionIndex index, ulong callRva,
        StringIndex? strings = null, int maxArgs = 8, int maxBack = 160)
    {
        var ordered = index.Ordered;
        int position = index.IndexOf(callRva);
        if (position < 0) return Array.Empty<TracedArgument>();

        var labels = index.BranchTargets as HashSet<ulong> ?? index.BranchTargets.ToHashSet();
        var pushes = new List<TracedArgument>();
        int back = 0;

        // stdcall 参数从右向左压栈：离 call 最近的 push 就是第 1 个实参，
        // 所以「向前回溯收集到的顺序」天然就是实参顺序，不需要反转。
        for (int i = position - 1; i >= 0 && back < maxBack && pushes.Count < maxArgs; i--, back++)
        {
            var item = ordered[i];
            var instruction = item.Instruction;

            if (instruction.Mnemonic == Mnemonic.Push)
            {
                pushes.Add(Describe(index, ordered, i, strings, labels));
            }
            else if (item.IsRet || item.IsUnconditionalJump || item.IsCall)
            {
                break;
            }

            // 基本块边界：当前指令是某个跳转的目标，再往前属于另一条路径
            if (labels.Contains(item.Address)) break;
        }

        return pushes;
    }

    private static TracedArgument Describe(InstructionIndex index, IndexedInstruction[] ordered, int position,
        StringIndex? strings, HashSet<ulong> labels)
    {
        var instruction = ordered[position].Instruction;
        string raw = instruction.Op0Kind.ToString();

        switch (instruction.Op0Kind)
        {
            case OpKind.Immediate8:
            case OpKind.Immediate8to16:
            case OpKind.Immediate8to32:
            case OpKind.Immediate16:
            case OpKind.Immediate32:
            case OpKind.Immediate32to64:
                return new TracedArgument("const", InstructionFacts.ImmediateOf(instruction, 0), null, raw);

            case OpKind.Register:
            {
                var resolved = ResolveRegister(index, ordered, position, instruction.Op0Register, strings, labels);
                if (resolved != null) return resolved;
                return new TracedArgument("reg", null, null, instruction.Op0Register.ToString());
            }

            case OpKind.Memory:
            {
                if (ordered[position].HasAbsoluteMemory)
                {
                    ulong va = ordered[position].AbsoluteMemory;
                    ulong rva = va >= index.Image.ImageBase ? va - index.Image.ImageBase : va;
                    if (strings != null && strings.TryGet((uint)rva, out var entry))
                        return new TracedArgument("string", (long)va, entry.Text, raw);
                    return new TracedArgument("mem", (long)va, null, raw);
                }
                return new TracedArgument("mem", null, null, raw);
            }

            default:
                return new TracedArgument("other", null, null, raw);
        }
    }

    private static TracedArgument? ResolveRegister(InstructionIndex index, IndexedInstruction[] ordered, int position,
        Register register, StringIndex? strings, HashSet<ulong> labels)
    {
        for (int i = position - 1, back = 0; i >= 0 && back < 40; i--, back++)
        {
            var item = ordered[i];
            var instruction = item.Instruction;

            if (instruction.Mnemonic is Mnemonic.Mov or Mnemonic.Lea)
            {
                if (instruction.Op0Kind == OpKind.Register && instruction.Op0Register == register)
                {
                    long? immediate = InstructionFacts.ImmediateOf(instruction, 1);
                    if (immediate != null)
                    {
                        return new TracedArgument("const", immediate.Value, null,
                            $"{register}=0x{immediate.Value:X}");
                    }

                    if (instruction.Op1Kind == OpKind.Memory && item.HasAbsoluteMemory)
                    {
                        ulong va = item.AbsoluteMemory;
                        ulong rva = va >= index.Image.ImageBase ? va - index.Image.ImageBase : va;
                        if (strings != null && strings.TryGet((uint)rva, out var entry))
                            return new TracedArgument("string", (long)va, entry.Text, $"{register}=str");
                        return new TracedArgument("mem", (long)va, null, $"{register}=[0x{va:X}]");
                    }

                    return null;
                }
            }

            if (InstructionFacts.WritesRegister(instruction, register)) return null;
            if (item.IsRet || item.IsUnconditionalJump || item.IsCall) return null;
            if (labels.Contains(item.Address)) return null;
        }

        return null;
    }
}
