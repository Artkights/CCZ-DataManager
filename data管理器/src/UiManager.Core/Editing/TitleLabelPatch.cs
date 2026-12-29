using System.Buffers.Binary;
using System.Drawing;
using System.Security.Cryptography;

namespace UiManager.Core.Editing;

/// <summary>
/// 6.5 标题四项艺术字的实机位置补丁：
/// 在 .text3 尾部注入 4 项位置表和 4 个小桩，把原固定坐标 x=432/y=88+64i 改为读表。
/// 默认表与原逻辑完全一致；只改表即可独立移动四个标签，绘制与命中同步。
/// </summary>
public static class TitleLabelPatch
{
    public static long ExpectedLength = 1_213_440;
    public static string ExpectedSha256 = "5BDC78F864340D987F5E354807EBB172652D4AEFEE3D2A61F82C3A20376B5DC9";

    private static int ImageBase = 0x400000;

    // .code 站点（RVA）
    private static int SiteARva = 0x35F7;   // 0x35DB 宽条/悬停
    private static int SiteBRva = 0x3641;   // 0x361C 正常/选中
    private static int SiteCRva = 0x4C65;   // 0x4C2C 鼠标跟随条
    private static int HitSiteRva = 0x4D00; // 标题菜单命中

    // 0x4C2C 入口的动画可见窗口 x∈[432,632] 与 state=1（悬停）
    private static int GateRva = 0x4C2F;    // mov eax,[ebp+10h] … ja 004C77（共 20 字节）
    private static int GateLength = 20;
    private static int StateRva = 0x4C44;   // push 1  →  push 0

    // 返回点（RVA）
    private static int ReturnARva = 0x3606;
    private static int ReturnBRva = 0x3650;
    private static int ReturnCRva = 0x4C72;
    private static int HitReturnRva = 0x4D25;
    private static int MissReturnRva = 0x4D4C;

    // .text3 尾部代码洞（RVA）
    private static int CaveRva = 0x131F00;
    private static int StubARva = 0x131F00;
    private static int StubBRva = 0x131F20;
    private static int StubCRva = 0x131F40;
    private static int StubHitRva = 0x131F60;
    private static int TableRva = 0x131FA0;
    private static int MarkerRva = 0x131FB0;
    private static int TableVa = ImageBase + TableRva;

    private static int CodeRaw = 0x400;
    private static int CodeVa = 0x1000;
    private static int Text3Raw = 0x9F800;
    private static int Text3Va = 0xCE000;

    public static readonly byte[] OriginalA =
    {
        0x8B, 0x45, 0x0C, 0x6B, 0xC0, 0x40, 0x83, 0xC0, 0x58, 0x50, 0x68, 0xB0, 0x01, 0x00, 0x00
    };

    public static readonly byte[] OriginalC =
    {
        0x8B, 0x45, 0x14, 0x6B, 0xC0, 0x40, 0x83, 0xC0, 0x58, 0x50, 0xFF, 0x75, 0xFC
    };

    public static readonly byte[] OriginalHit =
    {
        0x81, 0x7D, 0xF4, 0xB0, 0x01, 0x00, 0x00, 0x76, 0x43,
        0x81, 0x7D, 0xF4, 0x60, 0x02, 0x00, 0x00, 0x73, 0x3A,
        0x6B, 0xC0, 0x40, 0x83, 0xC0, 0x58, 0x3B, 0x45, 0xF0, 0x77, 0x2F,
        0x83, 0xC0, 0x2C, 0x39, 0x45, 0xF0, 0x73, 0x27
    };

    private static readonly byte[] Marker = { (byte)'T', (byte)'L', (byte)'B', (byte)'L' };

    private static byte[] CurrentC = OriginalC;
    private static byte[] CurrentGate = OriginalGate;
    private static byte[] CurrentHit = OriginalHit;
    private static byte[] CurrentState = OriginalState;

