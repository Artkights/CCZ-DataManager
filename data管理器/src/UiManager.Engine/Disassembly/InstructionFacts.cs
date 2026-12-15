using Iced.Intel;

namespace UiManager.Engine.Disassembly;

/// <summary>指令层面的通用小工具：立即数读取（统一转 long）与寄存器写入判定。</summary>
public static class InstructionFacts
{
    public static long? ImmediateOf(Instruction instruction, int operand) =>
        instruction.GetOpKind(operand) switch
        {
            OpKind.Immediate8 => instruction.Immediate8,
            OpKind.Immediate8to16 => instruction.Immediate8to16,
            OpKind.Immediate8to32 => instruction.Immediate8to32,
            OpKind.Immediate16 => instruction.Immediate16,
            OpKind.Immediate32 => instruction.Immediate32,
            OpKind.Immediate32to64 => instruction.Immediate32to64,
            _ => null
        };

    public static bool WritesRegister(Instruction instruction, Register register)
    {
        if (instruction.OpCount == 0) return false;
        if (instruction.Op0Kind != OpKind.Register) return false;
        if (instruction.Op0Register != register) return false;
        return instruction.Mnemonic is not Mnemonic.Cmp and not Mnemonic.Test;
    }

    public static bool IsPush(Instruction instruction) => instruction.Mnemonic == Mnemonic.Push;
}
