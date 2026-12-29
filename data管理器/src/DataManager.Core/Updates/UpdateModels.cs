namespace DataManager.Core.Updates;

/// <summary>更新通道：框架依赖（体积小，需 .NET 8 桌面运行时）或自含（体积大，免运行时）。</summary>
public enum UpdateChannel
{
    FrameworkDependent,
    SelfContained
}

/// <summary>一个发布附件（GitHub Release asset）。</summary>
public sealed record UpdateAsset(string Name, long Size, string? Sha256, string Url);

/// <summary>一次 GitHub Release（或稳定清单）解析后的发布信息。</summary>
public sealed record UpdateRelease(
    string Version,
    string Tag,
    string Name,
    string Body,
    DateTimeOffset? PublishedAt,
    IReadOnlyList<UpdateAsset> Assets);

/// <summary>更新检查结果。</summary>
public sealed record UpdateCheckResult(
    bool CheckSucceeded,
    string CurrentVersion,
    string? LatestVersion,
    bool UpdateAvailable,
    UpdateChannel Channel,
    UpdateAsset? Asset,
    UpdateRelease? Release,
    string Message,
    string? Error)
{
    public static UpdateCheckResult Failed(string currentVersion, UpdateChannel channel, string error)
        => new(false, currentVersion, null, false, channel, null, null, error, error);
}