    private static readonly byte[] Hit66 =
    {
        0x81, 0x7D, 0xF4, 0xB0, 0x01, 0x00, 0x00, 0x76, 0x3C,
        0x81, 0x7D, 0xF4, 0x60, 0x02, 0x00, 0x00, 0x73, 0x33,
        0x6B, 0xC0, 0x40, 0x83, 0xC0, 0x58, 0x3B, 0x45, 0xF0, 0x77, 0x28,
        0x83, 0xC0, 0x2C, 0x39, 0x45, 0xF0, 0x73, 0x20
    };

    private static readonly byte[] Hit64 =
    {
        0x81, 0x7D, 0xF4, 0xB0, 0x01, 0x00, 0x00, 0x76, 0x43,
        0x81, 0x7D, 0xF4, 0x60, 0x02, 0x00, 0x00, 0x73, 0x3A,
        0x6B, 0xC0, 0x40, 0x83, 0xC0, 0x58, 0x3B, 0x45, 0xF0, 0x77, 0x2F,
        0x83, 0xC0, 0x2C, 0x39, 0x45, 0xF0, 0x73, 0x27
    };

    /// <summary>按 EXE 长度切换 6.5 / 6.6（信奈）站点表；6.6 站点仅 +7 平移，Hit 区间 1B0..260。</summary>
    public static void Configure(byte[] exe)
    {
        if (exe.Length != 1_213_440 && exe.Length != 1_145_856 && exe.Length != 1_162_240)
        {
            ExpectedLength = exe.Length;
            SiteCRva = 0x4C6C;
            GateRva = 0x4C36;
            HitSiteRva = 0x4D07;
            StateRva = 0x4C4B;
            ReturnCRva = 0x4C79;
            HitReturnRva = 0x4D2C;
            MissReturnRva = 0x4D4C;
            CurrentC = OriginalC;
            CurrentGate = OriginalGate;
            CurrentHit = Hit66;
            CurrentState = OriginalState;
        }
        else if (exe.Length == 1_145_856 || exe.Length == 1_162_240)
        {
            ExpectedLength = 1_145_856;
            SiteCRva = 0x4C65;
            GateRva = 0x4C2F;
            HitSiteRva = 0x4D0A;
            StateRva = 0x4C44;
            ReturnCRva = 0x4C72;
            HitReturnRva = 0x4D2F;
            MissReturnRva = 0x4D56;
            CurrentC = OriginalC;
            CurrentGate = OriginalGate;
            CurrentHit = Hit64;
            CurrentState = OriginalState;
        }
        else
        {
            ExpectedLength = 1_213_440;
            SiteCRva = 0x4C65;
            GateRva = 0x4C2F;
            HitSiteRva = 0x4D00;
            StateRva = 0x4C44;
            ReturnCRva = 0x4C72;
            HitReturnRva = 0x4D25;
            MissReturnRva = 0x4D4C;
            CurrentC = OriginalC;
            CurrentGate = OriginalGate;
            CurrentHit = OriginalHit;
            CurrentState = OriginalState;
        }
    }

    // 0x4C2C 入口：x = slideX + i*50，仅当 x∈[0x1B0,0x278] 才绘制
    public static readonly byte[] OriginalGate =
    {
        0x8B, 0x45, 0x10,             // mov eax,[ebp+10h]
        0x03, 0x45, 0x0C,             // add eax,[ebp+0Ch]
        0x3D, 0xB0, 0x01, 0x00, 0x00, // cmp eax,1B0h
        0x72, 0x3B,                   // jb 004C77
        0x3D, 0x78, 0x02, 0x00, 0x00, // cmp eax,278h
        0x77, 0x34                    // ja 004C77
    };

    // 0x4C44：push 1（state=1 → fn_07E09B 亮条）
    public static readonly byte[] OriginalState = { 0x6A, 0x01 };

    // 0x4C44：push 0（state=0 → fn_07E239 带调色板的常态条）
    public static readonly byte[] PatchedState = { 0x6A, 0x00 };

    public static IReadOnlyList<Point> DefaultPositions { get; } = new[]
    {
        new Point(432, 88),
        new Point(432, 152),
        new Point(432, 216),
        new Point(432, 280)
    };

