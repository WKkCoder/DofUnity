using System.Text;
using Dnf.Cli.Analysis;
using Dnf.Data;
using Dnf.Data.Tests;
using Dnf.Game;
using Dnf.Game.Tests;
using Xunit;

namespace Dnf.Play.Tests;

/// <summary>
/// <see cref="SkillCensus"/> 的合成单元测试:覆盖 PE 三节解析边界、x86 解码分支、原生态/起手提取与报表脱敏逐行格式。
/// 全程只使用合成编号、合成脚本与合成 3 节 PE 字节,不含任何真实职业或技能数据。
/// </summary>
public sealed class SkillCensusTests
{
    private sealed class SyntheticPeBuilder
    {
        public const uint ImageBase = 0x00400000u;
        public const uint TextRva = 0x00001000u;
        public const uint RdataRva = 0x00200000u;
        public const uint DataRva = 0x00220000u;
        public const uint ProtRva = 0x00240000u;

        public byte[] Text = new byte[0x140000];
        public byte[] Rdata = new byte[0x8000];
        public byte[] Data = new byte[0x2000];
        public byte[] Prot = new byte[0x1000];

        /// <summary>实际写进映像的基址;缺省 = <see cref="ImageBase"/>。高基址用例(各节 VA ≥ 0x80000000)在写入任何绝对 VA 之前设好它。</summary>
        public uint Base = ImageBase;

        public SyntheticPeBuilder()
        {
            Array.Fill(Text, (byte)0xCC);
        }

        public uint TextVa(int off) => Base + TextRva + (uint)off;
        public uint RdataVa(int off) => Base + RdataRva + (uint)off;
        public uint DataVa(int off) => Base + DataRva + (uint)off;
        public uint ProtVa(int off) => Base + ProtRva + (uint)off;

        public void WriteU32(byte[] sec, int off, uint val)
        {
            BitConverter.GetBytes(val).CopyTo(sec, off);
        }

        public int EmitCallRel32(int off, uint targetVa)
        {
            uint srcVa = TextVa(off);
            int rel = unchecked((int)(targetVa - (srcVa + 5)));
            Text[off] = 0xE8;
            BitConverter.GetBytes(rel).CopyTo(Text, off + 1);
            return off + 5;
        }

        public int EmitJmpRel32(int off, uint targetVa)
        {
            uint srcVa = TextVa(off);
            int rel = unchecked((int)(targetVa - (srcVa + 5)));
            Text[off] = 0xE9;
            BitConverter.GetBytes(rel).CopyTo(Text, off + 1);
            return off + 5;
        }

        public int EmitJeRel8(int off, int targetOff)
        {
            int rel = targetOff - (off + 2);
            Text[off] = 0x74;
            Text[off + 1] = unchecked((byte)(sbyte)rel);
            return off + 2;
        }

        public int EmitMovEaxImm(int off, uint imm)
        {
            Text[off] = 0xB8;
            BitConverter.GetBytes(imm).CopyTo(Text, off + 1);
            return off + 5;
        }

        public int EmitMovEdxImm(int off, uint imm)
        {
            Text[off] = 0xBA;
            BitConverter.GetBytes(imm).CopyTo(Text, off + 1);
            return off + 5;
        }

        public int EmitMovEaxMemDisp32(int off, uint va)
        {
            // mov eax, [va] => A1 disp32
            Text[off] = 0xA1;
            BitConverter.GetBytes(va).CopyTo(Text, off + 1);
            return off + 5;
        }

        public int EmitPushImm(int off, int imm)
        {
            if (imm is >= -128 and <= 127)
            {
                Text[off] = 0x6A;
                Text[off + 1] = unchecked((byte)(sbyte)imm);
                return off + 2;
            }
            Text[off] = 0x68;
            BitConverter.GetBytes(imm).CopyTo(Text, off + 1);
            return off + 5;
        }

        public int EmitSetState(int off, int stateId)
        {
            // mov edx, [eax + 0x30c]; push stateId; call edx
            Text[off] = 0x8B;
            Text[off + 1] = 0x90;
            BitConverter.GetBytes(0x30Cu).CopyTo(Text, off + 2);
            off += 6;
            off = EmitPushImm(off, stateId);
            Text[off] = 0xFF;
            Text[off + 1] = 0xD2;
            return off + 2;
        }

        public int EmitRet(int off)
        {
            Text[off] = 0xC3;
            return off + 1;
        }

        public int EmitMovEdxSetStateSlot(int off)
        {
            // mov edx, [eax + 0x30c] => 8B 90 0C 03 00 00(与 EmitSetState 的前半段同形,但后面不一定有 push)
            Text[off] = 0x8B;
            Text[off + 1] = 0x90;
            BitConverter.GetBytes(0x30Cu).CopyTo(Text, off + 2);
            return off + 6;
        }

        public int EmitCallEdx(int off)
        {
            // call edx => FF D2
            Text[off] = 0xFF;
            Text[off + 1] = 0xD2;
            return off + 2;
        }

        public int EmitAddRegImm8(int off, byte modrm, sbyte imm)
        {
            // add r32, imm8 => 83 /0 ib(modrm 的 mod=3、reg=0、rm=目标寄存器:esp=C4、eax=C0)
            Text[off] = 0x83;
            Text[off + 1] = modrm;
            Text[off + 2] = unchecked((byte)imm);
            return off + 3;
        }

        public int EmitStackConst(int off, sbyte disp, int value)
        {
            // mov dword ptr [ebp + disp8], imm32 => C7 45 dd imm32
            Text[off] = 0xC7;
            Text[off + 1] = 0x45;
            Text[off + 2] = unchecked((byte)disp);
            BitConverter.GetBytes(value).CopyTo(Text, off + 3);
            return off + 7;
        }

        public byte[] Build(int sectionCount = 4)
        {
            const int peOff = 0x80;
            const int optSize = 0xE0;
            int secTableOff = peOff + 24 + optSize;
            int hdrEnd = (secTableOff + sectionCount * 40 + 0x1FF) & ~0x1FF;

            int textRaw = hdrEnd;
            int rdataRaw = textRaw + Text.Length;
            int dataRaw = rdataRaw + Rdata.Length;
            int protRaw = dataRaw + Data.Length;
            int totalLen = sectionCount >= 4 ? protRaw + Prot.Length
                : sectionCount == 3 ? dataRaw + Data.Length
                : sectionCount == 2 ? rdataRaw + Rdata.Length
                : sectionCount == 1 ? textRaw + Text.Length
                : hdrEnd;

            var pe = new byte[totalLen];
            pe[0] = (byte)'M';
            pe[1] = (byte)'Z';
            BitConverter.GetBytes(peOff).CopyTo(pe, 0x3C);
            pe[peOff] = (byte)'P';
            pe[peOff + 1] = (byte)'E';
            BitConverter.GetBytes((ushort)sectionCount).CopyTo(pe, peOff + 6);
            BitConverter.GetBytes((ushort)optSize).CopyTo(pe, peOff + 20);
            BitConverter.GetBytes(Base).CopyTo(pe, peOff + 24 + 28);

            void WriteSec(int idx, string name, uint vSize, uint vAddr, uint rSize, uint rPtr)
            {
                int o = secTableOff + idx * 40;
                Encoding.ASCII.GetBytes(name).CopyTo(pe, o);
                BitConverter.GetBytes(vSize).CopyTo(pe, o + 8);
                BitConverter.GetBytes(vAddr).CopyTo(pe, o + 12);
                BitConverter.GetBytes(rSize).CopyTo(pe, o + 16);
                BitConverter.GetBytes(rPtr).CopyTo(pe, o + 20);
                if (rSize > 0)
                {
                    byte[] src = idx == 0 ? Text : idx == 1 ? Rdata : idx == 2 ? Data : Prot;
                    Array.Copy(src, 0, pe, (int)rPtr, (int)rSize);
                }
            }

            if (sectionCount >= 1) WriteSec(0, ".text", (uint)Text.Length, TextRva, (uint)Text.Length, (uint)textRaw);
            if (sectionCount >= 2) WriteSec(1, ".rdata", (uint)Rdata.Length, RdataRva, (uint)Rdata.Length, (uint)rdataRaw);
            if (sectionCount >= 3) WriteSec(2, ".data", (uint)Data.Length, DataRva, (uint)Data.Length, (uint)dataRaw);
            if (sectionCount >= 4) WriteSec(3, ".prot", (uint)Prot.Length, ProtRva, (uint)Prot.Length, (uint)protRaw);
            return pe;
        }
    }

    private static (PvfArchive Pvf, byte[] PeBytes) BuildSyntheticWorld()
    {
        var pe = new SyntheticPeBuilder();

        // 1. 构造 11 张 Character 虚表(间隔 0x500 >= 0x400), 共享 +0x918 按键读取槽与 +0x30c 切状态槽
        uint keyGetterVa = pe.TextVa(0x100);
        pe.EmitRet(0x100);
        uint setStateVa = pe.TextVa(0x120);
        pe.EmitRet(0x120);
        uint keyHelperVa = pe.TextVa(0x140);
        pe.EmitRet(0x140);

        // Class 0 = BaseChar; Class 1 = JobAlpha; Class 2 = JobBeta/Gamma; Class 3 = PerStateJob; Class 4 = BranchAlt; Class 5..10 = filler
        var vtables = new uint[11];
        var procVas = new uint[11];
        var enterVas = new uint[11];
        for (int i = 0; i < 11; i++)
        {
            int vtOff = i * 0x500;
            vtables[i] = pe.RdataVa(vtOff);
            int procOff = 0x10000 + i * 0x18000;
            int enterOff = procOff + 0x200;
            procVas[i] = pe.TextVa(procOff);
            enterVas[i] = pe.TextVa(enterOff);
            pe.EmitRet(procOff);
            pe.EmitRet(enterOff);

            pe.WriteU32(pe.Rdata, vtOff + 0x1F0, procVas[i]);
            pe.WriteU32(pe.Rdata, vtOff + 0x29C, enterVas[i]);
            pe.WriteU32(pe.Rdata, vtOff + 0x30C, setStateVa);
            pe.WriteU32(pe.Rdata, vtOff + 0x918, keyGetterVa);
        }

        // Class 1 (+0xa20) 覆写委托初始化: 将技能 901 映射到处理函数并进入 0x2a
        int delHandlerOff = 0x28400; // 在 Class 1 (0x28000) 的 DelegateInitVa (0x28300) 附近
        int p = delHandlerOff;
        p = pe.EmitSetState(p, 0x2A);
        pe.EmitRet(p);

        int delInitOff = 0x28300;
        pe.WriteU32(pe.Rdata, 1 * 0x500 + 0xA20, pe.TextVa(delInitOff));
        p = delInitOff;
        p = pe.EmitMovEaxImm(p, pe.TextVa(delHandlerOff));
        // mov dword ptr [ebp-8], 901 => C7 45 F8 85 03 00 00
        pe.Text[p] = 0xC7;
        pe.Text[p + 1] = 0x45;
        pe.Text[p + 2] = 0xF8;
        BitConverter.GetBytes(901).CopyTo(pe.Text, p + 3);
        p += 7;
        // call mapInsert (距离 > 0x10000 才触发 ScanDelegateInitializers 匹配)
        uint mapInsertVa = pe.TextVa(0x138000);
        pe.EmitRet(0x138000);
        p = pe.EmitCallRel32(p, mapInsertVa);
        pe.EmitRet(p);

        // 2. 至少 100 处 `+0x918` 后的 `call keyHelperVa`, 以触发 DiscoverKeyHelperVa (>=100 门限)
        int dummyBaseOff = 0x120000;
        for (int k = 0; k < 100; k++)
        {
            int o = dummyBaseOff + k * 36;
            // mov edx, [eax+0x918] => 8B 90 18 09 00 00
            pe.Text[o] = 0x8B;
            pe.Text[o + 1] = 0x90;
            BitConverter.GetBytes(0x918u).CopyTo(pe.Text, o + 2);
            pe.EmitCallRel32(o + 6, keyHelperVa);
        }

        // 3. 构造函数 + 角色工厂跳转表 (4 个职业: 10=Class0+1, 20=Class0+2, 30=Class0+2, 40=Class0+3 与 ConditionalBranch Class4)
        int ctorBaseOff = 0x110000;
        int ctorC1Off = 0x110040;
        int ctorC2Off = 0x110080;
        int ctorC3Off = 0x1100C0;
        int ctorC4Off = 0x110100;

        void EmitCtor(int off, uint vt, uint? baseCtorVa)
        {
            int q = off;
            if (baseCtorVa.HasValue)
            {
                q = pe.EmitCallRel32(q, baseCtorVa.Value);
            }
            q = pe.EmitMovEaxImm(q, vt);
            pe.EmitRet(q);
        }
        EmitCtor(ctorBaseOff, vtables[0], null);
        EmitCtor(ctorC1Off, vtables[1], pe.TextVa(ctorBaseOff));
        EmitCtor(ctorC2Off, vtables[2], pe.TextVa(ctorBaseOff));
        EmitCtor(ctorC3Off, vtables[3], pe.TextVa(ctorBaseOff));
        EmitCtor(ctorC4Off, vtables[4], pe.TextVa(ctorBaseOff));

        int switchAreaOff = 0x110200;
        int tblOff = 0x110300;
        // Case 0 (job 10): call ctorC1
        int c0 = switchAreaOff;
        c0 = pe.EmitCallRel32(c0, pe.TextVa(ctorC1Off));
        pe.EmitRet(c0);
        // Case 1 (job 20): call ctorC2
        int c1 = switchAreaOff + 0x20;
        c1 = pe.EmitCallRel32(c1, pe.TextVa(ctorC2Off));
        pe.EmitRet(c1);
        // Case 2 (job 30): call ctorC2 (同 C++ 类共享)
        int c2 = switchAreaOff + 0x40;
        c2 = pe.EmitCallRel32(c2, pe.TextVa(ctorC2Off));
        pe.EmitRet(c2);
        // Case 3 (job 40): jz -> call ctorC3 else call ctorC4 (触发 ConditionalBranchJobs + >=4 vtables)
        int c3 = switchAreaOff + 0x60;
        int c3Else = c3 + 0x18;
        c3 = pe.EmitJeRel8(c3, c3Else);
        c3 = pe.EmitCallRel32(c3, pe.TextVa(ctorC3Off));
        pe.EmitRet(c3);
        c3Else = pe.EmitCallRel32(c3Else, pe.TextVa(ctorC4Off));
        pe.EmitRet(c3Else);

        pe.WriteU32(pe.Text, tblOff + 0, pe.TextVa(switchAreaOff));
        pe.WriteU32(pe.Text, tblOff + 4, pe.TextVa(switchAreaOff + 0x20));
        pe.WriteU32(pe.Text, tblOff + 8, pe.TextVa(switchAreaOff + 0x40));
        pe.WriteU32(pe.Text, tblOff + 12, pe.TextVa(switchAreaOff + 0x60));

        // 4. 在各个职业类的过程区放入 KeyHub / LoopTable / StackArray / PerStatePointer 起手调用点
        // (a) Class 0 (BaseChar, procOff=0x10000): BaseBuff 循环表 (.data 技能号 [904]) -> 0x11
        pe.WriteU32(pe.Data, 0x00, 904u);
        pe.WriteU32(pe.Data, 0x04, 0u);
        int bSite = 0x10080;
        bSite = pe.EmitMovEaxImm(bSite, pe.DataVa(0x00));
        bSite = pe.EmitPushImm(bSite, 0);
        // push eax (寄存器非已知常量, 落入 rdataIsPtrLoop)
        pe.Text[bSite++] = 0x50;
        int bCall = bSite;
        bSite = pe.EmitCallRel32(bSite, keyHelperVa);
        // cmp eax, -1; je skip
        pe.Text[bSite++] = 0x83; pe.Text[bSite++] = 0xF8; pe.Text[bSite++] = 0xFF;
        int jeAt = bSite;
        bSite += 2;
        bSite = pe.EmitSetState(bSite, 0x11);
        int bSkip = bSite;
        pe.EmitJeRel8(jeAt, bSkip);
        pe.EmitRet(bSite);
        // 确认 bCall 被识别为指针循环
        _ = bCall;

        // (b) Class 1 (procOff=0x28000): KeyHub 技能 902 -> 0x0d; LoopTable(.data) 技能 903 -> 0x0d
        int k1 = 0x28060;
        k1 = pe.EmitPushImm(k1, 902);
        k1 = pe.EmitCallRel32(k1, keyHelperVa);
        pe.Text[k1++] = 0x83; pe.Text[k1++] = 0xF8; pe.Text[k1++] = 0xFF;
        int k1Je = k1; k1 += 2;
        k1 = pe.EmitSetState(k1, 0x0D);
        pe.EmitJeRel8(k1Je, k1);
        pe.EmitRet(k1);

        pe.WriteU32(pe.Data, 0x20, 903u);
        pe.WriteU32(pe.Data, 0x24, 0u);
        int l1 = 0x28100;
        l1 = pe.EmitMovEdxImm(l1, pe.DataVa(0x20));
        pe.Text[l1++] = 0x52; // push edx
        l1 = pe.EmitCallRel32(l1, keyHelperVa);
        pe.Text[l1++] = 0x83; pe.Text[l1++] = 0xF8; pe.Text[l1++] = 0xFF;
        int l1Je = l1; l1 += 2;
        l1 = pe.EmitSetState(l1, 0x0D);
        pe.EmitJeRel8(l1Je, l1);
        pe.EmitRet(l1);

        // (c) Class 2 (procOff=0x40000): KeyHub 911 -> 0x0d, 912 -> 0x2a, 921 -> 0x32, 栈常量数组 [914,915,916] -> 0x11
        void EmitKeyHubSite(int off, int skillId, int stateId)
        {
            int q = off;
            q = pe.EmitPushImm(q, skillId);
            q = pe.EmitCallRel32(q, keyHelperVa);
            pe.Text[q++] = 0x83; pe.Text[q++] = 0xF8; pe.Text[q++] = 0xFF;
            int je = q; q += 2;
            q = pe.EmitSetState(q, stateId);
            pe.EmitJeRel8(je, q);
            pe.EmitRet(q);
        }
        EmitKeyHubSite(0x40060, 911, 0x0D);
        EmitKeyHubSite(0x400C0, 912, 0x2A);
        EmitKeyHubSite(0x40120, 921, 0x32);

        // 栈常量数组 [ebp-0x20], [ebp-0x1c], [ebp-0x18] = [914, 915, 916]
        int s2 = 0x40240;
        void EmitStackConst(int disp, int val)
        {
            pe.Text[s2++] = 0xC7;
            pe.Text[s2++] = 0x45;
            pe.Text[s2++] = unchecked((byte)(sbyte)disp);
            BitConverter.GetBytes(val).CopyTo(pe.Text, s2);
            s2 += 4;
        }
        EmitStackConst(-0x20, 914);
        EmitStackConst(-0x1C, 915);
        EmitStackConst(-0x18, 916);
        pe.Text[s2++] = 0x50; // push eax
        s2 = pe.EmitCallRel32(s2, keyHelperVa);
        pe.Text[s2++] = 0x83; pe.Text[s2++] = 0xF8; pe.Text[s2++] = 0xFF;
        int s2Je = s2; s2 += 2;
        s2 = pe.EmitSetState(s2, 0x11);
        pe.EmitJeRel8(s2Je, s2);
        pe.EmitRet(s2);

        // (d) Class 3 (procOff=0x58000, enterOff=0x58200): PerStatePointer (+0x70a8) 前序函数 -> 913 -> 0x31
        int psFnOff = 0x57E00; // 紧邻前方以 CC 对齐
        EmitKeyHubSite(psFnOff, 913, 0x31);
        int init3 = 0x58060;
        // 含大偏移量 0x70a8 与指向 psFnOff 的 mov eax, psFnVa
        BitConverter.GetBytes(0x70A8u).CopyTo(pe.Text, init3);
        init3 += 4;
        init3 = pe.EmitMovEaxImm(init3, pe.TextVa(psFnOff));
        pe.EmitRet(init3);

        // 5. 构造合成 PVF(4 个职业: 10, 20, 30, 40; 含 Squirrel + token .chr / .skl + secret 名字检查脱敏)
        var pool = new List<string>();
        byte[] BuildTokens(Action<TokenStreamBuilder> write)
        {
            var tb = new TokenStreamBuilder(pool);
            write(tb);
            return tb.Bytes();
        }
        byte[] BuildList(params (int Key, string Val)[] rows)
        {
            var tb = new TokenStreamBuilder(pool);
            foreach (var (k, v) in rows)
            {
                tb.Int(k).Str(v);
            }
            return tb.Bytes();
        }
        byte[] MakeSkill(string type, bool withCommand, string secretName)
        {
            return BuildTokens(w =>
            {
                w.Tag("[name]").Str(secretName).Tag("[type]").Str(type);
                if (withCommand)
                {
                    w.Tag("[command]").Str("Z");
                }
            });
        }
        byte[] MakeChr(string secretJobName, params string[] growNames)
        {
            return BuildTokens(w =>
            {
                w.Tag("[job]").Str(secretJobName).Tag("[growtype name]");
                foreach (string g in growNames)
                {
                    w.Str(g);
                }
            });
        }

        var files = new List<TestData.PvfFileSpec>
        {
            new("character/character.lst", BuildList(
                (10, "alpha_secret/alpha_secret.chr"),
                (20, "beta_secret/beta_secret.chr"),
                (30, "gamma_secret/gamma_secret.chr"),
                (40, "delta_secret/delta_secret.chr")), 0),
            new("character/alpha_secret/alpha_secret.chr", MakeChr("[alpha secret]", "AlphaBase"), 0),
            new("character/beta_secret/beta_secret.chr", MakeChr("[beta secret]", "BetaBase"), 0),
            new("character/gamma_secret/gamma_secret.chr", MakeChr("[gamma secret]", "GammaBase"), 0),
            new("character/delta_secret/delta_secret.chr", MakeChr("[delta secret]", "DeltaCustomGrow"), 0),

            new("skill/skilllist.lst", BuildList(
                (10, "alpha_skills.lst"),
                (20, "beta_skills.lst"),
                (30, "gamma_skills.lst"),
                (40, "delta_skills.lst")), 0),
            new("skill/alpha_skills.lst", BuildList(
                (901, "alpha/s901.skl"),
                (902, "alpha/s902.skl"),
                (903, "alpha/s903.skl"),
                (904, "alpha/s904.skl"),
                (905, "alpha/s905.skl"),
                (906, "alpha/s906.skl")), 0),
            new("skill/beta_skills.lst", BuildList(
                (911, "beta/s911.skl"),
                (912, "beta/s912.skl"),
                (914, "beta/s914.skl"),
                (915, "beta/s915.skl"),
                (916, "beta/s916.skl"),
                (921, "beta/s921.skl")), 0),
            new("skill/gamma_skills.lst", BuildList(
                (921, "gamma/s921.skl"),
                (922, "gamma/s922.skl"),
                (923, "gamma/s923.skl")), 0),
            new("skill/delta_skills.lst", BuildList(
                (913, "delta/s913.skl"),
                (924, "delta/s924.skl")), 0),

            new("skill/alpha/s901.skl", MakeSkill("[active]", true, "SecretAlphaDispatch"), 0),
            new("skill/alpha/s902.skl", MakeSkill("[active]", true, "SecretAlphaKeyHub"), 0),
            new("skill/alpha/s903.skl", MakeSkill("[active]", false, "SecretAlphaLoop"), 0),
            new("skill/alpha/s904.skl", MakeSkill("[active]", true, "SecretAlphaBaseBuff"), 0),
            new("skill/alpha/s905.skl", MakeSkill("[passive]", false, "SecretAlphaPassive"), 0),
            new("skill/alpha/s906.skl", MakeSkill("[active]", true, "SecretAlphaUnmatched"), 0),

            new("skill/beta/s911.skl", MakeSkill("[active]", true, "SecretBetaThrow"), 0),
            new("skill/beta/s912.skl", MakeSkill("[active]", true, "SecretBetaClash"), 0),
            new("skill/beta/s914.skl", MakeSkill("[active]", true, "SecretBetaStack1"), 0),
            new("skill/beta/s915.skl", MakeSkill("[active]", true, "SecretBetaStack2"), 0),
            new("skill/beta/s916.skl", MakeSkill("[active]", true, "SecretBetaStack3"), 0),
            new("skill/beta/s921.skl", MakeSkill("[active]", true, "SecretBetaShared"), 0),

            new("skill/gamma/s921.skl", MakeSkill("[active]", true, "SecretGammaShared"), 0),
            new("skill/gamma/s922.skl", MakeSkill("[active]", true, "SecretGammaSqActive"), 0),
            new("skill/gamma/s923.skl", MakeSkill("[passive]", false, "SecretGammaSqPassive"), 0),

            new("skill/delta/s913.skl", MakeSkill("[active]", true, "SecretDeltaPerState"), 0),
            new("skill/delta/s924.skl", MakeSkill("[active]", true, "SecretDeltaCustomSq"), 0),

            new("sqr/dnf_enum_header.nut", Encoding.UTF8.GetBytes(
                "JOB_GAMMA <- 30;\n" +
                "STATE_SQ_MIX <- 0x2a;\n" +
                "STATE_SQ_PASSIVE <- 0x35;\n"), 0),
            new("sqr/loadstate.nut", Encoding.UTF8.GetBytes(
                "sq_RunScript(\"gamma_sq.nut\");\n" +
                "sq_RunScript(\"deltacustomgrow_sq.nut\");\n"), 0),
            new("sqr/gamma_sq.nut", Encoding.UTF8.GetBytes(
                "IRDSQRCharacter.pushState(JOB_GAMMA, \"a.nut\", \"A\", STATE_SQ_MIX, 922);\n" +
                "IRDSQRCharacter.pushState(JOB_GAMMA, \"b.nut\", \"B\", STATE_SQ_PASSIVE, 923);\n"), 0),
            new("sqr/deltacustomgrow_sq.nut", Encoding.UTF8.GetBytes(
                "pushScriptFiles(\"custom_hdr.nut\");\n" +
                "CustomSubObj.pushState(\"c.nut\", \"C\", CUSTOM_STATE_HEX, 924);\n"), 0),
            new("sqr/custom_hdr.nut", Encoding.UTF8.GetBytes(
                "CUSTOM_STATE_HEX <- 0x36;\n"), 0),
        };

        byte[] strBin = new TokenStreamBuilder(pool).StringTableBytes();
        files.Insert(0, new TestData.PvfFileSpec("stringtable.bin", strBin, 0));

        (byte[] pvfBytes, _) = TestData.BuildPvf(files, validChecksums: true);
        return (new PvfArchive(new MemoryStream(pvfBytes)), pe.Build(sectionCount: 4));
    }

