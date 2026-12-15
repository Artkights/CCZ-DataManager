using System.Buffers.Binary;
using UiManager.Core.Binary;

namespace UiManager.Core.Assets;

public enum EmbeddedContainerKind { Exe, Dll }

public enum EmbeddedResourceKind { Bitmap, Icon, IconGroup, Cursor, CursorGroup }

public enum EmbeddedDecodeState { Ok, PngIcon, Group, CursorOnly, Unsupported }

/// <summary>
/// PE 内嵌资源的一条记录（只读）。图像字节不常驻，由 <see cref="EmbeddedAssetCatalog.ReadRaw"/> 按需读取。
/// </summary>
public sealed class EmbeddedAssetSlot
{
    public required string FilePath { get; init; }
    public required string FileName { get; init; }
    public EmbeddedContainerKind Container { get; init; }
    public int TypeId { get; init; }
    public int NameId { get; init; }
    public uint LangId { get; init; }
    public int ByteLength { get; init; }
    public uint DataRva { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public int BitCount { get; init; }
    public int Compression { get; init; }
    public bool IsPng { get; init; }
    public int GroupImageId { get; init; }
    public int HotspotX { get; init; }
    public int HotspotY { get; init; }
    public string Role { get; set; } = "";
    public string Note { get; set; } = "";
    public bool Editable { get; init; }
    public EmbeddedDecodeState DecodeState { get; init; }

    public EmbeddedResourceKind Kind => TypeId switch
    {
        2 => EmbeddedResourceKind.Bitmap,
        3 => EmbeddedResourceKind.Icon,
        14 => EmbeddedResourceKind.IconGroup,
        1 => EmbeddedResourceKind.Cursor,
        12 => EmbeddedResourceKind.CursorGroup,
        _ => EmbeddedResourceKind.Bitmap
    };

    public string TypeName => TypeId switch
    {
        1 => "RT_CURSOR",
        2 => "RT_BITMAP",
        3 => "RT_ICON",
        12 => "RT_GROUP_CURSOR",
        14 => "RT_GROUP_ICON",
        _ => $"#{TypeId}"
    };

    public string SizeText => Width > 0 && Height > 0 ? $"{Width}×{Height}" : "—";

    public string Detail =>
        $"{TypeName} {NameId} · {SizeText}" +
        (BitCount > 0 ? $" · {BitCount}bpp" : string.Empty) +
        $" · {ByteLength} B · 语言 {LangId}" +
        (DecodeState == EmbeddedDecodeState.PngIcon ? " · PNG" : string.Empty);

    public string ListLabel => $"{TypeName} {NameId}  {Role}";
}

/// <summary>Ekd5.exe 与外部 DLL 的 PE 内嵌图标/位图目录（只读枚举）。</summary>
public sealed class EmbeddedAssetCatalog : IDisposable
{
    private static readonly (string File, EmbeddedContainerKind Kind, string Display, bool Default)[] Definitions =
    {
        ("Ekd5.exe", EmbeddedContainerKind.Exe, "基底 EXE（界面条带/快捷按钮/应用图标/指针）", true),
        ("Koeicda.dll", EmbeddedContainerKind.Dll, "Koeicda（扩展界面 DLL 图标）", true),
        ("Cmdicon.dll", EmbeddedContainerKind.Dll, "命令图标（6.1-6.5）", true),
        ("Itemicon.dll", EmbeddedContainerKind.Dll, "宝物图标（6.1-6.5）", true),
        ("Mgcicon.dll", EmbeddedContainerKind.Dll, "策略图标（6.1-6.5）", true),
        ("Mapatr.dll", EmbeddedContainerKind.Dll, "地形属性图标", false)
    };