    public static bool IsApplicable(byte[] exe)
    {
        Configure(exe);
        if (exe.Length != ExpectedLength) return false;
        if (HasMarker(exe)) return true;
        if (exe.Length == 1_213_440 && !Sha256(exe).Equals(ExpectedSha256, StringComparison.OrdinalIgnoreCase)) return false;
        return Matches(exe, SiteARva, OriginalA)
               && Matches(exe, SiteBRva, OriginalA)
               && Matches(exe, SiteCRva, CurrentC)
               && Matches(exe, HitSiteRva, CurrentHit)
               && Matches(exe, GateRva, CurrentGate)
               && Matches(exe, StateRva, CurrentState);
    }

    public static bool IsPatched(byte[] exe) => exe.Length == ExpectedLength && HasMarker(exe);

    public static IReadOnlyList<Point> ReadPositions(byte[] exe)
    {
        Configure(exe);
        if (!IsPatched(exe)) return DefaultPositions;
        var result = new Point[4];
        int offset = Text3Offset(TableRva);
        for (int i = 0; i < 4; i++)
        {
            short x = BinaryPrimitives.ReadInt16LittleEndian(exe.AsSpan(offset + i * 4, 2));
            short y = BinaryPrimitives.ReadInt16LittleEndian(exe.AsSpan(offset + i * 4 + 2, 2));
            result[i] = new Point(x, y);
        }
        return result;
    }

    public static byte[] Apply(byte[] exe, IReadOnlyList<Point> positions)
    {
        Configure(exe);
        if (exe.Length != ExpectedLength)
            throw new InvalidDataException($"Ekd5.exe 长度 {exe.Length} 与 6.5 基底 {ExpectedLength} 不符。");
        if (positions.Count != 4)
            throw new ArgumentException("标题标签必须正好 4 个位置。", nameof(positions));

        var result = (byte[])exe.Clone();
        if (!IsPatched(result))
        {
            // 不能校验整文件 SHA：同一次保存可能已经包含 .rsrc 对话框改动。
            // 四个站点的原始代码字节才是 6.5 标题绘制版本的判据（长度已校验）。
            VerifyOriginal(result);
        }

        // 桩、站点、动画窗口、state 一律重写：已打过旧版补丁的 EXE 也要升级到新版桩
        // （旧版 Stub C 只改 y、且保留了 x∈[432,632] 硬编码窗口，会导致标签移出该区间后不可见）。
        WriteStubs(result);
        PatchSites(result);
        WriteMarker(result);

        WriteTable(result, positions);

        // 落盘后强制回读校验：桩的表地址、jmp 目标、窗口 NOP、state 都必须与预期逐字节一致。
        VerifyPatched(result);
        return result;
    }

    public static byte[] Restore(byte[] exe)
    {
        Configure(exe);
        if (exe.Length != ExpectedLength)
            throw new InvalidDataException("Ekd5.exe 长度不符。");
        var result = (byte[])exe.Clone();
        if (!HasMarker(result)) return result;

        Write(result, SiteARva, OriginalA);
        Write(result, SiteBRva, OriginalA);
        Write(result, SiteCRva, CurrentC);
        Write(result, HitSiteRva, CurrentHit);
        Write(result, GateRva, CurrentGate);
        Write(result, StateRva, CurrentState);

        int cave = Text3Offset(CaveRva);
        int end = Text3Offset(MarkerRva) + Marker.Length;
        Array.Clear(result, cave, Math.Max(0, end - cave));
        return result;
    }

    public static Point ToBuffer(Point canvas)
    {
        int x = (int)Math.Round(canvas.X / 1.5);
        int y = (int)Math.Round(canvas.Y / 1.5) + 40;
        return new Point(Math.Clamp(x, 0, 640), Math.Clamp(y, 0, 480));
    }

    public static Point ToCanvas(Point buffer) =>
        new((int)Math.Round(buffer.X * 1.5), (int)Math.Round((buffer.Y - 40) * 1.5));