    [Fact]
    public void PeImage_TryParse_RejectsMalformedAndIgnoresProtectedSections()
    {
        Assert.Null(SkillCensus.PeImage.TryParse(new byte[0xFF]));
        // 正好 0x100 字节的最小有效 0 节 PE 不应因长度下界误拒
        byte[] minLenPe = new byte[0x100];
        minLenPe[0] = (byte)'M'; minLenPe[1] = (byte)'Z';
        BitConverter.GetBytes(0x80).CopyTo(minLenPe, 0x3C);
        minLenPe[0x80] = (byte)'P'; minLenPe[0x81] = (byte)'E';
        BitConverter.GetBytes((ushort)32).CopyTo(minLenPe, 0x80 + 20);
        Assert.NotNull(SkillCensus.PeImage.TryParse(minLenPe));

        byte[] badMz = new byte[0x200];
        Assert.Null(SkillCensus.PeImage.TryParse(badMz));

        byte[] badPeOff = new byte[0x200];
        badPeOff[0] = (byte)'M';
        badPeOff[1] = (byte)'Z';
        BitConverter.GetBytes(-1).CopyTo(badPeOff, 0x3C);
        Assert.Null(SkillCensus.PeImage.TryParse(badPeOff));

        BitConverter.GetBytes(0x1C0).CopyTo(badPeOff, 0x3C); // peOff + 24 + 96 > 0x200
        Assert.Null(SkillCensus.PeImage.TryParse(badPeOff));

        byte[] badPeSig = new byte[0x200];
        badPeSig[0] = (byte)'M';
        badPeSig[1] = (byte)'Z';
        BitConverter.GetBytes(0x80).CopyTo(badPeSig, 0x3C);
        Assert.Null(SkillCensus.PeImage.TryParse(badPeSig));

        byte[] smallOpt = new byte[0x300];
        smallOpt[0] = (byte)'M'; smallOpt[1] = (byte)'Z';
        BitConverter.GetBytes(0x80).CopyTo(smallOpt, 0x3C);
        smallOpt[0x80] = (byte)'P'; smallOpt[0x81] = (byte)'E';
        BitConverter.GetBytes((ushort)1).CopyTo(smallOpt, 0x80 + 6);
        BitConverter.GetBytes((ushort)31).CopyTo(smallOpt, 0x80 + 20);
        Assert.Null(SkillCensus.PeImage.TryParse(smallOpt));

        var sb = new SyntheticPeBuilder();
        byte[] raw = sb.Build(sectionCount: 4);
        SkillCensus.PeImage pe = SkillCensus.PeImage.TryParse(raw);
        Assert.NotNull(pe);

        // #0(.text) 边界
        Assert.False(pe!.IsTextVa(sb.TextVa(0) - 1));
        Assert.True(pe.IsTextVa(sb.TextVa(0)));
        Assert.True(pe.IsTextVa(sb.TextVa(sb.Text.Length - 1)));
        Assert.False(pe.IsTextVa(sb.TextVa(sb.Text.Length)));

        // #1(.rdata) 与 #2(.data) 边界
        Assert.False(pe.IsRdataVa(sb.RdataVa(0) - 1));
        Assert.True(pe.IsRdataVa(sb.RdataVa(0)));
        Assert.True(pe.IsRdataVa(sb.RdataVa(sb.Rdata.Length - 1)));
        Assert.False(pe.IsRdataVa(sb.RdataVa(sb.Rdata.Length)));

        Assert.True(pe.IsStaticDataVa(sb.RdataVa(0)));
        Assert.True(pe.IsStaticDataVa(sb.DataVa(sb.Data.Length - 1)));
        Assert.False(pe.IsStaticDataVa(sb.TextVa(0)));

        // 第 4 节(.prot) 被严格忽略: 既不算静态数据, 也不映射到偏移
        Assert.False(pe.IsStaticDataVa(sb.ProtVa(0)));
        Assert.False(pe.TryVaToOff(sb.ProtVa(0), out _));

        // TryReadU32 边界
        sb.WriteU32(sb.Data, sb.Data.Length - 4, 0x12345678u);
        pe = SkillCensus.PeImage.TryParse(sb.Build(sectionCount: 3));
        Assert.NotNull(pe);
        Assert.True(pe!.TryReadU32(sb.DataVa(sb.Data.Length - 4), out uint u32));
        Assert.Equal(0x12345678u, u32);
        Assert.False(pe.TryReadU32(sb.DataVa(sb.Data.Length - 3), out _));

        // 截断的节表/越界节指针应被拒绝
        byte[] trunc = sb.Build(sectionCount: 3);
        Array.Resize(ref trunc, trunc.Length - 1);
        Assert.Null(SkillCensus.PeImage.TryParse(trunc));
    }

    [Fact]
    public void TryDecodeX86_CoversInstructionsPrefixesAndBounds()
    {
        // 空/越界返回 false
        Assert.False(SkillCensus.TryDecodeX86(Array.Empty<byte>(), 0, 0, 0x401000, out _));
        Assert.False(SkillCensus.TryDecodeX86(new byte[] { 0x90 }, -1, 1, 0x401000, out _));
        Assert.False(SkillCensus.TryDecodeX86(new byte[] { 0x66 }, 0, 1, 0x401000, out _)); // 仅前缀截断

        // mov edx, [eax+0x30c] (ReadsMemDisp 命中与不命中)
        byte[] movDisp = { 0x8B, 0x90, 0x0C, 0x03, 0x00, 0x00 };
        Assert.True(SkillCensus.TryDecodeX86(movDisp, 0, movDisp.Length, 0x401000, out var ins));
        Assert.Equal(SkillCensus.X86OpKind.Mov, ins.Kind);
        Assert.Equal(6, ins.Length);
        Assert.True(ins.ReadsMemDisp(0x30C));
        Assert.False(ins.ReadsMemDisp(0x308));

        // mod=3 寄存器-寄存器 mov 不算 ReadsMemDisp
        byte[] movReg = { 0x8B, 0xD0 };
        Assert.True(SkillCensus.TryDecodeX86(movReg, 0, movReg.Length, 0x401000, out ins));
        Assert.Equal(SkillCensus.X86OpKind.Mov, ins.Kind);
        Assert.False(ins.ReadsMemDisp(0));

        // 0F 84 rel32 (Jcc) 与 66 0F 84 rel16
        byte[] jcc32 = { 0x0F, 0x84, 0x10, 0x00, 0x00, 0x00 };
        Assert.True(SkillCensus.TryDecodeX86(jcc32, 0, jcc32.Length, 0x401000, out ins));
        Assert.Equal(SkillCensus.X86OpKind.Jcc, ins.Kind);
        Assert.True(ins.HasRelTarget);
        Assert.Equal(0x401016u, ins.RelTarget);

        // 0F 31 (rdtsc 无 ModRM) 与 0F 70 imm8
        byte[] rdtsc = { 0x0F, 0x31 };
        Assert.True(SkillCensus.TryDecodeX86(rdtsc, 0, rdtsc.Length, 0x401000, out ins));
        Assert.Equal(2, ins.Length);
        byte[] pshufw = { 0x0F, 0x70, 0xC1, 0x4E };
        Assert.True(SkillCensus.TryDecodeX86(pshufw, 0, pshufw.Length, 0x401000, out ins));
        Assert.Equal(4, ins.Length);
        Assert.Equal(0x4E, ins.Imm);

        // SIB base=5 disp32: 8B 04 25 10 00 00 00 (mod=0 rm=4 sib=0x25 -> base=5 disp32)
        byte[] sibDisp = { 0x8B, 0x04, 0x25, 0x10, 0x00, 0x00, 0x00 };
        Assert.True(SkillCensus.TryDecodeX86(sibDisp, 0, sibDisp.Length, 0x401000, out ins));
        Assert.Equal(7, ins.Length);
        Assert.True(ins.HasSib);
        Assert.Equal(5, ins.SibBase);
        Assert.Equal(0x10, ins.Disp);

        // addr16 mod=0 rm=6 disp16: 67 8B 06 34 12
        byte[] addr16 = { 0x67, 0x8B, 0x06, 0x34, 0x12 };
        Assert.True(SkillCensus.TryDecodeX86(addr16, 0, addr16.Length, 0x401000, out ins));
        Assert.Equal(5, ins.Length);
        Assert.Equal(0x1234, ins.Disp);

        // F6/0 test imm8 vs F6/2 not (无 imm)
        byte[] testImm = { 0xF6, 0xC0, 0x04 };
        Assert.True(SkillCensus.TryDecodeX86(testImm, 0, testImm.Length, 0x401000, out ins));
        Assert.Equal(SkillCensus.X86OpKind.Test, ins.Kind);
        Assert.Equal(3, ins.Length);
        Assert.Equal(4, ins.Imm);

        byte[] notOp = { 0xF6, 0xD0 };
        Assert.True(SkillCensus.TryDecodeX86(notOp, 0, notOp.Length, 0x401000, out ins));
        Assert.Equal(2, ins.Length);
        Assert.False(ins.HasImm);

        // 83/0 add, 83/5 sub, 83/7 cmp
        Assert.True(SkillCensus.TryDecodeX86(new byte[] { 0x83, 0xC4, 0x04 }, 0, 3, 0x401000, out ins));
        Assert.Equal(SkillCensus.X86OpKind.Add, ins.Kind);
        Assert.True(SkillCensus.TryDecodeX86(new byte[] { 0x83, 0xE8, 0x01 }, 0, 3, 0x401000, out ins));
        Assert.Equal(SkillCensus.X86OpKind.Sub, ins.Kind);
        Assert.True(SkillCensus.TryDecodeX86(new byte[] { 0x83, 0xF8, 0xFF }, 0, 3, 0x401000, out ins));
        Assert.Equal(SkillCensus.X86OpKind.Cmp, ins.Kind);
        Assert.Equal(-1, ins.Imm);

        // FF/2 call, FF/4 jmp, FF/6 push
        Assert.True(SkillCensus.TryDecodeX86(new byte[] { 0xFF, 0xD2 }, 0, 2, 0x401000, out ins));
        Assert.Equal(SkillCensus.X86OpKind.Call, ins.Kind);
        Assert.True(SkillCensus.TryDecodeX86(new byte[] { 0xFF, 0xE0 }, 0, 2, 0x401000, out ins));
        Assert.Equal(SkillCensus.X86OpKind.Jmp, ins.Kind);
        Assert.True(SkillCensus.TryDecodeX86(new byte[] { 0xFF, 0xF1 }, 0, 2, 0x401000, out ins));
        Assert.Equal(SkillCensus.X86OpKind.Push, ins.Kind);

        // 0x66 0x0F 0x84 rel16 (Jcc op16) 与 0x0F 0x3A 4-byte op
        Assert.True(SkillCensus.TryDecodeX86(new byte[] { 0x66, 0x0F, 0x84, 0x10, 0x00 }, 0, 5, 0x401000, out ins));
        Assert.Equal(SkillCensus.X86OpKind.Jcc, ins.Kind);
        Assert.Equal(5, ins.Length);
        Assert.True(SkillCensus.TryDecodeX86(new byte[] { 0x0F, 0x3A, 0x0F, 0xC1, 0x01 }, 0, 5, 0x401000, out ins));
        Assert.Equal(5, ins.Length);

        // ret imm16 / enter / far call / moffs / xor / cmp al / F7 test / jmp rel8
        Assert.True(SkillCensus.TryDecodeX86(new byte[] { 0xC2, 0x08, 0x00 }, 0, 3, 0x401000, out ins));
        Assert.Equal(SkillCensus.X86OpKind.Ret, ins.Kind);
        Assert.Equal(8, ins.Imm);
        Assert.True(SkillCensus.TryDecodeX86(new byte[] { 0xC8, 0x10, 0x00, 0x00 }, 0, 4, 0x401000, out ins));
        Assert.Equal(4, ins.Length);
        Assert.True(SkillCensus.TryDecodeX86(new byte[] { 0x9A, 0x01, 0x02, 0x03, 0x04, 0x05, 0x00 }, 0, 7, 0x401000, out ins));
        Assert.Equal(7, ins.Length);
        Assert.True(SkillCensus.TryDecodeX86(new byte[] { 0xA1, 0x40, 0x30, 0x20, 0x00 }, 0, 5, 0x401000, out ins));
        Assert.Equal(SkillCensus.X86OpKind.Mov, ins.Kind);
        Assert.Equal(0x00203040, ins.Disp);
        Assert.True(SkillCensus.TryDecodeX86(new byte[] { 0x67, 0xA1, 0x20, 0x10 }, 0, 4, 0x401000, out ins));
        Assert.Equal(4, ins.Length);
        Assert.Equal(0x1020, ins.Disp);
        Assert.True(SkillCensus.TryDecodeX86(new byte[] { 0x33, 0xC0 }, 0, 2, 0x401000, out ins));
        Assert.Equal(SkillCensus.X86OpKind.Xor, ins.Kind);
        Assert.True(SkillCensus.TryDecodeX86(new byte[] { 0x3C, 0x05 }, 0, 2, 0x401000, out ins));
        Assert.Equal(SkillCensus.X86OpKind.Cmp, ins.Kind);
        Assert.Equal(5, ins.Imm);
        Assert.True(SkillCensus.TryDecodeX86(new byte[] { 0xF7, 0xC0, 0x02, 0x00, 0x00, 0x00 }, 0, 6, 0x401000, out ins));
        Assert.Equal(SkillCensus.X86OpKind.Test, ins.Kind);
        Assert.Equal(2, ins.Imm);
        Assert.True(SkillCensus.TryDecodeX86(new byte[] { 0xEB, 0xFE }, 0, 2, 0x401000, out ins));
        Assert.Equal(SkillCensus.X86OpKind.Jmp, ins.Kind);
        Assert.Equal(0x401000u, ins.RelTarget);
    }

    [Fact]
    public void Helpers_CoverageLabelsPriorityAndCastability_MatchExactBoundaries()
    {
        Assert.Equal("0x00", SkillCensus.FormatHex(0));
        Assert.Equal("0x0d", SkillCensus.FormatHex(13));
        Assert.Equal("0x3f", SkillCensus.FormatHex(63));

        Assert.Equal("否", SkillCensus.DescribeStateRecipeCoverage(0, 5));
        Assert.Equal("部分(1/5)", SkillCensus.DescribeStateRecipeCoverage(1, 5));
        Assert.Equal("部分(4/5)", SkillCensus.DescribeStateRecipeCoverage(4, 5));
        Assert.Equal("是(全覆盖)", SkillCensus.DescribeStateRecipeCoverage(5, 5));
        Assert.Equal("是(全覆盖)", SkillCensus.DescribeStateRecipeCoverage(6, 5));

        // 优先级: Squirrel < Dispatch < LoopTable < BaseBuff < PerStatePointer < KeyHub
        Assert.Equal(SkillCensus.EntryKind.Squirrel, SkillCensus.ChoosePrimaryKind(new List<SkillCensus.EntryPoint>
        {
            new(0x11, SkillCensus.EntryKind.KeyHub),
            new(0x2A, SkillCensus.EntryKind.Squirrel),
            new(0x0D, SkillCensus.EntryKind.LoopTable),
        }));
        Assert.Equal(SkillCensus.EntryKind.Dispatch, SkillCensus.ChoosePrimaryKind(new List<SkillCensus.EntryPoint>
        {
            new(0x0D, SkillCensus.EntryKind.KeyHub),
            new(0x2A, SkillCensus.EntryKind.Dispatch),
        }));
        Assert.Equal(SkillCensus.EntryKind.BaseBuff, SkillCensus.ChoosePrimaryKind(new List<SkillCensus.EntryPoint>
        {
            new(0x11, SkillCensus.EntryKind.PerStatePointer),
            new(0x11, SkillCensus.EntryKind.BaseBuff),
        }));

        // 跨职业共享口径: 首职业有专属技能(如 1, 24), 非首职业仅通用后跳/倒地起身/基类 Buff(如 175)
        Assert.True(SkillCensus.IsCastableForJob(0, 1));
        Assert.False(SkillCensus.IsCastableForJob(1, 1));
        Assert.True(SkillCensus.IsCastableForJob(1, SkillIds.BackStep));
        Assert.True(SkillCensus.IsCastableForJob(1, SkillIds.QuickStand));
        Assert.True(SkillCensus.IsCastableForJob(1, 175));
        Assert.False(SkillCensus.IsCastableForJob(1, 24));

        Assert.True(SkillCensus.TryParseIntLiteral("0x1a", out int hexVal));
        Assert.Equal(26, hexVal);
        Assert.True(SkillCensus.TryParseIntLiteral("-0x1a", out int negHexVal));
        Assert.Equal(-26, negHexVal);
        Assert.True(SkillCensus.TryParseIntLiteral("-42", out int decVal));
        Assert.Equal(-42, decVal);
        Assert.False(SkillCensus.TryParseIntLiteral("not_num", out _));
    }