    private static readonly Dictionary<(string File, int Id), (string Role, string? Note)> RoleMap = new()
    {
[("Ekd5.exe", 106)] = ("快捷窗口按钮条带（22×28 格，288×28）", "fn_075D21 @0x475D3D push 6Ah（与 350/351 同函数）"),
        [("Ekd5.exe", 302)] = ("主工具栏条带（13 按钮）", "CreateToolbarEx @0x476070 push 12Eh"),
        [("Ekd5.exe", 341)] = ("快捷窗口·卖出", "0x4195AA → 0x423C4B(0x155)"),
        [("Ekd5.exe", 342)] = ("快捷窗口·买进", "0x4195AA → 0x423C4B(0x156)"),
        [("Ekd5.exe", 343)] = ("快捷窗口·装备/仓库", "0x4195AA → 0x423C4B(0x157)"),
        [("Ekd5.exe", 344)] = ("快捷窗口·出兵/场景", "0x4195AA → 0x423C4B(0x158)"),
        [("Ekd5.exe", 350)] = ("快捷窗口状态标记（22×22 红）", "fn_062F79 @0x475E08 push 15Eh"),
        [("Ekd5.exe", 351)] = ("快捷窗口状态标记（22×22 蓝）", "fn_062F79 @0x475E2B push 15Fh")
    };

    private static readonly Dictionary<string, Dictionary<int, string>> DllRoleMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Cmdicon.dll"] = new() { [1] = "攻击", [2] = "策略", [3] = "道具" }
    };

    private readonly Dictionary<string, PeImage> _images = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, byte[]> _bytes = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<EmbeddedAssetSlot> _slots = new();

    private EmbeddedAssetCatalog()
    {
    }

    public IReadOnlyList<EmbeddedAssetSlot> Slots => _slots;
    public IReadOnlyList<string> Files => _images.Keys.ToArray();

    public static EmbeddedAssetCatalog Load(UiProject project)
    {
        var catalog = new EmbeddedAssetCatalog();
        foreach (var (file, kind, _, _) in Definitions)
        {
            var path = project.FindFile(file);
            if (path == null) continue;
            catalog.AddFile(path, kind, file);
        }
        catalog.Sort();
        return catalog;
    }

    public void Reload(UiProject project)
    {
        Dispose();
        var fresh = Load(project);
        _images.Clear();
        _bytes.Clear();
        _slots.Clear();
        foreach (var pair in fresh._images) _images[pair.Key] = pair.Value;
        foreach (var pair in fresh._bytes) _bytes[pair.Key] = pair.Value;
        _slots.AddRange(fresh._slots);
        fresh._images.Clear();
        fresh._bytes.Clear();
        fresh._slots.Clear();
    }

    private void AddFile(string path, EmbeddedContainerKind kind, string displayName)
    {
        if (!PeImage.TryLoad(path, out var image, out _) || image == null) return;
        _images[displayName] = image;
        _bytes[displayName] = File.ReadAllBytes(path);

        var entries = PeResourceDirectory.Read(image)
            .Where(entry => entry.TypeId is 1 or 2 or 3 or 12 or 14 && entry.TypeName == null)
            .ToArray();

        foreach (var entry in entries)
        {
            var slot = BuildSlot(displayName, path, kind, image, entry);
            if (slot != null) _slots.Add(slot);
        }
    }

    private static EmbeddedAssetSlot? BuildSlot(string fileName, string path, EmbeddedContainerKind container,
        PeImage image, PeResourceEntry entry)
    {
        var data = PeResourceDirectory.ReadData(image, entry);
        if (data.Length < 6) return null;
        int type = entry.TypeId;
        int nameId = entry.NameId ?? 0;

int width = 0, height = 0, bpp = 0, compression = 0;
        bool png = false;
        bool coreHeader = false;
        int groupImage = 0, hotX = 0, hotY = 0;
        var state = EmbeddedDecodeState.Ok;

        if (type == 14)
        {
            state = EmbeddedDecodeState.Group;
            groupImage = ReadGroupImageId(data, icon: true, out width, out height, out bpp, out _);
        }
        else if (type == 12)
        {
            state = EmbeddedDecodeState.Group;
            groupImage = ReadGroupImageId(data, icon: false, out width, out height, out bpp, out _);
        }
        else if (type == 3 && data.Length >= 8 && data[0] == 0x89 && data[1] == (byte)'P')
        {
            // PNG 压缩 RT_ICON（Vista+ 支持），PNG 没有位深字段，按 32bpp 显示。
            png = true;
            state = EmbeddedDecodeState.PngIcon;
            bpp = 32;
            TryParsePngSize(data, out width, out height);
        }
        else if (type is 1 or 2 or 3 &&
                 PeDibHeader.TryParse(data, type switch
                 {
                     1 => PeImageKind.Cursor,
                     3 => PeImageKind.Icon,
                     _ => PeImageKind.Bitmap
                 }, out var dib))
        {
            // 统一按真实 DIB 头取宽高：负高度是 top-down，RT_ICON/RT_CURSOR 是双半高，
            // RT_CURSOR 还有 4 字节热点前缀（此前把前缀当 biSize，全部指针变成 40×16/0bpp）。
            width = dib.Width;
            height = dib.Height;
            bpp = dib.BitCount;
            compression = dib.Compression;
            coreHeader = dib.Format == DibHeaderFormat.Core;
            if (type == 1)
            {
                // RT_CURSOR 资源的 4 字节前缀就是热点（x, y WORD），替换时必须原样保留。
                hotX = BinaryPrimitives.ReadUInt16LittleEndian(data);
                hotY = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(2));
            }
            if (coreHeader) state = EmbeddedDecodeState.Ok; // 可解码；写回按 Info 头重编码
        }
        else
        {
            state = EmbeddedDecodeState.Unsupported;
        }

