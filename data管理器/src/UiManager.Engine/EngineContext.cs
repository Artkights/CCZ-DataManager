using UiManager.Core.Binary;
using UiManager.Engine.Disassembly;

namespace UiManager.Engine;

/// <summary>
/// 一次性构建全部静态分析产物：导入表、指令索引、函数边界、导入调用点、字符串表、xref。
/// 所有地址对外统一用 RVA；输入同时接受 VA（>= ImageBase 时自动换算）。
/// </summary>
public sealed class EngineContext
{
    private EngineContext(PeImage image, PeImportTable imports, InstructionIndex index, FunctionIndex functions,
        ImportIndex importIndex, StringIndex strings, XrefIndex xrefs)
    {
        Image = image;
        Imports = imports;
        Index = index;
        Functions = functions;
        ImportIndex = importIndex;
        Strings = strings;
        Xrefs = xrefs;
    }

    public PeImage Image { get; }
    public PeImportTable Imports { get; }
    public InstructionIndex Index { get; }
    public FunctionIndex Functions { get; }
    public ImportIndex ImportIndex { get; }
    public StringIndex Strings { get; }
    public XrefIndex Xrefs { get; }

    public static EngineContext Load(string exePath)
    {
        var image = PeImage.Load(exePath);
        var imports = PeImportTable.Parse(image);
        var index = InstructionIndex.Build(image);
        var functions = FunctionIndex.Build(index);
        var importIndex = ImportIndex.Build(index, imports);
        var strings = StringIndex.Build(image);
        var xrefs = XrefIndex.Build(index, imports, strings, functions);
        return new EngineContext(image, imports, index, functions, importIndex, strings, xrefs);
    }

    public ulong ParseAddress(string text)
    {
        string value = text.Trim();
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) value = value[2..];
        ulong parsed = Convert.ToUInt64(value, 16);
        return parsed >= Image.ImageBase ? parsed - Image.ImageBase : parsed;
    }

    public string DescribeFunction(ulong rva)
    {
        var function = Functions.Containing(rva);
        return function == null ? "(未知函数)" : function.Display;
    }
}
