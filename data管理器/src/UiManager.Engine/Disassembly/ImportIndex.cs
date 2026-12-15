using Iced.Intel;
using UiManager.Core.Binary;

namespace UiManager.Engine.Disassembly;

public sealed record ImportCallSite(ulong Rva, string Dll, string Name, string Kind, uint IatVa, ulong? ThunkRva)
{
    public string Display => $"{Dll}!{Name}";
}

/// <summary>
/// 把「call/jmp [IAT]」与「call 导入跳板（jmp [IAT]）」解析成 DLL!函数名，
/// 让 BitBlt / TextOut / MoveWindow / GetDlgItem / SendMessage 这类调用可以被精确定位。
/// </summary>
public sealed class ImportIndex
{
    private readonly List<ImportCallSite> _sites;
    private readonly Dictionary<ulong, ImportEntry> _bySite;
    private readonly Dictionary<ulong, ImportEntry> _byThunk;

    private ImportIndex(List<ImportCallSite> sites, Dictionary<ulong, ImportEntry> bySite,
        Dictionary<ulong, ImportEntry> byThunk)
    {
        _sites = sites;
        _bySite = bySite;
        _byThunk = byThunk;
    }

    public IReadOnlyList<ImportCallSite> Sites => _sites;

    public static ImportIndex Build(InstructionIndex index, PeImportTable imports)
    {
        var thunks = new Dictionary<ulong, ImportEntry>();
        foreach (var item in index.Ordered)
        {
            if (!item.IsUnconditionalJump || !item.HasAbsoluteMemory) continue;
            if (imports.TryGet((uint)item.AbsoluteMemory, out var entry)) thunks[item.Address] = entry;
        }

        var sites = new List<ImportCallSite>();
        var bySite = new Dictionary<ulong, ImportEntry>();

        foreach (var item in index.Ordered)
        {
            if (item.IsCall || item.IsUnconditionalJump)
            {
                if (item.HasAbsoluteMemory && imports.TryGet((uint)item.AbsoluteMemory, out var direct))
                {
                    sites.Add(new ImportCallSite(item.Address, direct.Dll, direct.Name,
                        item.IsCall ? "call" : "jmp", direct.IatVa, null));
                    bySite[item.Address] = direct;
                    continue;
                }

                var target = item.BranchTarget;
                if (target != null && thunks.TryGetValue(target.Value, out var thunked))
                {
                    sites.Add(new ImportCallSite(item.Address, thunked.Dll, thunked.Name,
                        item.IsCall ? "call→thunk" : "jmp→thunk", thunked.IatVa, target.Value));
                    bySite[item.Address] = thunked;
                }
                continue;
            }

            // 数据引用（如 mov eax,[IAT] 取函数指针）
            if (item.HasAbsoluteMemory && imports.TryGet((uint)item.AbsoluteMemory, out var load))
            {
                sites.Add(new ImportCallSite(item.Address, load.Dll, load.Name, "ref", load.IatVa, null));
                bySite[item.Address] = load;
            }
        }

        return new ImportIndex(sites, bySite, thunks);
    }

    public IReadOnlyList<ImportCallSite> Find(string api) =>
        _sites.Where(s => s.Name.Contains(api, StringComparison.OrdinalIgnoreCase)
                           || s.Display.Contains(api, StringComparison.OrdinalIgnoreCase))
              .OrderBy(s => s.Rva)
              .ToArray();

    public bool TryResolve(ulong siteRva, out ImportEntry entry) => _bySite.TryGetValue(siteRva, out entry!);

    public bool TryResolveThunk(ulong thunkRva, out ImportEntry entry) => _byThunk.TryGetValue(thunkRva, out entry!);
}