    [Fact]
    public void DiscoverKeyHelperVa_RequiresAtLeast100Sites()
    {
        var sb99 = new SyntheticPeBuilder();
        uint targetVa = sb99.TextVa(0x100);
        sb99.EmitRet(0x100);
        for (int k = 0; k < 99; k++)
        {
            int o = 0x400 + k * 36;
            sb99.Text[o] = 0x8B; sb99.Text[o + 1] = 0x90;
            BitConverter.GetBytes(0x918u).CopyTo(sb99.Text, o + 2);
            sb99.EmitCallRel32(o + 6, targetVa);
        }
        var pe99 = SkillCensus.PeImage.TryParse(sb99.Build(sectionCount: 3))!;
        Assert.Equal(0u, SkillCensus.DiscoverKeyHelperVa(pe99));

        var sb100 = new SyntheticPeBuilder();
        targetVa = sb100.TextVa(0x100);
        sb100.EmitRet(0x100);
        for (int k = 0; k < 100; k++)
        {
            int o = 0x400 + k * 36;
            sb100.Text[o] = 0x8B; sb100.Text[o + 1] = 0x90;
            BitConverter.GetBytes(0x918u).CopyTo(sb100.Text, o + 2);
            sb100.EmitCallRel32(o + 6, targetVa);
        }
        var pe100 = SkillCensus.PeImage.TryParse(sb100.Build(sectionCount: 3))!;
        Assert.Equal(targetVa, SkillCensus.DiscoverKeyHelperVa(pe100));
    }

    [Fact]
    public void WriteReport_MissingCharacterList_ReturnsErrorLine()
    {
        (byte[] emptyPvf, _) = TestData.BuildPvf(Array.Empty<TestData.PvfFileSpec>(), validChecksums: true);
        using var pvf = new PvfArchive(new MemoryStream(emptyPvf));
        var sw = new StringWriter();

        int code = SkillCensus.WriteReport(pvf, pe: null, sw);

        Assert.Equal(1, code);
        Assert.Equal(new[] { "  [失败] 读不到角色表" }, sw.ToString().TrimEnd('\r', '\n').Split(new[] { "\r\n", "\n" }, StringSplitOptions.None));
    }

