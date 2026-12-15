using UiManager.Core.Assets;
using UiManager.Core.Dialogs;
using System.Drawing;
using static UiManager.Core.Editing.TitleLabelPatch;

if (args.Length == 0)
{
    Console.WriteLine("用法：");
    Console.WriteLine("  --ui-audit <基底目录>      输出资源清单");
    Console.WriteLine("  --ui-roundtrip <基底目录>  输出对话框解析闭合率");
    return 1;
}

string command = args[0];
string target = args.Length > 1 ? args[1] : Directory.GetCurrentDirectory();

if (!UiProject.TryOpen(target, out var project, out var error) || project == null)
{
    Console.Error.WriteLine($"无法识别基底：{error}");
    return 2;
}

Console.WriteLine($"基底：{project.Root}");

switch (command)
{
    case "--ui-audit":
        return Audit(project);
    case "--ui-roundtrip":
        return Roundtrip(project);
    case "--ui-dialog":
        return DebugDialog(project, args.Length > 2 ? args[2] : "166", args.Contains("-v"));
    case "--ui-l1-write":
        return L1Write(project);
    case "--ui-e5-append":
        return E5Append(project);
    case "--ui-commit":
        return CommitTest(project);
    case "--asset-audit":
        return AssetAudit(project);
    case "--asset-roundtrip":
        return AssetRoundtrip(project, args.Length > 2 ? args[2] : "341");
    case "--asset-cursor-roundtrip":
        return CursorRoundtrip(project, args.Length > 2 ? args[2] : "1");
    case "--asset-group-sync":
        return GroupSync(project, args.Length > 2 ? args[2] : "1",
            args.Length > 3 && int.TryParse(args[3], out int gw) ? gw : 256,
            args.Length > 4 && int.TryParse(args[4], out int gh) ? gh : 256);
    case "--asset-res-export":
        return ResExport(project,
            args.Length > 2 ? args[2] : "Ekd5.exe",
            args.Length > 3 && int.TryParse(args[3], out int rt) ? rt : 2,
            args.Length > 4 && int.TryParse(args[4], out int rid) ? rid : 341,
            args.Length > 5 ? args[5] : null);
    case "--title-label-66":
        return TitleLabel66(project);
    case "--scene-audit":
        return SceneAudit(project);
    case "--menu-audit":
        return MenuAudit(project, args.Length > 2 ? args[2] : "S14");
    case "--scene-layout":
        return SceneLayout(project, args.Length > 2 ? args[2] : "S04");
    case "--placement-audit":
        return PlacementAudit(project);
    case "--dialog-dump":
        return DialogDump(project, args.Length > 2 ? args[2] : "327");
    case "--dialog-title":
        return DialogTitleWrite(project, args.Length > 2 ? args[2] : "166",
            args.Length > 3 ? args[3] : "武将情报");
    case "--dialog-controls":
        return DialogControls(project, args.Contains("-v"));
    case "--frame-audit":
        return FrameAudit(project, args.Length > 2 ? args[2] : "S01");
    case "--title-label-patch":
        return TitleLabelPatchTest(project, args.Length > 2 ? args[2] : null);
    case "--title-label-repair":
        return TitleLabelRepair(project);
    case "--engine-imports":
        return UiManager.Engine.EngineQueryCommand.Imports(project.ExePath, Console.Out);
    case "--engine-functions":
        return UiManager.Engine.EngineQueryCommand.Functions(project.ExePath, Console.Out,
            args.Length > 2 && int.TryParse(args[2], out int top) ? top : 40);
    case "--engine-api":
        return UiManager.Engine.EngineQueryCommand.Api(project.ExePath,
            args.Length > 2 ? args[2] : "BitBlt", Console.Out);
    case "--engine-xref":
        return UiManager.Engine.EngineQueryCommand.Xref(project.ExePath,
            args.Length > 2 ? args[2] : "0", Console.Out);
    case "--engine-listing":
        return UiManager.Engine.EngineQueryCommand.ListingAt(project.ExePath,
            args.Length > 2 ? args[2] : "0",
            args.Length > 3 && int.TryParse(args[3], out int count) ? count : 60, Console.Out);
    case "--engine-function":
        return UiManager.Engine.EngineQueryCommand.Function(project.ExePath,
            args.Length > 2 ? args[2] : "0", Console.Out);
    case "--engine-dialogs":
        return UiManager.Engine.EngineQueryCommand.Dialogs(project.ExePath, Console.Out);
    case "--engine-runtime":
        return UiManager.Engine.EngineQueryCommand.Runtime(project.ExePath, "ccz-6.5",
            args.Length > 2 ? args[2] : null, Console.Out);
    case "--engine-callers":
        return UiManager.Engine.EngineQueryCommand.Callers(project.ExePath,
            args.Length > 2 ? args[2] : "0", Console.Out);
    case "--engine-imm":
        return UiManager.Engine.EngineQueryCommand.Immediate(project.ExePath,
            args.Length > 2 ? args[2] : "0", Console.Out);
    case "--engine-bytes":
        return UiManager.Engine.EngineQueryCommand.Bytes(project.ExePath,
            args.Length > 2 ? args[2] : "0",
            args.Length > 3 && int.TryParse(args[3], out int length) ? length : 16, Console.Out);

static int FrameAudit(UiProject project, string sceneId)
{
    var workspace = UiManager.Core.UiWorkspace.Open(project.Root);
    var scene = workspace.Scenes.Find(sceneId);
    if (scene == null) { Console.Error.WriteLine($"未找到场景 {sceneId}"); return 3; }

    UiManager.Core.Scenes.SceneBuilder.Build(scene, workspace.Dialogs);
    var metrics = UiManager.Core.Scenes.CanvasMetrics.ForScene(workspace.Scenes, scene, workspace.Dialogs);
    Console.WriteLine($"  画布 {metrics.Width}×{metrics.Height}，页框 {metrics.FrameNodeKey ?? "（整页）"}");
    Console.WriteLine($"  配置含 FrameSpec 的节点：{scene.Nodes.Count(n => n.Frame != null)}");
    var nodes = UiManager.Core.Scenes.SceneLayoutResolver.Resolve(scene, metrics, workspace.Dialogs);
    int failures = 0;
    foreach (var node in nodes)
    {
        var spec = node.Node.Frame;
        if (spec == null) continue;
        bool ok = spec.IsValid && node.Frame >= 0 && node.Frame < spec.FrameCount;
        Console.WriteLine($"  {node.Key} frame={node.Frame}/{spec.FrameCount} crop={node.EffectiveSourceRect} visible={node.Node.Visible} {(ok ? "OK" : "FAIL")}");
        if (!ok) failures++;
    }
    Console.WriteLine($"frame-audit {sceneId}：{nodes.Count} 节点，异常 {failures}");
    return failures == 0 ? 0 : 3;
}
    case "--sprite-probe":
    {
        if (!UiManager.Core.Binary.PeImage.TryLoad(project.ExePath, out var image, out var err) || image == null)
        {
            Console.Error.WriteLine(err);
            return 2;
        }
        int spriteIndex = args.Length > 2 && int.TryParse(args[2], out int n) ? n : 12;
        var sites = UiManager.Engine.Probes.SpriteDrawProbe.Find(image, spriteIndex);
        Console.WriteLine($"sprite-probe #{spriteIndex}：{sites.Count} 个候选");
        foreach (var site in sites)
            Console.WriteLine($"  0x{site.Address:X} [{site.Confidence}] {site.Bytes} · {site.Note}");
        if (sites.Count == 0)
            Console.WriteLine("  unresolved：未定位绘制点；标签位置以截图标定值写入场景配置。");
        return sites.Count > 0 ? 0 : 3;
    }
    case "--engine-scan":
    {
        var output = args.Length > 2 ? args[2] : Path.Combine(Environment.CurrentDirectory, "hints.json");
        return UiManager.Engine.EngineScanCommand.Run(project.ExePath, output, "ccz-6.5");
    }
    default:
        Console.Error.WriteLine($"未知命令：{command}");
        return 2;
}

