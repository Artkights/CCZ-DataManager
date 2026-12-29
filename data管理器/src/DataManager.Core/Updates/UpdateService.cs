using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace DataManager.Core.Updates;

/// <summary>
/// 基于 GitHub Releases 的轻量更新器：检查最新版本、按通道选择附件、下载并做 SHA256 校验。
/// 纯逻辑，无 UI 依赖，可在 CLI/测试里直接调用。
/// </summary>
public static class UpdateService
{
    public const string DefaultRepository = "Artkights/CCZ-DataManager";

    /// <summary>稳定清单附件名；存在时优先按其声明选择资产。</summary>
    public const string ManifestAssetName = "update-manifest.json";

    /// <summary>判定自含包的可执行文件体积阈值（40 MiB）。</summary>
    private const long SelfContainedThresholdBytes = 40L * 1024 * 1024;

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CCZ-DataManager-Updater/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    /// <summary>按体积判定当前变体；overrideChannel 非空时优先采用手动指定。</summary>
    public static UpdateChannel DetectChannel(long executableSizeBytes, string? overrideChannel)
    {
        if (!string.IsNullOrWhiteSpace(overrideChannel))
        {
            if (overrideChannel.Equals("self", StringComparison.OrdinalIgnoreCase) ||
                overrideChannel.Equals("self-contained", StringComparison.OrdinalIgnoreCase) ||
                overrideChannel.Equals("selfcontained", StringComparison.OrdinalIgnoreCase))
                return UpdateChannel.SelfContained;
            if (overrideChannel.Equals("framework", StringComparison.OrdinalIgnoreCase) ||
                overrideChannel.Equals("framework-dependent", StringComparison.OrdinalIgnoreCase) ||
                overrideChannel.Equals("frameworkdependent", StringComparison.OrdinalIgnoreCase))
                return UpdateChannel.FrameworkDependent;
        }
        return executableSizeBytes >= SelfContainedThresholdBytes ? UpdateChannel.SelfContained : UpdateChannel.FrameworkDependent;
    }

    /// <summary>去除前缀 v、'+' 之后的构建元数据，得到纯版本串。</summary>
    public static string NormalizeVersion(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "0.0.0.0";
        var value = raw.Trim();
        var plus = value.IndexOf('+');
        if (plus >= 0) value = value[..plus];
        if (value.StartsWith("v", StringComparison.OrdinalIgnoreCase)) value = value[1..];
        return value.Trim();
    }

    /// <summary>版本数值比较：latest 严格大于 current 才视为有更新（不降级）。</summary>
    public static bool IsNewer(string? latest, string? current)
        => TryParse(latest, out var l) && TryParse(current, out var c) && l > c;

    private static bool TryParse(string? value, out Version version)
    {
        if (!string.IsNullOrWhiteSpace(value) && Version.TryParse(NormalizeVersion(value), out var parsed) && parsed != null)
        {
            version = parsed;
            return true;
        }
        version = new Version(0, 0, 0, 0);
        return false;
    }

    /// <summary>从发布资产中按通道挑选可执行文件；兼容新旧两套命名。</summary>
    public static UpdateAsset? ResolveAsset(UpdateRelease release, UpdateChannel channel)
    {
        static bool Ends(string name, string suffix) => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
        static bool Has(string name, string token) => name.Contains(token, StringComparison.OrdinalIgnoreCase);

        var executables = release.Assets
            .Where(a => Ends(a.Name, ".exe") && !Has(a.Name, "license") && !Has(a.Name, "notice"))
            .ToList();
        if (executables.Count == 0) return null;

        if (channel == UpdateChannel.SelfContained)
        {
            return executables.FirstOrDefault(a => Has(a.Name, "self-contained") || Has(a.Name, "selfcontained") || Has(a.Name, "self_contained"))
                ?? executables.FirstOrDefault(a => !Has(a.Name, "framework"))
                ?? executables[0];
        }
        return executables.FirstOrDefault(a => Has(a.Name, "framework-dependent") || Has(a.Name, "frameworkdependent") || Has(a.Name, "framework"))
            ?? executables.FirstOrDefault(a => !Has(a.Name, "self"))
            ?? executables[0];
    }

