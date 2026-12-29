using System.Windows.Forms;

namespace DataManager.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationBootstrap.Initialize();
        Application.ApplicationExit += (_, _) =>
        {
            ImageManager.Core.ImagePreviewService.Shared.Dispose();
            ImageManager.Core.ImageResourceCoordinator.Shared.Dispose();
        };
        if (args.Length > 0 && args[0].Equals("--verify-bundle", StringComparison.OrdinalIgnoreCase))
            return BundleVerification.Run(args);
        if (args.Length > 0 && args[0].Equals("--verify-resources", StringComparison.OrdinalIgnoreCase))
            return BundleVerification.Run(args, resourcesOnly: true);
        if (args.Length > 0 && args[0].Equals("--verify-extend", StringComparison.OrdinalIgnoreCase))
            return ExtendBundleVerification.Run(args);
        if (args.Length > 0 && args[0].Equals("--verify-update", StringComparison.OrdinalIgnoreCase))
            return UpdateCli.Verify();
        if (args.Length > 0 && args[0].Equals("--check-update", StringComparison.OrdinalIgnoreCase))
            return UpdateCli.Check(args);
        Application.Run(new MainForm());
        return 0;
    }
}