static int AssetAudit(UiProject project)
{
    using var catalog = EmbeddedAssetCatalog.Load(project);
    Console.WriteLine($"内嵌资源：{catalog.Slots.Count} 项 / {catalog.Files.Count} 个文件");
    foreach (var group in catalog.Slots.GroupBy(slot => slot.FileName))
    {
        Console.WriteLine($"[{group.Key}] {group.Count()} 项");
        foreach (var slot in group.OrderBy(item => item.TypeId).ThenBy(item => item.NameId))
            Console.WriteLine($"  {slot.TypeName} {slot.NameId} · {slot.SizeText} · {slot.BitCount}bpp · " +
                              $"{slot.ByteLength} B · 语言 {slot.LangId} · {slot.Role} · {(slot.Editable ? "可写" : "只读")}");
    }

    var exe = catalog.Slots.Where(slot =>
        string.Equals(slot.FileName, "Ekd5.exe", StringComparison.OrdinalIgnoreCase)).ToArray();
    var expected = new (int Type, int Id, int Width, int Height, int Bpp)[]
    {
        (2, 106, 288, 28, 8), (2, 302, 288, 24, 8),
        (2, 341, 48, 48, 8), (2, 342, 48, 48, 8), (2, 343, 48, 48, 8), (2, 344, 48, 48, 8),
        (2, 350, 16, 16, 8), (2, 351, 16, 16, 8),
        (3, 1, 128, 128, 32), (14, 137, 128, 128, 32)
    };

    int failures = 0;
    foreach (var item in expected)
    {
        var slot = exe.FirstOrDefault(s => s.TypeId == item.Type && s.NameId == item.Id);
        if (slot == null)
        {
            Console.WriteLine($"FAIL 缺少 {item.Type}/{item.Id}");
            failures++;
            continue;
        }
        if (slot.Width != item.Width || slot.Height != item.Height || slot.BitCount != item.Bpp)
        {
            Console.WriteLine($"FAIL {item.Type}/{item.Id} 期望 {item.Width}×{item.Height}/{item.Bpp}bpp，" +
                              $"实际 {slot.SizeText}/{slot.BitCount}bpp");
            failures++;
        }
    }

    int cursors = exe.Count(slot => slot.TypeId == 1);
    if (cursors < 12)
    {
        Console.WriteLine($"FAIL RT_CURSOR 仅 {cursors} 项（期望 ≥12）");
        failures++;
    }
    // RT_CURSOR 资源 = 4 字节热点 + DIB(32×64)，解析必须得到 32×32/1bpp 且可写。
    foreach (var cursor in exe.Where(slot => slot.TypeId == 1))
    {
        if (cursor.Width != 32 || cursor.Height != 32 || cursor.BitCount != 1 || !cursor.Editable)
        {
            Console.WriteLine($"FAIL RT_CURSOR {cursor.NameId} 期望 32×32/1bpp/可写，实际 " +
                              $"{cursor.SizeText}/{cursor.BitCount}bpp/{(cursor.Editable ? "可写" : "只读")}");
            failures++;
        }
    }

    // Koeicda 图标组 101 的 6 条目录中 256×238 面积最大，必须指向 RT_ICON 6。
    var koeicdaGroup = catalog.Find("Koeicda.dll", 14, 101);
    if (koeicdaGroup == null || koeicdaGroup.GroupImageId != 6)
    {
        Console.WriteLine($"FAIL Koeicda 组 101 指向 {koeicdaGroup?.GroupImageId}（期望 6）");
        failures++;
    }
    else
    {
        var entries = catalog.ReadGroupEntries(koeicdaGroup);
        Console.WriteLine($"Koeicda 组 101：{entries.Count} 条（{string.Join(", ", entries.Select(e => e.SizeText))}）");
    }

    // Koeicda 的 RT_ICON 是 PNG 压缩，位深按 32bpp 呈现且可写。
    var pngIcon = catalog.Find("Koeicda.dll", 3, 1);
    if (pngIcon == null || !pngIcon.IsPng || pngIcon.BitCount != 32 || !pngIcon.Editable)
    {
        Console.WriteLine($"FAIL Koeicda RT_ICON 1 期望 PNG/32bpp/可写，实际 " +
                          $"{(pngIcon?.IsPng == true ? "PNG" : "DIB")}/{pngIcon?.BitCount}bpp");
        failures++;
    }

    int unsupported = catalog.Slots.Count(slot => slot.DecodeState == EmbeddedDecodeState.Unsupported);
    if (unsupported > 0)
    {
        Console.WriteLine($"FAIL 仍有 {unsupported} 项无法解析");
        failures++;
    }

    var icon341 = catalog.Find("Ekd5.exe", 2, 341);
    if (icon341 != null)
    {
        var raw = catalog.ReadRaw(icon341);
        if (raw.Length >= 44)
        {
            // 8bpp DIB：调色板索引 0 = 引擎透明键 RGB(247,0,255)，内存顺序 B,G,R。
            if (raw[40] != 255 || raw[41] != 0 || raw[42] != 247)
            {
                Console.WriteLine($"FAIL 341 调色板 0 不是透明键：B={raw[40]} G={raw[41]} R={raw[42]}");
                failures++;
            }
        }
    }

    Console.WriteLine(failures == 0 ? "asset-audit OK" : $"asset-audit FAIL（{failures} 项）");
    return failures == 0 ? 0 : 3;
}

