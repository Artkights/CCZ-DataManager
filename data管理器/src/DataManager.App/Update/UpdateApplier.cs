using System.Diagnostics;
using System.Text;

namespace DataManager.App;

/// <summary>
/// 应用就地更新：生成一个等待当前进程退出、替换 exe 并重启的 PowerShell helper。
/// Windows 不允许覆盖正在运行的 exe，故用独立进程在退出后替换（与 Onova/Squirrel 同思路）。
/// </summary>
internal static class UpdateApplier
{
    public static bool TryApply(string newExePath, out string message)
    {
        message = string.Empty;
        var target = Environment.ProcessPath;
        if (string.IsNullOrEmpty(target) || !File.Exists(target))
        {
            message = "无法定位当前程序位置。";
            return false;
        }
        if (!File.Exists(newExePath))
        {
            message = "更新文件不存在，请重新检查更新。";
            return false;
        }
        if (!CanWrite(target))
        {
            message = "当前程序所在目录不可写，请将程序放到可写目录，或以管理员身份运行后再更新。";
            return false;
        }

        var scriptPath = Path.Combine(Path.GetTempPath(), "DataManager-update-" + Guid.NewGuid().ToString("N") + ".ps1");
        try
        {
            File.WriteAllText(scriptPath, HelperScript, new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            message = "无法写入更新脚本：" + ex.Message;
            return false;
        }

        var startInfo = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("Bypass");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(scriptPath);
        startInfo.ArgumentList.Add("-ProcessId");
        startInfo.ArgumentList.Add(Environment.ProcessId.ToString());
        startInfo.ArgumentList.Add("-NewExe");
        startInfo.ArgumentList.Add(newExePath);
        startInfo.ArgumentList.Add("-Target");
        startInfo.ArgumentList.Add(target);
        try
        {
            Process.Start(startInfo);
        }
        catch (Exception ex)
        {
            message = "无法启动更新进程：" + ex.Message;
            return false;
        }
        message = "更新程序已启动，正在重启以完成安装…";
        return true;
    }

    private static bool CanWrite(string path)
    {
        try
        {
            using var _ = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            return true;
        }
        catch { return false; }
    }

    private const string HelperScript =
        """
        param([int]$ProcessId,[string]$NewExe,[string]$Target)
        $ErrorActionPreference = 'SilentlyContinue'
        try { $p = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue; if ($p) { $p.WaitForExit(120000) } } catch {}
        Start-Sleep -Milliseconds 600
        $old = $Target + '.old'
        if (Test-Path -LiteralPath $old) { Remove-Item -LiteralPath $old -Force }
        if (Test-Path -LiteralPath $Target) { Move-Item -LiteralPath $Target -Destination $old -Force }
        Move-Item -LiteralPath $NewExe -Destination $Target -Force
        Start-Process -FilePath $Target
        Start-Sleep -Milliseconds 800
        if (Test-Path -LiteralPath $old) { Remove-Item -LiteralPath $old -Force }
        Remove-Item -LiteralPath $PSCommandPath -Force
        """;
}
