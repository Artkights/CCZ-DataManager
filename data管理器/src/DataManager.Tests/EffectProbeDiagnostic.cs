using DataManager.Core.Profiles;

namespace DataManager.Tests;

internal static class EffectProbeDiagnostic
{
    public static int Run(string path)
    {
        var layout = StrategyEffectClassProbe.Inspect(File.ReadAllBytes(path));
        Console.WriteLine($"VERIFIED={layout.Verified} MAX=0x{layout.MaximumClass:X2} OFFSET=0x{layout.Offset:X} FAMILY={layout.HandlerFamily}");
        Console.WriteLine(layout.Evidence);
        return layout.Verified ? 0 : 1;
    }
}