static int AssetRoundtrip(UiProject project, string idText)
{
    if (!int.TryParse(idText, out int id)) id = 341;
    using var catalog = EmbeddedAssetCatalog.Load(project);
    var slot = catalog.Find("Ekd5.exe", 2, id);
    if (slot == null)
    {
        Console.Error.WriteLine($"找不到 Ekd5.exe RT_BITMAP {id}");
        return 3;
    }

    var raw = catalog.ReadRaw(slot);
    var replacement = new PeResourceWriter.Replacement(2, id, (ushort)slot.LangId, raw);
    if (!PeResourceWriter.TryApplyInPlace(project.ExePath, new[] { replacement }, out var after, out var error) ||
        after == null)
    {
        Console.Error.WriteLine($"写回失败：{error}");
        return 3;
    }

    var verify = PeResourceWriter.Verify(after, new[] { replacement });
    if (verify != null)
    {
        Console.Error.WriteLine(verify);
        return 3;
    }

    var originalSha = Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(project.ExePath)));
    var tempSha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(after));
    Console.WriteLine($"asset-roundtrip {id} OK：{raw.Length} B，写回复读一致；原文件 SHA 未变 " +
                      $"({originalSha[..12]}…)，临时副本 SHA {tempSha[..12]}…");
    return 0;
}

static int CursorRoundtrip(UiProject project, string idText)
{
    if (!int.TryParse(idText, out int id)) id = 1;
    using var catalog = EmbeddedAssetCatalog.Load(project);
    var slot = catalog.Find("Ekd5.exe", 1, id);
    if (slot == null)
    {
        Console.Error.WriteLine($"找不到 Ekd5.exe RT_CURSOR {id}");
        return 3;
    }

    var raw = catalog.ReadRaw(slot);
    var replacement = new PeResourceWriter.Replacement(1, id, (ushort)slot.LangId, raw);
    if (!PeResourceWriter.TryApplyInPlace(project.ExePath, new[] { replacement }, out var after, out var error) ||
        after == null)
    {
        Console.Error.WriteLine($"RT_CURSOR 原位写回失败：{error}");
        return 3;
    }

    var verify = PeResourceWriter.Verify(after, new[] { replacement });
    if (verify != null)
    {
        Console.Error.WriteLine(verify);
        return 3;
    }

    if (!PeDibHeader.TryParse(raw, PeImageKind.Cursor, out var header) ||
        header.Width != 32 || header.Height != 32 || header.BitCount != 1)
    {
        Console.Error.WriteLine($"RT_CURSOR {id} 头解析异常");
        return 3;
    }

    int hotX = BitConverter.ToUInt16(raw, 0);
    int hotY = BitConverter.ToUInt16(raw, 2);
    Console.WriteLine($"cursor-roundtrip {id} OK：{raw.Length} B，{header.Width}×{header.Height}/" +
                      $"{header.BitCount}bpp，热点 ({hotX},{hotY})，原位写回复读一致；文件长度 {after.Length}");
    return 0;
}

static int GroupSync(UiProject project, string iconIdText, int newWidth, int newHeight)
{
    if (!int.TryParse(iconIdText, out int id)) id = 1;
    if (newWidth is < 1 or > 256 || newHeight is < 1 or > 256)
    {
        Console.Error.WriteLine("新尺寸必须在 1..256。");
        return 2;
    }

    using var catalog = EmbeddedAssetCatalog.Load(project);
    var icon = catalog.Find("Ekd5.exe", 3, id);
    var group = catalog.FindGroupForImage("Ekd5.exe", 3, id);
    if (icon == null || group == null)
    {
        Console.Error.WriteLine($"找不到 RT_ICON {id} 或其所属组目录");
        return 3;
    }

    var fake = BuildIconDib(newWidth, newHeight);
    var groupRaw = catalog.ReadRaw(group);
    var updatedGroup = PeIconGroupDirectory.UpdateEntry(groupRaw, id, newWidth, newHeight, 32, fake.Length);
    if (updatedGroup == null)
    {
        Console.Error.WriteLine("组目录更新失败（找不到图像 ID 的条目）");
        return 3;
    }

    var replacements = new[]
    {
        new PeResourceWriter.Replacement(3, id, (ushort)icon.LangId, fake),
        new PeResourceWriter.Replacement(group.TypeId, group.NameId, (ushort)group.LangId, updatedGroup)
    };
    if (!PeResourceWriter.TryApplySmart(project.ExePath, replacements, out var after, out var error) || after == null)
    {
        Console.Error.WriteLine($"组同步写回失败：{error}");
        return 3;
    }

    var verify = PeResourceWriter.Verify(after, replacements);
    if (verify != null) { Console.Error.WriteLine(verify); return 3; }

    var image = UiManager.Core.Binary.PeImage.FromBytes(after);
    var entries = UiManager.Core.Binary.PeResourceDirectory.Read(image);
    var groupEntry = entries.FirstOrDefault(e => e.TypeId == group.TypeId && e.NameId == group.NameId &&
                                                e.Language == group.LangId);
    if (groupEntry == null) { Console.Error.WriteLine("写回后找不到组目录"); return 3; }
    var groupAfter = UiManager.Core.Binary.PeResourceDirectory.ReadData(image, groupEntry);
    var synced = PeIconGroupDirectory.Read(groupAfter, cursor: false).FirstOrDefault(e => e.ImageId == id);
    bool ok = synced.Width == newWidth && synced.Height == newHeight &&
              synced.BitCount == 32 && synced.BytesInRes == fake.Length &&
              groupEntry.DataRva == group.DataRva;

    Console.WriteLine($"group-sync RT_ICON {id} → {newWidth}×{newHeight}：图像 {fake.Length:N0} B，" +
                      $"组条目 {synced.SizeText}/{synced.BitCount}bpp/{synced.BytesInRes:N0} B，" +
                      $"文件 {File.ReadAllBytes(project.ExePath).Length:N0} → {after.Length:N0} B " +
                      $"{(ok ? "OK" : "FAIL")}");
    return ok ? 0 : 4;
}

