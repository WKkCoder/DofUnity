using System.Text;
using Dnf.Data;
using Dnf.Data.Tests;
using Dnf.Game;
using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.Net.Tests;
using Dnf.Play;
using Dnf.Render;
using static Dnf.Client.Tests.OnlineSettlementGapAKit;

namespace Dnf.Client.Tests;

/// <summary>
/// S-8(联网结算页掉落行数量)控制器级测试的共用夹具:合成的装备与可叠加物品号、合成答案表与名字表、直接造结算数据、
/// 一份迷你资源包(默认接线用)、以及"杀光就结算、结算通知 B 里带自定义物品"的联网副本回包。
/// 驱动控制器的场景台复用 <see cref="OnlineSettlementGapAKit.DirectRig"/> 与 <see cref="OnlineSettlementGapAKit.SettleRig"/>(只用不改)。
/// 全是合成数据:物品号 9870 段,10 位大整数 1234567890;真服读到的任何数值都不在这里。
/// </summary>
internal static class OnlineSettlementS8Kit
{
    public const int Belt = 9871;       // 合成装备
    public const int Ring = 9872;       // 合成装备
    public const int Gem = 9881;        // 合成可叠加物品
    public const int Stone = 9882;      // 合成可叠加物品
    public const int Big = 1234567890;  // 合成的 10 位大整数

    /// <summary>画面上结算战果文字的精灵标签(覆盖层里每一行战果一个精灵)。</summary>
    public const string RewardTag = "online-settle-reward";

    /// <summary>战果文字最后一行的颜色(其余行是 <see cref="OverlayArt.White"/>)。</summary>
    public const uint LastRowColor = 0xB8C6DAu;

    /// <summary>合成答案表:装备 → false,可叠加物品 → true,其余 → null。</summary>
    public static Func<int, bool?> Answers()
    {
        return id => id == Belt || id == Ring ? false : (id == Gem || id == Stone ? true : (bool?)null);
    }

    /// <summary>合成名字表(没有的号 null)。</summary>
    public static string Name(int id)
    {
        switch (id)
        {
            case Belt: return "Synth Belt";
            case Ring: return "Synth Ring";
            case Gem: return "Synth Gem";
            case Stone: return "Synth Stone";
            default: return null;
        }
    }

    public static OnlineSettlementItemData Quest(int itemId, int data)
        => new OnlineSettlementItemData(slot: 0, itemId: itemId, data: data, durability: 0, amplifyType: 0, amplifyValue: 0);

    public static OnlineSettlementRewardSlotData Slot(byte status, int value, int itemId, int itemData)
        => new OnlineSettlementRewardSlotData(status, reserved: 0, value: value, itemId: itemId, itemData: itemData);

    /// <summary>合成的"服务端奖励解析成功"结算数据:通关结果段不适用;奖励段带任务清图物品与奖励槽位。</summary>
    public static OnlineDungeonSettlementData Data(OnlineSettlementItemData[] questItems, OnlineSettlementRewardSlotData[] slots)
    {
        var reward = new OnlineSettlementRewardData(
            expValues: null,
            expKind: 0,
            questItems: questItems,
            rewards: slots,
            receiverValue: 0,
            reservedBytes: null,
            premiumRewards: null,
            percent: 0,
            isReturnUserParty: false,
            isEventCharacParty: false,
            hasDeadUserPenalty: false);
        return new OnlineDungeonSettlementData(
            DungeonAId,
            "dungeon/test/dunga.dgn",
            difficulty: 0,
            reportedKills: 2,
            droppedKills: 0,
            roomsEntered: 1,
            resultParseState: OnlineSettlementParseState.NotApplicable,
            result: null,
            rewardParseState: OnlineSettlementParseState.Succeeded,
            reward: reward);
    }

    /// <summary>开一次结算:把 <paramref name="data"/> 直接交给控制器公开的 <c>OnSettlementStarted</c>(没有真会话;选定回调进 <c>rig.Completed</c>)。</summary>
    public static void Start(DirectRig rig, OnlineDungeonSettlementData data)
    {
        rig.Ctrl.OnSettlementStarted(new OnlineDungeonSettlementReady(data, null, c => rig.Completed.Add(c)));
    }

    /// <summary>摘要里各条掉落的数量(次序与列表一致)。</summary>
    public static int[] Counts(OnlineSettlementSummary summary)
    {
        return summary.Drops.Select(d => d.Count).ToArray();
    }

