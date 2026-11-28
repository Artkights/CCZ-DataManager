using System.Buffers.Binary;

namespace RangeManager.App;

public enum IconFixMode { None, Restore, Key24, Index8 }

public sealed record IconFixReport(IconFixMode Mode, IReadOnlyList<int> Ids, IReadOnlyList<string> Messages);

/// <summary>
/// Repairs the three 48x48 UI bitmaps. Key24 keeps the 24bpp artwork and turns
/// the border-connected background into the game's RGB(247,0,255) key.
/// Index8 additionally converts to the native paletted format with index 0
/// reserved for transparency. Restore copies the original payloads from a
/// reference executable.
/// </summary>
public static class IconRepairService
{
    public static readonly int[] TargetIds = [341, 343, 344];

    public static byte[]? Apply(byte[] image, string? referencePath, IconFixMode mode,
        int tolerance, out IconFixReport? report, out string error)
    {
        report = null;
        error = "";
        if (mode == IconFixMode.None) return image;
        if (mode == IconFixMode.Restore)
        {
            if (referencePath == null || !File.Exists(referencePath))
            {
                error = "恢复原图标需要提供参考 EXE";
                return null;
            }
            return Restore(image, referencePath, out report, out error);
        }

        var messages = new List<string>();
        byte[] working = (byte[])image.Clone();
        foreach (int id in TargetIds)
        {
            var exe = new PeFile("Ekd5.exe", working);
            var info = ExeBitmapResource.Read(exe, id, out string readError);
            if (info == null)
            {
                error = readError;
                return null;
            }
            if (info.BitCount != 24)
            {
                messages.Add($"{id}: 已是 {info.BitCount}bpp，跳过");
                continue;
            }
            var mask = BuildBackgroundMask(working, info, tolerance, out int masked, out string maskError);
            if (mask == null)
            {
                error = $"{id}: {maskError}";
                return null;
            }
            byte[] dib = mode == IconFixMode.Key24
                ? BuildKeyed24(working, info, mask)
                : BuildIndexed8(working, info, mask);
            if (!ExeResourceWriter.TryReplaceInPlace(working, info.Entry, dib, out string writeError))
            {
                error = $"{id}: {writeError}";
                return null;
            }
            messages.Add($"{id}: {info.Width}x{info.Height} 24bpp -> " +
                         (mode == IconFixMode.Key24 ? "24bpp 洋红键" : "8bpp 调色板") +
                         $"，背景像素 {masked}");
        }
        report = new IconFixReport(mode, TargetIds, messages);
        return working;
    }

    private static byte[]? Restore(byte[] image, string referencePath,
        out IconFixReport? report, out string error)
    {
        report = null;
        error = "";
        var reference = new PeFile(referencePath);
        byte[] working = (byte[])image.Clone();
        var messages = new List<string>();
        foreach (int id in TargetIds)
        {
            byte[]? raw = ExeBitmapResource.ReadRaw(reference, id);
            if (raw == null || raw.Length < 40)
            {
                error = $"参考 EXE 缺少 RT_BITMAP {id}";
                return null;
            }
            var exe = new PeFile("Ekd5.exe", working);
            var entry = ExeBitmapResource.Find(exe, id);
            if (entry == null)
            {
                error = $"当前 EXE 缺少 RT_BITMAP {id}";
                return null;
            }
            if (!ExeResourceWriter.TryReplaceInPlace(working, entry, raw, out string writeError))
            {
                error = $"{id}: {writeError}";
                return null;
            }
            messages.Add($"{id}: 从参考恢复 {raw.Length} 字节");
        }
        report = new IconFixReport(IconFixMode.Restore, TargetIds, messages);
        return working;
    }

    /// <summary>Flood fill from the image border with a per-channel tolerance.</summary>
    private static bool[,]? BuildBackgroundMask(byte[] image, ExeBitmapInfo info,
        int tolerance, out int masked, out string error)
    {
        masked = 0;
        error = "";
        int width = info.Width, height = info.Height;
        var mask = new bool[height, width];
        var visited = new bool[height, width];
        var queue = new Queue<(int X, int Y)>();
        void Seed(int x, int y)
        {
            if (x < 0 || y < 0 || x >= width || y >= height || visited[y, x]) return;
            visited[y, x] = true;
            mask[y, x] = true;
            queue.Enqueue((x, y));
        }
        for (int x = 0; x < width; x++) { Seed(x, 0); Seed(x, height - 1); }
        for (int y = 0; y < height; y++) { Seed(0, y); Seed(width - 1, y); }

        int limit = (int)(width * height * 0.90);
        while (queue.Count != 0)
        {
            var (x, y) = queue.Dequeue();
            if (!ExeBitmapResource.TryGetPixel(image, info, x, y, out byte b0, out byte g0, out byte r0))
                continue;
            foreach (var (nx, ny) in new[] { (x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1) })
            {
                if (nx < 0 || ny < 0 || nx >= width || ny >= height || visited[ny, nx]) continue;
                if (!ExeBitmapResource.TryGetPixel(image, info, nx, ny, out byte b1, out byte g1, out byte r1))
                    continue;
                int delta = Math.Max(Math.Abs(b0 - b1), Math.Max(Math.Abs(g0 - g1), Math.Abs(r0 - r1)));
                if (delta > tolerance) continue;
                visited[ny, nx] = true;
                mask[ny, nx] = true;
                masked++;
                if (masked > limit)
                {
                    error = $"背景掩码覆盖超过 90% 像素（{masked}/{width * height}），容差过大或图像没有闭合边界";
                    return null;
                }
                queue.Enqueue((nx, ny));
            }
        }
        // Border seeds themselves are background; recount the final mask below.
        int count = 0;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            if (mask[y, x]) count++;
        masked = count;
        if (masked > limit)
        {
            error = $"背景掩码覆盖 {masked}/{width * height} 像素（超过 90%），容差过大或图像没有闭合边界";
            return null;
        }
        if (masked == 0)
        {
            error = "没有识别到边框连通背景";
            return null;
        }
        return mask;
    }