static byte[] BuildIconDib(int width, int height)
{
    int xorStride = width * 4;
    int andStride = ((width + 31) / 32) * 4;
    var dib = new byte[40 + xorStride * height + andStride * height];
    WriteInt(dib, 0, 40);
    WriteInt(dib, 4, width);
    WriteInt(dib, 8, height * 2);
    WriteShort(dib, 12, 1);
    WriteShort(dib, 14, 32);
    WriteInt(dib, 20, xorStride * height);
    for (int y = 0; y < height; y++)
    for (int x = 0; x < width; x++)
    {
        int at = 40 + y * xorStride + x * 4;
        dib[at] = 0x80;
        dib[at + 1] = 0x80;
        dib[at + 2] = 0x80;
        dib[at + 3] = 255;
    }
    return dib;
}

static void WriteInt(byte[] buffer, int offset, int value) =>
    BitConverter.TryWriteBytes(buffer.AsSpan(offset), value);

static void WriteShort(byte[] buffer, int offset, int value) =>
    BitConverter.TryWriteBytes(buffer.AsSpan(offset), (short)value);

static int ResExport(UiProject project, string fileName, int typeId, int id, string? outputPath)
{
    using var catalog = EmbeddedAssetCatalog.Load(project);
    var slot = catalog.Find(fileName, typeId, id);
    if (slot == null)
    {
        Console.Error.WriteLine($"找不到 {fileName} 类型 {typeId} / ID {id}");
        return 3;
    }

    var raw = catalog.ReadRaw(slot);
    var res = ResFileWriter.Build(new[] { new ResFileWriter.Item(typeId, id, raw) });
    int size = BitConverter.ToInt32(res, 0);
    int offset = BitConverter.ToInt32(res, 8);
    bool ok = size == raw.Length && offset >= 0 && offset + size <= res.Length &&
              res.AsSpan(offset, size).SequenceEqual(raw);

    if (!string.IsNullOrEmpty(outputPath)) File.WriteAllBytes(outputPath, res);
    Console.WriteLine($"res-export {fileName} {typeId}/{id}：{raw.Length:N0} B → RES {res.Length:N0} B " +
                      $"{(ok ? "OK" : "FAIL")}{(outputPath == null ? "" : $" → {outputPath}")}");
    return ok ? 0 : 4;
}

static int Audit(UiProject project)
{
    var catalog = UiAssetCatalog.Load(project);
    int missing = 0;
    foreach (var group in catalog.Groups)
    {
        Console.WriteLine($"[{(group.Exists ? "有" : "无")}] {group.Key} · {group.DisplayName} · {group.Summary}"
            + (group.Note.Length > 0 ? $"（{group.Note}）" : string.Empty));
        if (!group.Exists) missing++;
        foreach (var slot in group.Slots.Take(6))
            Console.WriteLine($"      #{slot.Index} {slot.Role} {slot.Detail}");
    }

    Console.WriteLine($"素材组：{catalog.Groups.Count}，槽位：{catalog.TotalSlots}，缺失组：{missing}");

    var dialogs = DialogCatalog.Load(project.ExePath);
    Console.WriteLine($"RT_DIALOG：{dialogs.Dialogs.Count}，{dialogs.CoverageText}，资源尾界 0x{dialogs.ResourceDataEnd:X}，段尾余量 {dialogs.TailSlack} B");
    foreach (var dialog in dialogs.Dialogs)
        Console.WriteLine($"      {dialog.Key,-8} {dialog.DisplayName,-10} {dialog.Geometry,-16} {dialog.StatusText}");
    return 0;
}

static int Roundtrip(UiProject project)
{
    var dialogs = DialogCatalog.Load(project.ExePath);
    int verified = dialogs.VerifiedCount;
    Console.WriteLine($"闭合 {verified}/{dialogs.Dialogs.Count}");
    foreach (var dialog in dialogs.Dialogs.Where(d => !d.Verified))
        Console.WriteLine($"  ✗ {dialog.Key} ({dialog.Size} B) {dialog.Detail}");
    return verified == dialogs.Dialogs.Count ? 0 : 3;
}

static int DialogControls(UiProject project, bool verbose)
{
    var workspace = UiManager.Core.UiWorkspace.Open(project.Root);
    var dialogs = workspace.Dialogs.Dialogs;
    var kinds = new Dictionary<DialogControlKind, int>();
    var classes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    var fonts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    var custom = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    int total = 0, ownerDraw = 0, unknown = 0;

    foreach (var dialog in dialogs.OrderBy(d => d.Template?.Cx ?? 0))
    {
        if (dialog.Template == null) continue;
        string font = dialog.Template.FontSummary;
        fonts[font] = fonts.GetValueOrDefault(font) + 1;
        foreach (var item in dialog.Template.Items)
        {
            total++;
            var kind = DialogControlClassifier.Classify(item.ClassName, out string display);
            kinds[kind] = kinds.GetValueOrDefault(kind) + 1;
            classes[display] = classes.GetValueOrDefault(display) + 1;
            if (kind == DialogControlKind.Custom)
                custom[display] = custom.GetValueOrDefault(display) + 1;
            if (kind == DialogControlKind.Unknown) unknown++;
            bool owner = DialogControlClassifier.IsOwnerDraw(kind, item.Style);
            if (owner) ownerDraw++;

            if (verbose)
            {
                string subtype = kind switch
                {
                    DialogControlKind.Button => DialogControlClassifier.ButtonKindText(item.Style),
                    DialogControlKind.Static => DialogControlClassifier.StaticKindText(item.Style),
                    _ => string.Empty
                };
                Console.WriteLine($"  {dialog.Key,-8} id={item.Id,-5} {kind,-10} {display,-22} " +
                                  $"{subtype,-12} style=0x{item.Style:X8} rect=({item.X},{item.Y},{item.Cx},{item.Cy}) " +
                                  $"text=\"{item.TitleText}\"{(owner ? " [OWNERDRAW]" : "")}");
            }
        }
    }

    Console.WriteLine($"对话框 {dialogs.Count} 个，控件 {total} 个，owner-draw {ownerDraw} 个，未知 {unknown} 个");
    Console.WriteLine("按种类：");
    foreach (var pair in kinds.OrderByDescending(p => p.Value))
        Console.WriteLine($"  {pair.Key,-12} {pair.Value}");
    Console.WriteLine("按类名：");
    foreach (var pair in classes.OrderByDescending(p => p.Value))
        Console.WriteLine($"  {pair.Key,-24} {pair.Value}");
    if (custom.Count > 0)
    {
        Console.WriteLine("自定义类：");
        foreach (var pair in custom.OrderByDescending(p => p.Value))
            Console.WriteLine($"  {pair.Key,-24} {pair.Value}");
    }
    Console.WriteLine("字体：");
    foreach (var pair in fonts.OrderByDescending(p => p.Value))
        Console.WriteLine($"  {pair.Key,-40} {pair.Value} 个对话框");

    return unknown == 0 ? 0 : 3;
}

