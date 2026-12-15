namespace UiManager.Core.Commit;

/// <summary>把多份「以同一原始文件为基底」的改动合并成一份；区域重叠则报告冲突。</summary>
public static class ByteMerge
{
    public static bool TryMerge(byte[] original, IReadOnlyList<byte[]> variants,
        out byte[] merged, out string conflict)
    {
        merged = original.ToArray();
        conflict = string.Empty;
        if (variants.Count == 0) return true;
        if (variants.Count == 1)
        {
            merged = variants[0].ToArray();
            return true;
        }

        var regions = new List<(int Start, int End)>();
        foreach (var variant in variants)
        {
            if (variant.Length != original.Length)
            {
                conflict = "待合并的文件长度不一致（可能来自不同基底快照）。";
                return false;
            }

            int i = 0;
            while (i < original.Length)
            {
                if (variant[i] == original[i]) { i++; continue; }
                int start = i;
                while (i < original.Length && variant[i] != original[i]) i++;
                int end = i;

                foreach (var (s, e) in regions)
                {
                    if (start < e && s < end)
                    {
                        conflict = $"改动区域重叠：0x{start:X}–0x{end:X} 与 0x{s:X}–0x{e:X}。请先保存其中一页。";
                        return false;
                    }
                }

                Buffer.BlockCopy(variant, start, merged, start, end - start);
                regions.Add((start, end));
            }
        }

        return true;
    }
}
