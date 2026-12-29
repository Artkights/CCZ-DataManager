using ImageManager.Core;

namespace ImageManager.App;

/// <summary>头像框素材位置与枚举。默认只使用工作区素材，不随发布包复制。</summary>
public sealed record PortraitFrameAssetInfo(string Path, string DisplayName);

public static class PortraitFrameAssetDirectory
{
    private static readonly string[] SupportedExtensions = [".png", ".bmp", ".jpg", ".jpeg", ".webp"];

    /// <summary>返回存在的素材目录：项目根 头像框、向上查找 老版游戏制作工具\头像框。</summary>
    public static IReadOnlyList<string> ResolveKnownDirectories(ProjectProfile project)
    {
        var directories = new List<string>();
        var projectFrames = Path.Combine(project.RootPath, "头像框");
        if (Directory.Exists(projectFrames)) directories.Add(projectFrames);

        for (var current = Directory.GetParent(Path.GetFullPath(project.RootPath)); current != null; current = current.Parent)
        {
            var candidate = Path.Combine(current.FullName, "老版游戏制作工具", "头像框");
            if (Directory.Exists(candidate))
            {
                directories.Add(candidate);
                break;
            }
        }
        return directories.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static IReadOnlyList<PortraitFrameAssetInfo> Enumerate(ProjectProfile project)
    {
        var result = new List<PortraitFrameAssetInfo>();
        foreach (var directory in ResolveKnownDirectories(project))
        {
            foreach (var path in Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly)
                         .Where(path => SupportedExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                         .OrderBy(path => Path.GetFileName(path), StringComparer.CurrentCultureIgnoreCase))
                result.Add(new PortraitFrameAssetInfo(path, Path.GetFileNameWithoutExtension(path)));
        }
        return result;
    }

    public static string ResolveInitialDirectory(ProjectProfile project)
        => ResolveKnownDirectories(project).FirstOrDefault() ?? project.RootPath;
}
