using Iced.Intel;
using UiManager.Core.Binary;

namespace UiManager.Engine.Disassembly;

/// <summary>一条已索引指令：地址 + 指令 + 便于筛选的派生标志。</summary>
public sealed record IndexedInstruction(ulong Address, Instruction Instruction)
{
    public bool IsCall => Instruction.Mnemonic == Mnemonic.Call;
    public bool IsRet => Instruction.Mnemonic is Mnemonic.Ret or Mnemonic.Retf or Mnemonic.Iret;
    public bool IsUnconditionalJump => Instruction.Mnemonic == Mnemonic.Jmp;
    public bool IsConditionalJump => Instruction.Mnemonic is Mnemonic.Je or Mnemonic.Jne or Mnemonic.Jl
        or Mnemonic.Jle or Mnemonic.Jg or Mnemonic.Jge or Mnemonic.Jb or Mnemonic.Jbe or Mnemonic.Ja
        or Mnemonic.Jae or Mnemonic.Js or Mnemonic.Jns or Mnemonic.Jo or Mnemonic.Jno or Mnemonic.Jp
        or Mnemonic.Jnp;
    public bool IsJump => IsUnconditionalJump || IsConditionalJump;

    /// <summary>直接调用/跳转目标（rel32/rel16）。</summary>
    public ulong? BranchTarget
    {
        get
        {
            if (!IsCall && !IsJump) return null;
            var kind = Instruction.Op0Kind;
            if (kind is OpKind.NearBranch32 or OpKind.NearBranch16) return Instruction.NearBranchTarget;
            return null;
        }
    }

    /// <summary>无基址的绝对内存操作数（[disp32]）：IAT 槽、全局变量、字符串地址。</summary>
    public bool HasAbsoluteMemory =>
        Instruction.MemoryBase == Register.None && Instruction.MemoryDisplacement64 != 0;

    public ulong AbsoluteMemory => HasAbsoluteMemory ? Instruction.MemoryDisplacement64 : 0;
}

/// <summary>
/// 逐节反汇编并建立「地址→指令 / 立即数→使用点 / 绝对地址→使用点 / 调用目标↔调用点」索引。
/// 线性解码后允许按函数起点做递归下降覆盖（Overwrite），修正代码中夹数据导致的错位。
/// </summary>
public sealed class InstructionIndex
{
    private readonly Dictionary<ulong, IndexedInstruction> _byAddress = new();

    private IndexedInstruction[]? _ordered;
    private Dictionary<long, List<ulong>>? _immediates;
    private Dictionary<long, List<ulong>>? _displacements;
    private Dictionary<ulong, List<ulong>>? _callers;
    private Dictionary<ulong, List<ulong>>? _callees;

    private InstructionIndex(PeImage image)
    {
        Image = image;
    }

    public PeImage Image { get; }
    public IReadOnlyDictionary<ulong, IndexedInstruction> Instructions => _byAddress;
    public int Count => _byAddress.Count;

    public static InstructionIndex Build(PeImage image, int maxInstructionsPerSection = 2_000_000)
    {
        var index = new InstructionIndex(image);

        foreach (var section in image.Sections)
        {
            if (!section.IsExecutable) continue;
            if (section.RawSize == 0) continue;
            int start = (int)section.RawPointer;
            int length = (int)Math.Min(section.RawSize, (uint)(image.Length - start));
            if (length <= 0) continue;

            var bytes = image.Bytes.Slice(start, length).ToArray();
            var reader = new ByteArrayCodeReader(bytes);
            var decoder = Decoder.Create(32, reader, DecoderOptions.None);
            decoder.IP = section.VirtualAddress;

            int guard = 0;
            while (reader.CanReadByte && guard++ < maxInstructionsPerSection)
            {
                var instruction = decoder.Decode();
                if (instruction.Length == 0) break;
                if (instruction.IsInvalid) continue;

                ulong address = instruction.IP;
                index._byAddress[address] = new IndexedInstruction(address, instruction);
            }
        }

        return index;
    }

    /// <summary>用递归下降结果覆盖 [start, endExclusive) 区间（修正线性解码错位）。</summary>
    public void Overwrite(ulong start, ulong endExclusive, IReadOnlyList<IndexedInstruction> instructions)
    {
        if (instructions.Count == 0) return;

        var stale = _byAddress.Keys.Where(a => a >= start && a < endExclusive).ToArray();
        foreach (var address in stale) _byAddress.Remove(address);
        foreach (var instruction in instructions) _byAddress[instruction.Address] = instruction;

        _ordered = null;
        _immediates = null;
        _displacements = null;
        _callers = null;
        _callees = null;
    }

    /// <summary>一次性整体替换指令表（函数边界重建后调用，避免逐个区间反复全量扫描）。</summary>
    public void ReplaceAll(IEnumerable<IndexedInstruction> entries)
    {
        _byAddress.Clear();
        foreach (var entry in entries) _byAddress[entry.Address] = entry;

        _ordered = null;
        _immediates = null;
        _displacements = null;
        _callers = null;
        _callees = null;
    }

    public IndexedInstruction[] Ordered => _ordered ??= _byAddress.Values
        .OrderBy(i => i.Address)
        .ToArray();

    public int IndexOf(ulong address)
    {
        var ordered = Ordered;
        int low = 0, high = ordered.Length - 1;
        while (low <= high)
        {
            int mid = (low + high) / 2;
            ulong value = ordered[mid].Address;
            if (value == address) return mid;
            if (value < address) low = mid + 1;
            else high = mid - 1;
        }
        return -1;
    }

    public IndexedInstruction? At(ulong address) =>
        _byAddress.TryGetValue(address, out var item) ? item : null;