    private static byte[] BuildKeyed24(byte[] image, ExeBitmapInfo info, bool[,] mask)
    {
        int stride = info.Width * 3;
        var dib = new byte[40 + stride * info.Height];
        Array.Copy(image, info.Entry.DataFileOffset, dib, 0, 40);
        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(20), (uint)(stride * info.Height));
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(32), 0);
        for (int y = 0; y < info.Height; y++)
        {
            int row = info.Height - 1 - y;
            for (int x = 0; x < info.Width; x++)
            {
                int dst = 40 + row * stride + x * 3;
                if (mask[y, x])
                {
                    dib[dst] = IconCompatibilityProbe.KeyBlue;
                    dib[dst + 1] = IconCompatibilityProbe.KeyGreen;
                    dib[dst + 2] = IconCompatibilityProbe.KeyRed;
                }
                else
                {
                    ExeBitmapResource.TryGetPixel(image, info, x, y, out byte b, out byte g, out byte r);
                    dib[dst] = b;
                    dib[dst + 1] = g;
                    dib[dst + 2] = r;
                }
            }
        }
        return dib;
    }

    private static byte[] BuildIndexed8(byte[] image, ExeBitmapInfo info, bool[,] mask)
    {
        var palette = BuildPalette(image, info, mask);
        int stride = (info.Width + 3) / 4 * 4;
        var dib = new byte[40 + 1024 + stride * info.Height];
        Array.Copy(image, info.Entry.DataFileOffset, dib, 0, 40);
        BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(14), 8);
        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(20), (uint)(stride * info.Height));
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(32), 0);
        for (int i = 0; i < 256; i++)
        {
            var color = i < palette.Count ? palette[i] : (B: (byte)0, G: (byte)0, R: (byte)0);
            int at = 40 + i * 4;
            dib[at] = color.B;
            dib[at + 1] = color.G;
            dib[at + 2] = color.R;
            dib[at + 3] = 0;
        }
        int pixelBase = 40 + 1024;
        for (int y = 0; y < info.Height; y++)
        {
            int row = info.Height - 1 - y;
            int rowBase = pixelBase + row * stride;
            for (int x = 0; x < info.Width; x++)
            {
                if (mask[y, x])
                {
                    dib[rowBase + x] = 0;
                    continue;
                }
                ExeBitmapResource.TryGetPixel(image, info, x, y, out byte b, out byte g, out byte r);
                dib[rowBase + x] = (byte)Nearest(palette, b, g, r);
            }
        }
        return dib;
    }

    private static List<(byte B, byte G, byte R)> BuildPalette(byte[] image, ExeBitmapInfo info, bool[,] mask)
    {
        var counts = new Dictionary<int, int>();
        for (int y = 0; y < info.Height; y++)
        for (int x = 0; x < info.Width; x++)
        {
            if (mask[y, x]) continue;
            ExeBitmapResource.TryGetPixel(image, info, x, y, out byte b, out byte g, out byte r);
            int key = (r << 16) | (g << 8) | b;
            counts[key] = counts.TryGetValue(key, out int n) ? n + 1 : 1;
        }
        IEnumerable<(byte B, byte G, byte R)> colors;
        if (counts.Count <= 255)
        {
            colors = counts.OrderByDescending(pair => pair.Value)
                .Select(pair => ((byte)(pair.Key & 0xFF), (byte)((pair.Key >> 8) & 0xFF), (byte)((pair.Key >> 16) & 0xFF)));
        }
        else
        {
            var buckets = new Dictionary<int, (long B, long G, long R, int Count)>();
            foreach (var pair in counts)
            {
                byte b = (byte)(pair.Key & 0xFF), g = (byte)((pair.Key >> 8) & 0xFF), r = (byte)((pair.Key >> 16) & 0xFF);
                int key = ((r >> 4) << 8) | ((g >> 4) << 4) | (b >> 4);
                var sum = buckets.TryGetValue(key, out var old) ? old : default;
                buckets[key] = (sum.B + b * pair.Value, sum.G + g * pair.Value, sum.R + r * pair.Value,
                    sum.Count + pair.Value);
            }
            colors = buckets.Values.OrderByDescending(item => item.Count).Take(255)
                .Select(item => ((byte)(item.B / item.Count), (byte)(item.G / item.Count), (byte)(item.R / item.Count)));
        }
        var palette = new List<(byte B, byte G, byte R)>
        {
            (IconCompatibilityProbe.KeyBlue, IconCompatibilityProbe.KeyGreen, IconCompatibilityProbe.KeyRed)
        };
        palette.AddRange(colors);
        while (palette.Count < 256) palette.Add((0, 0, 0));
        return palette;
    }

    private static int Nearest(List<(byte B, byte G, byte R)> palette, byte b, byte g, byte r)
    {
        int best = 1;
        long bestDistance = long.MaxValue;
        for (int i = 1; i < palette.Count; i++)
        {
            long db = palette[i].B - b, dg = palette[i].G - g, dr = palette[i].R - r;
            long distance = db * db + dg * dg + dr * dr;
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            best = i;
        }
        return best;
    }
}
