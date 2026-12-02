using Dnf.Net.Frame;
using Dnf.Net.Session;
using Dnf.Play;
using Dnf.Render;
using static Dnf.Client.Tests.OnlineSettlementGapAKit;
using S8 = Dnf.Client.Tests.OnlineSettlementS8Kit;

namespace Dnf.Client.Tests;

/// <summary>
/// S-8:联网结算控制器把"是否可叠加"的查询器接到结算摘要上(<see cref="OnlineSettlementOptions.ItemStackableResolver"/> 与缺省接线),
/// 以及从联网副本的结算通知一路到画面文字的整条链。背景:真服 R-14 第一次出现掉落物品行,装备行后面画成了 "x" 加一个 10 位大整数——
/// 服务端给的是"附加信息",只有可叠加物品它才是数量。规则本身的逐条测试在 Play 层(OnlineSettlementS8*Tests),这里只测控制器的接线与画面:
/// 注入的查询器被用上、没注入时用资源包造的缺省查询器、两者都没有(没有资源包)时保持旧行为、注入的优先于缺省的;
/// 画面上的战果文字逐行核对(装备行没有 " x"、可叠加物品行有 " x3"/" x5");
/// 整条链用带真联网进副本控制器 + 结算控制器的 <see cref="OnlineSettlementGapAKit.SettleRig"/>(结算通知 B 里放合成物品)。
/// 全是合成数据,期望值手算。
/// </summary>
public sealed class OnlineSettlementS8DropCountFlowTests
{
    // 保护的行为:注入的查询器被控制器用在摘要上——奖励槽位里的一件装备,附加信息是 10 位大整数 → 摘要里数量 1,
    // 画面上这一行只有 "DROP: Synth Belt"(没有 " x"、没有那串数字);画面文字与摘要的各行逐行一致。
    [Fact]
    public void An_equipment_reward_slot_with_a_ten_digit_additional_info_is_drawn_without_a_count()
    {
        using DirectRig rig = OnlineSettlementGapA5Kit.NewRig(out OverlayArt art, o =>
        {
            o.ItemNameResolver = S8.Name;
            o.ItemStackableResolver = S8.Answers();
        });
        S8.Start(rig, S8.Data(null, new[] { S8.Slot(2, 520, S8.Belt, S8.Big) }));

        OnlineSettlementDropItem drop = Assert.Single(rig.Ctrl.Summary.Drops);
        Assert.Equal((S8.Belt, 1, false, "Synth Belt"), (drop.ItemId, drop.Count, drop.IsQuestItem, drop.Name));

        string[] lines = S8.AssertRowsDrawn(art, rig.Ctrl.Summary, OnlineSettlementGapA5Kit.Hud(rig));
        Assert.Single(lines, l => l == "DROP: Synth Belt");
        Assert.DoesNotContain(lines, l => l.Contains(" x", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Contains("1234567890", StringComparison.Ordinal));
    }

    // 保护的行为:可叠加物品仍按附加信息显示数量,装备与可叠加物品并存时各按各的;任务清图物品在前、奖励槽位物品在后。
    // 期望值手算:任务 [Gem(3) → 3];奖励槽 [Stone(5) → 5, Belt(Big) → 1];画面三行 "QUEST ITEM: Synth Gem x3"、"DROP: Synth Stone x5"、"DROP: Synth Belt"。
    [Fact]
    public void A_stackable_item_keeps_its_count_on_screen_next_to_an_equipment_row_without_one()
    {
        using DirectRig rig = OnlineSettlementGapA5Kit.NewRig(out OverlayArt art, o =>
        {
            o.ItemNameResolver = S8.Name;
            o.ItemStackableResolver = S8.Answers();
        });
        S8.Start(rig, S8.Data(
            new[] { S8.Quest(S8.Gem, 3) },
            new[] { S8.Slot(2, 0, S8.Stone, 5), S8.Slot(2, 0, S8.Belt, S8.Big) }));

        Assert.Equal(new[] { S8.Gem, S8.Stone, S8.Belt }, rig.Ctrl.Summary.Drops.Select(d => d.ItemId).ToArray());
        Assert.Equal(new[] { 3, 5, 1 }, S8.Counts(rig.Ctrl.Summary));

        string[] lines = S8.AssertRowsDrawn(art, rig.Ctrl.Summary, OnlineSettlementGapA5Kit.Hud(rig));
        int quest = Array.IndexOf(lines, "QUEST ITEM: Synth Gem x3");
        int stone = Array.IndexOf(lines, "DROP: Synth Stone x5");
        int belt = Array.IndexOf(lines, "DROP: Synth Belt");
        Assert.True(quest >= 0 && stone > quest && belt > stone, "三行应按 任务物品、奖励物品(槽位次序)排列: " + string.Join(" | ", lines));
    }

    // 保护的行为:没注入查询器、给了资源包 → 控制器按资源包造缺省查询器(宿主走的就是这条路:它给了 Assets、没给查询器)。
    // 期望值手算(资源包:Belt、Ring 在装备列表,Gem、Stone 在可叠加物品列表):任务 [Gem(5) → 5, Belt(Big) → 1];奖励槽 [Belt(Big) → 1, Gem(5) → 5]。
    [Fact]
    public void Without_an_injected_resolver_the_controller_builds_one_from_the_assets()
    {
        using var fx = new S8.ItemAssets();
        using var rig = new DirectRig(o =>
        {
            o.Assets = fx.Assets;
            o.ItemNameResolver = S8.Name;
        });
        S8.Start(rig, S8.Data(
            new[] { S8.Quest(S8.Gem, 5), S8.Quest(S8.Belt, S8.Big) },
            new[] { S8.Slot(2, 0, S8.Belt, S8.Big), S8.Slot(2, 0, S8.Gem, 5) }));

        Assert.Equal(new[] { S8.Gem, S8.Belt, S8.Belt, S8.Gem }, rig.Ctrl.Summary.Drops.Select(d => d.ItemId).ToArray());
        Assert.Equal(new[] { 5, 1, 1, 5 }, S8.Counts(rig.Ctrl.Summary));
        Assert.Equal(
            new[] { "Synth Gem x5", "Synth Belt", "Synth Belt", "Synth Gem x5" },
            rig.Ctrl.Summary.Drops.Select(d => d.DisplayLabel(false)).ToArray());
    }

    // 保护的行为:缺省查询器遇到资源包里没有的物品号,按"未知"数量取 1(不是按附加信息)。
    // 期望值:Ring 在列表里是装备 → 1;9899 不在任何列表 → 1;Stone(可叠加,6)→ 6。
    [Fact]
    public void The_default_resolver_treats_items_missing_from_the_assets_as_unknown()
    {
        using var fx = new S8.ItemAssets();
        using var rig = new DirectRig(o =>
        {
            o.Assets = fx.Assets;
            o.ItemNameResolver = S8.Name;
        });
        S8.Start(rig, S8.Data(
            null,
            new[] { S8.Slot(2, 0, S8.Ring, S8.Big), S8.Slot(2, 0, 9899, S8.Big), S8.Slot(2, 0, S8.Stone, 6) }));

        Assert.Equal(new[] { 1, 1, 6 }, S8.Counts(rig.Ctrl.Summary));
    }

    // 保护的行为:注入的查询器优先于资源包造的缺省查询器(两者都有时用注入的)。
    // 资源包的答案是 Belt → 装备、Gem → 可叠加;注入的偏偏反过来(Belt → 可叠加、Gem → 装备)。
    // 期望值:Belt(Big)按注入的"可叠加"取 Big;Gem(5)按注入的"不可叠加"取 1(缺省查询器会给 1 与 5)。
    [Fact]
    public void An_injected_resolver_wins_over_the_default_one_built_from_the_assets()
    {
        using var fx = new S8.ItemAssets();
        using var rig = new DirectRig(o =>
        {
            o.Assets = fx.Assets;
            o.ItemNameResolver = S8.Name;
            o.ItemStackableResolver = id => id == S8.Belt ? true : (id == S8.Gem ? false : (bool?)null);
        });
        S8.Start(rig, S8.Data(null, new[] { S8.Slot(2, 0, S8.Belt, S8.Big), S8.Slot(2, 0, S8.Gem, 5) }));

        Assert.Equal(new[] { S8.Big, 1 }, S8.Counts(rig.Ctrl.Summary));
    }

    // 保护的行为:既没注入查询器、也没有资源包 → 没有查询器,数量保持旧行为(附加信息大于 0 取它、否则 1;装备也一样)。
    // 既有结算测试走的就是这条路;这里钉住"不会凭空冒出一个查询器"。期望值:Belt(Big) → Big、Gem(3) → 3、Ring(0) → 1。
    [Fact]
    public void Without_assets_and_without_a_resolver_the_additional_info_is_the_count_as_before()
    {
        using var rig = new DirectRig(o => o.ItemNameResolver = S8.Name);
        S8.Start(rig, S8.Data(
            new[] { S8.Quest(S8.Belt, S8.Big), S8.Quest(S8.Gem, 3) },
            new[] { S8.Slot(2, 0, S8.Ring, 0) }));

        Assert.Equal(new[] { S8.Big, 3, 1 }, S8.Counts(rig.Ctrl.Summary));
        Assert.Equal("Synth Belt x1234567890", rig.Ctrl.Summary.Drops[0].DisplayLabel(false));
    }

    // 保护的行为:整条链——联网副本的结算通知 B(0x23)里放一件带 10 位大整数附加信息的装备(奖励槽位)、一个可叠加的任务清图物品(附加信息 3)
    // 与一个可叠加的奖励物品(附加信息 5),经解析、映射、摘要、画面,装备行只有名字,可叠加物品行带 " x3"/" x5"。
    // 期望值手算:任务 [Gem(3) → 3];奖励槽 [Belt(Big) → 1, Stone(5) → 5];画面上 "QUEST ITEM: Synth Gem x3"、"DROP: Synth Belt"、"DROP: Synth Stone x5"。
    [Fact]
    public void A_settlement_notice_with_a_ten_digit_equipment_info_is_drawn_without_a_count_end_to_end()
    {
        var art = new OverlayArt();
        using var rig = new SettleRig(o =>
        {
            o.Art = art;
            o.ItemNameResolver = S8.Name;
            o.ItemStackableResolver = S8.Answers();
        });
        S8.WireDungeonResponder(rig, S8.SettlementBBytes(S8.Gem, 3, (S8.Belt, S8.Big), (S8.Stone, 5)));
        AutoAdvance(rig.Transport, CardRightBytes(1), payload =>
        {
            rig.Transport.Push(PacketClass.Cmd, 75, EplpOk(payload[1]));
            PushNoti2(rig.Transport);
        });

        rig.EnterTownAndDungeon();
        rig.KillAllInCurrentRun();
        rig.PumpUntil(() => rig.SettleCtrl.Phase == OnlineSettlementPhase.MenuReady);

        OnlineSettlementSummary summary = rig.SettleCtrl.Summary;
        Assert.Equal(new[] { S8.Gem, S8.Belt, S8.Stone }, summary.Drops.Select(d => d.ItemId).ToArray());
        Assert.Equal(new[] { 3, 1, 5 }, S8.Counts(summary));

        string[] lines = S8.AssertRowsDrawn(art, summary, rig.SettleCtrl.BuildHud(null, rig.NowMs));
        int quest = Array.IndexOf(lines, "QUEST ITEM: Synth Gem x3");
        int belt = Array.IndexOf(lines, "DROP: Synth Belt");
        int stone = Array.IndexOf(lines, "DROP: Synth Stone x5");
        Assert.True(quest >= 0 && belt > quest && stone > belt, "三行应按 任务物品、奖励物品(槽位次序)排列: " + string.Join(" | ", lines));
        Assert.DoesNotContain(lines, l => l.Contains("1234567890", StringComparison.Ordinal));
    }
}
