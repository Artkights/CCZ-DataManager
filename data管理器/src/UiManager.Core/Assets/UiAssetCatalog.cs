using System.Buffers.Binary;
using UiManager.Core.Binary;

namespace UiManager.Core.Assets;

public enum AssetContainer { E5, Dll, Avi, Unsupported }

public sealed class UiAssetSlot
{
    public required string GroupKey { get; init; }
    public required int Index { get; init; }
    public required string Role { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public int BitsPerPixel { get; init; }
    public string Format { get; init; } = "?";
    public bool Compressed { get; init; }
    public long Offset { get; init; }
    public int Length { get; init; }
    public int DecodedLength { get; init; }
    public bool Editable { get; init; } = true;

    public string ListLabel => $"{GroupKey}#{Index}：{Role}";
    public string SizeText => Width > 0 && Height > 0 ? $"{Width}×{Height}" : "—";
    public string Detail => $"{Format} {SizeText} · {Length} B{(Compressed ? " · LS12" : string.Empty)}";
}

public sealed class UiAssetGroup
{
    public required string Key { get; init; }
    public required string DisplayName { get; init; }
    public required AssetContainer Container { get; init; }
    public string? FilePath { get; init; }
    public string Note { get; set; } = string.Empty;
    public List<UiAssetSlot> Slots { get; } = new();

    public bool Exists => FilePath != null;

    public string ListLabel
    {
        get
        {
            var name = DisplayName;
            int bracket = name.IndexOf('（');
            if (bracket > 0) name = name[..bracket];
            return $"{Key}：{name}";
        }
    }
    public string Summary => Exists ? $"{Slots.Count} 项" : "缺失";
}

/// <summary>基底内所有界面相关素材的目录（只读枚举，写入由 UiAssetWriter 负责）。</summary>
public sealed class UiAssetCatalog
{
    private static readonly (string Key, string[] Candidates, string Display, AssetContainer Kind)[] Definitions =
    {
        ("Logo.e5", new[] { @"E5\Logo.e5", @"E5\logo.e5" }, "背景插图（标题/单挑/结局）", AssetContainer.E5),
        ("U_select.e5", new[] { @"E5\U_select.e5", @"E5\u_select.e5" }, "界面图片（选择框/数字图/图标）", AssetContainer.E5),
        ("Face.e5", new[] { @"E5\Face.e5", @"E5\face.e5" }, "头像", AssetContainer.E5),
        ("Item.e5", new[] { @"E5\Item.e5", @"E5\item.e5" }, "宝物图标（6.6 专用）", AssetContainer.E5),
        ("Mtem.e5", new[] { @"E5\Mtem.e5", @"E5\mtem.e5" }, "策略图标（6.6 专用）", AssetContainer.E5),
        ("Meff.e5", new[] { @"E5\Meff.e5", @"E5\meff.e5" }, "小动画", AssetContainer.E5),
        ("Weather.e5", new[] { @"E5\Weather.e5" }, "天气图片", AssetContainer.E5),
        ("Hitarea.e5", new[] { @"E5\Hitarea.e5" }, "攻击范围", AssetContainer.E5),
        ("Effarea.e5", new[] { @"E5\Effarea.e5" }, "穿透范围", AssetContainer.E5),
        ("Gate.e5", new[] { @"E5\Gate.e5" }, "场景门图", AssetContainer.E5),
        ("Tr.e5", new[] { @"E5\Tr.e5" }, "过场图片", AssetContainer.E5),
        ("Mark.e5", new[] { @"E5\Mark.e5" }, "标记图片（非 Ls12）", AssetContainer.Unsupported),
        ("Cmdicon.dll", new[] { "Cmdicon.dll" }, "命令图标（界面）", AssetContainer.Dll),
        ("Itemicon.dll", new[] { "Itemicon.dll" }, "宝物图标（6.4/6.5）", AssetContainer.Dll),
        ("Mgcicon.dll", new[] { "Mgcicon.dll" }, "策略图标（6.4/6.5）", AssetContainer.Dll),
        ("Logo.avi", new[] { "Logo.avi" }, "开场/标题动画", AssetContainer.Avi),
        ("Open.avi", new[] { "Open.avi" }, "过场动画", AssetContainer.Avi),
        ("End.avi", new[] { "End.avi" }, "结局动画", AssetContainer.Avi),
        ("Press.avi", new[] { "Press.avi" }, "按键演示动画", AssetContainer.Avi),
        ("Font.e5", new[] { "Font.e5" }, "字库（格式未解析，只诊断）", AssetContainer.Unsupported)
    };