    /// <summary>
    /// 校验补丁落盘后的真实字节。桩里的表地址必须是 <see cref="TableVa"/>（虚拟地址 VA），
    /// 写成 RVA 会让桩去读未映射的低地址，实机表现为「开局界面概率性闪退」——
    /// 某些情况下该地址恰好被某个 DLL 占用，于是不崩但读到垃圾，标签因此不显示。
    /// </summary>
    public static void VerifyPatched(byte[] exe)
    {
        if (exe.Length != ExpectedLength) throw new InvalidDataException("Ekd5.exe 长度不符。");
        if (!HasMarker(exe)) throw new InvalidDataException("标题标签补丁标记 TLBL 缺失。");

        CheckStub(exe, StubARva, BuildDrawStub(StubARva, ReturnARva, 0x0C, includeX: true), "桩 A（宽条 0x35F7）");
        CheckStub(exe, StubBRva, BuildDrawStub(StubBRva, ReturnBRva, 0x0C, includeX: true), "桩 B（标签 0x3641）");
        CheckStub(exe, StubCRva, BuildDrawStub(StubCRva, ReturnCRva, 0x14, includeX: true), "桩 C（动画标签 0x4C65）");
        CheckStub(exe, StubHitRva, BuildHitStub(), "命中桩（0x4D00）");

        for (int i = 0; i < GateLength; i++)
        {
            if (exe[CodeOffset(GateRva) + i] != 0x90)
                throw new InvalidDataException($"动画可见窗口 0x{GateRva:X} 未完全 NOP（偏移 {i}）。");
        }
        if (!Matches(exe, StateRva, PatchedState))
            throw new InvalidDataException($"state 站点 0x{StateRva:X} 不是 push 0。");

        // 四个绘制/命中站点必须是跳到各自桩的 jmp
        CheckSite(exe, SiteARva, StubARva, "站点 A");
        CheckSite(exe, SiteBRva, StubBRva, "站点 B");
        CheckSite(exe, SiteCRva, StubCRva, "站点 C");
        CheckSite(exe, HitSiteRva, StubHitRva, "命中站点");
    }

    private static void CheckStub(byte[] exe, int stubRva, byte[] expected, string name)
    {
        int offset = Text3Offset(stubRva);
        if (!exe.AsSpan(offset, expected.Length).SequenceEqual(expected))
        {
            int actualTable = exe[offset + 3] == 0xBA
                ? BinaryPrimitives.ReadInt32LittleEndian(exe.AsSpan(offset + 4, 4))
                : -1;
            throw new InvalidDataException(
                $"{name} 字节与预期不符：表地址 0x{actualTable:X8}，应为 0x{TableVa:X8}（VA，不是 RVA 0x{TableRva:X}）。");
        }
    }

    private static void CheckSite(byte[] exe, int siteRva, int stubRva, string name)
    {
        int offset = CodeOffset(siteRva);
        if (exe[offset] != 0xE9)
            throw new InvalidDataException($"{name} 0x{siteRva:X} 不是 jmp。");
        int target = siteRva + 5 + BinaryPrimitives.ReadInt32LittleEndian(exe.AsSpan(offset + 1, 4));
        if (target != stubRva)
            throw new InvalidDataException($"{name} 0x{siteRva:X} 跳到 0x{target:X}，应为 0x{stubRva:X}。");
    }

    private static void VerifyOriginal(byte[] exe)
    {
        if (!Matches(exe, SiteARva, OriginalA)) throw new InvalidDataException("站点 0x35F7 原始字节不匹配。");
        if (!Matches(exe, SiteBRva, OriginalA)) throw new InvalidDataException("站点 0x3641 原始字节不匹配。");
        if (!Matches(exe, SiteCRva, CurrentC)) throw new InvalidDataException("站点 0x4C65 原始字节不匹配。");
        if (!Matches(exe, HitSiteRva, CurrentHit)) throw new InvalidDataException("命中站点 0x4D00 原始字节不匹配。");
        if (!Matches(exe, GateRva, CurrentGate)) throw new InvalidDataException("动画窗口站点 0x4C2F 原始字节不匹配。");
        if (!Matches(exe, StateRva, CurrentState)) throw new InvalidDataException("state 站点 0x4C44 原始字节不匹配。");
    }