        // 可写性：
        // - RT_BITMAP：Info 头、未压缩、8/24/32bpp（CORE 头只读，避免改写老格式）；
        // - RT_ICON：PNG 或 32bpp Info（1..256 尺寸）；尺寸变化时同步组目录；
        // - RT_CURSOR：可解码即可写（同尺寸，重编码为 32bpp XOR+AND，热点前缀保留）。
        bool editable = compression == 0 && (type switch
        {
            2 => !coreHeader && !png && (bpp is 8 or 24 or 32),
            3 => (png || bpp == 32) && (width is > 0 and <= 256) && (height is > 0 and <= 256),
            1 => (bpp is 1 or 4 or 8 or 24 or 32) && width > 0 && height > 0,
            _ => false
        });

        var role = RoleMap.TryGetValue((fileName, nameId), out var mapped)
            ? mapped.Role
            : type switch
            {
                14 => $"图标组（指向 RT_ICON {groupImage}）",
                12 => $"指针组（指向 RT_CURSOR {groupImage}）",
                3 => string.Equals(fileName, "Ekd5.exe", StringComparison.OrdinalIgnoreCase) && nameId == 1
                    ? "EXE 应用图标 128×128（32bpp，可替换）"
                    : $"图标图像 {nameId}",
                1 => $"鼠标指针 {nameId}",
                _ => DllRoleMap.TryGetValue(fileName, out var roles) && roles.TryGetValue(nameId, out var r)
                    ? r
                    : $"位图 {nameId}"
            };
        var note = RoleMap.TryGetValue((fileName, nameId), out var mapNote) ? mapNote.Note ?? "" : "";