    private static readonly Dictionary<string, Dictionary<int, string>> RoleMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Logo.e5"] = new() { [1] = "标题背景", [2] = "单挑背景", [3] = "结局背景" },
        ["U_select.e5"] = new() { [1] = "选择框", [2] = "血条/状态条", [3] = "光标" },
        ["Cmdicon.dll"] = new() { [1] = "攻击", [2] = "策略", [3] = "道具", [4] = "待命", [5] = "必杀" }
    };

    private UiAssetCatalog(IReadOnlyList<UiAssetGroup> groups)
    {
        Groups = groups;
    }

    public IReadOnlyList<UiAssetGroup> Groups { get; }

    public UiAssetGroup? FindGroup(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        var name = Path.GetFileName(fileName);
        var bare = Path.GetFileNameWithoutExtension(name);
        return Groups.FirstOrDefault(g =>
                   string.Equals(g.Key, name, StringComparison.OrdinalIgnoreCase)
                   || string.Equals(g.Key, bare, StringComparison.OrdinalIgnoreCase)
                   || (g.FilePath != null && Path.GetFileName(g.FilePath).Equals(name, StringComparison.OrdinalIgnoreCase)));
    }

    public int TotalSlots => Groups.Sum(g => g.Slots.Count);

    public static UiAssetCatalog Load(UiProject project)
    {
        var groups = new List<UiAssetGroup>();
        foreach (var (key, candidates, display, kind) in Definitions)
        {
            var path = project.Resolve(candidates);
            var group = new UiAssetGroup
            {
                Key = key,
                DisplayName = display,
                Container = kind,
                FilePath = path,
                Note = path == null ? "此基底不存在该文件" : string.Empty
            };

            if (path != null)
            {
                switch (kind)
                {
                    case AssetContainer.E5:
                        EnrichE5(group, path, key);
                        break;
                    case AssetContainer.Dll:
                        EnrichDll(group, path, key);
                        break;
                    case AssetContainer.Avi:
                        EnrichAvi(group, path, key);
                        break;
                    default:
                        break;
                }
            }

            groups.Add(group);
        }

        return new UiAssetCatalog(groups);
    }

    private static void EnrichE5(UiAssetGroup group, string path, string key)
    {
        var bytes = File.ReadAllBytes(path);
        var index = E5ArchiveIndex.Parse(bytes);
        if (!index.IsValid)
        {
            group.Note = $"非 Ls12 索引封包（魔数 {Printable(bytes) }），仅定位不替换。";
            return;
        }

        var roles = RoleMap.TryGetValue(key, out var map) ? map : new Dictionary<int, string>();
        foreach (var entry in index.Entries)
        {
            var payload = bytes.AsSpan((int)entry.Offset, Math.Min(entry.StoredLength, 256)).ToArray();
            var info = ImageHeader.Sniff(payload);
            group.Slots.Add(new UiAssetSlot
            {
                GroupKey = key,
                Index = entry.Number,
                Role = roles.TryGetValue(entry.Number, out var role) ? role : (entry.Number == 1 ? "首图" : $"图 {entry.Number}"),
                Width = info.Width,
                Height = info.Height,
                BitsPerPixel = info.BitsPerPixel,
                Format = info.Format,
                Compressed = entry.IsCompressed,
                Offset = entry.Offset,
                Length = entry.StoredLength,
                DecodedLength = entry.DecodedLength,
                Editable = info.Format is "BMP" or "PNG" or "JPG" && !entry.IsCompressed
            });
        }
    }