    /// <summary>查询 GitHub 最新 Release，并与当前版本比较。</summary>
    public static async Task<UpdateCheckResult> CheckAsync(
        string currentVersion, UpdateChannel channel, CancellationToken cancellationToken = default)
    {
        var current = NormalizeVersion(currentVersion);
        try
        {
            using var response = await Http.GetAsync(
                $"https://api.github.com/repos/{DefaultRepository}/releases/latest", cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return UpdateCheckResult.Failed(current, channel, $"更新服务器返回 {(int)response.StatusCode} {response.ReasonPhrase}。");

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = document.RootElement;

            var tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? string.Empty : string.Empty;
            var latest = NormalizeVersion(tag);
            var name = root.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? string.Empty : string.Empty;
            var body = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() ?? string.Empty : string.Empty;
            DateTimeOffset? published = null;
            if (root.TryGetProperty("published_at", out var pubEl) && pubEl.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(pubEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var pub))
                published = pub;

            var assets = new List<UpdateAsset>();
            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in assetsEl.EnumerateArray())
                {
                    var assetName = item.TryGetProperty("name", out var an) ? an.GetString() ?? string.Empty : string.Empty;
                    if (string.IsNullOrEmpty(assetName)) continue;
                    var size = item.TryGetProperty("size", out var szEl) && szEl.TryGetInt64(out var sz) ? sz : 0L;
                    string? sha = null;
                    if (item.TryGetProperty("digest", out var dEl) && dEl.ValueKind == JsonValueKind.String)
                    {
                        var digest = dEl.GetString();
                        if (!string.IsNullOrWhiteSpace(digest))
                        {
                            var colon = digest.IndexOf(':');
                            sha = colon >= 0 ? digest[(colon + 1)..] : digest;
                        }
                    }
                    var url = item.TryGetProperty("browser_download_url", out var uEl) ? uEl.GetString() ?? string.Empty : string.Empty;
                    assets.Add(new UpdateAsset(assetName, size, sha, url));
                }
            }

            var release = new UpdateRelease(latest, tag, name, body, published, assets);
            var manifestAsset = assets.FirstOrDefault(a => a.Name.Equals(ManifestAssetName, StringComparison.OrdinalIgnoreCase));
            if (manifestAsset != null &&
                await TryBuildManifestReleaseAsync(release, manifestAsset, cancellationToken).ConfigureAwait(false) is { } manifestRelease)
                release = manifestRelease;

            var asset = ResolveAsset(release, channel);
            var available = IsNewer(release.Version, current);
            var message = !available
                ? $"已是最新版本（当前 {current}，最新 {release.Version}）。"
                : asset == null
                    ? $"发现新版本 {release.Version}，但未提供适配当前通道的安装包。"
                    : $"发现新版本 {release.Version}（当前 {current}）。";
            return new UpdateCheckResult(true, current, release.Version, available, channel, asset, release, message, null);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return UpdateCheckResult.Failed(current, channel, "无法连接更新服务器：" + ex.Message);
        }
    }

    /// <summary>若发布带稳定清单，则按清单声明的版本/文件/哈希构建修正后的发布；失败返回 null 回退。</summary>
    private static async Task<UpdateRelease?> TryBuildManifestReleaseAsync(
        UpdateRelease release, UpdateAsset manifestAsset, CancellationToken cancellationToken)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(manifestAsset.Url)) return null;
            var json = await Http.GetStringAsync(manifestAsset.Url, cancellationToken).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var version = release.Version;
            if (root.TryGetProperty("version", out var vEl) && vEl.GetString() is { Length: > 0 } manifestVersion)
                version = NormalizeVersion(manifestVersion);
            if (!root.TryGetProperty("assets", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return release with { Version = version };

            var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in arr.EnumerateArray())
            {
                var file = item.TryGetProperty("file", out var fEl) ? fEl.GetString() ?? string.Empty : string.Empty;
                if (string.IsNullOrWhiteSpace(file)) continue;
                if (item.TryGetProperty("sha256", out var sEl) && sEl.GetString() is { Length: > 0 } sha)
                    overrides[file] = sha;
            }
            if (overrides.Count == 0) return release with { Version = version };

            var assets = new List<UpdateAsset>(release.Assets.Count);
            foreach (var asset in release.Assets)
                assets.Add(overrides.TryGetValue(asset.Name, out var sha) ? asset with { Sha256 = sha } : asset);
            return release with { Version = version, Assets = assets };
        }
        catch { return null; /* 清单解析失败不影响直接解析发布资产 */ }
    }

    /// <summary>下载更新包到目标路径，边下边算 SHA256；若资产带哈希则校验，不一致抛 InvalidDataException。</summary>
    public static async Task<string> DownloadAsync(
        UpdateAsset asset, string destinationPath, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(asset.Url)) throw new InvalidOperationException("更新地址为空。");
        var directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        using var response = await Http.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? asset.Size;
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var target = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        using var hasher = SHA256.Create();
        var buffer = new byte[81920];
        long written = 0;
        int read;
        while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            hasher.TransformBlock(buffer, 0, read, null, 0);
            written += read;
            if (total > 0) progress?.Report(Math.Min(1d, (double)written / total));
        }
        hasher.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        var actual = Convert.ToHexString(hasher.Hash!).ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(asset.Sha256) &&
            !actual.Equals(asset.Sha256.Trim().ToLowerInvariant(), StringComparison.Ordinal))
        {
            try { File.Delete(destinationPath); } catch { /* 清理失败忽略 */ }
            throw new InvalidDataException($"更新包校验失败（期望 {asset.Sha256}，实际 {actual}）。");
        }
        progress?.Report(1d);
        return destinationPath;
    }
}