        return new EmbeddedAssetSlot
        {
            FilePath = path,
            FileName = fileName,
            Container = container,
            TypeId = type,
            NameId = nameId,
            LangId = entry.Language,
            ByteLength = data.Length,
            DataRva = entry.DataRva,
            Width = width,
            Height = height,
            BitCount = bpp,
            Compression = compression,
            IsPng = png,
            GroupImageId = groupImage,
            HotspotX = hotX,
            HotspotY = hotY,
            Role = role,
            Note = note,
            Editable = editable,
            DecodeState = state
        };
    }

    private static int ReadGroupImageId(byte[] data, bool icon, out int width, out int height, out int bpp, out int hot)
    {
        width = height = bpp = hot = 0;
        int count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4));
        if (count <= 0) return 0;
        int best = 0, bestArea = -1;
        for (int i = 0; i < count; i++)
        {
            int at = 6 + i * 14;
            if (at + 14 > data.Length) break;
int w = data[at];
            int h = data[at + 1];
            int bit = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at + 6));
            int id = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at + 12));
            // 宽/高为 0 表示 256；必须先归一化再比较面积，否则 Koeicda 256×238 会被
            // 128×119 压过，组被错误解析成指向小图。
            int nw = w == 0 ? 256 : w;
            int nh = h == 0 ? 256 : h;
            int area = nw * nh;
            if (area > bestArea || (area == bestArea && bit > bpp))
            {
                bestArea = area;
                best = id;
                width = nw;
                height = nh;
                bpp = bit;
                hot = 0;
            }
        }
        return best;
    }

    private static void TryParsePngSize(byte[] data, out int width, out int height)
    {
        width = height = 0;
        if (data.Length < 24) return;
        width = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(16));
        height = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(20));
    }

    private static int TypeOrder(int typeId) => typeId switch
    {
        2 => 0,   // RT_BITMAP
        3 => 1,   // RT_ICON
        14 => 2,  // RT_GROUP_ICON
        1 => 3,   // RT_CURSOR
        12 => 4,  // RT_GROUP_CURSOR
        _ => 5
    };

    private void Sort()
    {
        var order = _images.Keys
            .Select((file, index) => (file, index))
            .ToDictionary(pair => pair.file, pair => pair.index, StringComparer.OrdinalIgnoreCase);
        _slots.Sort((a, b) =>
        {
            int fa = order.TryGetValue(a.FileName, out var ai) ? ai : int.MaxValue;
            int fb = order.TryGetValue(b.FileName, out var bi) ? bi : int.MaxValue;
            if (fa != fb) return fa.CompareTo(fb);
            int type = TypeOrder(a.TypeId).CompareTo(TypeOrder(b.TypeId));
            return type != 0 ? type : a.NameId.CompareTo(b.NameId);
        });
    }

    public EmbeddedAssetSlot? Find(string fileName, int typeId, int nameId) =>
        _slots.FirstOrDefault(slot =>
            string.Equals(slot.FileName, fileName, StringComparison.OrdinalIgnoreCase)
            && slot.TypeId == typeId && slot.NameId == nameId);

    public EmbeddedAssetSlot? FindImage(string fileName, int nameId) =>
        Find(fileName, 2, nameId) ?? Find(fileName, 3, nameId);

    public byte[] ReadRaw(EmbeddedAssetSlot slot)
    {
        if (!_bytes.TryGetValue(slot.FileName, out var bytes)) return Array.Empty<byte>();
        if (!_images.TryGetValue(slot.FileName, out var image)) return Array.Empty<byte>();
        var entry = PeResourceDirectory.Read(image).FirstOrDefault(e =>
            e.TypeId == slot.TypeId && e.NameId == slot.NameId && e.Language == slot.LangId);
        return entry == null ? Array.Empty<byte>() : PeResourceDirectory.ReadData(image, entry);
    }

/// <summary>组目录（RT_ICON/RT_CURSOR）对应的实际图像 ID；普通位图返回自身 ID。</summary>
    public int ResolveImageId(EmbeddedAssetSlot slot) =>
        slot.Kind is EmbeddedResourceKind.IconGroup or EmbeddedResourceKind.CursorGroup
            ? slot.GroupImageId
            : slot.NameId;

    /// <summary>读取组目录的全部条目（一个组可含多尺寸，如 Koeicda 组 101 有 6 条）。</summary>
    public IReadOnlyList<PeIconGroupEntry> ReadGroupEntries(EmbeddedAssetSlot group)
    {
        if (group.Kind is not (EmbeddedResourceKind.IconGroup or EmbeddedResourceKind.CursorGroup))
            return Array.Empty<PeIconGroupEntry>();
        return PeIconGroupDirectory.Read(ReadRaw(group), group.Kind == EmbeddedResourceKind.CursorGroup);
    }

    /// <summary>查找包含指定图像 ID 的组（图像替换后需要同步组目录的尺寸/字节数）。</summary>
    public EmbeddedAssetSlot? FindGroupForImage(string fileName, int imageType, int imageId)
    {
        int groupType = imageType == 3 ? 14 : imageType == 1 ? 12 : 0;
        if (groupType == 0) return null;
        foreach (var group in _slots)
        {
            if (group.TypeId != groupType) continue;
            if (!string.Equals(group.FileName, fileName, StringComparison.OrdinalIgnoreCase)) continue;
            if (ReadGroupEntries(group).Any(entry => entry.ImageId == imageId)) return group;
        }
        return null;
    }

    public void Dispose()
    {
        _images.Clear();
        _bytes.Clear();
    }
}