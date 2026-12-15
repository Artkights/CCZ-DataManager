using Iced.Intel;
using UiManager.Core.Binary;

namespace UiManager.Engine.Disassembly;

public sealed record FunctionInfo(ulong Start, ulong End, int InstructionCount, int CallerCount)
{
    public int Size => (int)Math.Max(0, End - Start);
    public string Display => $"fn_{Start:X6}";
}

/// <summary>不相交区间集合：用于「已被某个函数覆盖」的快速判定。</summary>
internal sealed class RangeSet
{
    private readonly List<ulong> _starts = new();
    private readonly List<ulong> _ends = new();

    public int Count => _starts.Count;

    public bool Contains(ulong value)
    {
        int low = 0, high = _starts.Count - 1, candidate = -1;
        while (low <= high)
        {
            int mid = (low + high) / 2;
            if (_starts[mid] <= value)
            {
                candidate = mid;
                low = mid + 1;
            }
            else high = mid - 1;
        }
        return candidate >= 0 && value < _ends[candidate];
    }

    public void Add(ulong start, ulong end)
    {
        int position = _starts.Count;
        while (position > 0 && _starts[position - 1] > start) position--;
        _starts.Insert(position, start);
        _ends.Insert(position, end);
    }
}

/// <summary>
/// 函数边界索引：线性解码之外，用「调用目标 + 指向代码的立即数/绝对地址 + 序言扫描」做种子，
/// 再从每个种子递归下降解码并覆盖线性结果，得到可靠的函数区间。
/// 对话框过程（DlgProc）只以立即数形式传给 CreateDialogParam，必须靠「指向代码的立即数」才能发现。
/// </summary>
public sealed class FunctionIndex
{
    private readonly List<FunctionInfo> _functions;

    private FunctionIndex(List<FunctionInfo> functions) => _functions = functions;

    public IReadOnlyList<FunctionInfo> Functions => _functions;

    public static FunctionIndex Build(InstructionIndex index)
    {
        var image = index.Image;
        var seeds = new SortedSet<ulong>();

        // 1) 直接调用目标与尾调用（无条件 jmp）目标；条件跳转目标是函数内部标签，不能当种子
        foreach (var item in index.Ordered)
        {
            if (!item.IsCall && !item.IsUnconditionalJump) continue;
            var target = item.BranchTarget;
            if (target != null && IsCode(image, target.Value)) seeds.Add(target.Value);
        }

        // 2) 指向代码的立即数与绝对地址（DlgProc、回调表、虚表槽）
        foreach (var item in index.Ordered)
        {
            for (int i = 0; i < item.Instruction.OpCount; i++)
            {
                long? value = InstructionFacts.ImmediateOf(item.Instruction, i);
                if (value == null || value.Value <= 0) continue;
                ulong rva = ToRva(image, (ulong)value.Value);
                if (IsCode(image, rva)) seeds.Add(rva);
            }

            if (item.HasAbsoluteMemory)
            {
                ulong rva = ToRva(image, item.AbsoluteMemory);
                if (IsCode(image, rva)) seeds.Add(rva);
            }
        }

        // 3) 序言扫描（后续由「是否已覆盖 + 能否解出完整函数」过滤）
        foreach (var section in image.Sections)
        {
            if (!section.IsExecutable || section.RawSize == 0) continue;
            int start = (int)section.RawPointer;
            int length = (int)Math.Min(section.RawSize, (uint)(image.Length - start));
            if (length <= 4) continue;
            var bytes = image.Bytes.Slice(start, length);

            for (int i = 0; i + 4 < bytes.Length; i++)
            {
                if (!IsProlog(bytes, i)) continue;
                seeds.Add(section.VirtualAddress + (uint)i);
            }
        }

        var covered = new RangeSet();
        var discovered = new List<FunctionInfo>();
        var bodies = new List<List<IndexedInstruction>>();

        foreach (var seed in seeds)
        {
            if (covered.Contains(seed)) continue;
            var body = Decode(image, seed, covered);
            if (!IsPlausibleBody(body)) continue;
            var last = body[^1];
            if (!last.IsRet && !last.IsUnconditionalJump) continue;

            ulong end = last.Address + (ulong)last.Instruction.Length;
            covered.Add(seed, end);
            bodies.Add(body);
            discovered.Add(new FunctionInfo(seed, end, body.Count, 0));
        }

        // 一次性重建指令表：未被任何函数区间覆盖的线性结果 + 递归下降结果
        var linear = index.Ordered;
        var rebuilt = new List<IndexedInstruction>(linear.Length);
        foreach (var item in linear)
        {
            if (!covered.Contains(item.Address)) rebuilt.Add(item);
        }
        foreach (var body in bodies) rebuilt.AddRange(body);
        rebuilt.Sort((a, b) => a.Address.CompareTo(b.Address));
        index.ReplaceAll(rebuilt);

        discovered.Sort((a, b) => a.Start.CompareTo(b.Start));
        var withCallers = discovered
            .Select(f => f with { CallerCount = index.CallersOf(f.Start).Count })
            .ToList();
        return new FunctionIndex(withCallers);
    }

