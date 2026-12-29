namespace DataManager.Core.Domain;

// File offsets in the verified 6.4 code layout. Unknown builds keep the profile default.
public enum AccessoryRule { Standard, LevelOnly, Extended, ExtendedWithFallback, ExtendedWithStandardLevels }

public static class AccessoryEffectStorage
{
    public static AccessoryRule Detect(ReadOnlySpan<byte> exe)
    {
        if (exe.Length < 0x30800) return AccessoryRule.Standard;
        bool extended = exe.Slice(0x6f80,5).SequenceEqual(Convert.FromHexString("E80B720200")) &&
            exe.Slice(0x2e190,12).SequenceEqual(Convert.FromHexString("80791180720B807914027505"));
        bool levels = exe.Slice(0x19dae,8).SequenceEqual(Convert.FromHexString("3CA574183C807414")) &&
            exe.Slice(0x19dbc,12).SequenceEqual(Convert.FromHexString("3CA6740A3C8074063C817402"));
        if (extended && exe.Slice(0x2e19c,5).SequenceEqual(Convert.FromHexString("0FB64116C3")))
            return AccessoryRule.Extended;
        if (levels && extended && exe.Slice(0x2e19c,5).SequenceEqual(Convert.FromHexString("E92F260000")) &&
            exe.Slice(0x19dca,5).SequenceEqual(Convert.FromHexString("E9316A0100")))
        {
            if (exe[0x307d0..].StartsWith(Convert.FromHexString("0FB6411685C0752080791402751A8A41113C80740F3C81740B3CA574073CA6740331C0C30FB64115C3")))
                return AccessoryRule.ExtendedWithFallback;
            if (exe[0x307d0..].StartsWith(Convert.FromHexString("0FB6411680791402751C8A41113C8074113C81740D3CA574093CA674050FB64116C30FB64115C3")))
                return AccessoryRule.ExtendedWithStandardLevels;
        }
        return levels && exe[0x19dca..].StartsWith(Convert.FromHexString("0FB64116EB02"))
            ? AccessoryRule.LevelOnly : AccessoryRule.Standard;
    }

    public static bool FallsBack(this AccessoryRule rule, int selector) =>
        rule == AccessoryRule.ExtendedWithFallback && selector is 0x80 or 0x81 or 0xa5 or 0xa6;

    public static int Offset(this AccessoryRule rule, int selector, int value16)
    {
        if (selector < 0x80 || selector == 255 || rule == AccessoryRule.Standard) return 0x15;
        bool level = selector is 0x80 or 0x81 or 0xa5 or 0xa6;
        if (rule == AccessoryRule.LevelOnly) return level ? 0x16 : 0x15;
        if (rule == AccessoryRule.ExtendedWithStandardLevels && level ||
            rule.FallsBack(selector) && value16 == 0) return 0x15;
        return 0x16;
    }
}
