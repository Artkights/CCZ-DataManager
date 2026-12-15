using UiManager.Core.Binary;

namespace UiManager.Engine;

public static class EngineScanCommand
{
    public static int Run(string exePath, string outputPath, string profile)
    {
        if (!PeImage.TryLoad(exePath, out var image, out var error) || image == null)
        {
            Console.Error.WriteLine($"PE 读取失败：{error}");
            return 2;
        }

        var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(exePath)));
        var document = Hints.HintDocumentBuilder.Build(image, profile, sha);
        File.WriteAllText(outputPath, document.ToJson());
        Console.WriteLine($"engine-scan：hints {document.Hints.Count}，unresolved {document.Unresolved.Count} → {outputPath}");
        foreach (var hint in document.Hints)
            Console.WriteLine($"  {hint.Id} {hint.Rect.X},{hint.Rect.Y},{hint.Rect.Cx},{hint.Rect.Cy} [{hint.Confidence}]");
        foreach (var item in document.Unresolved)
            Console.WriteLine($"  ✗ {item.Id}：{item.Reason}");
        return document.Hints.Count > 0 ? 0 : 3;
    }
}
