using System.Drawing;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UiManager.Core.Hints;

public enum HintKind { Hit, Text, Visual }

public enum HintConfidence { Verified, Derived, Guess }

public sealed class HintRect
{
    public string Space { get; set; } = "scene";
    public int X { get; set; }
    public int Y { get; set; }
    public int Cx { get; set; }
    public int Cy { get; set; }
    public string? Anchor { get; set; }

    public Rectangle ToRectangle() => new(X, Y, Cx, Cy);
}

public sealed class HintEvidence
{
    public List<string> Addresses { get; set; } = new();
    public string? Bytes { get; set; }
    public List<string> CallChain { get; set; } = new();
    public string? Screenshot { get; set; }
    public string? Notes { get; set; }
}

public sealed class HintBinding
{
    public string? File { get; set; }
    public int? Index { get; set; }
    public string? DialogKey { get; set; }
}

public sealed class UiHint
{
    public string Id { get; set; } = "";
    public string Scene { get; set; } = "";
    public HintKind Kind { get; set; }
    public HintRect Rect { get; set; } = new();
    public string Label { get; set; } = "";
    public HintConfidence Confidence { get; set; }
    public HintEvidence Evidence { get; set; } = new();
    public HintBinding Bindings { get; set; } = new();
}

public sealed class UiHintUnresolved
{
    public string Id { get; set; } = "";
    public string Scene { get; set; } = "";
    public HintKind Kind { get; set; }
    public string Reason { get; set; } = "";
    public List<string> Attempts { get; set; } = new();
    public string? Suggestion { get; set; }
}

public sealed class UiHintDocument
{
    public int SchemaVersion { get; set; } = 1;
    public string Profile { get; set; } = "";
    public string ExeSha256 { get; set; } = "";

    /// <summary>
    /// 允许的等价样本指纹。基底 EXE 会被补丁改写（当前含标题标签位置表 + 5 个函数级 hook +
    /// .rsrc 内嵌 CCZRNG02 框架元数据），但对话框模板资源区未被改动（已用独立解析器全量验证
    /// 40/40 控件数一致），因此这些变体对 hints 仍然有效。
    /// </summary>
    public List<string> AcceptedExeSha256 { get; set; } = new();

    /// <summary>补丁说明，供审计显示。</summary>
    public string? ExePatchNote { get; set; }

    public string ScannerVersion { get; set; } = "ui-engine-scan/1";
    public string GeneratedAt { get; set; } = "";
    public List<UiHint> Hints { get; set; } = new();
    public List<UiHintUnresolved> Unresolved { get; set; } = new();

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static UiHintDocument Parse(string json) =>
        JsonSerializer.Deserialize<UiHintDocument>(json, JsonOptions)
        ?? throw new InvalidDataException("hints JSON 解析为空。");

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
}

public sealed record HintValidationError(string HintId, string Message);

public static class UiHintValidator
{
    public static IReadOnlyList<HintValidationError> Validate(UiHintDocument document, string actualExeSha256,
        int canvasWidth, int canvasHeight)
    {
        var errors = new List<HintValidationError>();

        if (!string.IsNullOrEmpty(document.ExeSha256)
            && !string.Equals(document.ExeSha256, actualExeSha256, StringComparison.OrdinalIgnoreCase)
            && !document.AcceptedExeSha256.Any(s =>
                string.Equals(s, actualExeSha256, StringComparison.OrdinalIgnoreCase)))
            errors.Add(new HintValidationError("*",
                $"exeSha256 不匹配：hints={document.ExeSha256} 实际={actualExeSha256}"
                + "（若这是已知的补丁变体，请把它加进 acceptedExeSha256）。"));

        foreach (var hint in document.Hints)
        {
            if (string.IsNullOrWhiteSpace(hint.Id)) errors.Add(new("?", "hint 缺少 id。"));
            if (hint.Rect.Cx <= 0 || hint.Rect.Cy <= 0) errors.Add(new(hint.Id, "矩形为空。"));

            if (!string.Equals(hint.Rect.Space, "anchor-px", StringComparison.OrdinalIgnoreCase))
            {
                if (hint.Rect.X < 0 || hint.Rect.Y < 0
                    || hint.Rect.X + hint.Rect.Cx > canvasWidth || hint.Rect.Y + hint.Rect.Cy > canvasHeight)
                    errors.Add(new(hint.Id, "矩形越出画布。"));
            }
            else if (string.IsNullOrWhiteSpace(hint.Rect.Anchor))
            {
                errors.Add(new(hint.Id, "anchor-px 必须指定 anchor。"));
            }

            if (hint.Confidence == HintConfidence.Verified && hint.Evidence.Addresses.Count == 0
                && string.IsNullOrEmpty(hint.Evidence.Screenshot))
                errors.Add(new(hint.Id, "verified 缺少地址或截图证据。"));
        }

        return errors;
    }

    public static string Sha256OfFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