    public FunctionInfo? StartingAt(ulong rva)
    {
        int low = 0, high = _functions.Count - 1;
        while (low <= high)
        {
            int mid = (low + high) / 2;
            ulong value = _functions[mid].Start;
            if (value == rva) return _functions[mid];
            if (value < rva) low = mid + 1;
            else high = mid - 1;
        }
        return null;
    }

    public FunctionInfo? Containing(ulong rva)
    {
        int low = 0, high = _functions.Count - 1, candidate = -1;
        while (low <= high)
        {
            int mid = (low + high) / 2;
            if (_functions[mid].Start <= rva)
            {
                candidate = mid;
                low = mid + 1;
            }
            else high = mid - 1;
        }
        if (candidate < 0) return null;
        var function = _functions[candidate];
        return rva < function.End ? function : null;
    }

    private static List<IndexedInstruction> Decode(PeImage image, ulong rva, RangeSet covered)
    {
        var result = new List<IndexedInstruction>();
        if (!image.TryRvaToOffset((uint)rva, out int offset)) return result;
        int available = (int)Math.Min(0x4000u, (uint)(image.Length - offset));
        if (available <= 0) return result;

        var bytes = image.Bytes.Slice(offset, available).ToArray();
        var reader = new ByteArrayCodeReader(bytes);
        var decoder = Decoder.Create(32, reader, DecoderOptions.None);
        decoder.IP = rva;

        while (reader.CanReadByte && result.Count < 20000)
        {
            var instruction = decoder.Decode();
            if (instruction.Length == 0 || instruction.IsInvalid) break;

            var item = new IndexedInstruction(instruction.IP, instruction);
            if (result.Count > 0 && covered.Contains(item.Address)) break;
            result.Add(item);

            if (item.IsRet || item.IsUnconditionalJump) break;
            if (instruction.Mnemonic == Mnemonic.Int3) break;
        }

        return result;
    }

    /// <summary>过滤填充区/数据区误判：首指令不能是 nop/int3，填充占比不能过半，平均指令长度要合理。</summary>
    private static bool IsPlausibleBody(List<IndexedInstruction> body)
    {
        if (body.Count < 3) return false;

        var first = body[0].Instruction;
        if (first.Mnemonic is Mnemonic.Nop or Mnemonic.Int3) return false;

        int padding = body.Count(b => b.Instruction.Mnemonic is Mnemonic.Nop or Mnemonic.Int3);
        if (padding * 2 > body.Count) return false;

        double average = body.Average(b => (double)b.Instruction.Length);
        return average >= 1.4;
    }

    private static bool IsProlog(ReadOnlySpan<byte> bytes, int i)    {
        // push ebp; mov ebp,esp
        if (bytes[i] == 0x55 && bytes[i + 1] == 0x8B && bytes[i + 2] == 0xEC) return true;
        // mov edi,edi; push ebp; mov ebp,esp
        if (bytes[i] == 0x8B && bytes[i + 1] == 0xFF
            && bytes[i + 2] == 0x55 && bytes[i + 3] == 0x8B && bytes[i + 4] == 0xEC) return true;
        // sub esp,imm8 / sub esp,imm32
        if (bytes[i] == 0x83 && bytes[i + 1] == 0xEC) return true;
        if (bytes[i] == 0x81 && bytes[i + 1] == 0xEC) return true;
        return false;
    }

    public static bool IsCode(PeImage image, ulong rva)
    {
        if (rva == 0) return false;
        var section = image.SectionOfRva((uint)rva);
        return section != null && section.IsExecutable;
    }

    public static ulong ToRva(PeImage image, ulong value) =>
        value >= image.ImageBase ? value - image.ImageBase : value;

    public static ulong ToVa(PeImage image, ulong rva) => image.ImageBase + rva;
}
