using System.Text.Json;

namespace DataManager.Core.Updates;

/// <summary>
/// 更新检查的本地设置，落盘到 %LocalAppData%\DataManager\updater\settings.json。
/// 与既有 AppearanceRecovery 一致地使用 LocalApplicationData 目录。
/// </summary>
public sealed class UpdateSettings
{
    /// <summary>启动时是否自动检查更新。</summary>
    public bool AutoCheck { get; set; } = true;

    /// <summary>被用户「跳过此版本」的版本号；再次检查时不再提示该版本。</summary>
    public string? SkippedVersion { get; set; }

    /// <summary>通道覆盖：null 表示按运行中可执行文件体积自动识别；"framework" / "self" 手动指定。</summary>
    public string? ChannelOverride { get; set; }

    /// <summary>上次检查时间（UTC），用于降低请求频率。</summary>
    public DateTimeOffset? LastCheckUtc { get; set; }

    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };

    public static string BaseDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DataManager", "updater");

    public static string FilePath => Path.Combine(BaseDirectory, "settings.json");

    public static UpdateSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                var loaded = JsonSerializer.Deserialize<UpdateSettings>(json, SerializerOptions);
                if (loaded != null) return loaded;
            }
        }
        catch { /* 损坏或不可读时回退默认值，绝不影响主流程 */ }
        return new UpdateSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(BaseDirectory);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, SerializerOptions));
        }
        catch { /* 设置写失败不影响更新流程 */ }
    }

    public bool IsSkipped(string? version)
        => !string.IsNullOrWhiteSpace(version) &&
           string.Equals(UpdateService.NormalizeVersion(SkippedVersion ?? string.Empty), UpdateService.NormalizeVersion(version), StringComparison.Ordinal);
}