    [Fact]
    public void WriteReport_SyntheticPvfAndPe_ExactSanitizedLinesAndAllScopes()
    {
        (PvfArchive pvf, byte[] peBytes) = BuildSyntheticWorld();
        using (pvf)
        {
            SkillCensus.PeImage pe = SkillCensus.PeImage.TryParse(peBytes)!;
            var sw = new StringWriter();
            bool SyntheticCastable(int job, int skill) => (job == 10 && skill == 904) || (job == 20 && (skill == 911 || skill == 921)) || (job == 30 && skill == 921);

            int code = SkillCensus.WriteReport(pvf, pe, sw, SyntheticCastable);
            Assert.Equal(0, code);

            string output = sw.ToString();
            string[] lines = output.TrimEnd('\r', '\n').Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);

            // 脱敏逐字检查: 任何真实/合成职业名、技能名、脚本路径都不能出现在输出中
            Assert.DoesNotContain("alpha", output, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("beta", output, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("gamma", output, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("delta", output, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Secret", output, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(".chr", output, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(".skl", output, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(".nut", output, StringComparison.OrdinalIgnoreCase);

            // 逐行手算字面期望断言
            var expected = new[]
            {
                "技能普查: 角色脚本共 4 个, 客户端二进制=已读入普通节",
                "",
                "一、分职业技能与起手路径汇总(严格匿名编号)",
                "职业   | 总技能 | 主动 | 被动 | 有指令主动 | 已有配方已能施放 | 起手匹配数(Squirrel/分派/循环表/基类/指针键/过程键/未匹配) | 可读原生状态数 | 原生状态集合",
                new string('-', 128),
                "职业甲  |      6 |    5 |    1 |          4 |                1 | 0/1/1/1/0/1/1                                 |              3 | 0x0d,0x11,0x2a",
                "职业乙  |      6 |    6 |    0 |          6 |                2 | 0/0/3/0/0/3/0                                 |              4 | 0x0d,0x11,0x2a,0x32",
                "职业丙  |      3 |    2 |    1 |          2 |                1 | 1/0/0/0/0/1/0                                 |              3 | 0x2a,0x32,0x35",
                "职业丁  |      2 |    2 |    0 |          2 |                0 | 1/0/0/0/1/0/0                                 |              2 | 0x31,0x36",
                "",
                "全职业主动技能已有配方已能施放合计: 4 (按职业作用域与基类共享表统计)",
                "",
                "二、跨职业原生状态号直方图(按可解锁主动技能数从大到小排序)",
                "状态号 | 涉及职业数 | 关联主动技能数 | 作用域     | 已有配方状态 | 已实现关联技能数 | 涉及职业",
                new string('-', 104),
                "0x11   |          2 |              4 | 基类共享(同码)         | 部分(1/4)        |                1 | 职业甲,职业乙",
                "0x2a   |          3 |              3 | 异类同号(各自状态)       | 否              |                0 | 职业甲,职业乙,职业丙",
                "0x0d   |          2 |              3 | 基类共享(同码)         | 部分(1/3)        |                1 | 职业甲,职业乙",
                "0x32   |          2 |              2 | 同C++类共享          | 是(全覆盖)         |                2 | 职业乙,职业丙",
                "0x31   |          1 |              1 | 单C++类局部          | 否              |                0 | 职业丁",
                "0x36   |          1 |              1 | 单C++类局部          | 否              |                0 | 职业丁",
            };

            Assert.Equal(expected, lines);
        }
    }

    [Fact]
    public void WriteReport_WithoutPe_StillExtractsSquirrelAndMarksBinaryMissing()
    {
        (PvfArchive pvf, _) = BuildSyntheticWorld();
        using (pvf)
        {
            var sw = new StringWriter();
            int code = SkillCensus.WriteReport(pvf, pe: null, sw, (_, _) => false);
            Assert.Equal(0, code);

            string[] lines = sw.ToString().TrimEnd('\r', '\n').Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            Assert.Equal("技能普查: 角色脚本共 4 个, 客户端二进制=缺失(仅统计脚本侧)", lines[0]);
            Assert.Equal("职业甲  |      6 |    5 |    1 |          4 |                0 | 0/0/0/0/0/0/5                                 |              0 | -", lines[5]);
            Assert.Equal("职业丙  |      3 |    2 |    1 |          2 |                0 | 1/0/0/0/0/0/1                                 |              2 | 0x2a,0x35", lines[7]);
            Assert.Equal("0x2a   |          1 |              1 | 单C++类局部          | 否              |                0 | 职业丙", lines[15]);
        }
    }

    [Fact]
    public void WriteReport_IndexLoopAndDescentAndOverflowJobLabels_WorkAsExpected()
    {
        // 验证下标步进循环表(!isPtrLoop) + TraceSetStates 浅下潜 1 层 + 超过 11 职业时的 "职业12" 标签 + 注释与负十六进制常量忽略
        var pe = new SyntheticPeBuilder();
        uint keyGetterVa = pe.TextVa(0x100); pe.EmitRet(0x100);
        uint setStateVa = pe.TextVa(0x120); pe.EmitRet(0x120);
        uint keyHelperVa = pe.TextVa(0x140); pe.EmitRet(0x140);

        var vtables = new uint[11];
        for (int i = 0; i < 11; i++)
        {
            int vtOff = i * 0x500;
            vtables[i] = pe.RdataVa(vtOff);
            int procOff = 0x10000 + i * 0x18000;
            int enterOff = procOff + 0x200;
            pe.EmitRet(procOff);
            pe.EmitRet(enterOff);
            pe.WriteU32(pe.Rdata, vtOff + 0x1F0, pe.TextVa(procOff));
            pe.WriteU32(pe.Rdata, vtOff + 0x29C, pe.TextVa(enterOff));
            pe.WriteU32(pe.Rdata, vtOff + 0x30C, setStateVa);
            pe.WriteU32(pe.Rdata, vtOff + 0x918, keyGetterVa);
        }

        int dummyBaseOff = 0x120000;
        for (int k = 0; k < 100; k++)
        {
            int o = dummyBaseOff + k * 36;
            pe.Text[o] = 0x8B; pe.Text[o + 1] = 0x90;
            BitConverter.GetBytes(0x918u).CopyTo(pe.Text, o + 2);
            pe.EmitCallRel32(o + 6, keyHelperVa);
        }

        // 2 个职业的构造与跳转表(让 job 0..11 共 12 个职业都能触发分析)
        int ctor1 = 0x110000;
        int pC = pe.EmitMovEaxImm(ctor1, vtables[1]);
        pe.EmitRet(pC);
        int sw = 0x110200;
        int tbl = 0x110300;
        for (int j = 0; j < 12; j++)
        {
            int ce = sw + j * 0x10;
            int r = pe.EmitCallRel32(ce, pe.TextVa(ctor1));
            pe.EmitRet(r);
            pe.WriteU32(pe.Text, tbl + j * 4, pe.TextVa(ce));
        }

        // Class 1 (proc=0x28000): 1) 下标循环表 (.data [931, 932, 933] 但 cmp esi, 2 截断为 2 项) + 浅下潜辅助函数 -> 0x37
        pe.WriteU32(pe.Data, 0x40, 931u);
        pe.WriteU32(pe.Data, 0x44, 932u);
        pe.WriteU32(pe.Data, 0x48, 933u);
        pe.WriteU32(pe.Data, 0x4C, 0u);
        int helperOff = 0x28400;
        int h = pe.EmitSetState(helperOff, 0x37);
        pe.EmitRet(h);

        int idxSite = 0x28060;
        // mov ecx, [esi*4 + DataVa(0x40)] => 8B 0C B5 <disp32>
        pe.Text[idxSite++] = 0x8B; pe.Text[idxSite++] = 0x0C; pe.Text[idxSite++] = 0xB5;
        BitConverter.GetBytes(pe.DataVa(0x40)).CopyTo(pe.Text, idxSite);
        idxSite += 4;
        pe.Text[idxSite++] = 0x51; // push ecx
        idxSite = pe.EmitCallRel32(idxSite, keyHelperVa);
        pe.Text[idxSite++] = 0x83; pe.Text[idxSite++] = 0xF8; pe.Text[idxSite++] = 0xFF;
        int idxJe = idxSite; idxSite += 2;
        idxSite = pe.EmitCallRel32(idxSite, pe.TextVa(helperOff));
        pe.EmitJeRel8(idxJe, idxSite);
        // cmp esi, 2 => 83 FE 02 (curVa > callVa 且 imm==2)
        pe.Text[idxSite++] = 0x83; pe.Text[idxSite++] = 0xFE; pe.Text[idxSite++] = 0x02;
        pe.EmitRet(idxSite);

        var pool = new List<string>();
        byte[] BuildList(params (int Key, string Val)[] rows)
        {
            var tb = new TokenStreamBuilder(pool);
            foreach (var (k, v) in rows) tb.Int(k).Str(v);
            return tb.Bytes();
        }
        byte[] MakeSkill(bool active = true)
        {
            var tb = new TokenStreamBuilder(pool);
            tb.Tag("[type]").Str(active ? "[active]" : "[passive]");
            if (active) tb.Tag("[command]").Str("X");
            return tb.Bytes();
        }
        var charRows = Enumerable.Range(1, 12).Select(i => (i, $"c{i}/c{i}.chr")).ToArray();
        var skListRows = Enumerable.Range(1, 12).Select(i => (i, i == 12 ? "s12.lst" : i == 11 ? "s11.lst" : "s_empty.lst")).ToArray();
        var files = new List<TestData.PvfFileSpec>
        {
            new("character/character.lst", BuildList(charRows), 0),
            new("skill/skilllist.lst", BuildList(skListRows), 0),
            new("skill/s_empty.lst", BuildList(), 0),
            new("skill/s11.lst", BuildList((934, "s934.skl")), 0),
            new("skill/s12.lst", BuildList((931, "s931.skl"), (932, "s932.skl"), (933, "s933.skl")), 0),
            new("skill/s931.skl", MakeSkill(true), 0),
            new("skill/s932.skl", MakeSkill(true), 0),
            new("skill/s933.skl", MakeSkill(true), 0),
            new("skill/s934.skl", MakeSkill(false), 0),
            new("sqr/loadstate.nut", Encoding.UTF8.GetBytes("sq_RunScript(\"sq12.nut\");\n"), 0),
            new("sqr/hdr12.nut", Encoding.UTF8.GetBytes(
                "// COMMENTED_STATE <- 0x39\n" +
                "local NEG_STATE <- -0x10;\n" +
                "const ZERO_STATE = 0x00;\n" +
                "const GOOD_STATE = 0x38;\n"), 0),
            new("sqr/sq12.nut", Encoding.UTF8.GetBytes(
                "pushScriptFiles(\"hdr12.nut\");\n" +
                "IRDSQRCharacter.pushState(11, \"x.nut\", \"X\", ZERO_STATE, 934);\n" +
                "IRDSQRCharacter.pushState(12, \"x.nut\", \"X\", NEG_STATE, 931);\n" +
                "IRDSQRCharacter.pushState(12, \"x.nut\", \"X\", COMMENTED_STATE, 931);\n" +
                "IRDSQRCharacter.pushState(12, \"x.nut\", \"X\", ZERO_STATE, 932);\n" +
                "IRDSQRCharacter.pushState(12, \"x.nut\", \"X\", GOOD_STATE, 932);\n"), 0),
        };
        files.Insert(0, new TestData.PvfFileSpec("stringtable.bin", new TokenStreamBuilder(pool).StringTableBytes(), 0));
        (byte[] pvfBytes, _) = TestData.BuildPvf(files, validChecksums: true);

        using var pvf = new PvfArchive(new MemoryStream(pvfBytes));
        var parsedPe = SkillCensus.PeImage.TryParse(pe.Build(sectionCount: 3))!;
        var writer = new StringWriter();
        Assert.Equal(0, SkillCensus.WriteReport(pvf, parsedPe, writer, (_, _) => false));

        string[] lines = writer.ToString().TrimEnd('\r', '\n').Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
        Assert.Equal("技能普查: 角色脚本共 12 个, 客户端二进制=已读入普通节", lines[0]);
        Assert.Equal("职业子  |      1 |    0 |    1 |          0 |                0 | 0/0/0/0/0/0/0                                 |              1 | 0x00", lines[15]);
        Assert.Equal("职业12 |      3 |    3 |    0 |          3 |                0 | 1/0/1/0/0/0/1                                 |              3 | 0x00,0x37,0x38", lines[16]);
        Assert.Equal("0x37   |          1 |              2 | 单C++类局部          | 否              |                0 | 职业12", lines[23]);
        Assert.Equal("0x00   |          1 |              1 | 基类共享(同码)         | 否              |                0 | 职业12", lines[24]);
        Assert.Equal("0x38   |          1 |              1 | 单C++类局部          | 否              |                0 | 职业12", lines[25]);
    }

    [Fact]
    public void DescribeStateRecipeCoverageAndPeMzValidationHandleZeroAndCorruptedHeaders()
    {
        Assert.Equal("否", SkillCensus.DescribeStateRecipeCoverage(0, 0));
        Assert.Equal("否", SkillCensus.DescribeStateRecipeCoverage(0, 5));
        Assert.Equal("部分(2/5)", SkillCensus.DescribeStateRecipeCoverage(2, 5));
        Assert.Equal("是(全覆盖)", SkillCensus.DescribeStateRecipeCoverage(5, 5));

        var validPe = new SyntheticPeBuilder().Build(sectionCount: 3);
        Assert.NotNull(SkillCensus.PeImage.TryParse(validPe));

        var badM = (byte[])validPe.Clone();
        badM[0] = (byte)'X';
        Assert.Null(SkillCensus.PeImage.TryParse(badM));

        var badZ = (byte[])validPe.Clone();
        badZ[1] = (byte)'Y';
        Assert.Null(SkillCensus.PeImage.TryParse(badZ));

        // 阶段 2a 职业作用域接入校验: 跨职业配方与共享基类项生效,首职业局部项不泄漏给其它职业
        Assert.True(SkillCensus.IsCastableForJob(9, 1));
        Assert.False(SkillCensus.IsCastableForJob(3, 1));      // 取一个没有任何职业专属登记的职业(枪手系两个职业有自己的登记,不适合当"首职业局部项不外泄"的对照)
        Assert.True(SkillCensus.IsCastableForJob(2, SkillIds.BackStep));
        Assert.False(SkillCensus.IsCastableForJob(-1, SkillIds.BackStep));
    }

    // ------------------------------------------------------------------ 变异测试补缺口(r19 修补一)
    // 下面 7 组用例补的是集成者变异测试里"现有测试全绿也杀不死"的缺口:普通节访问器的节数边界、
    // 逐状态指针写入的 C7 三种 ModRM 写法、无置状态调用时的 -1 哨兵、技能号 1 的下界、add esp 清栈的判断。
    // 全部用合成映像与合成编号,期望值手算,不依赖墙钟与执行顺序。

    /// <summary>骨架里第 <paramref name="cls"/> 个类的过程入口在 .text 里的偏移(类与类相隔 0x18000,进入入口在其后 0x200)。</summary>
    private static int ClassProcOff(int cls) => 0x10000 + cls * 0x18000;

    /// <summary>
    /// 最小的"能被 <see cref="SkillCensus.Analyze"/> 识别"的合成映像骨架:11 张 Character 虚表(.rdata 里相隔 0x500,
    /// 共享 +0x918 按键读取槽与 +0x30c 切状态槽,+0x1f0/+0x29c 各不相同)、100 处 `mov edx,[eax+0x918]; call keyHelper`
    /// (凑够按键助手的发现门限)、其余 .text 全是 0xCC。只放骨架,不放任何技能起手点。
    /// </summary>
    private static (SyntheticPeBuilder Pe, uint[] Vtables, uint KeyHelperVa) BuildClassSkeleton(uint imageBase = SyntheticPeBuilder.ImageBase)
    {
        var pe = new SyntheticPeBuilder { Base = imageBase };
        uint keyGetterVa = pe.TextVa(0x100);
        pe.EmitRet(0x100);
        uint setStateVa = pe.TextVa(0x120);
        pe.EmitRet(0x120);
        uint keyHelperVa = pe.TextVa(0x140);
        pe.EmitRet(0x140);

        var vtables = new uint[11];
        for (int i = 0; i < 11; i++)
        {
            int vtOff = i * 0x500;
            int procOff = ClassProcOff(i);
            vtables[i] = pe.RdataVa(vtOff);
            pe.EmitRet(procOff);
            pe.EmitRet(procOff + 0x200);
            pe.WriteU32(pe.Rdata, vtOff + 0x1F0, pe.TextVa(procOff));
            pe.WriteU32(pe.Rdata, vtOff + 0x29C, pe.TextVa(procOff + 0x200));
            pe.WriteU32(pe.Rdata, vtOff + 0x30C, setStateVa);
            pe.WriteU32(pe.Rdata, vtOff + 0x918, keyGetterVa);
        }

        for (int k = 0; k < 100; k++)
        {
            int o = 0x120000 + k * 36;
            pe.Text[o] = 0x8B;
            pe.Text[o + 1] = 0x90;
            BitConverter.GetBytes(0x918u).CopyTo(pe.Text, o + 2);
            pe.EmitCallRel32(o + 6, keyHelperVa);
        }
        return (pe, vtables, keyHelperVa);
    }

    /// <summary>
    /// 一个按键助手起手调用点:`prefix; call keyHelper; cmp eax,-1; je skip; body; skip: ret`
    /// (与 BuildSyntheticWorld 里的 EmitKeyHubSite 同形,但前导与 `je` 之后的内容由调用方决定)。返回 ret 之后的偏移。
    /// </summary>
    private static int EmitHubSite(SyntheticPeBuilder pe, uint keyHelperVa, int off, Func<int, int> prefix, Func<int, int> body)
    {
        int q = prefix(off);
        q = pe.EmitCallRel32(q, keyHelperVa);
        pe.Text[q++] = 0x83; pe.Text[q++] = 0xF8; pe.Text[q++] = 0xFF; // cmp eax, -1
        int je = q;
        q += 2;
        q = body(q);
        pe.EmitJeRel8(je, q);
        return pe.EmitRet(q);
    }

    /// <summary>对合成映像直接跑原生分析(空脚本库、只传 1 个职业:跳过与本组用例无关的工厂职业继承推断)。</summary>
    private static SkillCensus.NativeAnalysis AnalyzeSkeleton(SyntheticPeBuilder pe)
    {
        (byte[] emptyPvf, _) = TestData.BuildPvf(Array.Empty<TestData.PvfFileSpec>(), validChecksums: true);
        using var pvf = new PvfArchive(new MemoryStream(emptyPvf));
        SkillCensus.PeImage image = SkillCensus.PeImage.TryParse(pe.Build(sectionCount: 3));
        Assert.NotNull(image);
        return SkillCensus.Analyze(pvf, image, new[] { 0 });
    }

    private static List<SkillCensus.EntryPoint> EntriesOf(SkillCensus.NativeAnalysis analysis, uint vtable, int skillId)
    {
        Assert.True(analysis.ClassEntries.TryGetValue(vtable, out Dictionary<int, List<SkillCensus.EntryPoint>> bySkill), "该类没有登记任何起手点");
        Assert.True(bySkill.TryGetValue(skillId, out List<SkillCensus.EntryPoint> entries), "该类没有登记这个技能号");
        return entries;
    }

    /// <summary>在类 1 的过程区放一个以 `push skillId` 起头的起手点,<paramref name="body"/> 决定 `je` 之后的内容,返回该技能号登记的入口点。</summary>
    private static List<SkillCensus.EntryPoint> EntriesOfSingleSite(int skillId, Func<SyntheticPeBuilder, int, int> body)
    {
        (SyntheticPeBuilder pe, uint[] vtables, uint keyHelperVa) = BuildClassSkeleton();
        EmitHubSite(pe, keyHelperVa, ClassProcOff(1) + 0x60, q => pe.EmitPushImm(q, skillId), q => body(pe, q));
        return EntriesOf(AnalyzeSkeleton(pe), vtables[1], skillId);
    }

    [Fact]
    public void PeImage_ZeroAndSingleOrdinarySection_OnlyTextWindowIsExposedAndRdataAccessorsStayZero()
    {
        // 手算(合成映像):ImageBase=0x00400000;.text:RVA 0x1000、原始大小 0x140000、原始偏移=节头区对齐后的 0x200。
        // 节表起于 0x80+24+0xE0=0x178,0/1 个节时 0x178+40n ≤ 0x200,节头区按 0x200 对齐后恰为 0x200。
        var sb = new SyntheticPeBuilder();

        // 0 个节:TryParse 给出空节表映像,所有节访问器与按 VA 的判定都是 0 / false,且不抛异常
        SkillCensus.PeImage none = SkillCensus.PeImage.TryParse(sb.Build(sectionCount: 0));
        Assert.NotNull(none);
        Assert.Equal((0u, 0u, 0u, 0), (none.TextStartVa, none.TextEndVa, none.TextRawOffset, none.TextRawSize));
        Assert.Equal((0u, 0u, 0u, 0), (none.RdataStartVa, none.RdataEndVa, none.RdataRawOffset, none.RdataRawSize));
        Assert.False(none.IsTextVa(sb.TextVa(0)));
        Assert.False(none.IsRdataVa(sb.RdataVa(0)));
        Assert.False(none.IsStaticDataVa(sb.RdataVa(0)));
        Assert.False(none.TryVaToOff(sb.TextVa(0), out _));

        // 只有 1 个普通节(.text):TextStartVa = ImageBase + TextRva = 0x00401000;
        // TextEndVa = 0x00401000 + 0x140000 = 0x00541000;原始偏移 0x200;原始大小 0x140000。
        SkillCensus.PeImage one = SkillCensus.PeImage.TryParse(sb.Build(sectionCount: 1));
        Assert.NotNull(one);
        Assert.Equal(0x00401000u, SyntheticPeBuilder.ImageBase + SyntheticPeBuilder.TextRva);
        Assert.Equal(0x00401000u, one.TextStartVa);
        Assert.Equal(0x00541000u, one.TextEndVa);
        Assert.Equal(0x200u, one.TextRawOffset);
        Assert.Equal(0x140000, one.TextRawSize);

        // 没有第二节:.rdata 的四个访问器全为 0(尤其 RdataRawOffset 不能越界取 [1] 抛异常)
        Assert.Equal(0u, one.RdataStartVa);
        Assert.Equal(0u, one.RdataEndVa);
        Assert.Equal(0u, one.RdataRawOffset);
        Assert.Equal(0, one.RdataRawSize);

        // 依赖这些访问器的按 VA 判定也跟着自洽:.text 边界内外、.rdata/.data 一律不认、.text 内偏移 = 0x200 + 0x10
        Assert.False(one.IsTextVa(0x00401000u - 1));
        Assert.True(one.IsTextVa(0x00401000u));
        Assert.True(one.IsTextVa(0x00541000u - 1));
        Assert.False(one.IsTextVa(0x00541000u));
        Assert.False(one.IsRdataVa(sb.RdataVa(0)));
        Assert.False(one.IsStaticDataVa(sb.RdataVa(0)));
        Assert.False(one.TryVaToOff(sb.RdataVa(0), out _));
        Assert.True(one.TryVaToOff(0x00401010u, out int textOff));
        Assert.Equal(0x210, textOff);
    }

    [Fact]
    public void PeImage_TwoThreeAndFourSections_ExposeHandComputedTextAndRdataWindows()
    {
        // 手算:节表起于 0x80+24+0xE0=0x178,每节 40 字节,节头区按 0x200 对齐后才是 .text 的原始偏移:
        //   2 节 0x178+80=0x1C8 → 0x200;3 节 0x178+120=0x1F0 → 0x200;4 节 0x178+160=0x218 → 0x400。
        // .text 原始大小 0x140000,所以 .rdata 原始偏移 = .text 原始偏移 + 0x140000(0x140200 / 0x140200 / 0x140400)。
        // .text:RVA 0x1000 → VA 0x00401000..0x00541000;.rdata:RVA 0x200000、大小 0x8000 → VA 0x00600000..0x00608000。
        // 第 3 节(.data)与第 4 节(.prot)不进这两组访问器。
        var sb = new SyntheticPeBuilder();
        foreach ((int sections, uint textRaw, uint rdataRaw) in new[] { (2, 0x200u, 0x140200u), (3, 0x200u, 0x140200u), (4, 0x400u, 0x140400u) })
        {
            SkillCensus.PeImage pe = SkillCensus.PeImage.TryParse(sb.Build(sectionCount: sections));
            Assert.NotNull(pe);
            Assert.Equal((0x00401000u, 0x00541000u, textRaw, 0x140000), (pe.TextStartVa, pe.TextEndVa, pe.TextRawOffset, pe.TextRawSize));
            Assert.Equal((0x00600000u, 0x00608000u, rdataRaw, 0x8000), (pe.RdataStartVa, pe.RdataEndVa, pe.RdataRawOffset, pe.RdataRawSize));
            Assert.Equal(0x00600000u, SyntheticPeBuilder.ImageBase + SyntheticPeBuilder.RdataRva);
        }
    }

    [Fact]
    public void Analyze_PerStatePointersWrittenByC7WithEachModRmForm_AreAllRecognised()
    {
        // 类 4:过程入口 .text 偏移 0x70000、进入入口 0x70200。四个"逐状态函数"各自前面是 CC 填充,放在进入入口前 0x600/0x500/0x400/0x300 处,
        // 每个函数里是一个按键助手起手点(技能号 941/942/943/944 → 状态 0x31/0x33/0x34/0x35)。
        // 逐状态函数是否按"逐状态指针"登记,取决于它自己的入口有没有被指针扫描认出来(每个函数各自独立判定,不会被相邻函数带上)。
        // 类 4 的初始化代码(0x70060 起)里先有一个合成大偏移 dword 0x7134(落在 0x7000..0x8000,触发"逐状态指针数组"扫描),
        // 再用四种 C7 写法(三种 mov dword ptr [..], imm32 + 一种 mov r32, imm32)各写一个指向这些函数入口的代码指针。
        // 每条 C7 前面一个字节都不是 ModRM 的合理值:读前一字节会判到别的分支,立即数位置就错了。
        (SyntheticPeBuilder pe, uint[] vtables, uint keyHelperVa) = BuildClassSkeleton();
        const int cls = 4;
        const uint largeOffset = 0x7134;
        int procOff = ClassProcOff(cls); // 0x70000
        int[] fnOffs = { procOff - 0x600, procOff - 0x500, procOff - 0x400, procOff - 0x300 };
        int[] skills = { 941, 942, 943, 944 };
        int[] states = { 0x31, 0x33, 0x34, 0x35 };
        for (int i = 0; i < fnOffs.Length; i++)
        {
            int state = states[i];
            int skill = skills[i];
            EmitHubSite(pe, keyHelperVa, fnOffs[i], q => pe.EmitPushImm(q, skill), q => pe.EmitSetState(q, state));
        }

        int p = procOff + 0x60;
        BitConverter.GetBytes(largeOffset).CopyTo(pe.Text, p);
        p += 4;

        // 写法一(mod=01):mov dword ptr [eax+0x10], fn0  =>  C7 40 10 imm32;立即数在 +3;前一字节故意是 0x90(读成 mod=10 → 立即数在 +6)
        pe.Text[p++] = 0x90;
        pe.Text[p++] = 0xC7; pe.Text[p++] = 0x40; pe.Text[p++] = 0x10;
        BitConverter.GetBytes(pe.TextVa(fnOffs[0])).CopyTo(pe.Text, p);
        p += 4;

        // 写法二(mod=10):mov dword ptr [eax+0x7134], fn1  =>  C7 80 34 71 00 00 imm32;立即数在 +6;前一字节故意是 0xCC(读成默认 → 立即数在 +2)
        pe.Text[p++] = 0xCC;
        pe.Text[p++] = 0xC7; pe.Text[p++] = 0x80;
        BitConverter.GetBytes(largeOffset).CopyTo(pe.Text, p);
        p += 4;
        BitConverter.GetBytes(pe.TextVa(fnOffs[1])).CopyTo(pe.Text, p);
        p += 4;

        // 写法三(mod=00、rm=5):mov dword ptr [abs32], fn2  =>  C7 05 abs32 imm32;立即数在 +6;前一字节故意是 0xCC
        pe.Text[p++] = 0xCC;
        pe.Text[p++] = 0xC7; pe.Text[p++] = 0x05;
        BitConverter.GetBytes(pe.DataVa(0x100)).CopyTo(pe.Text, p);
        p += 4;
        BitConverter.GetBytes(pe.TextVa(fnOffs[2])).CopyTo(pe.Text, p);
        p += 4;

        // 写法四(mod=11,"其余"分支):mov ecx, fn3  =>  C7 C1 imm32;立即数在 +2;前一字节故意是 0x90(读成 mod=10 → 立即数在 +6)
        pe.Text[p++] = 0x90;
        pe.Text[p++] = 0xC7; pe.Text[p++] = 0xC1;
        BitConverter.GetBytes(pe.TextVa(fnOffs[3])).CopyTo(pe.Text, p);
        p += 4;
        pe.EmitRet(p);

        SkillCensus.NativeAnalysis analysis = AnalyzeSkeleton(pe);

        // 四个函数入口的指针都被认出来 → 函数里的起手点按"逐状态指针"登记(PerStatePointer),而不是普通的按键助手点(KeyHub)
        for (int i = 0; i < fnOffs.Length; i++)
        {
            Assert.Equal(new[] { new SkillCensus.EntryPoint(states[i], SkillCensus.EntryKind.PerStatePointer) },
                EntriesOf(analysis, vtables[cls], skills[i]));
        }
    }

    [Fact]
    public void Analyze_CallSiteWithoutAnySetStateCall_RecordsPureCallSentinelMinusOne()
    {
        // 起手点里没有 `mov edx,[eax+0x30c]`:只有一个无关的 `push 5; call edx`(没读 +0x30c 槽,不算置状态)。
        // 没找到任何状态时按"纯调用/切换"登记哨兵状态 -1;不是别的数。
        List<SkillCensus.EntryPoint> entries = EntriesOfSingleSite(961, (pe, q) =>
        {
            q = pe.EmitPushImm(q, 5);
            return pe.EmitCallEdx(q);
        });

        Assert.Equal(new[] { new SkillCensus.EntryPoint(-1, SkillCensus.EntryKind.KeyHub) }, entries);
        Assert.DoesNotContain(entries, e => e.StateId == -2);
        Assert.DoesNotContain(entries, e => e.StateId == 5);
    }

    [Fact]
    public void Analyze_StackConstantRunIds_KeepOneAndNineNineNineAndDropZeroAndOneThousand()
    {
        // 栈常量数组分支的"首项不校验范围":数组的第一项可以是 0 或 1000(非法),其后各项必须在 1..999 才继续。
        // 类 1 的起手点:[ebp-0x20]=0、[ebp-0x1c]=1、[ebp-0x18]=999 → 技能号序列 [0, 1, 999] → 0 被丢弃,1 与 999 保留(1 是合法下界)。
        // 类 2 的起手点:[ebp-0x20]=1000、[ebp-0x1c]=2、[ebp-0x18]=3 → 序列 [1000, 2, 3] → 1000 被丢弃,2 与 3 保留(证明这个点确实被处理过)。
        // 前导最后是 push eax(寄存器不是已知常量),所以技能号来源只能是栈常量数组。
        (SyntheticPeBuilder pe, uint[] vtables, uint keyHelperVa) = BuildClassSkeleton();
        EmitHubSite(pe, keyHelperVa, ClassProcOff(1) + 0x60, q =>
        {
            q = pe.EmitStackConst(q, -0x20, 0);
            q = pe.EmitStackConst(q, -0x1C, 1);
            q = pe.EmitStackConst(q, -0x18, 999);
            pe.Text[q++] = 0x50; // push eax
            return q;
        }, q => pe.EmitSetState(q, 0x2A));
        EmitHubSite(pe, keyHelperVa, ClassProcOff(2) + 0x60, q =>
        {
            q = pe.EmitStackConst(q, -0x20, 1000);
            q = pe.EmitStackConst(q, -0x1C, 2);
            q = pe.EmitStackConst(q, -0x18, 3);
            pe.Text[q++] = 0x50; // push eax
            return q;
        }, q => pe.EmitSetState(q, 0x2A));

        SkillCensus.NativeAnalysis analysis = AnalyzeSkeleton(pe);

        // 全部类里登记过的技能号恰好是 {1, 2, 3, 999}:0 与 1000 一个都不在
        int[] allIds = analysis.ClassEntries.Values.SelectMany(m => m.Keys).OrderBy(k => k).ToArray();
        Assert.Equal(new[] { 1, 2, 3, 999 }, allIds);

        var loopTable = new[] { new SkillCensus.EntryPoint(0x2A, SkillCensus.EntryKind.LoopTable) };
        Assert.Equal(loopTable, EntriesOf(analysis, vtables[1], 1));
        Assert.Equal(loopTable, EntriesOf(analysis, vtables[1], 999));
        Assert.Equal(loopTable, EntriesOf(analysis, vtables[2], 2));
        Assert.Equal(loopTable, EntriesOf(analysis, vtables[2], 3));
        Assert.DoesNotContain(0, analysis.ClassEntries[vtables[1]].Keys);
        Assert.DoesNotContain(1000, analysis.ClassEntries[vtables[2]].Keys);
    }

    [Fact]
    public void Analyze_AddEspBeforeSetStateCall_ClearsPushedArgumentsSoNoStateIsRecorded()
    {
        // `push 7; add esp,4; mov edx,[eax+0x30c]; call edx`:置状态调用前没有新的 push,栈已被 `add esp,4`(83 C4 04:mod=3、rm=4)清掉,
        // 7 不再是置状态的参数 → 不记 7,整个起手点落到"没找到状态"的 -1 哨兵。
        List<SkillCensus.EntryPoint> entries = EntriesOfSingleSite(971, (pe, q) =>
        {
            q = pe.EmitPushImm(q, 7);
            q = pe.EmitAddRegImm8(q, 0xC4, 4);
            q = pe.EmitMovEdxSetStateSlot(q);
            return pe.EmitCallEdx(q);
        });

        Assert.Equal(new[] { new SkillCensus.EntryPoint(-1, SkillCensus.EntryKind.KeyHub) }, entries);
        Assert.DoesNotContain(entries, e => e.StateId == 7);
    }

    [Fact]
    public void Analyze_AddToOtherRegisterBeforeSetStateCall_KeepsStackTopAsStateArgument()
    {
        // `push 9; add eax,4; mov edx,[eax+0x30c]; call edx`:`add` 的目标是 eax(83 C0 04:mod=3、rm=0)而不是 esp,不清栈,
        // 栈顶的 9 仍是置状态参数 → 必须记成状态 9(不是 -1)。
        List<SkillCensus.EntryPoint> entries = EntriesOfSingleSite(972, (pe, q) =>
        {
            q = pe.EmitPushImm(q, 9);
            q = pe.EmitAddRegImm8(q, 0xC0, 4);
            q = pe.EmitMovEdxSetStateSlot(q);
            return pe.EmitCallEdx(q);
        });

        Assert.Equal(new[] { new SkillCensus.EntryPoint(9, SkillCensus.EntryKind.KeyHub) }, entries);
        Assert.DoesNotContain(entries, e => e.StateId == -1);
    }

    // ------------------------------------------------------------------ M0-a:`dnf skill-census --detail`("三、单职业分状态明细")
    // 神枪手线 M0:--detail 默认关闭;打开后在既有输出末尾空一行,追加"三、单职业分状态明细(严格匿名编号)"(只看 IsGunner 为真的两个职业)。
    // 下面的用例钉住:默认输出不变、明细逐行字面期望(手算)、一个技能映射到两个状态、没有入口、共享与类专属混合、
    // 三类互斥且合计等于主动技能数、请求的职业不在角色表、输出只含固定词与数字(不泄漏任何名字)。
    // 夹具 BuildGunnerShapedWorld 是数据驱动的小世界:给每个职业一张技能表,按角色表里升序的位置依次对应第 1、2、3… 个合成类。
    // 全部合成编号与合成名字,期望值手算,不读任何真数据。

    /// <summary>合成技能:技能号、是不是主动、有没有 [command]、起手点落到的状态(每个状态一个按键助手起手点;<see cref="PureCall"/> = 只有没置状态的"纯调用"起手点;空 = 没有任何起手点)。</summary>
    private sealed record DetailSkill(int Id, bool Active, bool Command, int[] States);

    /// <summary>起手点里没有置状态调用时,分析登记的哨兵状态号(见 Analyze_CallSiteWithoutAnySetStateCall_RecordsPureCallSentinelMinusOne)。</summary>
    private const int PureCall = -1;

    private static DetailSkill Act(int id, params int[] states) => new(id, true, true, states);

    private static DetailSkill ActNoCmd(int id, params int[] states) => new(id, true, false, states);

    private static DetailSkill PassiveSkill(int id) => new(id, false, false, Array.Empty<int>());

    /// <summary>职业 0(不是枪手,只用来占第 1 个位置、让工厂跳转表至少有 2 项):它的两个技能绝不能出现在明细里。</summary>
    private static DetailSkill[] FillerSkills() => new[] { Act(1, 0x11), Act(2, 0x2a) };

    /// <summary>
    /// 第一个枪手职业的技能表(手算期望见 <see cref="ExpectedFirstGunnerBlock"/>):
    /// 101/102 只落共享 0x11;103 无指令、落共享 0x0c(低于 0x13 但不在已知共享表里);104 落 0xfe(高于 0x13,只靠已知共享表算共享);
    /// 105 落 0x13(恰好等于下限,类专属);106/107 落类专属 0x2a;108 无指令、同时落类专属 0x2a 与共享 0x11(一个技能映射两个状态);
    /// 109 同时落两个共享状态 0x11 与 0x0c;110 没有任何起手点(无入口);111 只有纯调用哨兵入口(有入口但没有状态号);112 是被动。
    /// </summary>
    private static DetailSkill[] GunnerSkills() => new[]
    {
        Act(101, 0x11),
        Act(102, 0x11),
        ActNoCmd(103, 0x0c),
        Act(104, 0xfe),
        Act(105, 0x13),
        Act(106, 0x2a),
        Act(107, 0x2a),
        ActNoCmd(108, 0x2a, 0x11),
        Act(109, 0x11, 0x0c),
        Act(110),
        Act(111, PureCall),
        PassiveSkill(112),
    };

    /// <summary>第二个枪手职业的技能表(手算期望见 <see cref="ExpectedSecondGunnerBlock"/>):同样的状态号 0x2a 在这里只有 1 个技能(各职业各算各的)。</summary>
    private static DetailSkill[] FemaleGunnerSkills() => new[]
    {
        Act(201, 0x2a),
        Act(202, 0x2b),
        Act(203, 0x2b),
        Act(204, 0x2b),
        Act(205, 0x11),
        PassiveSkill(206),
    };

    /// <summary>"已能施放"的合成判定:第一个枪手职业的 101/108/110/111,第二个枪手职业的 205(别的职业一律不能)。</summary>
    private static bool DetailCastable(int job, int skill) =>
        (job == JobCombatProfile.GunnerJob && (skill == 101 || skill == 108 || skill == 110 || skill == 111))
        || (job == JobCombatProfile.FemaleGunnerJob && skill == 205);

    /// <summary>
    /// 数据驱动的合成世界:<paramref name="jobs"/> 按职业号升序给出(与角色表的升序一致),第 i 个(从 0 数)职业对应第 i+1 个合成类(类 0 是基类);
    /// 工厂跳转表第 i 项调用第 i+1 个类的构造(构造先调基类构造再写自己的虚表)。技能的每个入口状态在所属类的过程区放一个按键助手起手点:
    /// `push 技能号; call keyHelper; cmp eax,-1; je skip; mov edx,[eax+0x30c]; push 状态; call edx; skip: ret`
    /// (<see cref="PureCall"/> 则是 `push 5; call edx`,没读 +0x30c 槽,登记成哨兵 -1)。技能列表、技能脚本与角色表全是合成的,不含 .chr 与 Squirrel。
    /// </summary>
    private static (PvfArchive Pvf, byte[] PeBytes) BuildGunnerShapedWorld(params (int Job, DetailSkill[] Skills)[] jobs)
    {
        (SyntheticPeBuilder pe, uint[] vtables, uint keyHelperVa) = BuildClassSkeleton();

        // 构造与工厂:0x110000 基类构造,0x110000+c*0x40 第 c 个类的构造,0x110200+i*0x20 第 i 项 case,0x110300 跳转表
        uint baseCtorVa = pe.TextVa(0x110000);
        int q = pe.EmitMovEaxImm(0x110000, vtables[0]);
        pe.EmitRet(q);
        for (int i = 0; i < jobs.Length; i++)
        {
            int cls = i + 1;
            int ctorOff = 0x110000 + cls * 0x40;
            q = pe.EmitCallRel32(ctorOff, baseCtorVa);
            q = pe.EmitMovEaxImm(q, vtables[cls]);
            pe.EmitRet(q);

            int caseOff = 0x110200 + i * 0x20;
            q = pe.EmitCallRel32(caseOff, pe.TextVa(ctorOff));
            pe.EmitRet(q);
            pe.WriteU32(pe.Text, 0x110300 + i * 4, pe.TextVa(caseOff));
        }

        // 起手点:第 i 个职业的类在过程区 +0x400 起每 0x40 字节放一个(每个技能的每个入口状态一个)
        for (int i = 0; i < jobs.Length; i++)
        {
            int site = ClassProcOff(i + 1) + 0x400;
            foreach (DetailSkill sk in jobs[i].Skills)
            {
                foreach (int st in sk.States)
                {
                    int skillId = sk.Id;
                    int state = st;
                    EmitHubSite(pe, keyHelperVa, site, o => pe.EmitPushImm(o, skillId), o =>
                    {
                        if (state == PureCall)
                        {
                            o = pe.EmitPushImm(o, 5);
                            return pe.EmitCallEdx(o);
                        }
                        return pe.EmitSetState(o, state);
                    });
                    site += 0x40;
                }
            }
        }

        var pool = new List<string>();
        byte[] BuildList(params (int Key, string Val)[] rows)
        {
            var tb = new TokenStreamBuilder(pool);
            foreach (var (k, v) in rows)
            {
                tb.Int(k).Str(v);
            }
            return tb.Bytes();
        }
        byte[] MakeSkill(DetailSkill sk)
        {
            var tb = new TokenStreamBuilder(pool);
            tb.Tag("[type]").Str(sk.Active ? "[active]" : "[passive]");
            if (sk.Command)
            {
                tb.Tag("[command]").Str("X");
            }
            return tb.Bytes();
        }

        var files = new List<TestData.PvfFileSpec>
        {
            new("character/character.lst", BuildList(jobs.Select(j => (j.Job, $"c{j.Job}/c{j.Job}.chr")).ToArray()), 0),
            new("skill/skilllist.lst", BuildList(jobs.Select(j => (j.Job, $"s{j.Job}.lst")).ToArray()), 0),
        };
        foreach ((int job, DetailSkill[] skills) in jobs)
        {
            files.Add(new($"skill/s{job}.lst", BuildList(skills.Select(s => (s.Id, $"j{job}/s{s.Id}.skl")).ToArray()), 0));
            foreach (DetailSkill sk in skills)
            {
                files.Add(new($"skill/j{job}/s{sk.Id}.skl", MakeSkill(sk), 0));
            }
        }
        files.Insert(0, new TestData.PvfFileSpec("stringtable.bin", new TokenStreamBuilder(pool).StringTableBytes(), 0));
        (byte[] pvfBytes, _) = TestData.BuildPvf(files, validChecksums: true);
        return (new PvfArchive(new MemoryStream(pvfBytes)), pe.Build(sectionCount: 3));
    }

    /// <summary>"职业 0(非枪手,凑位置) + 可选的两个枪手职业"的合成世界。</summary>
    private static (PvfArchive Pvf, byte[] PeBytes) BuildDetailWorld(bool gunner, bool femaleGunner)
    {
        var jobs = new List<(int Job, DetailSkill[] Skills)> { (0, FillerSkills()) };
        if (gunner)
        {
            jobs.Add((JobCombatProfile.GunnerJob, GunnerSkills()));
        }
        if (femaleGunner)
        {
            jobs.Add((JobCombatProfile.FemaleGunnerJob, FemaleGunnerSkills()));
        }
        return BuildGunnerShapedWorld(jobs.ToArray());
    }

    /// <summary>跑一遍报表并按行切开;<paramref name="detail"/> 为 null = 不传这个参数(走默认值)。</summary>
    private static string[] RunDetailReport(PvfArchive pvf, byte[] peBytes, Func<int, int, bool> castable, bool? detail)
    {
        SkillCensus.PeImage pe = SkillCensus.PeImage.TryParse(peBytes);
        Assert.NotNull(pe);
        var sw = new StringWriter();
        int code = detail.HasValue
            ? SkillCensus.WriteReport(pvf, pe, sw, castable, detail.Value)
            : SkillCensus.WriteReport(pvf, pe, sw, castable);
        Assert.Equal(0, code);
        return sw.ToString().TrimEnd('\r', '\n').Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
    }

    /// <summary>
    /// 手算:<see cref="GunnerSkills"/> 的明细块。主动 101..111 共 11 个;有指令 = 11 减去无指令的 103、108 = 9;已能施放 = 101/108/110/111 = 4;
    /// 状态行 5 条:0x0c = {103,109}(2 个、带指令 1、能施放 0)、0x11 = {101,102,108,109}(4/3/2)、0x13 = {105}(1/1/0)、
    /// 0x2a = {106,107,108}(3/2/1)、0xfe = {104}(1/1/0);含类专属状态 = {105,106,107,108} = 4;无入口 = {110} = 1;
    /// 只落共享状态 = 11 − 1 − 4 = 6(= {101,102,103,104,109,111},其中 111 没有状态号)。
    /// </summary>
    private static string[] ExpectedFirstGunnerBlock(string label) => new[]
    {
        label + " | 主动 11 | 有指令 9 | 已能施放 4 | 不同状态号 5 | 只落共享状态 6(其中无状态号 1) | 含类专属状态 4 | 无入口 1",
        "状态号 | 主动技能数 | 带指令数 | 已能施放数 | 作用域",
        new string('-', 52),
        "0x0c   |          2 |        1 |          0 | 基类共享",
        "0x11   |          4 |        3 |          2 | 基类共享",
        "0x13   |          1 |        1 |          0 | 类专属",
        "0x2a   |          3 |        2 |          1 | 类专属",
        "0xfe   |          1 |        1 |          0 | 基类共享",
    };

    /// <summary>
    /// 手算:<see cref="FemaleGunnerSkills"/> 的明细块。主动 201..205 共 5 个且都有指令;已能施放 = 205 = 1;
    /// 状态行 3 条:0x11 = {205}(1/1/1)、0x2a = {201}(1/1/0)、0x2b = {202,203,204}(3/3/0);含类专属状态 = 4;无入口 0;只落共享状态 = 5 − 0 − 4 = 1。
    /// </summary>
    private static string[] ExpectedSecondGunnerBlock(string label) => new[]
    {
        label + " | 主动 5 | 有指令 5 | 已能施放 1 | 不同状态号 3 | 只落共享状态 1(其中无状态号 0) | 含类专属状态 4 | 无入口 0",
        "状态号 | 主动技能数 | 带指令数 | 已能施放数 | 作用域",
        new string('-', 52),
        "0x11   |          1 |        1 |          1 | 基类共享",
        "0x2a   |          1 |        1 |          0 | 类专属",
        "0x2b   |          3 |        3 |          0 | 类专属",
    };

    [Fact]
    public void WriteReport_DetailOmittedOrFalse_HasNoDetailSection_AndTrueOnlyAppendsAfterOneBlankLine()
    {
        (PvfArchive pvf, byte[] peBytes) = BuildDetailWorld(gunner: true, femaleGunner: true);
        using (pvf)
        {
            string[] omitted = RunDetailReport(pvf, peBytes, DetailCastable, null);
            string[] off = RunDetailReport(pvf, peBytes, DetailCastable, false);
            string[] on = RunDetailReport(pvf, peBytes, DetailCastable, true);

            Assert.Equal("技能普查: 角色脚本共 3 个, 客户端二进制=已读入普通节", omitted[0]);
            Assert.Equal(omitted, off);
            Assert.DoesNotContain(omitted, l => l.Contains("三、") || l.Contains("明细") || l.Contains("该职业不在角色表"));

            // 打开后:前面逐行就是默认输出(一节、二节一个字不动),然后正好一个空行与标题行,再往后才是明细
            Assert.True(on.Length > omitted.Length + 2);
            Assert.Equal(omitted, on.Take(omitted.Length).ToArray());
            Assert.Equal("", on[omitted.Length]);
            Assert.Equal("三、单职业分状态明细(严格匿名编号)", on[omitted.Length + 1]);
        }
    }

    [Fact]
    public void WriteReport_Detail_TwoGunnerJobs_ExactSummaryAndTableLines()
    {
        (PvfArchive pvf, byte[] peBytes) = BuildDetailWorld(gunner: true, femaleGunner: true);
        using (pvf)
        {
            string[] omitted = RunDetailReport(pvf, peBytes, DetailCastable, null);
            string[] on = RunDetailReport(pvf, peBytes, DetailCastable, true);

            // 标签按角色表升序的位置给:位置 0(职业 0)= 甲,不在明细里;第一个枪手 = 乙,第二个枪手 = 丙
            var expected = new List<string> { "", "三、单职业分状态明细(严格匿名编号)" };
            expected.AddRange(ExpectedFirstGunnerBlock("职业乙"));
            expected.Add("");
            expected.AddRange(ExpectedSecondGunnerBlock("职业丙"));
            Assert.Equal(expected, on.Skip(omitted.Length).ToArray());
        }
    }

    [Fact]
    public void WriteReport_Detail_OnlyFirstGunnerInTable_SecondGunnerPrintsAbsentLine()
    {
        (PvfArchive pvf, byte[] peBytes) = BuildDetailWorld(gunner: true, femaleGunner: false);
        using (pvf)
        {
            string[] omitted = RunDetailReport(pvf, peBytes, DetailCastable, null);
            string[] on = RunDetailReport(pvf, peBytes, DetailCastable, true);

            var expected = new List<string> { "", "三、单职业分状态明细(严格匿名编号)" };
            expected.AddRange(ExpectedFirstGunnerBlock("职业乙"));
            expected.Add("");
            expected.Add("(该职业不在角色表)");
            Assert.Equal(expected, on.Skip(omitted.Length).ToArray());
        }
    }

    [Fact]
    public void WriteReport_Detail_OnlySecondGunnerInTable_FirstGunnerPrintsAbsentLineAndBlockKeepsPositionalLabel()
    {
        (PvfArchive pvf, byte[] peBytes) = BuildDetailWorld(gunner: false, femaleGunner: true);
        using (pvf)
        {
            string[] omitted = RunDetailReport(pvf, peBytes, DetailCastable, null);
            string[] on = RunDetailReport(pvf, peBytes, DetailCastable, true);

            // 第一个枪手不在角色表 → 先一行"(该职业不在角色表)";第二个枪手在位置 1 → 标签是"职业乙",明细块与上面同一套手算数
            var expected = new List<string> { "", "三、单职业分状态明细(严格匿名编号)", "(该职业不在角色表)", "" };
            expected.AddRange(ExpectedSecondGunnerBlock("职业乙"));
            Assert.Equal(expected, on.Skip(omitted.Length).ToArray());
        }
    }

    [Fact]
    public void WriteReport_Detail_NeitherGunnerInTable_PrintsTwoAbsentLines()
    {
        // 既有的合成世界:职业号 10/20/30/40,一个枪手也没有
        (PvfArchive pvf, byte[] peBytes) = BuildSyntheticWorld();
        using (pvf)
        {
            SkillCensus.PeImage pe = SkillCensus.PeImage.TryParse(peBytes)!;
            bool SyntheticCastable(int job, int skill) => (job == 10 && skill == 904) || (job == 20 && (skill == 911 || skill == 921)) || (job == 30 && skill == 921);

            var defaultWriter = new StringWriter();
            Assert.Equal(0, SkillCensus.WriteReport(pvf, pe, defaultWriter, SyntheticCastable));
            var detailWriter = new StringWriter();
            Assert.Equal(0, SkillCensus.WriteReport(pvf, pe, detailWriter, SyntheticCastable, detail: true));

            string[] omitted = defaultWriter.ToString().TrimEnd('\r', '\n').Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            string[] on = detailWriter.ToString().TrimEnd('\r', '\n').Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            Assert.Equal(
                new[] { "", "三、单职业分状态明细(严格匿名编号)", "(该职业不在角色表)", "", "(该职业不在角色表)" },
                on.Skip(omitted.Length).ToArray());
            Assert.Equal(omitted, on.Take(omitted.Length).ToArray());
        }
    }

    [Fact]
    public void WriteReport_Detail_ThreeClassesAreMutuallyExclusive_SumToActive_AndAgreeWithSectionOne()
    {
        (PvfArchive pvf, byte[] peBytes) = BuildDetailWorld(gunner: true, femaleGunner: true);
        using (pvf)
        {
            string[] omitted = RunDetailReport(pvf, peBytes, DetailCastable, null);
            string[] on = RunDetailReport(pvf, peBytes, DetailCastable, true);

            var summary = new System.Text.RegularExpressions.Regex(
                @"^(职业.) \| 主动 (\d+) \| 有指令 (\d+) \| 已能施放 (\d+) \| 不同状态号 (\d+) \| 只落共享状态 (\d+)\(其中无状态号 (\d+)\) \| 含类专属状态 (\d+) \| 无入口 (\d+)$");
            var blocks = on.Skip(omitted.Length)
                .Select(l => summary.Match(l))
                .Where(m => m.Success)
                .ToArray();
            Assert.Equal(2, blocks.Length);

            foreach (System.Text.RegularExpressions.Match m in blocks)
            {
                int[] n = Enumerable.Range(2, 8).Select(g => int.Parse(m.Groups[g].Value)).ToArray();
                int active = n[0], withCmd = n[1], castable = n[2], states = n[3], onlyShared = n[4], noState = n[5], withClassSpecific = n[6], unmatched = n[7];

                // 三类互斥、合计等于主动技能数;"无状态号"只是"只落共享状态"里的一小部分
                Assert.Equal(active, onlyShared + withClassSpecific + unmatched);
                Assert.True(noState <= onlyShared);

                // 与一节同一职业那一行的同名列逐项一致(一节行:职业 | 总技能 | 主动 | 被动 | 有指令主动 | 已能施放 | 起手匹配数 | 可读原生状态数 | 集合)
                string[] cols = omitted.Single(l => l.StartsWith(m.Groups[1].Value + " ", StringComparison.Ordinal) && l.Contains(" | "))
                    .Split('|').Select(c => c.Trim()).ToArray();
                Assert.Equal(active, int.Parse(cols[2]));
                Assert.Equal(withCmd, int.Parse(cols[4]));
                Assert.Equal(castable, int.Parse(cols[5]));
                Assert.Equal(unmatched, int.Parse(cols[6].Split('/')[6]));
                Assert.Equal(states, int.Parse(cols[7]));
            }
        }
    }

    [Fact]
    public void WriteReport_Detail_StateScopeAgreesWithSectionTwoHistogramScope()
    {
        // 明细里的"基类共享/类专属"与二节直方图里同一状态号的"基类共享(同码)/其它"必须一致(两处各有一份判据,靠这个防漂移)
        (PvfArchive pvf, byte[] peBytes) = BuildDetailWorld(gunner: true, femaleGunner: true);
        using (pvf)
        {
            string[] omitted = RunDetailReport(pvf, peBytes, DetailCastable, null);
            string[] on = RunDetailReport(pvf, peBytes, DetailCastable, true);

            int histStart = Array.FindIndex(omitted, l => l.StartsWith("二、", StringComparison.Ordinal));
            Assert.True(histStart >= 0);
            var histogramShared = new Dictionary<string, bool>();
            foreach (string l in omitted.Skip(histStart + 3))
            {
                string[] cols = l.Split('|').Select(c => c.Trim()).ToArray();
                histogramShared[cols[0]] = cols[3].StartsWith("基类共享", StringComparison.Ordinal);
            }

            var rows = on.Skip(omitted.Length)
                .Where(l => l.StartsWith("0x", StringComparison.Ordinal))
                .Select(l => l.Split('|').Select(c => c.Trim()).ToArray())
                .ToArray();
            Assert.Equal(8, rows.Length); // 5 + 3 条状态行
            foreach (string[] cols in rows)
            {
                Assert.True(histogramShared.TryGetValue(cols[0], out bool shared), $"二节直方图里没有 {cols[0]}");
                Assert.Equal(shared, cols[4] == "基类共享");
            }
            // 两种作用域都真的出现过(否则这个对照什么也没比)
            Assert.Contains(rows, c => c[4] == "基类共享");
            Assert.Contains(rows, c => c[4] == "类专属");
        }
    }

    [Fact]
    public void WriteReport_Detail_TailContainsOnlyFixedWordsAndNumbers()
    {
        // 严格匿名:明细段每一行必须落在固定格式的白名单里(空行、标题、总括、表头、横线、状态行、缺席提示),
        // 技能名、职业名、素材路径、脚本里的任何字都进不来;职业标签只能是 一节 的"职业+一个天干/地支字"。
        (PvfArchive pvf, byte[] peBytes) = BuildDetailWorld(gunner: true, femaleGunner: true);
        using (pvf)
        {
            string[] omitted = RunDetailReport(pvf, peBytes, DetailCastable, null);
            string[] on = RunDetailReport(pvf, peBytes, DetailCastable, true);

            var whitelist = new[]
            {
                @"^$",
                @"^三、单职业分状态明细\(严格匿名编号\)$",
                @"^职业[甲乙丙丁戊己庚辛壬癸子] \| 主动 \d+ \| 有指令 \d+ \| 已能施放 \d+ \| 不同状态号 \d+ \| 只落共享状态 \d+\(其中无状态号 \d+\) \| 含类专属状态 \d+ \| 无入口 \d+$",
                @"^状态号 \| 主动技能数 \| 带指令数 \| 已能施放数 \| 作用域$",
                @"^-{52}$",
                @"^0x[0-9a-f]{2} {3}\| +\d+ \| +\d+ \| +\d+ \| (基类共享|类专属)$",
                @"^\(该职业不在角色表\)$",
            }.Select(p => new System.Text.RegularExpressions.Regex(p)).ToArray();

            string[] tail = on.Skip(omitted.Length).ToArray();
            Assert.NotEmpty(tail);
            Assert.All(tail, line => Assert.True(whitelist.Any(r => r.IsMatch(line)), $"不在白名单格式里的行: {line}"));
        }
    }

    [Theory]
    [InlineData(0x00, true)]
    [InlineData(0x0c, true)]
    [InlineData(0x12, true)]
    [InlineData(0x13, false)]
    [InlineData(0x2a, false)]
    [InlineData(0xfd, false)]
    [InlineData(0xfe, true)]
    [InlineData(0xff, false)]
    public void IsSharedState_BelowBaseLimitOrKnownSharedList_IsShared(int state, bool expectedShared)
    {
        // 0x13 是下限(含)起算类专属;0xfe 高于下限,只靠已知共享表算共享;0xfd/0xff 相邻但不在表里
        Assert.Equal(expectedShared, SkillCensus.IsSharedState(state));
    }

    [Fact]
    public void DetailJobIds_AreExactlyTheGunnerJobsFromIsGunner_InAscendingOrder()
    {
        IReadOnlyList<int> ids = SkillCensus.DetailJobIds();
        Assert.Equal(new[] { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob }, ids);
        Assert.All(ids, id => Assert.True(JobCombatProfile.IsGunner(id)));
        // 候选范围里其余职业一个也不在
        Assert.Equal(2, ids.Count);
    }

    [Fact]
    public void BuildJobDetail_SplitsByScope_AndCountsSentinelOnlySkillsAsOnlySharedWithoutState()
    {
        // 主动 7 个(技能 1..7):0x0c = {3,5}、0x11 = {1,2}、0x2a = {3,4};技能 6 只有纯调用哨兵(有入口、不在任何状态行);技能 7 没有入口。
        // 含类专属 = {3,4} = 2;出现在任何状态行里的 = {1,2,3,4,5} = 5;只落共享 = 7 − 1 − 2 = 4(= {1,2,5,6});其中无状态号 = 7 − 1 − 5 = 1(= {6})。
        // 已能施放按 (职业号, 技能号) 判:只有职业 7 的 1 和 3 能;空技能目录 → 各状态的"带指令数"都是 0。
        var skillToStates = new Dictionary<int, HashSet<int>>
        {
            [0x0c] = new() { 3, 5 },
            [0x11] = new() { 1, 2 },
            [0x2a] = new() { 3, 4 },
        };

        SkillCensus.JobDetail d = SkillCensus.BuildJobDetail("职业子", 7, SkillCatalog.Empty, (job, skill) => job == 7 && (skill == 1 || skill == 3),
            skillToStates, active: 7, activeWithCmd: 6, castable: 2, unmatched: 1);

        Assert.Equal("职业子", d.Label);
        Assert.Equal((7, 6, 2), (d.Active, d.WithCommand, d.Castable));
        Assert.Equal((4, 1, 2, 1), (d.OnlyShared, d.NoState, d.WithClassSpecific, d.Unmatched));
        Assert.Equal(new[] { 0x0c, 0x11, 0x2a }, d.States.Keys);
        Assert.Equal(new SkillCensus.StateDetail(2, 0, 1), d.States[0x0c]);
        Assert.Equal(new SkillCensus.StateDetail(2, 0, 1), d.States[0x11]);
        Assert.Equal(new SkillCensus.StateDetail(2, 0, 1), d.States[0x2a]);
        Assert.Equal(d.Active, d.OnlyShared + d.WithClassSpecific + d.Unmatched);
    }

    [Fact]
    public void WriteDetailSection_FormatsWideNumbersAndSortsRowsByStateNumber()
    {
        // 状态行故意先放 0x2a 再放 0x03:输出必须按状态号升序;三位数、两位数的右对齐宽度(10/8/10)与固定词原样
        var states = new SortedDictionary<int, SkillCensus.StateDetail>
        {
            [0x2a] = new(100, 99, 10),
            [0x03] = new(5, 4, 3),
        };
        var details = new Dictionary<int, SkillCensus.JobDetail>
        {
            [JobCombatProfile.FemaleGunnerJob] = new("职业子", 120, 100, 12, 30, 2, 80, 10, states),
        };

        var sw = new StringWriter();
        SkillCensus.WriteDetailSection(sw, new[] { JobCombatProfile.FemaleGunnerJob }, details);

        Assert.Equal(
            new[]
            {
                "",
                "三、单职业分状态明细(严格匿名编号)",
                "职业子 | 主动 120 | 有指令 100 | 已能施放 12 | 不同状态号 2 | 只落共享状态 30(其中无状态号 2) | 含类专属状态 80 | 无入口 10",
                "状态号 | 主动技能数 | 带指令数 | 已能施放数 | 作用域",
                new string('-', 52),
                "0x03   |          5 |        4 |          3 | 基类共享",
                "0x2a   |        100 |       99 |         10 | 类专属",
            },
            sw.ToString().TrimEnd('\r', '\n').Split(new[] { "\r\n", "\n" }, StringSplitOptions.None));
    }

    // ------------------------------------------------------------------ M0c:索引式循环表的项数与回看窗口
    // 神枪手线 M0c 修 `skill-census` 的两处读码缺陷(N-4 §2.4(A)(C)),下面的用例钉住新读法:
    //  (A) 下标步进的循环表(`mov reg,[idx+表基址]` 取表项、`add idx,4` 步进、`cmp idx,字节偏移` 收尾)。旧读法取"调用点之后第一条带立即数的 cmp、立即数落在 2..60 就当项数",
    //      碰上调用点之后、循环尾之前的无关 `cmp [内存], 6` 就读多,把紧邻的另一张表的前几项算成这张表的技能;新读法认被索引寄存器自己的 `cmp idx, imm`(项数 = imm ÷ 4),
    //      认不出被索引寄存器或没有对应的比较就原样退回旧读法。
    //  (B) 技能号寄存器装载(`mov edi, 技能号`)相距调用点 228 / 259 字节,旧回看窗口 180 够不着,那个技能被算成"没有入口";新窗口 260。
    // 全部是合成映像与合成编号(901–970);机器码是按指令形状自己拼的最小样本(xor / mov / push / call / add / cmp / jl),期望值手算;不读任何真数据。

    /// <summary>32 位通用寄存器(ModRM 里的编号)。</summary>
    public enum Gpr { Eax, Ecx, Edx, Ebx, Esp, Ebp, Esi, Edi }

    /// <summary>把若干字节原样写进 .text,返回写完后的偏移。</summary>
    private static int Raw(SyntheticPeBuilder pe, int off, params int[] bytes)
    {
        foreach (int b in bytes)
        {
            pe.Text[off++] = (byte)b;
        }
        return off;
    }

    private static int RawU32(SyntheticPeBuilder pe, int off, uint value)
    {
        BitConverter.GetBytes(value).CopyTo(pe.Text, off);
        return off + 4;
    }

    private static int EmitNops(SyntheticPeBuilder pe, int off, int count)
    {
        for (int i = 0; i < count; i++)
        {
            pe.Text[off++] = 0x90;
        }
        return off;
    }

    /// <summary>xor r,r(33 /r、mod=3)。</summary>
    private static int EmitXorSelf(SyntheticPeBuilder pe, int off, Gpr r) => Raw(pe, off, 0x33, 0xC0 | ((int)r << 3) | (int)r);

    /// <summary>mov dst,[idx+表基址](8B /r、mod=2、无 SIB、disp32)。idx 不能是 ESP(那个 rm 是 SIB 的编码)。</summary>
    private static int EmitLoadIndexed(SyntheticPeBuilder pe, int off, Gpr dst, Gpr idx, uint tableVa)
    {
        off = Raw(pe, off, 0x8B, 0x80 | ((int)dst << 3) | (int)idx);
        return RawU32(pe, off, tableVa);
    }

    private static int EmitPushReg(SyntheticPeBuilder pe, int off, Gpr r) => Raw(pe, off, 0x50 + (int)r);

    /// <summary>cmp r,imm8(83 /7 ib,imm8 符号扩展)。</summary>
    private static int EmitCmpRegImm8(SyntheticPeBuilder pe, int off, Gpr r, int imm) => Raw(pe, off, 0x83, 0xF8 | (int)r, imm & 0xFF);

    /// <summary>cmp r,imm32(81 /7 id)。</summary>
    private static int EmitCmpRegImm32(SyntheticPeBuilder pe, int off, Gpr r, int imm) => RawU32(pe, Raw(pe, off, 0x81, 0xF8 | (int)r), unchecked((uint)imm));

    /// <summary>cmp r8,imm8(80 /7 ib,或它的别名 82 /7 ib):8 位寄存器,与同号 32 位寄存器是同一个 rm,但操作码不是 81 / 83。</summary>
    private static int EmitCmpReg8Imm8(SyntheticPeBuilder pe, int off, Gpr r, int imm, int opcode = 0x80) => Raw(pe, off, opcode, 0xF8 | (int)r, imm & 0xFF);

    /// <summary>cmp dword ptr [r],imm8(83 /7 ib、内存操作数,rm 就是 r);r = EBP 时写成 [ebp+0](mod=0 的 rm=5 是绝对地址)。</summary>
    private static int EmitCmpMemBaseImm8(SyntheticPeBuilder pe, int off, Gpr baseReg, int imm) => baseReg == Gpr.Ebp
        ? Raw(pe, off, 0x83, 0x7D, 0x00, imm & 0xFF)
        : Raw(pe, off, 0x83, 0x38 | (int)baseReg, imm & 0xFF);

    /// <summary>cmp dword ptr [ebp-4],6(83 /7 ib、内存操作数):旧读法的陷阱——立即数 6 落在旧窗口 2..60 里,又不是任何寄存器的比较。</summary>
    private static int EmitCmpStateSlot6(SyntheticPeBuilder pe, int off) => Raw(pe, off, 0x83, 0x7D, 0xFC, 0x06);

    /// <summary>add r,4(83 /0 ib)。</summary>
    private static int EmitAddRegImm4(SyntheticPeBuilder pe, int off, Gpr r) => pe.EmitAddRegImm8(off, (byte)(0xC0 | (int)r), 4);

    /// <summary>jl 回跳(7C rel8)。</summary>
    private static int EmitJlBack(SyntheticPeBuilder pe, int off, int targetOff) => Raw(pe, off, 0x7C, (targetOff - (off + 2)) & 0xFF);

    /// <summary>在 .data 的 <paramref name="dataOff"/> 处写一张每项 4 字节的表(其后全是 0),返回表基址的 VA。</summary>
    private static uint WriteTable(SyntheticPeBuilder pe, int dataOff, params int[] ids)
    {
        for (int i = 0; i < ids.Length; i++)
        {
            pe.WriteU32(pe.Data, dataOff + 4 * i, (uint)ids[i]);
        }
        return pe.DataVa(dataOff);
    }

    /// <summary>
    /// 循环表起手点的通用骨架:`prefix; call keyHelper; cmp eax,-1; je skip; (每个状态一段 mov edx,[eax+0x30c]; push 状态; call edx); skip: tail; ret`。
    /// 与 <see cref="EmitHubSite"/> 的区别:`skip:` 之后、`ret` 之前还有一段 <paramref name="tail"/>(循环尾)。返回 ret 之后的偏移。
    /// </summary>
    private static int EmitLoopSite(SyntheticPeBuilder pe, uint keyHelperVa, int off, Func<int, int> prefix, int[] states, Func<int, int> tail)
    {
        int q = prefix(off);
        q = pe.EmitCallRel32(q, keyHelperVa);
        q = Raw(pe, q, 0x83, 0xF8, 0xFF); // cmp eax, -1
        int je = q;
        q += 2;
        foreach (int state in states)
        {
            q = pe.EmitSetState(q, state);
        }
        pe.EmitJeRel8(je, q);
        q = tail(q);
        return pe.EmitRet(q);
    }

    /// <summary>
    /// 下标步进循环表的起手点:`xor idx,idx; [beforeHead]; head: mov dst,[idx+T]; push dst; [beforeCall]; call keyHelper; …; skip: [tail]; ret`。
    /// <paramref name="beforeHead"/> / <paramref name="beforeCall"/> 可为 null(什么也不放);<paramref name="tail"/> 收到(当前偏移, 循环头偏移),写循环尾(比较 / 步进 / 回跳)。
    /// </summary>
    private static int EmitIndexedLoopSite(SyntheticPeBuilder pe, uint keyHelperVa, int off, uint tableVa, Gpr idx, Gpr dst, int[] states,
        Func<int, int> beforeHead, Func<int, int> beforeCall, Func<int, int, int> tail)
    {
        int head = 0;
        return EmitLoopSite(pe, keyHelperVa, off, q =>
        {
            q = EmitXorSelf(pe, q, idx);
            if (beforeHead != null)
            {
                q = beforeHead(q);
            }
            head = q;
            q = EmitLoadIndexed(pe, q, dst, idx, tableVa);
            q = EmitPushReg(pe, q, dst);
            return beforeCall != null ? beforeCall(q) : q;
        }, states, q => tail != null ? tail(q, head) : q);
    }

    /// <summary>在骨架的类 1 过程区(+0x400)放一个起手点并跑原生分析,返回整份分析结果与类 1 的虚表地址。</summary>
    private static (SkillCensus.NativeAnalysis Analysis, uint Vtable) AnalyzeClass1SiteRaw(Action<SyntheticPeBuilder, uint, int> emit, uint imageBase = SyntheticPeBuilder.ImageBase)
    {
        (SyntheticPeBuilder pe, uint[] vtables, uint keyHelperVa) = BuildClassSkeleton(imageBase);
        emit(pe, keyHelperVa, ClassProcOff(1) + 0x400);
        return (AnalyzeSkeleton(pe), vtables[1]);
    }

    /// <summary>同上,只返回类 1 登记的 技能号 → 入口点(什么也没登记返回空表)。</summary>
    private static Dictionary<int, List<SkillCensus.EntryPoint>> AnalyzeClass1Site(Action<SyntheticPeBuilder, uint, int> emit, uint imageBase = SyntheticPeBuilder.ImageBase)
    {
        (SkillCensus.NativeAnalysis analysis, uint vtable) = AnalyzeClass1SiteRaw(emit, imageBase);
        return analysis.ClassEntries.TryGetValue(vtable, out Dictionary<int, List<SkillCensus.EntryPoint>> map)
            ? map
            : new Dictionary<int, List<SkillCensus.EntryPoint>>();
    }

    /// <summary>登记的技能号恰是 <paramref name="expectedSkills"/>,每个技能的入口都是"循环表、每个状态一条(状态号升序)"。</summary>
    private static void AssertLoopTableEntries(Dictionary<int, List<SkillCensus.EntryPoint>> map, IEnumerable<int> expectedSkills, params int[] states)
    {
        int[] ids = expectedSkills.OrderBy(x => x).ToArray();
        Assert.Equal(ids, map.Keys.OrderBy(x => x).ToArray());
        SkillCensus.EntryPoint[] entries = states.OrderBy(s => s).Select(s => new SkillCensus.EntryPoint(s, SkillCensus.EntryKind.LoopTable)).ToArray();
        foreach (int id in ids)
        {
            Assert.Equal(entries, map[id]);
        }
    }

    [Fact]
    public void Analyze_IndexedLoopTable_ItemCountFollowsTheIndexRegisterCmp_NotTheFirstUnrelatedCmpAfterTheCall()
    {
        // 表 T = [901,902,903],紧接着(+12 字节)是邻表 N = [911..916, 0]。
        // 循环:xor edi,edi; head: mov ecx,[edi+T]; push ecx; call keyHelper; cmp eax,-1; je skip; <置状态 0x2a>; skip: cmp [ebp-4],6; add edi,4; cmp edi,0xc; jl head; ret。
        // 旧读法取"调用之后第一条带立即数的 cmp、立即数 2..60"= `cmp [ebp-4],6`,项数 6:把邻表的前 3 项(911/912/913)也算成这张表的技能,各得状态 0x2a(假入口);
        // 新读法认被索引寄存器 EDI 自己的 `cmp edi,0xc`:项数 = 0xc ÷ 4 = 3 → 只登记 901/902/903,邻表一项也不登记。
        Dictionary<int, List<SkillCensus.EntryPoint>> map = AnalyzeClass1Site((pe, keyHelperVa, off) =>
        {
            uint table = WriteTable(pe, 0x100, 901, 902, 903);
            WriteTable(pe, 0x100 + 12, 911, 912, 913, 914, 915, 916);
            EmitIndexedLoopSite(pe, keyHelperVa, off, table, Gpr.Edi, Gpr.Ecx, new[] { 0x2A }, null, null, (q, head) =>
            {
                q = EmitCmpStateSlot6(pe, q);
                q = EmitAddRegImm4(pe, q, Gpr.Edi);
                q = EmitCmpRegImm8(pe, q, Gpr.Edi, 0x0C);
                return EmitJlBack(pe, q, head);
            });
        });

        AssertLoopTableEntries(map, new[] { 901, 902, 903 }, 0x2A);
        Assert.DoesNotContain(map.Keys, id => id >= 911);
    }

    [Theory]
    [InlineData(false, 0x04, 1)]   // cmp edi,4:恰 1 项(83 /7 ib)
    [InlineData(true, 0x04, 1)]    // 同上(81 /7 id)
    [InlineData(false, 0x0C, 3)]
    [InlineData(true, 0x0C, 3)]
    [InlineData(false, 0x05, 1)]   // imm 不是 4 的倍数:项数向下取整(5 ÷ 4 = 1)
    [InlineData(false, 0x0F, 3)]   // 15 ÷ 4 = 3(不向上取整成 4)
    [InlineData(true, 0x13, 4)]    // 19 ÷ 4 = 4
    [InlineData(false, 0x7C, 31)]  // imm8 能表示的最大的 4 的倍数
    [InlineData(true, 0x80, 32)]   // imm8 装不下(0x80 符号扩展成 -128),只能用 81 /7 id
    [InlineData(true, 0xFC, 63)]   // 上限的前一格
    [InlineData(true, 0x100, 64)]  // 恰 64 项
    [InlineData(true, 0x104, 64)]  // 65 项 → 仍只读 64
    [InlineData(true, 0x400, 64)]  // 256 项 → 仍只读 64(去掉 2..60 限制之后,上限靠 64 项封顶)
    public void Analyze_IndexedLoopTable_ItemCountIsImmDividedByFour_ForBothCmpEncodings_AndCappedAtSixtyFour(bool imm32Encoding, int imm, int expectedItems)
    {
        // 表 T = [901..970](70 项,足够把读多的情况全暴露出来)。循环尾:cmp [ebp-4],6(旧读法的陷阱:项数 6);add edi,4;cmp edi,<imm>;jl head。
        // 手算:项数 = imm ÷ 4(整数除),最多 64 项;期望的技能号 = 901 起的前 项数 个。
        Dictionary<int, List<SkillCensus.EntryPoint>> map = AnalyzeClass1Site((pe, keyHelperVa, off) =>
        {
            uint table = WriteTable(pe, 0x100, Enumerable.Range(901, 70).ToArray());
            EmitIndexedLoopSite(pe, keyHelperVa, off, table, Gpr.Edi, Gpr.Ecx, new[] { 0x2A }, null, null, (q, head) =>
            {
                q = EmitCmpStateSlot6(pe, q);
                q = EmitAddRegImm4(pe, q, Gpr.Edi);
                q = imm32Encoding ? EmitCmpRegImm32(pe, q, Gpr.Edi, imm) : EmitCmpRegImm8(pe, q, Gpr.Edi, imm);
                return EmitJlBack(pe, q, head);
            });
        });

        AssertLoopTableEntries(map, Enumerable.Range(901, expectedItems), 0x2A);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    [InlineData(false, -4)]
    [InlineData(true, 0)]
    [InlineData(true, 3)]
    [InlineData(true, -1)]
    [InlineData(true, int.MinValue)]
    public void Analyze_IndexedLoopTable_CmpOnTheIndexRegisterBelowFour_IsNotALoopBound_SoTheLegacyFirstCmpReadingApplies(bool imm32Encoding, int imm)
    {
        // imm < 4 的 `cmp idx, imm` 给不出"至少 1 项、每项 4 字节"的循环尾(0、1..3、负数):不算对应的比较,跳过;
        // 这张表后面再没有别的 `cmp idx, imm`,于是退回旧读法 = 调用之后第一条带立即数的 cmp(2..60)= 它前面的 `cmp [ebp-4],6` → 6 项 [901..906]。
        // 既不是"项数 0、什么也不读",也不会把负立即数当成超大的项数。
        Dictionary<int, List<SkillCensus.EntryPoint>> map = AnalyzeClass1Site((pe, keyHelperVa, off) =>
        {
            uint table = WriteTable(pe, 0x100, Enumerable.Range(901, 70).ToArray());
            EmitIndexedLoopSite(pe, keyHelperVa, off, table, Gpr.Edi, Gpr.Ecx, new[] { 0x2A }, null, null, (q, head) =>
            {
                q = EmitCmpStateSlot6(pe, q);
                q = EmitAddRegImm4(pe, q, Gpr.Edi);
                q = imm32Encoding ? EmitCmpRegImm32(pe, q, Gpr.Edi, imm) : EmitCmpRegImm8(pe, q, Gpr.Edi, imm);
                return EmitJlBack(pe, q, head);
            });
        });

        AssertLoopTableEntries(map, Enumerable.Range(901, 6), 0x2A);
    }

    [Theory]
    [InlineData(0, 6)]    // 循环尾只有无关的 cmp [ebp-4],6 → 旧读法:6 项
    [InlineData(1, 4)]    // 循环尾没有任何比较 → 回退扫描 .rdata:表 [901..904] 后是 0,读 4 项
    [InlineData(2, 12)]   // 循环尾只有另一个寄存器的 cmp esi,0xc(不是被索引寄存器)→ 旧读法取它的立即数 12 当项数 → 12 项
    [InlineData(3, 32)]   // 循环尾没有任何比较、表有 70 项 → 回退扫描 .rdata,最多读 32 项
    public void Analyze_IndexedLoopTable_IndexRegisterFoundButNoCmpOnIt_FallsBackToTheLegacyReading(int variant, int expectedItems)
    {
        // 被索引寄存器是 EDI(认得出),但调用之后没有 `cmp edi, imm`:原样退回旧读法(不丢站点)。四种循环尾各自对应旧读法的一条路径。
        Dictionary<int, List<SkillCensus.EntryPoint>> map = AnalyzeClass1Site((pe, keyHelperVa, off) =>
        {
            uint table = variant == 1
                ? WriteTable(pe, 0x100, 901, 902, 903, 904)
                : WriteTable(pe, 0x100, Enumerable.Range(901, 70).ToArray());
            EmitIndexedLoopSite(pe, keyHelperVa, off, table, Gpr.Edi, Gpr.Ecx, new[] { 0x2A }, null, null, (q, head) =>
            {
                switch (variant)
                {
                    case 0:
                        q = EmitCmpStateSlot6(pe, q);
                        break;
                    case 2:
                        q = EmitCmpRegImm8(pe, q, Gpr.Esi, 0x0C);
                        break;
                }
                q = EmitAddRegImm4(pe, q, Gpr.Edi);
                return EmitJlBack(pe, q, head);
            });
        });

        AssertLoopTableEntries(map, Enumerable.Range(901, expectedItems), 0x2A);
    }

    [Theory]
    [InlineData(Gpr.Eax, Gpr.Ecx)]
    [InlineData(Gpr.Ecx, Gpr.Edx)]
    [InlineData(Gpr.Edx, Gpr.Ecx)]
    [InlineData(Gpr.Ebx, Gpr.Ecx)]
    [InlineData(Gpr.Ebp, Gpr.Ecx)]
    [InlineData(Gpr.Esi, Gpr.Ecx)]
    [InlineData(Gpr.Edi, Gpr.Ecx)]
    public void Analyze_IndexedLoopTable_IndexRegisterComesFromTheLoad_NotBoundToEdi_AndOnlyItsOwnCmpCounts(Gpr idx, Gpr dst)
    {
        // 被索引寄存器是哪个由装载 `mov dst,[idx+T]` 的 rm 决定。每个样本里,被索引寄存器之外的"形似循环尾"的东西都排在真正的循环尾之前:
        //   调用点之前的 cmp idx,8(方向不对);调用之后:cmp [ebp-4],6(内存)、cmp [idx],8(内存操作数、rm 恰是 idx)、cmp r8(idx),8(80 /7 与它的别名 82 /7,同一个 rm、操作码不对)、
        //   cmp 别的寄存器,0x10、add idx,4(83 /0,同一个 rm、同一种 ModRM 形状但不是比较);然后才是 cmp idx,0xc → 项数 3。
        // 任何一条被误认成循环尾,项数就是 2(8÷4)、1(6÷4 或 4÷4)或 4(0x10÷4),都不是 3。idx = EAX 时还有按键助手自己的 `cmp eax,-1`(立即数 < 4,跳过)。
        Gpr other = idx == Gpr.Esi ? Gpr.Edi : Gpr.Esi;
        Dictionary<int, List<SkillCensus.EntryPoint>> map = AnalyzeClass1Site((pe, keyHelperVa, off) =>
        {
            uint table = WriteTable(pe, 0x100, Enumerable.Range(901, 70).ToArray());
            EmitIndexedLoopSite(pe, keyHelperVa, off, table, idx, dst, new[] { 0x2A },
                q => EmitCmpRegImm8(pe, q, idx, 8), null, (q, head) =>
                {
                    q = EmitCmpStateSlot6(pe, q);
                    q = EmitCmpMemBaseImm8(pe, q, idx, 8);
                    q = EmitCmpReg8Imm8(pe, q, idx, 8);
                    q = EmitCmpReg8Imm8(pe, q, idx, 8, 0x82);
                    q = EmitCmpRegImm8(pe, q, other, 0x10);
                    q = EmitAddRegImm4(pe, q, idx);
                    q = EmitCmpRegImm8(pe, q, idx, 0x0C);
                    return EmitJlBack(pe, q, head);
                });
        });

        AssertLoopTableEntries(map, new[] { 901, 902, 903 }, 0x2A);
    }

    [Theory]
    [InlineData(7, true)]    // 装载紧挨着 push、再紧挨着调用
    [InlineData(40, true)]   // 装载起点距调用点恰好 40 字节:在窗口里(含边界)
    [InlineData(41, false)]  // 41 字节:出窗口 → 认不出被索引寄存器 → 退回旧读法(cmp [ebp-4],6 → 6 项)
    public void Analyze_IndexedLoopTable_IndexLoadMustStartWithinFortyBytesBeforeTheCall(int loadToCallDistance, bool indexRegisterFound)
    {
        // 距离 = 装载(6 字节)+ push(1 字节)+ NOP 垫片 = loadToCallDistance → 垫片 = 距离 − 7。找得到:cmp edi,0xc → 3 项;找不到:旧读法 → 6 项。
        Dictionary<int, List<SkillCensus.EntryPoint>> map = AnalyzeClass1Site((pe, keyHelperVa, off) =>
        {
            uint table = WriteTable(pe, 0x100, Enumerable.Range(901, 70).ToArray());
            EmitIndexedLoopSite(pe, keyHelperVa, off, table, Gpr.Edi, Gpr.Ecx, new[] { 0x2A }, null, q => EmitNops(pe, q, loadToCallDistance - 7), (q, head) =>
            {
                q = EmitCmpStateSlot6(pe, q);
                q = EmitAddRegImm4(pe, q, Gpr.Edi);
                q = EmitCmpRegImm8(pe, q, Gpr.Edi, 0x0C);
                return EmitJlBack(pe, q, head);
            });
        });

        AssertLoopTableEntries(map, Enumerable.Range(901, indexRegisterFound ? 3 : 6), 0x2A);
    }

    [Fact]
    public void Analyze_IndexedLoopTable_CmpBeforeTheCallIsNotTheLoopBound()
    {
        // 调用点之前(旧读法的扫描起点 = 调用点往前 16 字节,也扫得到)有一条 `cmp edi,8`;调用之后只有真正的循环尾 `cmp edi,0xc`。
        // 项数必须是 3(0xc ÷ 4),不是 2(8 ÷ 4):只认"调用点之后"的比较。
        Dictionary<int, List<SkillCensus.EntryPoint>> map = AnalyzeClass1Site((pe, keyHelperVa, off) =>
        {
            uint table = WriteTable(pe, 0x100, Enumerable.Range(901, 70).ToArray());
            EmitIndexedLoopSite(pe, keyHelperVa, off, table, Gpr.Edi, Gpr.Ecx, new[] { 0x2A },
                q => EmitCmpRegImm8(pe, q, Gpr.Edi, 8), null, (q, head) =>
                {
                    q = EmitAddRegImm4(pe, q, Gpr.Edi);
                    q = EmitCmpRegImm8(pe, q, Gpr.Edi, 0x0C);
                    return EmitJlBack(pe, q, head);
                });
        });

        AssertLoopTableEntries(map, Enumerable.Range(901, 3), 0x2A);
    }

    [Fact]
    public void Analyze_IndexedLoopTable_WhenSeveralLoadsOfTheTableExist_TheOneClosestToTheCallNamesTheIndexRegister()
    {
        // 调用前 40 字节里有两条 `mov ecx,[reg+T]`:较早的用 ESI,紧挨着调用的用 EDI。取离调用点最近的一条 → 被索引寄存器是 EDI。
        // 调用之后先有 `cmp esi,8`(较早那条的寄存器),再有 `cmp edi,0xc`:项数 3(取错了会是 2)。
        Dictionary<int, List<SkillCensus.EntryPoint>> map = AnalyzeClass1Site((pe, keyHelperVa, off) =>
        {
            uint table = WriteTable(pe, 0x100, Enumerable.Range(901, 70).ToArray());
            EmitIndexedLoopSite(pe, keyHelperVa, off, table, Gpr.Edi, Gpr.Ecx, new[] { 0x2A },
                q => EmitLoadIndexed(pe, q, Gpr.Ecx, Gpr.Esi, table), null, (q, head) =>
                {
                    q = EmitCmpRegImm8(pe, q, Gpr.Esi, 8);
                    q = EmitAddRegImm4(pe, q, Gpr.Edi);
                    q = EmitCmpRegImm8(pe, q, Gpr.Edi, 0x0C);
                    return EmitJlBack(pe, q, head);
                });
        });

        AssertLoopTableEntries(map, Enumerable.Range(901, 3), 0x2A);
    }

    [Fact]
    public void Analyze_IndexedLoopTable_OnlyALoadWhoseDisplacementIsTheTableBaseNamesTheIndexRegister()
    {
        // 表装载之后、调用之前还有一条 `mov edx,[esi+0x1234]`(读结构体字段:mod=2,位移不是表基址,也不是静态数据地址 → 不改表基址)。
        // 它离调用点更近,但位移不是表基址,不能当"表项装载":被索引寄存器仍是 EDI。调用之后先有 `cmp esi,8`,再有 `cmp edi,0xc`:项数 3(取错了会是 2)。
        Dictionary<int, List<SkillCensus.EntryPoint>> map = AnalyzeClass1Site((pe, keyHelperVa, off) =>
        {
            uint table = WriteTable(pe, 0x100, Enumerable.Range(901, 70).ToArray());
            EmitIndexedLoopSite(pe, keyHelperVa, off, table, Gpr.Edi, Gpr.Ecx, new[] { 0x2A }, null,
                q => RawU32(pe, Raw(pe, q, 0x8B, 0x96), 0x1234), (q, head) =>
                {
                    q = EmitCmpRegImm8(pe, q, Gpr.Esi, 8);
                    q = EmitAddRegImm4(pe, q, Gpr.Edi);
                    q = EmitCmpRegImm8(pe, q, Gpr.Edi, 0x0C);
                    return EmitJlBack(pe, q, head);
                });
        });

        AssertLoopTableEntries(map, Enumerable.Range(901, 3), 0x2A);
    }

    [Theory]
    [InlineData("absolute", 6)]    // mov ecx,[T](mod=0、rm=5 的绝对地址):没有被索引寄存器。`cmp ebp,0xc` 是诱饵(rm=EBP,装载的 rm 也是 5)。旧读法:cmp [ebp-4],6 → 6 项
    [InlineData("scaled", 3)]      // mov ecx,[esi*4+T](SIB 缩放、下标每次加 1):旧读法的本意,cmp esi,3 → 3 项
    [InlineData("sib-disp32", 6)]  // mov ecx,[esi+edi*4+T](mod=2 但带 SIB,rm=4 不是寄存器):不能当被索引寄存器。`cmp esp,0xc` 是诱饵。旧读法:cmp [ebp-4],6 → 6 项
    public void Analyze_LoopTableWithoutAnIndexRegisterLoad_KeepsTheLegacyFirstCmpReading(string shape, int expectedItems)
    {
        // 每个样本都在调用点之前放一条 `cmp edx,8`(旧读法的扫描起点在调用点往前 16 字节,扫得到,但只认调用点之后的比较),
        // 并在循环尾最后放一条 `cmp eax,8`(没有被索引寄存器时,不能把 EAX 当成默认的被索引寄存器去认它);都不能影响期望的项数。
        Dictionary<int, List<SkillCensus.EntryPoint>> map = AnalyzeClass1Site((pe, keyHelperVa, off) =>
        {
            uint table = WriteTable(pe, 0x100, Enumerable.Range(901, 70).ToArray());
            EmitLoopSite(pe, keyHelperVa, off, q =>
            {
                q = EmitCmpRegImm8(pe, q, Gpr.Edx, 8);
                switch (shape)
                {
                    case "absolute":
                        q = RawU32(pe, Raw(pe, q, 0x8B, 0x0D), table);       // mov ecx, [T]
                        break;
                    case "scaled":
                        q = RawU32(pe, Raw(pe, q, 0x8B, 0x0C, 0xB5), table); // mov ecx, [esi*4+T]
                        break;
                    default:
                        q = RawU32(pe, Raw(pe, q, 0x8B, 0x8C, 0xBE), table); // mov ecx, [esi+edi*4+T]
                        break;
                }
                return EmitPushReg(pe, q, Gpr.Ecx);
            }, new[] { 0x2A }, q =>
            {
                switch (shape)
                {
                    case "absolute":
                        q = EmitCmpStateSlot6(pe, q);
                        q = EmitCmpRegImm8(pe, q, Gpr.Ebp, 0x0C);
                        break;
                    case "scaled":
                        q = EmitCmpRegImm8(pe, q, Gpr.Esi, 3);
                        break;
                    default:
                        q = EmitCmpStateSlot6(pe, q);
                        q = EmitCmpRegImm8(pe, q, Gpr.Esp, 0x0C);
                        break;
                }
                return EmitCmpRegImm8(pe, q, Gpr.Eax, 8);
            });
        });

        AssertLoopTableEntries(map, Enumerable.Range(901, expectedItems), 0x2A);
    }

    [Theory]
    [InlineData(1, 3)]    // 第一条 cmp 的立即数 1 < 2:旧读法不收,继续往后 → 后面的 cmp esi,3 → 3 项
    [InlineData(2, 2)]    // 恰 2:收 → 2 项
    [InlineData(60, 60)]  // 恰 60:收 → 60 项
    [InlineData(61, 3)]   // 61 > 60:不收 → 3 项
    public void Analyze_LoopTableWithoutAnIndexRegisterLoad_LegacyReadingTakesTheFirstCmpWithAnImmediateFromTwoToSixty(int firstCmpImm, int expectedItems)
    {
        // 旧读法在这里是回退路径(没有被索引寄存器时的读法),它的窗口"立即数 2..60"原样保留:样本 = SIB 缩放装载 mov ecx,[esi*4+T];循环尾 cmp edi,<imm>;cmp esi,3。
        Dictionary<int, List<SkillCensus.EntryPoint>> map = AnalyzeClass1Site((pe, keyHelperVa, off) =>
        {
            uint table = WriteTable(pe, 0x100, Enumerable.Range(901, 70).ToArray());
            EmitLoopSite(pe, keyHelperVa, off, q =>
            {
                q = RawU32(pe, Raw(pe, q, 0x8B, 0x0C, 0xB5), table); // mov ecx, [esi*4+T]
                return EmitPushReg(pe, q, Gpr.Ecx);
            }, new[] { 0x2A }, q =>
            {
                q = EmitCmpRegImm8(pe, q, Gpr.Edi, firstCmpImm);
                return EmitCmpRegImm8(pe, q, Gpr.Esi, 3);
            });
        });

        AssertLoopTableEntries(map, Enumerable.Range(901, expectedItems), 0x2A);
    }

    [Theory]
    [InlineData(0x03)]   // add edx,[esi+T]
    [InlineData(0x2B)]   // sub edx,[esi+T]
    [InlineData(0x3B)]   // cmp edx,[esi+T]
    [InlineData(0x89)]   // mov [esi+T],edx(存储,不是取表项)
    [InlineData(0x8D)]   // lea edx,[esi+T]
    public void Analyze_IndexedLoopTable_OnlyAMovLoadNamesTheIndexRegister_NotOtherInstructionsWithTheSameDisplacement(int opcode)
    {
        // 取表项的装载 `mov ecx,[edi+T]` 之后、调用之前,另有一条位移同样是表基址的 mod=2 指令(rm = ESI),它离调用点更近。
        // 只有 8B /r 的取表项装载才点名被索引寄存器:被索引寄存器仍是 EDI。调用之后先有 cmp esi,8,再有 cmp edi,0xc:项数 3(认成 ESI 会是 2)。
        Dictionary<int, List<SkillCensus.EntryPoint>> map = AnalyzeClass1Site((pe, keyHelperVa, off) =>
        {
            uint table = WriteTable(pe, 0x100, Enumerable.Range(901, 70).ToArray());
            EmitIndexedLoopSite(pe, keyHelperVa, off, table, Gpr.Edi, Gpr.Ecx, new[] { 0x2A }, null,
                q => RawU32(pe, Raw(pe, q, opcode, 0x96), table), (q, head) =>
                {
                    q = EmitCmpRegImm8(pe, q, Gpr.Esi, 8);
                    q = EmitAddRegImm4(pe, q, Gpr.Edi);
                    q = EmitCmpRegImm8(pe, q, Gpr.Edi, 0x0C);
                    return EmitJlBack(pe, q, head);
                });
        });

        AssertLoopTableEntries(map, Enumerable.Range(901, 3), 0x2A);
    }

    [Fact]
    public void Analyze_IndexedLoopTable_ValuesAreTakenAsSkillIdsOnlyFromOneToNineNineNine_AndZerosDoNotEndTheTable()
    {
        // 表(6 项)= [1, 0, 999, 1000, 0xFFFFFFFF, 902];cmp edi,0x18 → 6 项。1 与 999 是合法技能号的两端,0 / 1000 / 超大值不是:
        // 只登记 {1, 999, 902};表中间的 0 不终止读取(.rdata 回退扫描才遇 0 就停)。
        Dictionary<int, List<SkillCensus.EntryPoint>> map = AnalyzeClass1Site((pe, keyHelperVa, off) =>
        {
            uint table = WriteTable(pe, 0x100, 1, 0, 999, 1000, -1, 902);
            EmitIndexedLoopSite(pe, keyHelperVa, off, table, Gpr.Edi, Gpr.Ecx, new[] { 0x2A }, null, null, (q, head) =>
            {
                q = EmitAddRegImm4(pe, q, Gpr.Edi);
                q = EmitCmpRegImm8(pe, q, Gpr.Edi, 0x18);
                return EmitJlBack(pe, q, head);
            });
        });

        AssertLoopTableEntries(map, new[] { 1, 999, 902 }, 0x2A);
    }

    [Fact]
    public void Analyze_IndexedLoopTable_ATableOfOnlyInvalidValuesRegistersNothing_NotEvenAnEmptyClassMap()
    {
        // 表(4 项)= [0, 1000, 0xFFFFFFFF, 5000]:一个像技能号的值都没有 → 读出的技能号清单为空 → 这个起手点什么也不登记(类 1 连空表都不建)。
        (SkillCensus.NativeAnalysis analysis, uint vtable) = AnalyzeClass1SiteRaw((pe, keyHelperVa, off) =>
        {
            uint table = WriteTable(pe, 0x100, 0, 1000, -1, 5000);
            EmitIndexedLoopSite(pe, keyHelperVa, off, table, Gpr.Edi, Gpr.Ecx, new[] { 0x2A }, null, null, (q, head) =>
            {
                q = EmitAddRegImm4(pe, q, Gpr.Edi);
                q = EmitCmpRegImm8(pe, q, Gpr.Edi, 0x10);
                return EmitJlBack(pe, q, head);
            });
        });

        Assert.False(analysis.ClassEntries.ContainsKey(vtable));
    }

    [Fact]
    public void Analyze_PointerLoopTable_StillEndsAtTheAddressCmp_AndTheIndexRegisterRuleDoesNotTouchIt()
    {
        // 指针式循环表(mov esi,T 起头、esi 逐项加 4、`cmp esi, T+12` 收尾)不走新规则:表尾 = T+12 → 3 项。
        // 样本里故意放了 `mov ecx,[edi+T]`(mod=2、位移 = T)和调用之后的 `cmp edi,8`:如果指针式也走"被索引寄存器"规则,会读成 8 ÷ 4 = 2 项。
        // `mov esi,T` 排在装载之后(指针式 / 下标式以解码路径上最后出现的那条为准),所以这个站点是指针式。
        Dictionary<int, List<SkillCensus.EntryPoint>> map = AnalyzeClass1Site((pe, keyHelperVa, off) =>
        {
            uint table = WriteTable(pe, 0x100, Enumerable.Range(901, 70).ToArray());
            int head = 0;
            EmitLoopSite(pe, keyHelperVa, off, q =>
            {
                q = EmitLoadIndexed(pe, q, Gpr.Ecx, Gpr.Edi, table);          // mov ecx,[edi+T]
                head = q;
                q = RawU32(pe, Raw(pe, q, 0xBE), table);                       // mov esi, T
                return EmitPushReg(pe, q, Gpr.Ecx);
            }, new[] { 0x2A }, q =>
            {
                q = EmitCmpRegImm8(pe, q, Gpr.Edi, 8);
                q = EmitCmpStateSlot6(pe, q);
                q = EmitAddRegImm4(pe, q, Gpr.Esi);
                q = EmitCmpRegImm32(pe, q, Gpr.Esi, unchecked((int)table) + 12);
                return EmitJlBack(pe, q, head);
            });
        });

        AssertLoopTableEntries(map, Enumerable.Range(901, 3), 0x2A);
    }

    [Fact]
    public void Analyze_PointerLoopTable_PlainShape_EndsAtTheAddressCmp()
    {
        // 最朴素的指针式循环:mov esi,T; head: mov eax,[esi]; push eax; call keyHelper; …; cmp [ebp-4],6; add esi,4; cmp esi,T+12; jl head。
        // 旧读法与新读法对指针式都取"立即数落在 (T, T+0x200] 的第一条 cmp"= `cmp esi,T+12` → 3 项(不是 `cmp [ebp-4],6` 的 6)。
        Dictionary<int, List<SkillCensus.EntryPoint>> map = AnalyzeClass1Site((pe, keyHelperVa, off) =>
        {
            uint table = WriteTable(pe, 0x100, Enumerable.Range(901, 70).ToArray());
            int head = 0;
            EmitLoopSite(pe, keyHelperVa, off, q =>
            {
                q = RawU32(pe, Raw(pe, q, 0xBE), table);                       // mov esi, T
                head = q;
                q = Raw(pe, q, 0x8B, 0x06);                                    // mov eax, [esi]
                return EmitPushReg(pe, q, Gpr.Eax);
            }, new[] { 0x2A }, q =>
            {
                q = EmitCmpStateSlot6(pe, q);
                q = EmitAddRegImm4(pe, q, Gpr.Esi);
                q = EmitCmpRegImm32(pe, q, Gpr.Esi, unchecked((int)table) + 12);
                return EmitJlBack(pe, q, head);
            });
        });

        AssertLoopTableEntries(map, Enumerable.Range(901, 3), 0x2A);
    }

    [Theory]
    [InlineData(0, 12, 3)]       // 先有 cmp esi,T(立即数 = 表基址:窗口的下界是开的,不算),再有 cmp esi,T+12 → 3 项
    [InlineData(0x201, 12, 3)]   // 先有 cmp esi,T+0x201(超出 0x200 的窗口,不算),再有 cmp esi,T+12 → 3 项
    [InlineData(-1, 0x200, 64)]  // 只有 cmp esi,T+0x200(窗口的上沿,含)→ 0x200 ÷ 4 = 128 项 → 封顶 64 项
    [InlineData(-1, 0x201, 32)]  // 只有 cmp esi,T+0x201(超出窗口)→ 认不出表尾 → 回退扫描 .rdata → 最多 32 项
    public void Analyze_PointerLoopTable_EndAddressWindowIsOpenAtTheTableBaseAndClosedAtBasePlus0x200(int decoyOffset, int endOffset, int expectedItems)
    {
        // 指针式循环表的表尾 = 调用点附近第一条"立即数落在 (T, T+0x200]"的 cmp(窗口规则在新旧读法里都不变)。样本 = 朴素的指针式循环,循环尾:[cmp esi,T+decoy;] add esi,4; cmp esi,T+end; jl head。
        Dictionary<int, List<SkillCensus.EntryPoint>> map = AnalyzeClass1Site((pe, keyHelperVa, off) =>
        {
            uint table = WriteTable(pe, 0x100, Enumerable.Range(901, 70).ToArray());
            int head = 0;
            EmitLoopSite(pe, keyHelperVa, off, q =>
            {
                q = RawU32(pe, Raw(pe, q, 0xBE), table);                       // mov esi, T
                head = q;
                q = Raw(pe, q, 0x8B, 0x06);                                    // mov eax, [esi]
                return EmitPushReg(pe, q, Gpr.Eax);
            }, new[] { 0x2A }, q =>
            {
                if (decoyOffset >= 0)
                {
                    q = EmitCmpRegImm32(pe, q, Gpr.Esi, unchecked((int)table) + decoyOffset);
                }
                q = EmitAddRegImm4(pe, q, Gpr.Esi);
                q = EmitCmpRegImm32(pe, q, Gpr.Esi, unchecked((int)table) + endOffset);
                return EmitJlBack(pe, q, head);
            });
        });

        AssertLoopTableEntries(map, Enumerable.Range(901, expectedItems), 0x2A);
    }

    [Theory]
    [InlineData(100, true)]   // 旧窗口(180)里就够得着
    [InlineData(228, true)]   // 旧窗口够不着、新窗口够得着(真数据里的一处)
    [InlineData(259, true)]   // 同上(真数据里的另一处)
    [InlineData(260, true)]   // 新窗口的边界(含)
    [InlineData(261, false)]  // 出新窗口:取不到技能号 → 没有入口
    [InlineData(300, false)]  // 放宽到 300 不应该多读出别的行
    public void Analyze_SkillRegisterLoadBeforeTheCall_IsSeenUpToExactlyTwoHundredSixtyBytes(int loadToCallDistance, bool expectedSeen)
    {
        // `mov edi,905; nop×(距离−6); push edi; call keyHelper; …`:装载起点距调用点 loadToCallDistance 字节(5 + (距离−6) + 1 = 距离)。
        // 回看窗口是"往回最多 260 字节找一条对齐的解码起点":装载在窗口里 → 追踪得到 edi = 905、技能号 905 登记 (0x2a, 按键助手);出窗口 → 追踪看不到装载,取不到技能号,什么也不登记。
        Dictionary<int, List<SkillCensus.EntryPoint>> map = AnalyzeClass1Site((pe, keyHelperVa, off) =>
        {
            EmitHubSite(pe, keyHelperVa, off, q =>
            {
                q = RawU32(pe, Raw(pe, q, 0xBF), 905);                           // mov edi, 905
                q = EmitNops(pe, q, loadToCallDistance - 6);
                return EmitPushReg(pe, q, Gpr.Edi);
            }, q => pe.EmitSetState(q, 0x2A));
        });

        if (expectedSeen)
        {
            Assert.Equal(new[] { 905 }, map.Keys.ToArray());
            Assert.Equal(new[] { new SkillCensus.EntryPoint(0x2A, SkillCensus.EntryKind.KeyHub) }, map[905]);
        }
        else
        {
            Assert.Empty(map);
        }
    }

    [Fact]
    public void Analyze_LoopTable_AllSkillsOfOneTableShareTheCallSiteStateUnion()
    {
        // 聚合口径(只加注释、不改行为;这里钉住现状):同一个循环表里的每个技能都得到这个调用点追到的全部状态——状态并集。
        // 起手点的 je 之后依次置状态 0x20 与 0x2a;表 [901,902,903] → 三个技能各 2 条入口(0x20 与 0x2a),共 6 条;逐技能一对一的口径(N-3)不是这里的口径。
        Dictionary<int, List<SkillCensus.EntryPoint>> map = AnalyzeClass1Site((pe, keyHelperVa, off) =>
        {
            uint table = WriteTable(pe, 0x100, 901, 902, 903);
            EmitIndexedLoopSite(pe, keyHelperVa, off, table, Gpr.Edi, Gpr.Ecx, new[] { 0x20, 0x2A }, null, null, (q, head) =>
            {
                q = EmitAddRegImm4(pe, q, Gpr.Edi);
                q = EmitCmpRegImm8(pe, q, Gpr.Edi, 0x0C);
                return EmitJlBack(pe, q, head);
            });
        });

        AssertLoopTableEntries(map, new[] { 901, 902, 903 }, 0x20, 0x2A);
        Assert.Equal(6, map.Values.Sum(entries => entries.Count));
    }

    // ------------------------------------------------------------------ M0c-fix2:独立变异补出来的缺口
    // 验收时另做的一批独立变异里有两处,M0c 自己的测试全绿也杀不死,这里各补一组:
    //  (A) `FindLoopIndexRegister` 里"装载的位移 = 表基址"改成 `>=` 之后全绿——既有的诱饵(位移 0x1234)比表基址**小**,只杀得住 `<=` 与 `!=`;缺位移**大于**表基址的诱饵。
    //  (B) `FindIndexedLoopEndVa` 沿 .text 按指令长度步进,改成逐字节步进(`pos += 1`)之后全绿——缺"别的指令的立即数 / 位移字节里恰好藏着 cmp 形字节"的错位诱饵。
    // 同一批里还有"解码失败时 `pos++` 改 `pos += 2`":解码器只在指令被 .text 节尾截断时才失败,所以要靠一个站点落在节尾的用例才杀得住(最后一个用例)。
    // 全部是合成映像与合成编号(901–970),机器码是按指令形状自己拼的最小样本,期望值手算;不读任何真数据。

    [Theory]
    [InlineData("table+4", 0x00400000u)]          // 表基址 + 4:刚好大一点(仍在 .data 里)
    [InlineData("table+0x1000", 0x00400000u)]     // 表基址 + 0x1000:大得多(仍在 .data 里)
    [InlineData("0xFFFFFFF0", 0x00400000u)]       // 接近 uint 上界:disp32 解码成 -16(负位移);按无符号看比任何映像里的表基址都大
    [InlineData("table+4", 0x80400000u)]          // 同第一行,但映像基址在 2GB 以上:表基址自己的 disp32 就解码成负数(见下面第 3 点)
    [InlineData("0xFFFFFFF0", 0x80400000u)]       // 同第三行,高基址
    public void Analyze_IndexedLoopTable_ACloserLoadWhoseDisplacementIsAboveTheTableBase_DoesNotNameTheIndexRegister(string decoyShape, uint imageBase)
    {
        // 表装载 `mov ecx,[edi+T]` 之后、调用之前,另有一条离调用点更近的 `mov edx,[esi+D]`(8B /r、mod=2、无 SIB),位移 D 的无符号值**大于**表基址 T。
        // 真代码里这种装载很常见:寄存器 + 别的数据地址 / 栈上局部变量的 disp32 写法(后者的 disp32 是负数,按无符号看接近 0xFFFFFFFF)。它不是取表项的装载:被索引寄存器仍是 EDI。
        // 调用之后先有陷阱 `cmp esi,8`(诱饵的寄存器),再有真正的 `cmp edi,0xc`:项数 3;位移判断一旦把诱饵也算成装载,取到 ESI 的比较,项数会变成 2。
        //
        // 1. 为什么再放一条 `mov ebx,[T]`:调用点之前"最后一条位移落在静态数据节(.data / .rdata)的 8B 装载"会被记成表基址(`ExtractCallSite`)。
        //    D = T + 4 / T + 0x1000 落在 .data 里,诱饵又排在真装载之后,不补这一条的话表基址就被诱饵自己改写成 D,那是"读另一张表"的另一件事,不是本用例要测的
        //    (实测:去掉这一条,未变异的原代码上 `table+4` 行读成 902、903,`table+0x1000` 行读成空表)。
        //    `mov ebx,[T]` 是 mod=0 的绝对地址装载(不是 mod=2,进不了被索引寄存器的候选),它排在最后,把表基址钉回 T。D = 0xFFFFFFF0 本来就不在静态数据节,钉不钉都一样,为了各行同形一律放。
        // 2. 各行杀什么(逐个变异体实测过):
        //    · 无符号的 `>=`:五行全杀。去掉强转后按有符号 `>=`:前四行杀,`0xFFFFFFF0` + 低基址那行不杀(它按有符号是 -16,比表基址小,本来就不会被当成装载)。
        //    · 去掉强转后按有符号 `==`:只有下面第 3 点的两个高基址行杀得住;其余行里 int 与 uint 数值相同,按哪种比都一样。
        //    · 位移比表基址小的诱饵(杀无符号 `<=`)见上面的既有用例 `OnlyALoadWhoseDisplacementIsTheTableBaseNamesTheIndexRegister`,本用例各行不负责。
        // 3. 高基址两行:基址 0x80400000 时 T = 0x80620100,真装载的 disp32 解码成 int -2141060864,表基址(uint)是 2153906432。位移必须按无符号与表基址比较:
        //    把强转去掉后 int 与 uint 都提升成 long 再比,两者不相等,真装载也认不出,退回旧读法(第一条 2..60 的 cmp = 陷阱 `cmp esi,8` → 8 项)。
        //    真实的 32 位映像基址在 2GB 以下,这两行是在合成映像上钉住"按无符号比较"这条规则。
        Dictionary<int, List<SkillCensus.EntryPoint>> map = AnalyzeClass1Site((pe, keyHelperVa, off) =>
        {
            uint table = WriteTable(pe, 0x100, Enumerable.Range(901, 70).ToArray());
            uint decoyDisp = decoyShape switch
            {
                "table+4" => table + 4,
                "table+0x1000" => table + 0x1000,
                "0xFFFFFFF0" => 0xFFFFFFF0u,
                _ => throw new ArgumentException(decoyShape),
            };
            EmitIndexedLoopSite(pe, keyHelperVa, off, table, Gpr.Edi, Gpr.Ecx, new[] { 0x2A }, null,
                q =>
                {
                    q = RawU32(pe, Raw(pe, q, 0x8B, 0x96), decoyDisp);   // mov edx,[esi+D]
                    return RawU32(pe, Raw(pe, q, 0x8B, 0x1D), table);    // mov ebx,[T]
                }, (q, head) =>
                {
                    q = EmitCmpRegImm8(pe, q, Gpr.Esi, 8);
                    q = EmitAddRegImm4(pe, q, Gpr.Edi);
                    q = EmitCmpRegImm8(pe, q, Gpr.Edi, 0x0C);
                    return EmitJlBack(pe, q, head);
                });
        }, imageBase);

        AssertLoopTableEntries(map, Enumerable.Range(901, 3), 0x2A);
    }

    [Theory]
    [InlineData(Gpr.Edi, false, 0x14, 0x0C, 3)]   // 诱饵 imm 0x14(5 项)比真比较 0xc(3 项)大:逐字节步进会读成 5 项
    [InlineData(Gpr.Edi, false, 0x08, 0x14, 5)]   // 诱饵 imm 0x08(2 项)比真比较 0x14(5 项)小:逐字节步进会读成 2 项
    [InlineData(Gpr.Esi, false, 0x14, 0x0C, 3)]   // 换一个被索引寄存器(诱饵字节里的 F8+寄存器号跟着变)
    [InlineData(Gpr.Edi, true, 0x14, 0x0C, 3)]    // 诱饵藏在 lea 的位移字节里(不是立即数)
    [InlineData(Gpr.Edi, true, 0x08, 0x14, 5)]
    public void Analyze_IndexedLoopTable_CmpImm8BytesHiddenInsideAnotherInstruction_AreNotTheLoopBound(Gpr idx, bool hiddenInDisplacement, int decoyImm, int realImm, int expectedItems)
    {
        // 调用点之后、真循环尾 `cmp idx,realImm` 之前,放一条别的指令,它的立即数 / 位移字节恰好是 `83 /7 ib` 形:`83 <F8+idx> <decoyImm> 00`。
        //   · 立即数:`mov eax,imm32`(B8 83 F8+idx ib 00,imm32 的小端字节就是诱饵);
        //   · 位移:`lea eax,[ebx+disp32]`(8D 83 83 F8+idx ib 00,disp32 的字节是诱饵)。
        // 这两条指令真实的长度分别是 5 与 6 字节,按指令长度步进的解码一步跨过去,看不到藏在里面的那条 `cmp idx,decoyImm`;
        // 逐字节步进的解码会在**不是指令起点**的位置把它读成一条以被索引寄存器为对象的 cmp(imm ≥ 4),先于真比较命中,项数读成 decoyImm ÷ 4。
        // 两个方向都要钉:诱饵比真比较大(多读)、比真比较小(少读)。
        Dictionary<int, List<SkillCensus.EntryPoint>> map = AnalyzeClass1Site((pe, keyHelperVa, off) =>
        {
            uint table = WriteTable(pe, 0x100, Enumerable.Range(901, 70).ToArray());
            EmitIndexedLoopSite(pe, keyHelperVa, off, table, idx, Gpr.Ecx, new[] { 0x2A }, null, null, (q, head) =>
            {
                q = hiddenInDisplacement
                    ? Raw(pe, q, 0x8D, 0x83, 0x83, 0xF8 | (int)idx, decoyImm, 0x00)   // lea eax,[ebx+disp32],disp32 = 83 F8+idx ib 00
                    : Raw(pe, q, 0xB8, 0x83, 0xF8 | (int)idx, decoyImm, 0x00);        // mov eax,imm32,imm32 = 83 F8+idx ib 00
                q = EmitAddRegImm4(pe, q, idx);
                q = EmitCmpRegImm8(pe, q, idx, realImm);
                return EmitJlBack(pe, q, head);
            });
        });

        AssertLoopTableEntries(map, Enumerable.Range(901, expectedItems), 0x2A);
    }

    [Theory]
    [InlineData(Gpr.Edi, 0x14, 0x0C, 3)]     // 诱饵 imm32 = 0x14(5 项)比真比较 0xc(3 项)大
    [InlineData(Gpr.Edi, 0x08, 0x14, 5)]     // 诱饵 imm32 = 0x08(2 项)比真比较 0x14(5 项)小
    [InlineData(Gpr.Esi, 0x100, 0x0C, 3)]    // 诱饵 imm32 = 0x100(64 项,imm32 的第二个字节非 0)
    public void Analyze_IndexedLoopTable_CmpImm32BytesHiddenInsideAnotherInstruction_AreNotTheLoopBound(Gpr idx, int decoyImm, int realImm, int expectedItems)
    {
        // 同上,但诱饵是 `81 /7 id`(cmp idx,imm32)形:6 个字节 `81 <F8+idx> <imm32 的 4 字节>`,装不进单个 imm32,
        // 就藏在 `mov dword ptr [ebx+disp32],imm32`(C7 83 <disp32> <imm32>)的 disp32 全部 + imm32 的前 2 个字节里
        // (真代码里"往结构体字段里存常数"的写法;这里 disp32 = 81 F8+idx 与 imm 的低 2 字节,存进去的常数是 imm 的高 2 字节与 0)。
        // 真实长度 10 字节,按指令长度步进的解码一步跨过;逐字节步进的解码在这条指令的第 3 个字节(偏移 +2,disp32 的第一个字节)处读到 `cmp idx,decoyImm`,先于真比较命中。真比较用 83 /7 ib 写。
        Dictionary<int, List<SkillCensus.EntryPoint>> map = AnalyzeClass1Site((pe, keyHelperVa, off) =>
        {
            uint table = WriteTable(pe, 0x100, Enumerable.Range(901, 70).ToArray());
            EmitIndexedLoopSite(pe, keyHelperVa, off, table, idx, Gpr.Ecx, new[] { 0x2A }, null, null, (q, head) =>
            {
                q = Raw(pe, q, 0xC7, 0x83,                                  // mov dword ptr [ebx+disp32],imm32
                    0x81, 0xF8 | (int)idx, decoyImm & 0xFF, (decoyImm >> 8) & 0xFF,   // disp32:81 F8+idx 与 imm 的低 2 字节
                    (decoyImm >> 16) & 0xFF, (decoyImm >> 24) & 0xFF, 0x00, 0x00);    // imm32:imm 的高 2 字节 + 2 个 0
                q = EmitAddRegImm4(pe, q, idx);
                q = EmitCmpRegImm8(pe, q, idx, realImm);
                return EmitJlBack(pe, q, head);
            });
        });

        AssertLoopTableEntries(map, Enumerable.Range(901, expectedItems), 0x2A);
    }

    [Fact]
    public void Analyze_IndexedLoopTable_LoopBoundAfterAnInstructionTruncatedByTheEndOfText_IsFoundByResyncingOneByteLater()
    {
        // 解码器只在"指令被 .text 节尾截断"时才返回失败(其余字节都能解出一条指令,未知操作码也算),所以"解码失败后往后挪几个字节重新同步"只能在节尾验证。
        // 站点放在 .text 的最后:循环尾 = `B8 | 83 FF 0C`,节到此为止——`B8`(mov eax,imm32)要 5 字节,节里只剩 4 字节,这一条解码失败;
        // 往后挪 **1** 个字节就是一条完整的 `cmp edi,0xc`(恰是 .text 的最后一条指令):项数 = 0xc ÷ 4 = 3。
        // 失败后若多挪一个字节(越过这条比较的 83),或者干脆收手不再往后找,新规则都读不到这条比较 → 退回旧读法
        // (旧读法对解码失败同样往后挪 1 字节,读到这条 `cmp edi,0xc`,把立即数 12 当项数 → 12 项),与期望的 3 项不符。
        // 站点放在骨架之后(0x121000,离类 10 的过程区 < 0x35000,归类 10)。
        (SyntheticPeBuilder pe, uint[] vtables, uint keyHelperVa) = BuildClassSkeleton();
        uint table = WriteTable(pe, 0x100, Enumerable.Range(901, 70).ToArray());
        int textEnd = 0;
        EmitIndexedLoopSite(pe, keyHelperVa, 0x121000, table, Gpr.Edi, Gpr.Ecx, new[] { 0x2A }, null, null, (q, head) =>
        {
            q = Raw(pe, q, 0xB8, 0x83, 0xFF, 0x0C);
            textEnd = q;
            return q;
        });
        pe.Text = pe.Text[..textEnd];   // 去掉骨架函数补的 ret 与后面的全部填充:.text 恰好在 `83 FF 0C` 之后结束

        SkillCensus.NativeAnalysis analysis = AnalyzeSkeleton(pe);

        Assert.True(analysis.ClassEntries.TryGetValue(vtables[10], out Dictionary<int, List<SkillCensus.EntryPoint>> map), "站点没有归到类 10");
        AssertLoopTableEntries(map, Enumerable.Range(901, 3), 0x2A);
    }
}
