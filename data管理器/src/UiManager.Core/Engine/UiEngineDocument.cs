using System.Text.Json;
using System.Text.Json.Serialization;

namespace UiManager.Core.Engine;

/// <summary>
/// 引擎运行时事实文档（config/ui-engine/runtime-*.json）：
/// 每个对话框模板的创建点、DlgProc、模态性、几何（DLU）与证据地址。
/// 由 UiManager.Engine 的静态反汇编生成，界面管理器只读消费。
/// </summary>
public sealed class UiEngineDocument
{
    public int SchemaVersion { get; set; } = 1;
    public string Profile { get; set; } = "";
    public string ExePath { get; set; } = "";
    public string ExeSha256 { get; set; } = "";
    public string BaselineSha256 { get; set; } = "";
    public bool ExePatched { get; set; }
    public long ExeLength { get; set; }
    public string ScannerVersion { get; set; } = "ui-engine-runtime/1";
    public string GeneratedAt { get; set; } = "";
    public List<UiDialogRuntime> Dialogs { get; set; } = new();
    public List<UiEngineUnresolved> Unresolved { get; set; } = new();

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static UiEngineDocument Parse(string json) =>
        JsonSerializer.Deserialize<UiEngineDocument>(json, JsonOptions)
        ?? throw new InvalidDataException("ui-engine JSON 解析为空。");

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public UiDialogRuntime? Find(string key) =>
        Dialogs.FirstOrDefault(d => string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase));
}

public sealed class UiDialogRuntime
{
    public string Key { get; set; } = "";
    public int? Id { get; set; }
    public string? Name { get; set; }
    public string DisplayName { get; set; } = "";
    public bool TemplateVerified { get; set; }
    public string? TemplateDetail { get; set; }

    /// <summary>模板几何（DLU）。</summary>
    public int X { get; set; }
    public int Y { get; set; }
    public int Cx { get; set; }
    public int Cy { get; set; }
    public bool DsCenter { get; set; }
    public int ControlCount { get; set; }

    public List<UiDialogInvocation> Invocations { get; set; } = new();

    public string? PrimaryDlgProcVa =>
        Invocations.Select(i => i.DlgProcVa).FirstOrDefault(v => !string.IsNullOrEmpty(v));

    public bool AnyModal => Invocations.Any(i => i.Modal);
    public bool AnyModeless => Invocations.Any(i => !i.Modal);
}

public sealed class UiDialogInvocation
{
    public string Api { get; set; } = "";
    public bool Modal { get; set; }
    public string SiteRva { get; set; } = "";
    public string HostFunction { get; set; } = "";
    public string? DlgProcVa { get; set; }
    public string? ParentVa { get; set; }
    public string? InitParam { get; set; }

    /// <summary>direct = 创建点直接带模板 ID；caller-walk = 上一层调用者传入；reachability = 可达性关联。</summary>
    public string Resolution { get; set; } = "";
    public List<string> Evidence { get; set; } = new();
    public List<string> RawArgs { get; set; } = new();
}

public sealed class UiEngineUnresolved
{
    public string Id { get; set; } = "";
    public string Reason { get; set; } = "";
    public List<string> Attempts { get; set; } = new();
}