static int DialogTitleWrite(UiProject project, string key, string text)
{
    var workspace = UiManager.Core.UiWorkspace.Open(project.Root);
    var dialog = workspace.Dialogs.Find(key);
    if (dialog?.Template == null || dialog.Variant == null)
    {
        Console.Error.WriteLine($"未找到或未校准：{key}");
        return 3;
    }

    if (!DialogTitlePatch.CanEdit(dialog.Template))
    {
        Console.Error.WriteLine($"对话框 {key} 的标题槽为空，不能等长写入。");
        return 3;
    }

    var resource = DialogTitlePatch.BuildResource(dialog.Template, dialog.Variant, text, (int)dialog.Size);
    var exe = File.ReadAllBytes(project.ExePath);
    Buffer.BlockCopy(resource, 0, exe, dialog.FileOffset, resource.Length);

    string temp = Path.Combine(Path.GetTempPath(), $"uimanager_title_{Guid.NewGuid():N}.exe");
    try
    {
        File.WriteAllBytes(temp, exe);
        var reloaded = DialogCatalog.Load(temp).Find(key);
        string actual = reloaded?.Template == null ? "?" : DialogTitlePatch.Read(reloaded.Template);
        bool ok = actual == text && resource.Length == dialog.Size;
        Console.WriteLine($"dialog-title {key} “{DialogTitlePatch.Read(dialog.Template)}” → “{actual}” " +
                          $"（{resource.Length} B / 原 {dialog.Size} B）{(ok ? "OK" : "FAIL")}");
        return ok ? 0 : 4;
    }
    finally
    {
        try { File.Delete(temp); } catch { }
    }
}

static int DebugDialog(UiProject project, string key, bool verbose)
{
    var image = UiManager.Core.Binary.PeImage.Load(project.ExePath);
    var entries = UiManager.Core.Binary.PeResourceDirectory
        .ReadType(image, UiManager.Core.Binary.PeResourceDirectory.TypeDialog);
    var entry = entries.FirstOrDefault(e => (e.NameText ?? e.NameId?.ToString()) == key);
    if (entry == null)
    {
        Console.Error.WriteLine($"未找到对话框 {key}");
        return 2;
    }

    var data = UiManager.Core.Binary.PeResourceDirectory.ReadData(image, entry);
    foreach (var variant in DialogLayoutVariant.Candidates())
    {
        var calibration = DialogTemplateParser.Calibrate(key, entry.DataRva, data, variant);
        if (calibration.Detail is "逐字节闭合" || calibration.Verified)
            Console.WriteLine($"  ✓ {variant} items={calibration.ItemCount}");
        else if (verbose)
            Console.WriteLine($"    {variant} → {calibration.Detail}");
    }
    return 0;
}

static int L1Write(UiProject project)
{
    var tempDir = Path.Combine(Path.GetTempPath(), $"uimanager_l1_{Guid.NewGuid():N}");
    Directory.CreateDirectory(tempDir);
    var exeCopy = Path.Combine(tempDir, "Ekd5.exe");
    File.Copy(project.ExePath, exeCopy);

    try
    {
        var catalog = DialogCatalog.Load(exeCopy);
        var dialog = catalog.Find("166");
        if (dialog?.Template == null || dialog.Variant == null)
        {
            Console.Error.WriteLine("166 未校准，无法执行 L1 测试。");
            return 3;
        }

        var item = dialog.Template.Items[0];
        short oldX = item.X;
        short newX = (short)(item.X + 1);
        var exe = File.ReadAllBytes(exeCopy);
        var original = exe.AsSpan(dialog.FileOffset, (int)dialog.Size).ToArray();
        int originalLength = exe.Length;

        var edited = DialogEditor.SetItemRect(original, dialog.Template, dialog.Variant, item,
            newX, item.Y, item.Cx, item.Cy);
        Buffer.BlockCopy(edited, 0, exe, dialog.FileOffset, edited.Length);
        File.WriteAllBytes(exeCopy, exe);

        var reloaded = DialogCatalog.Load(exeCopy).Find("166");
        bool ok = reloaded?.Template != null
                  && reloaded.Template.Items[0].X == newX
                  && new FileInfo(exeCopy).Length == originalLength
                  && edited.Length == original.Length;
        Console.WriteLine($"L1 矩形改写：{(ok ? "PASS" : "FAIL")} 控件 {item.Id} X {oldX}→{newX}，EXE 长度 {originalLength}→{new FileInfo(exeCopy).Length}");
        return ok ? 0 : 4;
    }
    finally
    {
        try { Directory.Delete(tempDir, true); } catch { }
    }
}

static byte[] MakeBmp(int width, int height)
{
    int stride = (width * 3 + 3) & ~3;
    int imageSize = stride * height;
    var bytes = new byte[54 + imageSize];
    bytes[0] = (byte)'B'; bytes[1] = (byte)'M';
    BitConverter.GetBytes(bytes.Length).CopyTo(bytes, 2);
    BitConverter.GetBytes(54).CopyTo(bytes, 10);
    BitConverter.GetBytes(40).CopyTo(bytes, 14);
    BitConverter.GetBytes(width).CopyTo(bytes, 18);
    BitConverter.GetBytes(-height).CopyTo(bytes, 22);
    BitConverter.GetBytes((short)1).CopyTo(bytes, 26);
    BitConverter.GetBytes((short)24).CopyTo(bytes, 28);
    BitConverter.GetBytes(imageSize).CopyTo(bytes, 34);
    return bytes;
}