    private static void EnrichDll(UiAssetGroup group, string path, string key)
    {
        if (!PeImage.TryLoad(path, out var image, out var error) || image == null)
        {
            group.Note = $"PE 读取失败：{error}";
            return;
        }

        var entries = PeResourceDirectory.ReadType(image, PeResourceDirectory.TypeBitmap);
        var roles = RoleMap.TryGetValue(key, out var map) ? map : new Dictionary<int, string>();
        foreach (var entry in entries)
        {
            var data = PeResourceDirectory.ReadData(image, entry);
            if (data.Length < 16) continue;
            int headerSize = BinaryPrimitives.ReadInt32LittleEndian(data);
            int width = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
            int height = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(8));
            int bpp = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(14));
            group.Slots.Add(new UiAssetSlot
            {
                GroupKey = key,
                Index = entry.NameId ?? 0,
                Role = roles.TryGetValue(entry.NameId ?? 0, out var role) ? role : $"位图 {entry.NameId}",
                Width = width,
                Height = Math.Abs(height),
                BitsPerPixel = bpp,
                Format = "DIB",
                Offset = 0,
                Length = data.Length,
                DecodedLength = data.Length,
                Editable = headerSize == 40
            });
        }
    }

    private static void EnrichAvi(UiAssetGroup group, string path, string key)
    {
        var info = AviInspector.Read(path);
        group.Slots.Add(new UiAssetSlot
        {
            GroupKey = key,
            Index = 0,
            Role = group.DisplayName,
            Width = info.Width,
            Height = info.Height,
            Format = "AVI",
            Length = (int)new FileInfo(path).Length,
            DecodedLength = (int)new FileInfo(path).Length,
            Editable = info.IsValid
        });
        if (!info.IsValid) group.Note = info.Detail;
    }

    private static string Printable(byte[] bytes)
    {
        var text = System.Text.Encoding.ASCII.GetString(bytes, 0, Math.Min(4, bytes.Length));
        return string.Concat(text.Select(ch => ch >= 0x20 && ch < 0x7F ? ch : '?'));
    }
}

public readonly record struct ImageInfo(int Width, int Height, int BitsPerPixel, string Format);

/// <summary>只读嗅探图片载荷的尺寸/格式（BMP / PNG / JPG）。</summary>
public static class ImageHeader
{
    public static ImageInfo Sniff(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 26 && data[0] == 'B' && data[1] == 'M')
        {
            int width = BinaryPrimitives.ReadInt32LittleEndian(data[18..]);
            int height = BinaryPrimitives.ReadInt32LittleEndian(data[22..]);
            int bpp = BinaryPrimitives.ReadUInt16LittleEndian(data[28..]);
            return new ImageInfo(width, Math.Abs(height), bpp, "BMP");
        }

        if (data.Length >= 24 && data[0] == 0x89 && data[1] == 'P' && data[2] == 'N' && data[3] == 'G')
        {
            int width = (int)BinaryPrimitives.ReadUInt32BigEndian(data[16..]);
            int height = (int)BinaryPrimitives.ReadUInt32BigEndian(data[20..]);
            return new ImageInfo(width, height, 0, "PNG");
        }

        if (data.Length >= 4 && data[0] == 0xFF && data[1] == 0xD8)
            return new ImageInfo(0, 0, 0, "JPG");

        return new ImageInfo(0, 0, 0, "RAW/其他");
    }
}

public readonly record struct AviInfo(bool IsValid, int Width, int Height, int Frames, string Detail);

public static class AviInspector
{
    public static AviInfo Read(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length < 0x30 || !(bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F'))
                return new AviInfo(false, 0, 0, 0, "非 RIFF/AVI 文件");

            // 'AVI ' 之后通常是 LIST hdrl → 'avih'
            int avih = IndexOf(bytes, "avih"u8.ToArray());
            if (avih < 0 || avih + 40 > bytes.Length)
                return new AviInfo(false, 0, 0, 0, "缺少 avih 头");

            int frames = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(avih + 8 + 16));
            int width = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(avih + 8 + 32));
            int height = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(avih + 8 + 36));
            return new AviInfo(true, width, height, frames, $"{width}×{height} / {frames} 帧");
        }
        catch (Exception ex)
        {
            return new AviInfo(false, 0, 0, 0, ex.Message);
        }
    }

    private static int IndexOf(byte[] haystack, byte[] needle)
    {
        for (int i = 0; i <= haystack.Length - needle.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < needle.Length; j++)
                if (haystack[i + j] != needle[j]) { match = false; break; }
            if (match) return i;
        }
        return -1;
    }
}
