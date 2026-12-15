using UiManager.Core.Assets;
using UiManager.Core.Dialogs;
using UiManager.Core.Engine;
using UiManager.Core.Scenes;
using UiManager.Core.Text;

namespace UiManager.Core;

/// <summary>一次打开的基底：素材目录 + 对话框目录 + 文本命中，供 UI 与验收共用。</summary>
public sealed class UiWorkspace
{
    private static readonly string[] MenuAnchors =
    {
        "读取", "保存", "环境设定", "武将一览", "持有道具一览", "结束游戏", "宝物图鉴", "结束回合", "撤退", "系统", "情报"
    };

    private static readonly string[] TitleAnchors = { "三国志曹操传", "三国志刘备传" };

    private UiWorkspace(string root, string version, byte[] exeBytes,
        IReadOnlyList<GbkString> titleHits, IReadOnlyList<GbkString> menuHits)
    {
        Project = UiProject.Open(root);
        Version = version;
        ExeBytes = exeBytes;
        TitleHits = titleHits;
        MenuHits = menuHits;
        Assets = UiAssetCatalog.Load(Project);
        EmbeddedAssets = EmbeddedAssetCatalog.Load(Project);
        Dialogs = DialogCatalog.Load(Project.ExePath);
        Scenes = UiSceneRegistry.TryLoad(Version) ?? UiSceneRegistry.Load("6.5");
    }

    public UiProject Project { get; }
    public string Root => Project.Root;
    public string Version { get; }
    public byte[] ExeBytes { get; }
    public IReadOnlyList<GbkString> TitleHits { get; }
    public IReadOnlyList<GbkString> MenuHits { get; }
    public UiAssetCatalog Assets { get; }
    public EmbeddedAssetCatalog EmbeddedAssets { get; }
    public DialogCatalog Dialogs { get; private set; }
    public UiSceneDocument Scenes { get; }

    /// <summary>丢弃未保存的对话框改动后重新解析（模板对象不可逆修改）。</summary>
    public void ReloadDialogs() => Dialogs = DialogCatalog.Load(Project.ExePath);

    /// <summary>写回 EXE/DLL 后重新读取内嵌资源（文件名 → 新字节）。</summary>
    public void ReloadEmbedded() => EmbeddedAssets.Reload(Project);

    public static UiWorkspace Open(string path)
    {
        var project = UiProject.Open(path);
        var dialogs = DialogCatalog.Load(project.ExePath);
        var version = UiEngineDiagnostics.DetectVersion(project, dialogs);
        var exe = File.ReadAllBytes(project.ExePath);

        var title = TitleAnchors
            .SelectMany(anchor => GbkTextTable.Find(exe, anchor))
            .OrderBy(hit => hit.Offset)
            .ToArray();

        var menu = MenuAnchors
            .SelectMany(anchor => GbkTextTable.Find(exe, anchor, 0x80000, 0x90000))
            .OrderBy(hit => hit.Offset)
            .ToArray();

        return new UiWorkspace(project.Root, version, exe, title, menu);
    }

    public string? AssetPath(string key) =>
        Assets.Groups.FirstOrDefault(g => string.Equals(g.Key, key, StringComparison.OrdinalIgnoreCase))?.FilePath;

    public string SummaryText =>
        $"{Version} · {Dialogs.Dialogs.Count} 对话框（{Dialogs.CoverageText}） · 段尾余量 {Dialogs.TailSlack} B";
}