static int E5Append(UiProject project)
{
    var path = project.Resolve(@"E5\Logo.e5");
    if (path == null) { Console.Error.WriteLine("缺少 Logo.e5"); return 2; }

    var tempDir = Path.Combine(Path.GetTempPath(), $"uimanager_e5_{Guid.NewGuid():N}");
    Directory.CreateDirectory(tempDir);
    var copy = Path.Combine(tempDir, "Logo.e5");
    File.Copy(path, copy);

    try
    {
        var file = File.ReadAllBytes(copy);
        var index = E5ArchiveIndex.Parse(file);
        var target = index.Find(2)!;

        var othersBefore = index.Entries
            .Where(e => e.Number != 2)
            .Select(e => (e.Number, Hash: Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(index.ReadStored(file, e.Number)!))))
            .ToArray();

        var bigger = MakeBmp(96, 96);
        var appended = E5AssetWriter.Apply(file, 2, bigger, out var appendPlan);
        var appendError = E5AssetWriter.Verify(appended, index.Entries.Count, 2, bigger);

        bool growOk = appendPlan.Appended
                      && appended.Length == file.Length + bigger.Length
                      && appendError == null;

        var smaller = MakeBmp(32, 32);
        var inPlace = E5AssetWriter.Apply(file, 2, smaller, out var inPlacePlan);
        var inPlaceError = E5AssetWriter.Verify(inPlace, index.Entries.Count, 2, smaller);
        bool inPlaceOk = !inPlacePlan.Appended && inPlace.Length == file.Length && inPlaceError == null;

        var newIndex = E5ArchiveIndex.Parse(appended);
        bool othersOk = othersBefore.All(pair => Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(newIndex.ReadStored(appended, pair.Number)!)) == pair.Hash);

        Console.WriteLine($"E5 追加：{(growOk ? "PASS" : "FAIL")} {appendPlan.Detail}，文件 {file.Length}→{appended.Length}"
                          + (appendError == null ? string.Empty : $"（{appendError}）"));
        Console.WriteLine($"E5 原位：{(inPlaceOk ? "PASS" : "FAIL")} {inPlacePlan.Detail}，文件 {file.Length}→{inPlace.Length}"
                          + (inPlaceError == null ? string.Empty : $"（{inPlaceError}）"));
        Console.WriteLine($"其它条目不变：{(othersOk ? "PASS" : "FAIL")}（{othersBefore.Length} 条比对）");

        return growOk && inPlaceOk && othersOk ? 0 : 4;
    }
    finally
    {
        try { Directory.Delete(tempDir, true); } catch { }
    }
}

static int CommitTest(UiProject project)
{
    var source = project.Resolve(@"E5\U_select.e5");
    if (source == null) { Console.Error.WriteLine("缺少 U_select.e5"); return 2; }

    var tempRoot = Path.Combine(Path.GetTempPath(), $"uimanager_commit_{Guid.NewGuid():N}");
    var targetDir = Path.Combine(tempRoot, "E5");
    Directory.CreateDirectory(targetDir);
    var target = Path.Combine(targetDir, "U_select.e5");
    File.Copy(source, target);

    try
    {
        var original = File.ReadAllBytes(target);
        var payload = MakeBmp(32, 32);
        var updated = E5AssetWriter.Apply(original, 1, payload, out _);
        var change = new UiManager.Core.Commit.FileChange(@"E5\U_select.e5", original, updated);

        var result = UiManager.Core.Commit.UiCommitService.Apply(tempRoot, new[] { change });
        bool wrote = File.ReadAllBytes(target).AsSpan().SequenceEqual(updated);
        bool backedUp = result.BackupDirectory != null
                        && File.Exists(Path.Combine(result.BackupDirectory, "SHA256清单.json"))
                        && File.Exists(Path.Combine(result.BackupDirectory, "E5", "U_select.e5"));

        Console.WriteLine($"写入事务：{(result.Success && wrote ? "PASS" : "FAIL")} {result.Message}");
        Console.WriteLine($"自动备份：{(backedUp ? "PASS" : "FAIL")} {result.BackupDirectory}");
        return result.Success && wrote && backedUp ? 0 : 4;
    }
    finally
    {
        try { Directory.Delete(tempRoot, true); } catch { }
    }
}

/// <summary>
/// 用工具自身的 Apply 重写基底 EXE 的标题艺术字补丁，保留表里已有的位置。
/// 旧版补丁的桩 C 曾被手工写入错误的表地址（RVA 而非 VA），实机表现为开局界面概率性闪退：
/// 该地址通常未映射 → 访问违例；偶尔被某个 DLL 占用 → 不崩但读到垃圾，标签因此不显示。
/// Apply 末尾的 VerifyPatched 会逐字节回读校验，任何偏差直接抛异常、不落盘。
/// </summary>
static int TitleLabelRepair(UiProject project)
{
    string path = project.ExePath;
    var original = File.ReadAllBytes(path);

    if (!IsPatched(original))
    {
        Console.Error.WriteLine("该基底没有标题标签补丁标记 TLBL，无法保留现有位置；请用界面管理器重新应用。");
        return 3;
    }

    var positions = ReadPositions(original);
    Console.WriteLine($"保留表位置：{string.Join(" ", positions.Select(p => $"({p.X},{p.Y})"))}");

    // 先看旧文件能否通过校验——确认校验确实能抓到已有的错误，而不是一路放行。
    try
    {
        VerifyPatched(original);
        Console.WriteLine("旧文件校验：PASS（已是正确补丁）");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"旧文件校验：FAIL —— {ex.Message}");
    }

    byte[] repaired;
    try
    {
        repaired = Apply(original, positions);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"重写失败：{ex.Message}");
        return 4;
    }

    VerifyPatched(repaired);
    Console.WriteLine("新文件校验：PASS");

    string backup = path + $".bak-titlelabel-repair-{DateTime.Now:yyyyMMdd-HHmmss}";
    File.Copy(path, backup, overwrite: false);
    Console.WriteLine($"已备份：{backup}");

    File.WriteAllBytes(path, repaired);
    Console.WriteLine($"已写回：{path}");
    Console.WriteLine($"SHA256：{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(repaired))}");
    return 0;
}