    private static void WriteStubs(byte[] exe)
    {
        var stubA = BuildDrawStub(StubARva, ReturnARva, 0x0C, includeX: true);
        var stubB = BuildDrawStub(StubBRva, ReturnBRva, 0x0C, includeX: true);
        // 0x4C2C 的下标在 [ebp+14h]；x 也改为读表，否则标签仍画在动画 x 上
        var stubC = BuildDrawStub(StubCRva, ReturnCRva, 0x14, includeX: true);
        var stubHit = BuildHitStub();

        if (stubA.Length > StubBRva - StubARva
            || stubB.Length > StubCRva - StubBRva
            || stubC.Length > StubHitRva - StubCRva
            || StubHitRva + stubHit.Length > TableRva)
            throw new InvalidOperationException("标题标签代码桩超出预留代码洞。");

        WriteRaw(exe, StubARva, stubA);
        WriteRaw(exe, StubBRva, stubB);
        WriteRaw(exe, StubCRva, stubC);
        WriteRaw(exe, StubHitRva, stubHit);
    }

    private static byte[] BuildDrawStub(int stubRva, int returnRva, byte indexOffset, bool includeX)
    {
        var bytes = new List<byte>();
        bytes.AddRange(new byte[] { 0x8B, 0x45, indexOffset });                          // mov eax,[ebp+indexOffset]
        bytes.Add(0xBA);                                                                  // mov edx,imm32
        bytes.AddRange(BitConverter.GetBytes(TableVa));
        if (includeX)
        {
            bytes.AddRange(new byte[] { 0x0F, 0xB7, 0x0C, 0x82 });                        // movzx ecx,word [edx+eax*4]
            bytes.AddRange(new byte[] { 0x0F, 0xB7, 0x44, 0x82, 0x02 });                  // movzx eax,word [edx+eax*4+2]
            bytes.Add(0x50);                                                              // push eax (y)
            bytes.Add(0x51);                                                              // push ecx (x)
        }
        else
        {
            bytes.AddRange(new byte[] { 0x0F, 0xB7, 0x44, 0x82, 0x02 });                  // movzx eax,word [edx+eax*4+2]
            bytes.Add(0x50);                                                              // push eax (y)
            bytes.AddRange(new byte[] { 0xFF, 0x75, 0xFC });                              // push dword [ebp-4]
        }
        EmitJmp(bytes, stubRva + bytes.Count, returnRva);
        return bytes.ToArray();
    }

    private static byte[] BuildHitStub()
    {
        var bytes = new List<byte>();
        bytes.AddRange(new byte[] { 0x8B, 0x45, 0xF8 });                                  // mov eax,[ebp-8]
        bytes.Add(0xBA);
        bytes.AddRange(BitConverter.GetBytes(TableVa));                                    // mov edx,table
        bytes.AddRange(new byte[] { 0x0F, 0xB7, 0x0C, 0x82 });                            // movzx ecx,word [edx+eax*4]
        bytes.AddRange(new byte[] { 0x0F, 0xB7, 0x44, 0x82, 0x02 });                      // movzx eax,word [edx+eax*4+2]
        bytes.AddRange(new byte[] { 0x39, 0x4D, 0xF4 });                                  // cmp [ebp-0Ch],ecx
        int jbe = AddRel8(bytes, 0x76);
        bytes.AddRange(new byte[] { 0x81, 0xC1, 0xB0, 0x00, 0x00, 0x00 });                // add ecx,0B0h
        bytes.AddRange(new byte[] { 0x39, 0x4D, 0xF4 });                                  // cmp [ebp-0Ch],ecx
        int jae = AddRel8(bytes, 0x73);
        bytes.AddRange(new byte[] { 0x3B, 0x45, 0xF0 });                                  // cmp eax,[ebp-10h]
        int ja = AddRel8(bytes, 0x77);
        bytes.AddRange(new byte[] { 0x83, 0xC0, 0x2C });                                  // add eax,2Ch
        bytes.AddRange(new byte[] { 0x39, 0x45, 0xF0 });                                  // cmp [ebp-10h],eax
        int jae2 = AddRel8(bytes, 0x73);

        EmitJmp(bytes, StubHitRva + bytes.Count, HitReturnRva);
        int missLabel = bytes.Count;
        EmitJmp(bytes, StubHitRva + bytes.Count, MissReturnRva);

        PatchRel8(bytes, jbe, missLabel);
        PatchRel8(bytes, jae, missLabel);
        PatchRel8(bytes, ja, missLabel);
        PatchRel8(bytes, jae2, missLabel);
        return bytes.ToArray();
    }

