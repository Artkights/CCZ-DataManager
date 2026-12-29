using System.Windows.Forms;
using DataManager.Core.Updates;

namespace DataManager.App;

/// <summary>更新功能的命令行自检：--verify-update（离线逻辑校验）与 --check-update（联网查询）。</summary>
internal static class UpdateCli
{
    /// <summary>离线校验版本比较、通道判定与资产选择。</summary>
    public static int Verify()
    {
        var failures = new List<string>();
        void Check(bool ok, string message) { if (!ok) failures.Add(message); }
        try
        {
            Check(UpdateService.IsNewer("1.2026.1209.13", "1.2026.1115.1"), "日期版本应可数值比较");
            Check(!UpdateService.IsNewer("1.2026.1115.1", "1.2026.1216.1"), "当前更新时不得判为需要更新");
            Check(!UpdateService.IsNewer("1.2026.1115.1", "1.2026.1115.1"), "相同版本不应更新");
            Check(UpdateService.NormalizeVersion("v1.2026.1115.1+build") == "1.2026.1115.1", "版本规范化错误");
            Check(UpdateService.DetectChannel(16L * 1024 * 1024, null) == UpdateChannel.FrameworkDependent, "小体积应判为框架依赖");
            Check(UpdateService.DetectChannel(76L * 1024 * 1024, null) == UpdateChannel.SelfContained, "大体积应判为自含");
            Check(UpdateService.DetectChannel(76L * 1024 * 1024, "framework") == UpdateChannel.FrameworkDependent, "通道覆盖失效");

            var releaseNew = new UpdateRelease("1.2026.1115.1", "v1.2026.1115.1", string.Empty, string.Empty, null, new List<UpdateAsset>
            {
                new("data-manager-1.2026.1115.1-framework-dependent.exe", 16_000_000, "aa", "u1"),
                new("data-manager-1.2026.1115.1-self-contained.exe", 76_000_000, "bb", "u2"),
                new("LICENSE-Iced.txt", 1000, "cc", "u3"),
            });
            Check(UpdateService.ResolveAsset(releaseNew, UpdateChannel.FrameworkDependent)?.Name.Contains("framework-dependent") == true, "框架依赖资产选择错误");
            Check(UpdateService.ResolveAsset(releaseNew, UpdateChannel.SelfContained)?.Name.Contains("self-contained") == true, "自含资产选择错误");

            var releaseOld = new UpdateRelease("1.2026.1113.1", "v1.2026.1113.1", string.Empty, string.Empty, null, new List<UpdateAsset>
            {
                new("DataManager-1.2026.1113.1.exe", 16_000_000, "dd", "u1"),
                new("DataManager-1.2026.1113.1-win-x64.zip", 17_000_000, "ee", "u2"),
                new("SHA256SUMS.txt", 500, "ff", "u3"),
            });
            Check(UpdateService.ResolveAsset(releaseOld, UpdateChannel.FrameworkDependent)?.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true, "旧命名回退选择错误");

            if (failures.Count == 0)
            {
                Console.WriteLine("UPDATE_VERIFY_OK");
                return 0;
            }
            foreach (var failure in failures) Console.WriteLine("UPDATE_VERIFY_FAIL: " + failure);
            return 1;
        }
        catch (Exception ex)
        {
            Console.WriteLine("UPDATE_VERIFY_ERROR: " + ex);
            return 1;
        }
    }

    /// <summary>联网查询最新 Release 并打印结果。可选：--check-update [framework|self] 或 --check-update --size=字节数 [通道]。</summary>
    public static int Check(string[] args)
    {
        try
        {
            var current = Application.ProductVersion.Split('+')[0];
            long size = 0;
            string? overrideChannel = null;
            if (args.Length > 1 && args[1].StartsWith("--size=", StringComparison.Ordinal))
            {
                _ = long.TryParse(args[1][7..], out size);
                overrideChannel = args.Length > 2 ? args[2] : null;
            }
            else if (args.Length > 1)
            {
                overrideChannel = args[1];
            }
            if (overrideChannel == null && size == 0)
            {
                try { if (!string.IsNullOrEmpty(Environment.ProcessPath)) size = new FileInfo(Environment.ProcessPath).Length; } catch { }
            }

            var channel = UpdateService.DetectChannel(size, overrideChannel);
            var result = UpdateService.CheckAsync(current, channel, CancellationToken.None).GetAwaiter().GetResult();
            Console.WriteLine($"当前版本: {result.CurrentVersion}");
            Console.WriteLine($"通道: {(channel == UpdateChannel.SelfContained ? "self-contained" : "framework-dependent")}");
            Console.WriteLine($"最新版本: {result.LatestVersion ?? "(unknown)"}");
            Console.WriteLine($"是否更新: {result.UpdateAvailable}");
            Console.WriteLine($"资产: {result.Asset?.Name ?? "(none)"}");
            Console.WriteLine($"消息: {result.Message}");
            if (!result.CheckSucceeded) Console.WriteLine($"错误: {result.Error}");
            return result.CheckSucceeded ? 0 : 2;
        }
        catch (Exception ex)
        {
            Console.WriteLine("CHECK_UPDATE_ERROR: " + ex);
            return 1;
        }
    }
}