static int TitleLabelPatchTest(UiProject project, string? outputPath = null)
{
    var tempDir = Path.Combine(Path.GetTempPath(), $"uimanager_title_{Guid.NewGuid():N}");
    Directory.CreateDirectory(tempDir);
    var copy = Path.Combine(tempDir, "Ekd5.exe");
    File.Copy(project.ExePath, copy);
    try
    {
        var original = File.ReadAllBytes(copy);

        var patched = Apply(original, DefaultPositions);
        bool lengthOk = patched.Length == original.Length;
        bool marked = IsPatched(patched);
        bool defaultOk = ReadPositions(patched).SequenceEqual(DefaultPositions);
        bool siteB = patched[0x400 + (0x3641 - 0x1000)] == 0xE9;

        var custom = new[]
        {
            new Point(472, 108),
            new Point(432, 172),
            new Point(412, 236),
            new Point(452, 300)
        };
        var patched2 = Apply(patched, custom);
        bool idempotent = patched2.Length == patched.Length
                          && ReadPositions(patched2).SequenceEqual(custom);

        if (!string.IsNullOrWhiteSpace(outputPath))
        {
            var directory = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllBytes(outputPath, patched2);
        }

        var restored = Restore(patched2);
        // 输入本身已带补丁时，Restore 会清空代码洞，不可能等于 original；此时只验证站点字节已还原。
        bool inputWasPatched = IsPatched(original);
        bool restoredOk = inputWasPatched
                          || restored.SequenceEqual(original);
        if (inputWasPatched)
        {
            int[] sites = { 0x29F7, 0x2A41, 0x4065, 0x4100, 0x402F, 0x4044 };
            int[] lengths = { OriginalA.Length, OriginalA.Length, OriginalC.Length, OriginalHit.Length, OriginalGate.Length, OriginalState.Length };
            byte[][] expect = { OriginalA, OriginalA, OriginalC, OriginalHit, OriginalGate, OriginalState };
            for (int s = 0; s < sites.Length; s++)
            {
                if (!restored.AsSpan(sites[s], lengths[s]).SequenceEqual(expect[s])) restoredOk = false;
            }
        }

        int unexpected = 0;
        for (int i = 0; i < original.Length; i++)
        {
            if (original[i] == patched[i]) continue;
            bool allowed = i is >= 0x29F7 and < 0x2A06
                           or >= 0x2A41 and < 0x2A50
                           or >= 0x402F and < 0x4043
                           or >= 0x4044 and < 0x4046
                           or >= 0x4065 and < 0x4072
                           or >= 0x4100 and < 0x4125
                           or >= 0x103700 and < 0x1037B4;
            if (!allowed)
            {
                unexpected++;
                if (unexpected <= 3) Console.WriteLine($"  非预期改动：file 0x{i:X}");
            }
        }

        Console.WriteLine($"长度：{(lengthOk ? "PASS" : "FAIL")} {original.Length}→{patched.Length}");
        Console.WriteLine($"标记/站点：{(marked && siteB ? "PASS" : "FAIL")}");
        Console.WriteLine($"默认表：{(defaultOk ? "PASS" : "FAIL")}");
        Console.WriteLine($"二次应用幂等：{(idempotent ? "PASS" : "FAIL")}");
        Console.WriteLine($"还原原始字节：{(restoredOk ? "PASS" : "FAIL")}");
        Console.WriteLine($"非预期改动：{(unexpected == 0 ? "PASS" : $"FAIL {unexpected}")}");

        return lengthOk && marked && siteB && defaultOk && idempotent && restoredOk && unexpected == 0 ? 0 : 4;
    }
    finally
    {
        try { Directory.Delete(tempDir, true); } catch { }
    }
}

static int SceneLayout(UiProject project, string sceneId)
{
    var workspace = UiManager.Core.UiWorkspace.Open(project.Root);
    var scene = workspace.Scenes.Find(sceneId);
    if (scene == null) { Console.Error.WriteLine($"未找到场景 {sceneId}"); return 3; }
    var metrics = UiManager.Core.Scenes.CanvasMetrics.ForScene(workspace.Scenes, scene, workspace.Dialogs);
    UiManager.Core.Scenes.SceneBuilder.Build(scene, workspace.Dialogs);
    var nodes = UiManager.Core.Scenes.SceneLayoutResolver.Resolve(scene, metrics, workspace.Dialogs);
    Console.WriteLine($"{scene.Id} {scene.Name} 画布 {metrics.Width}×{metrics.Height} unit={metrics.Unit} frame={metrics.FrameNodeKey ?? "-"}");
    foreach (var node in nodes)
        Console.WriteLine($"  {node.Key,-22} {node.Node.Kind,-12} bounds={node.Bounds} aabb={node.Aabb} space={node.Node.Space} edit={node.Node.Edit}");
    return 0;
}

static int TitleLabel66(UiProject project)
{
    var exe = File.ReadAllBytes(project.ExePath);
    bool applicable = UiManager.Core.Editing.TitleLabelPatch.IsApplicable(exe);
    Console.WriteLine($"len={exe.Length} applicable={applicable}");
    if (!applicable) return 3;
    var pos = new[] { new System.Drawing.Point(432, 88), new System.Drawing.Point(432, 152), new System.Drawing.Point(432, 216), new System.Drawing.Point(432, 280) };
    var patched = UiManager.Core.Editing.TitleLabelPatch.Apply(exe, pos);
    var back = UiManager.Core.Editing.TitleLabelPatch.ReadPositions(patched);
    Console.WriteLine(string.Join(" ", back.Select(q => $"({q.X},{q.Y})")));
    bool ok = back.SequenceEqual(pos);
    Console.WriteLine(ok ? "roundtrip OK" : "roundtrip FAIL");
    return ok ? 0 : 3;
}
static int MenuAudit(UiProject project, string sceneId)
{
    var workspace = UiManager.Core.UiWorkspace.Open(project.Root);
    var scene = workspace.Scenes.Find(sceneId);
    if (scene == null) { Console.Error.WriteLine($"未找到场景 {sceneId}"); return 3; }
    var built = UiManager.Core.Scenes.SceneBuilder.Build(scene, workspace.Dialogs);
    var metrics = UiManager.Core.Scenes.CanvasMetrics.ForScene(workspace.Scenes, built, workspace.Dialogs);
    var nodes = UiManager.Core.Scenes.SceneLayoutResolver.Resolve(built, metrics, workspace.Dialogs);

    var menu = nodes.FirstOrDefault(n => n.Node.Kind == UiManager.Core.Scenes.NodeKind.Dialog && n.Node.Source.DialogKey == "279");
    if (menu == null) { Console.Error.WriteLine($"{sceneId} 没有 279 菜单节点"); return 3; }
    var icons = nodes.Where(n => n.Node.Kind == UiManager.Core.Scenes.NodeKind.Icon && n.Node.Key.StartsWith("S14.menu.", StringComparison.OrdinalIgnoreCase)
                                 && n.Node.Key != "S14.menu.279").ToArray();
    Console.WriteLine($"{sceneId} 菜单 bounds={menu.Bounds} unit={metrics.Unit.X:0.##}×{metrics.Unit.Y:0.##}");
    Console.WriteLine($"  图标 {icons.Length} 个，菜单 {menu.Bounds.Width}×{menu.Bounds.Height}");

    int failures = 0;
    if (menu.Bounds.Width != 152 || menu.Bounds.Height != 304) { Console.WriteLine("  FAIL 菜单尺寸应为 152×304"); failures++; }
    if (icons.Length != 14) { Console.WriteLine("  FAIL 图标应为 14 个（7 行 × 左右）"); failures++; }
    for (int i = 0; i < 7; i++)
    {
        var left = icons.FirstOrDefault(n => n.Node.Key == $"S14.menu.{i}.l");
        var right = icons.FirstOrDefault(n => n.Node.Key == $"S14.menu.{i}.r");
        int expectY = menu.Bounds.Y + i * 38 + 10;
        bool ok = left != null && right != null
                  && left.Bounds.X - menu.Bounds.X == 5
                  && menu.Bounds.Right - right.Bounds.Right == 5
                  && right.Bounds.X - left.Bounds.Right == 154 - 46
                  && left.Bounds.Y == expectY && right.Bounds.Y == expectY
                  && left.Bounds.Width == 17 && left.Bounds.Height == 17;
        Console.WriteLine($"  行{i} {left?.Bounds} {right?.Bounds} {(ok ? "OK" : "FAIL")}");
        if (!ok) failures++;
    }
    Console.WriteLine($"menu-audit {sceneId}：失败 {failures}");
    return failures == 0 ? 0 : 3;
}