    /// <summary>画面上战果文字的精灵(按绘制次序)。</summary>
    public static List<SceneSprite> RewardRows(List<SceneSprite> hud)
    {
        Assert.NotNull(hud);
        return hud.Where(s => s.AnimationPath == RewardTag).ToList();
    }

    /// <summary>
    /// 核对画面上战果文字恰是 <see cref="OnlineSettlementOverlay.BuildResultLines"/>(无字体、评分字母没画)给出的各行:
    /// 第 i 个精灵的帧就是 <c>art.Text(第 i 行, 2, 颜色)</c>(最后一行 <see cref="LastRowColor"/>,其余白色)。返回这些行文字,供测试再对字面量。
    /// </summary>
    public static string[] AssertRowsDrawn(OverlayArt art, OnlineSettlementSummary summary, List<SceneSprite> hud)
    {
        List<string> lines = OnlineSettlementOverlay.BuildResultLines(summary, hasFonts: false, rankLetterDrawn: false);
        List<SceneSprite> rows = RewardRows(hud);
        Assert.Equal(lines.Count, rows.Count);
        for (int i = 0; i < lines.Count; i++)
        {
            uint color = i == lines.Count - 1 ? LastRowColor : OverlayArt.White;
            SpriteFrame expected = art.Text(lines[i], 2, color);
            Assert.True(ReferenceEquals(expected, rows[i].Frame), "第 " + i + " 行战果文字应是 \"" + lines[i] + "\"");
        }
        return lines.ToArray();
    }

    // ------------------------------------------------------------------------------------------------
    // 联网副本回包(结算通知 B 里带自定义物品)
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// 结算通知 B(0x23)的载荷:布局与 <see cref="OnlineSettlementGapAKit.ValidSettlementBBytes"/> 一致,只是任务清图物品与奖励槽位物品由参数给出。
    /// 奖励槽位:前几个写状态 2(状态、保留位、金额、物品号、附加信息;第 0 个金额 520,其余 0),其余写状态 0。
    /// </summary>
    public static byte[] SettlementBBytes(int questItemId, int questItemData, params (int ItemId, int ItemData)[] rewardItems)
    {
        Assert.True(rewardItems.Length <= 4);
        var b = new NoticePayloadBuilder()
            .I32(700)
            .I32(150)
            .I32(88888) // unknown slot 2
            .I32(40)    // avatar
            .U8(0);
        for (int i = 0; i < 12; i++)
        {
            b.I32(0);
        }
        b.U8(1); // 1 quest item
        b.U16(0).I32(questItemId).I32(questItemData).U16(0).U8(0).U16(0);
        for (int i = 0; i < 4; i++)
        {
            if (i < rewardItems.Length)
            {
                b.U8(2).I32(0).I32(i == 0 ? 520 : 0).I32(rewardItems[i].ItemId).I32(rewardItems[i].ItemData);
            }
            else
            {
                b.U8(0);
            }
        }
        b.I32(77777); // unknown receiverValue
        b.U8(0).U8(0).U8(0).U8(0);
        b.U8(0).U8(0).U8(0).U8(0); // premiumRewards
        b.I32(99); // unknown percent
        b.U8(0).U8(0).U8(0);
        return b.ToArray();
    }

    /// <summary>
    /// 把假端口摆成"杀光就结算"的标准联网副本(同 <see cref="OnlineSettlementGapAKit.WireStandardDungeonResponder"/>),
    /// 只是 CMD 49 回的 0x23 载荷用 <paramref name="settlementB"/>。
    /// </summary>
    public static void WireDungeonResponder(SettleRig rig, byte[] settlementB, int monsterCount = 1)
    {
        var combatServer = new FakeCombatServer(CombatKit.Sequential(monsterCount));
        rig.Port.SetResponder((cls, id, payload) =>
        {
            if (cls == PacketClass.Cmd && id == OnlineDungeonEntry.StartGamePacketId)
            {
                combatServer = new FakeCombatServer(CombatKit.Sequential(monsterCount));
                return new[] { new CombatKit.ServerFrame(CombatKit.Noti, OnlineDungeonEntry.LoadingNoticePacketId, DungeonEntryWire.Loading27()) };
            }
            if (cls == PacketClass.Cmd && id == OnlineDungeonEntry.SelectDungeonPacketId)
            {
                return new[]
                {
                    new CombatKit.ServerFrame(CombatKit.Noti, DungeonInfoParser.PacketId, DungeonEntryWire.Info28(DungeonAId)),
                    new CombatKit.ServerFrame(CombatKit.Noti, StartMapParser.PacketId, CombatKit.Map29Payload(CombatKit.Sequential(monsterCount), 0, 0, 905)),
                };
            }
            if (cls == PacketClass.Cmd && id == OnlineDungeonCombat.SettlementPacketId)
            {
                return new[]
                {
                    new CombatKit.ServerFrame(CombatKit.Noti, SettlementNoticeAParser.PacketId, ValidSettlementABytes()),
                    new CombatKit.ServerFrame(CombatKit.Noti, SettlementNoticeBParser.PacketId, settlementB),
                };
            }
            if (cls == PacketClass.Cmd && id == SessionLifecyclePayloads.GiveUpGamePacketId)
            {
                return OnlineDungeonFlowGapKit.ReturnStringFrames();
            }
            return combatServer.Handle(cls, id, payload);
        });
    }