    public bool IsStart(ulong address) => _byAddress.ContainsKey(address);

    public IndexedInstruction? Next(ulong address)
    {
        var ordered = Ordered;
        int position = IndexOf(address);
        if (position < 0)
        {
            // 落在指令中间：取第一个大于该地址的指令
            int low = 0, high = ordered.Length - 1;
            while (low < high)
            {
                int mid = (low + high) / 2;
                if (ordered[mid].Address > address) high = mid;
                else low = mid + 1;
            }
            return low < ordered.Length && ordered[low].Address > address ? ordered[low] : null;
        }
        return position + 1 < ordered.Length ? ordered[position + 1] : null;
    }

    public IndexedInstruction? Previous(ulong address)
    {
        var ordered = Ordered;
        int position = IndexOf(address);
        if (position < 0) return null;
        return position > 0 ? ordered[position - 1] : null;
    }

    /// <summary>按地址取前后若干条指令。</summary>
    public IReadOnlyList<IndexedInstruction> Window(ulong center, int before, int after)
    {
        var ordered = Ordered;
        int position = IndexOf(center);
        if (position < 0) return Array.Empty<IndexedInstruction>();
        int start = Math.Max(0, position - before);
        int end = Math.Min(ordered.Length, position + after + 1);
        return ordered[start..end];
    }

    public IReadOnlyList<IndexedInstruction> Range(ulong start, ulong endExclusive)
    {
        var ordered = Ordered;
        int from = LowerBound(ordered, start);
        int to = LowerBound(ordered, endExclusive);
        return from >= to ? Array.Empty<IndexedInstruction>() : ordered[from..to];
    }

    /// <summary>区间内所有 call 的直接目标（用于「函数 → 被调函数」的下行遍历）。</summary>
    public IReadOnlyList<ulong> CallTargetsIn(ulong start, ulong endExclusive)
    {
        var result = new List<ulong>();
        foreach (var item in Range(start, endExclusive))
        {
            if (!item.IsCall) continue;
            var target = item.BranchTarget;
            if (target != null) result.Add(target.Value);
        }
        return result;
    }

    private static int LowerBound(IndexedInstruction[] ordered, ulong address)
    {
        int low = 0, high = ordered.Length;
        while (low < high)
        {
            int mid = (low + high) / 2;
            if (ordered[mid].Address < address) low = mid + 1;
            else high = mid;
        }
        return low;
    }

    public IReadOnlyList<ulong> UsesOf(long immediate) =>
        Immediates.TryGetValue(immediate, out var list) ? list : Array.Empty<ulong>();

    public IReadOnlyList<ulong> UsesOfDisplacement(long value) =>
        Displacements.TryGetValue(value, out var list) ? list : Array.Empty<ulong>();

    public IReadOnlyList<ulong> CallersOf(ulong target) =>
        Callers.TryGetValue(target, out var list) ? list : Array.Empty<ulong>();

    public IReadOnlyList<ulong> CalleesOf(ulong target) =>
        Callees.TryGetValue(target, out var list) ? list : Array.Empty<ulong>();

    /// <summary>所有跳转/调用目标地址（基本块标签集合）。</summary>
    public IReadOnlyCollection<ulong> BranchTargets => Callers.Keys;

    private Dictionary<long, List<ulong>> Immediates => _immediates ??= BuildImmediates();
    private Dictionary<long, List<ulong>> Displacements => _displacements ??= BuildDisplacements();
    private Dictionary<ulong, List<ulong>> Callers => _callers ??= BuildCallers();
    private Dictionary<ulong, List<ulong>> Callees => _callees ??= BuildCallees();

    private Dictionary<long, List<ulong>> BuildImmediates()
    {
        var map = new Dictionary<long, List<ulong>>();
        foreach (var item in _byAddress.Values)
        {
            for (int i = 0; i < item.Instruction.OpCount; i++)
            {
                long? value = InstructionFacts.ImmediateOf(item.Instruction, i);
                if (value == null) continue;
                Add(map, value.Value, item.Address);
            }
        }
        return map;
    }

    private Dictionary<long, List<ulong>> BuildDisplacements()
    {
        var map = new Dictionary<long, List<ulong>>();
        foreach (var item in _byAddress.Values)
        {
            if (!item.HasAbsoluteMemory) continue;
            Add(map, (long)item.AbsoluteMemory, item.Address);
        }
        return map;
    }

    private Dictionary<ulong, List<ulong>> BuildCallers()
    {
        var map = new Dictionary<ulong, List<ulong>>();
        foreach (var item in _byAddress.Values)
        {
            var target = item.BranchTarget;
            if (target == null) continue;
            Add(map, target.Value, item.Address);
        }
        return map;
    }

    private Dictionary<ulong, List<ulong>> BuildCallees()
    {
        var map = new Dictionary<ulong, List<ulong>>();
        foreach (var item in _byAddress.Values)
        {
            var target = item.BranchTarget;
            if (target == null) continue;
            Add(map, item.Address, target.Value);
        }
        return map;
    }

    private static void Add<TKey>(Dictionary<TKey, List<ulong>> map, TKey key, ulong address)
        where TKey : notnull
    {
        if (!map.TryGetValue(key, out var list))
        {
            list = new List<ulong>();
            map[key] = list;
        }
        list.Add(address);
    }

    public byte[] BytesAt(ulong address, int length)
    {
        if (!Image.TryRvaToOffset((uint)address, out int offset)) return Array.Empty<byte>();
        int count = Math.Min(length, Image.Length - offset);
        return count <= 0 ? Array.Empty<byte>() : Image.Bytes.Slice(offset, count).ToArray();
    }
}
