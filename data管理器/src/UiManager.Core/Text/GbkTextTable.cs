using System.Text;

namespace UiManager.Core.Text;

public sealed record GbkString(int Offset, int ByteLength, string Text)
{
    public string OffsetText => $"0x{Offset:X}";
}

/// <summary>exe 内 GBK 字符串表（标题/菜单文本）的定位与等长改写。</summary>
public static class GbkTextTable
{
    public static byte[] Encode(string text) => GbkCodec.Encode(text);

    public static string Decode(ReadOnlySpan<byte> bytes) => GbkCodec.Decode(bytes.ToArray(), 0, bytes.Length);

    public static IReadOnlyList<GbkString> Find(byte[] data, string text, int start = 0, int end = -1)
    {
        var needle = Encode(text);
        if (needle.Length == 0) return Array.Empty<GbkString>();
        int limit = end < 0 || end > data.Length ? data.Length : end;
        var hits = new List<GbkString>();
        for (int i = Math.Max(0, start); i <= limit - needle.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < needle.Length; j++)
                if (data[i + j] != needle[j]) { match = false; break; }
            if (!match) continue;

            // 要求前后是可打印字符或 0，避免命中二进制噪声
            bool leftOk = i == 0 || data[i - 1] == 0 || data[i - 1] >= 0x20;
            bool rightOk = i + needle.Length >= data.Length
                || data[i + needle.Length] == 0
                || data[i + needle.Length] >= 0x20;
            if (leftOk && rightOk) hits.Add(new GbkString(i, needle.Length, text));
        }
        return hits;
    }

    /// <summary>扫描区间内的 GBK 文本串（以 00 结尾，长度 ≥2 字节）。</summary>
    public static IReadOnlyList<GbkString> Scan(byte[] data, int start, int end, int minBytes = 2)
    {
        int limit = Math.Min(end, data.Length);
        var result = new List<GbkString>();
        int i = Math.Max(0, start);
        while (i < limit)
        {
            if (data[i] == 0) { i++; continue; }
            int begin = i;
            while (i < limit && data[i] != 0 && IsPrintable(data[i])) i++;
            int length = i - begin;
            bool terminated = i < limit && data[i] == 0;
            if (terminated && length >= minBytes)
            {
                var raw = data.AsSpan(begin, length);
                result.Add(new GbkString(begin, length, Decode(raw)));
            }
            else if (!terminated)
            {
                // 跳过不可打印段
                while (i < limit && data[i] != 0) i++;
            }
        }
        return result;
    }

    private static bool IsPrintable(byte value) =>
        value >= 0x20 || value >= 0x80;

    /// <summary>等长改写（可用 00 截短），返回新 exe 字节。</summary>
    public static byte[] Replace(byte[] data, GbkString target, string newText)
    {
        var encoded = Encode(newText);
        if (encoded.Length > target.ByteLength)
            throw new InvalidOperationException(
                $"\"{newText}\" 需要 {encoded.Length} B，原槽位 {target.ByteLength} B；仅支持等长或更短（余位写 00）。");
        var output = data.ToArray();
        Buffer.BlockCopy(encoded, 0, output, target.Offset, encoded.Length);
        for (int i = encoded.Length; i < target.ByteLength; i++) output[target.Offset + i] = 0;
        return output;
    }
}