    // ------------------------------------------------------------------------------------------------
    // 迷你资源包(控制器默认接线用)
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// 临时目录里的迷你资源包:Script.pvf(合成字符串表 + 令牌脚本)与空的 ImagePacks2,用完删除。
    /// 装备列表两项(<see cref="Belt"/>、<see cref="Ring"/>),可叠加物品列表两项(<see cref="Gem"/>、<see cref="Stone"/>),脚本都只有最小的 <c>[grade]</c> 标签。
    /// </summary>
    internal sealed class ItemAssets : IDisposable
    {
        private const byte TagType = (byte)TokenType.Tag;
        private const byte IntType = (byte)TokenType.Int;
        private const byte StrType = (byte)TokenType.String;

        private readonly List<string> _pool = new List<string>();
        private readonly List<(string Name, byte[] Data)> _scripts = new List<(string, byte[])>();

        public ItemAssets()
        {
            Root = Path.Combine(Path.GetTempPath(), "dnf-s8-settle-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(Root, "ImagePacks2"));

            AddTokens(ItemCatalog.EquipmentListPath, new List<(byte, int)>
            {
                (IntType, Belt), (StrType, Intern("s8/belt.equ")),
                (IntType, Ring), (StrType, Intern("s8/ring.equ")),
            });
            AddMinimal("equipment/s8/belt.equ");
            AddMinimal("equipment/s8/ring.equ");

            AddTokens(ItemCatalog.StackableListPath, new List<(byte, int)>
            {
                (IntType, Gem), (StrType, Intern("s8/gem.stk")),
                (IntType, Stone), (StrType, Intern("s8/stone.stk")),
            });
            AddMinimal("stackable/s8/gem.stk");
            AddMinimal("stackable/s8/stone.stk");

            var files = new List<TestData.PvfFileSpec>();
            var strings = new List<byte[]>();
            foreach (string s in _pool)
            {
                strings.Add(Encoding.ASCII.GetBytes(s));
            }
            files.Add(new TestData.PvfFileSpec("stringtable.bin", TestData.BuildStringTable(strings), 0));
            foreach ((string name, byte[] data) in _scripts)
            {
                files.Add(new TestData.PvfFileSpec(name, data, 0));
            }
            (byte[] pvf, int _) = TestData.BuildPvf(files, validChecksums: true);
            File.WriteAllBytes(Path.Combine(Root, "Script.pvf"), pvf);
            Assets = DnfAssets.Open(Root);
        }

        public string Root { get; }

        public DnfAssets Assets { get; }

        private int Intern(string text)
        {
            int at = _pool.IndexOf(text);
            if (at < 0)
            {
                _pool.Add(text);
                at = _pool.Count - 1;
            }
            return at;
        }

        private void AddTokens(string path, List<(byte Type, int Value)> tokens)
        {
            _scripts.Add((path, TestData.BuildTokenScript(tokens)));
        }

        /// <summary>最小的物品脚本:只有 <c>[grade] 5</c>。</summary>
        private void AddMinimal(string path)
        {
            AddTokens(path, new List<(byte, int)> { (TagType, Intern("[grade]")), (IntType, 5) });
        }

        public void Dispose()
        {
            Assets.Dispose();
            try
            {
                Directory.Delete(Root, true);
            }
            catch (IOException)
            {
                // 临时目录清理失败不影响测试结论
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