    private static int AddRel8(List<byte> bytes, byte opcode)
    {
        bytes.Add(opcode);
        bytes.Add(0);
        return bytes.Count - 2;
    }

    private static void PatchRel8(List<byte> bytes, int position, int target)
    {
        int delta = target - (position + 2);
        if (delta is < sbyte.MinValue or > sbyte.MaxValue)
            throw new InvalidOperationException("标题标签命中桩短跳超出范围。");
        bytes[position + 1] = (byte)(sbyte)delta;
    }

    private static void EmitJmp(List<byte> bytes, int fromRva, int targetRva)
    {
        bytes.Add(0xE9);
        bytes.AddRange(BitConverter.GetBytes(targetRva - (fromRva + 5)));
    }

    private static void PatchSites(byte[] exe)
    {
        PatchSite(exe, SiteARva, OriginalA.Length, StubARva);
        PatchSite(exe, SiteBRva, OriginalA.Length, StubBRva);
        PatchSite(exe, SiteCRva, OriginalC.Length, StubCRva);
        PatchSite(exe, HitSiteRva, OriginalHit.Length, StubHitRva);

        // 去掉 0x4C2C 入口硬编码的 x∈[432,632] 可见窗口：标签改到表位置后必须每帧都画，
        // 否则静态那一轮会被 fn_01E5DB 的背景重绘擦掉且动画不再补画。
        int gate = CodeOffset(GateRva);
        for (int i = 0; i < GateLength; i++) exe[gate + i] = 0x90;

        // state 1（悬停/宽条）→ 0（正常）：否则动画最后一帧把 376×44 宽条留在悬停态，
        // 而取消悬停只重画 176×44 标签，宽条永远高亮。
        Write(exe, StateRva, new byte[] { 0x6A, 0x00 });
    }

    private static void PatchSite(byte[] exe, int siteRva, int length, int targetRva)
    {
        int offset = CodeOffset(siteRva);
        exe[offset] = 0xE9;
        Buffer.BlockCopy(BitConverter.GetBytes(targetRva - (siteRva + 5)), 0, exe, offset + 1, 4);
        for (int i = 5; i < length; i++) exe[offset + i] = 0x90;
    }

    private static void WriteTable(byte[] exe, IReadOnlyList<Point> positions)
    {
        int offset = Text3Offset(TableRva);
        for (int i = 0; i < 4; i++)
        {
            short x = (short)Math.Clamp(positions[i].X, 0, 640);
            short y = (short)Math.Clamp(positions[i].Y, 0, 480);
            BinaryPrimitives.WriteInt16LittleEndian(exe.AsSpan(offset + i * 4, 2), x);
            BinaryPrimitives.WriteInt16LittleEndian(exe.AsSpan(offset + i * 4 + 2, 2), y);
        }
    }

    private static void WriteMarker(byte[] exe) => WriteRaw(exe, MarkerRva, Marker);

    private static bool HasMarker(byte[] exe)
    {
        int offset = Text3Offset(MarkerRva);
        if (offset < 0 || offset + Marker.Length > exe.Length) return false;
        for (int i = 0; i < Marker.Length; i++)
            if (exe[offset + i] != Marker[i]) return false;
        return true;
    }

    private static bool Matches(byte[] exe, int rva, byte[] expected) =>
        exe.AsSpan(CodeOffset(rva), expected.Length).SequenceEqual(expected);

    private static void Write(byte[] exe, int rva, byte[] bytes) =>
        Buffer.BlockCopy(bytes, 0, exe, CodeOffset(rva), bytes.Length);

    private static void WriteRaw(byte[] exe, int rva, byte[] bytes) =>
        Buffer.BlockCopy(bytes, 0, exe, Text3Offset(rva), bytes.Length);

    private static int CodeOffset(int rva) => CodeRaw + (rva - CodeVa);

    private static int Text3Offset(int rva) => Text3Raw + (rva - Text3Va);

    private static string Sha256(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes));
}