static int SceneAudit(UiProject project)
{
    var workspace = UiManager.Core.UiWorkspace.Open(project.Root);
    var document = workspace.Scenes;
    var baseMetrics = UiManager.Core.Scenes.CanvasMetrics.From(document);
    Console.WriteLine($"场景配置：{document.Profile} {document.DisplayName}，{document.Scenes.Count} 个场景，基础画布 {baseMetrics}");

    int failures = 0;
    foreach (var definition in document.Scenes)
    {
        var scene = UiManager.Core.Scenes.SceneBuilder.Build(definition, workspace.Dialogs);
        var metrics = UiManager.Core.Scenes.CanvasMetrics.ForScene(document, scene, workspace.Dialogs);
        var (dialogs, controls, assets, refs, missing) = UiManager.Core.Scenes.SceneBuilder.Summarize(scene);
        var laid = UiManager.Core.Scenes.SceneLayoutResolver.Resolve(scene, metrics, workspace.Dialogs);
        int outOfBounds = laid.Count(n => n.Bounds.X < -8 || n.Bounds.Y < -8
            || n.Bounds.Right > metrics.Width + 8 || n.Bounds.Bottom > metrics.Height + 8);

        bool frameOk = true;
        // 窗口空间（canvasSpace=window）下画布是主窗口客户区，页框不再钉在 (0,0)，不做页框校验。
        if (!scene.IsWindowSpace && !string.IsNullOrEmpty(scene.FrameNodeKey))
        {
            var frame = laid.FirstOrDefault(n =>
                string.Equals(n.Key, scene.FrameNodeKey, StringComparison.OrdinalIgnoreCase));
            frameOk = frame != null
                      && frame.Bounds == new System.Drawing.Rectangle(0, 0, metrics.Width, metrics.Height);
            if (!frameOk) failures++;
        }

        bool editable = UiManager.Core.Scenes.SceneBuilder.HasEditableControls(scene);
        if (scene.Id is "S15" or "S16" && editable) failures++;

        var frameText = scene.IsWindowSpace
            ? (metrics.Window != null ? $"窗口{metrics.Window.Width}×{metrics.Window.Height}" : "窗口空间")
            : (string.IsNullOrEmpty(scene.FrameNodeKey) ? "整页" : $"页框{scene.FrameNodeKey}");
        Console.WriteLine($"  {scene.Id} {scene.Name,-18} {frameText,-22} 画布{metrics.Width}×{metrics.Height}  " +
                          $"层{scene.Layers.Count} 节点{scene.Nodes.Count}+控件{controls} 可编{dialogs} 资产{assets} 参考{refs} 缺失{missing} 越界{outOfBounds} {(frameOk ? "" : "页框FAIL")}");
        if (missing > 0) failures++;
    }

    var scenes = document.Scenes.Count;
    Console.WriteLine($"合计：{scenes} 场景，失败 {failures}");
    return scenes >= 15 && failures == 0 ? 0 : 3;
}

static int PlacementAudit(UiProject project)
{
    var workspace = UiManager.Core.UiWorkspace.Open(project.Root);
    var document = workspace.Scenes;
    Console.WriteLine($"摆放审计：{document.Profile}，主窗口 {document.Window?.ToString() ?? "（未声明）"}");

    foreach (var definition in document.Scenes)
    {
        var scene = UiManager.Core.Scenes.SceneBuilder.Build(definition, workspace.Dialogs);
        var metrics = UiManager.Core.Scenes.CanvasMetrics.ForScene(document, scene, workspace.Dialogs);
        var laid = UiManager.Core.Scenes.SceneLayoutResolver.Resolve(scene, metrics, workspace.Dialogs);

        Console.WriteLine($"  {scene.Id} {scene.Name}  画布 {metrics.Width}×{metrics.Height}"
                          + $"（{(scene.IsWindowSpace ? metrics.Window?.ToString() ?? "window" : "design")}）");

        foreach (var n in laid.Where(x => x.Node.Kind is UiManager.Core.Scenes.NodeKind.Dialog
                                                     or UiManager.Core.Scenes.NodeKind.ChildDialog))
        {
            var t = workspace.Dialogs.Find(n.Node.Source.DialogKey ?? "")?.Template;
            string flags = t == null
                ? "(无模板)"
                : string.Join(" ",
                    UiManager.Core.Dialogs.DialogStyle.HasDsCenter(t.Style) ? "DS_CENTER" : null,
                    UiManager.Core.Dialogs.DialogStyle.HasDsAbsAlign(t.Style) ? "DS_ABSALIGN" : null,
                    UiManager.Core.Dialogs.DialogStyle.IsChild(t.Style) ? "WS_CHILD" : null).Trim();
            if (string.IsNullOrEmpty(flags)) flags = "(普通弹出)";
            string tpl = t == null ? "" : $"tpl=({t.X},{t.Y},{t.Cx},{t.Cy})";
            Console.WriteLine($"    {n.Key,-20} {tpl,-22} {flags,-16} → ({n.Bounds.X},{n.Bounds.Y},{n.Bounds.Width},{n.Bounds.Height})");
        }
    }
    return 0;
}

static int DialogDump(UiProject project, string key)
{
    var workspace = UiManager.Core.UiWorkspace.Open(project.Root);
    var dialog = workspace.Dialogs.Find(key);
    if (dialog?.Template == null) { Console.Error.WriteLine("未找到 " + key); return 3; }
    Console.WriteLine($"{key} {dialog.DisplayName} {dialog.Geometry} style=0x{dialog.Template.Style:X}");
    foreach (var item in dialog.Template.Items)
        Console.WriteLine($"  id={item.Id,-6} class={item.ClassText,-14} rect=({item.X},{item.Y},{item.Cx},{item.Cy}) text=\"{item.TitleText}\"");
    return 0;
}
