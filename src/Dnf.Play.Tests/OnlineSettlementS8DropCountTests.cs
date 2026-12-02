using Kit = Dnf.Play.Tests.OnlineSettlementGapBKit;

namespace Dnf.Play.Tests;

/// <summary>
/// S-8:联网结算页掉落行的数量(<see cref="OnlineSettlementSummaryBuilder.Build"/> 的 <c>isStackable</c> 查询器)。
/// 背景:真服 R-14 第一次出现掉落物品行,装备行后面画成了 "x" 加一个 10 位大整数——服务端给的是"附加信息",只有可叠加物品它才是数量。
/// 规则(任务清图物品与奖励槽位物品两处同一条):没有查询器 → 附加信息大于 0 取它、否则 1(旧行为);
/// 查询器说可叠加(true)→ 同上;说不可叠加(false)→ 恒为 1;说未知(null:查不到、物品号 ≤ 0、查询器抛异常)→ 恒为 1。
/// 全是合成数据:物品号取 9870 段,10 位大整数取 1234567890;期望值手算。
/// </summary>
public sealed class OnlineSettlementS8DropCountTests
{
    private const int Belt = 9871;       // 合成装备
    private const int Ring = 9872;       // 合成装备
    private const int Gem = 9881;        // 合成可叠加物品
    private const int Stone = 9882;      // 合成可叠加物品
    private const int Ghost = 9899;      // 物品表里没有(查询器答"未知")
    private const int Big = 1234567890;  // 合成的 10 位大整数(没超过 int 上限 2147483647)

    /// <summary>合成答案表:装备 → false,可叠加物品 → true,其余(含 Ghost)→ null。</summary>
    private static Func<int, bool?> Answers()
    {
        return id => id == Belt || id == Ring ? false : (id == Gem || id == Stone ? true : (bool?)null);
    }

    /// <summary>合成名字:Ghost 查不到名字(null)。</summary>
    private static string Name(int id)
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

    private static OnlineSettlementSummary Build(
        OnlineSettlementItemData[] quest = null,
        OnlineSettlementRewardSlotData[] slots = null,
        Func<int, bool?> isStackable = null)
    {
        return OnlineSettlementSummaryBuilder.Build(
            Kit.Data(Kit.Reward(questItems: quest, rewards: slots)),
            local: null,
            resolveItemName: Name,
            isStackable: isStackable);
    }

    // 保护的行为:同一件物品、同一个附加信息,放在任务清图物品里与放在奖励槽位里(状态 2),数量都按同一条规则;
    // 任务清图物品在前、奖励槽位物品在后;标签里只有数量大于 1 才带 " x<n>"。
    // 期望值手算(答案表:Belt/Ring → false,Gem/Stone → true,Ghost → null):
    //   装备 + 任意附加信息(大整数、3、1、0、负数)→ 1;可叠加 + 3 → 3、+ 1 → 1、+ 0 → 1、+ 负数/int.MinValue → 1、+ 大整数 → 大整数(可叠加的数量不设上限);
    //   未知 + 任意附加信息 → 1。
    [Theory]
    [InlineData(Belt, Big, 1)]
    [InlineData(Belt, 3, 1)]
    [InlineData(Belt, 1, 1)]
    [InlineData(Belt, 0, 1)]
    [InlineData(Belt, -7, 1)]
    [InlineData(Ring, Big, 1)]
    [InlineData(Gem, 3, 3)]
    [InlineData(Gem, 1, 1)]
    [InlineData(Gem, 0, 1)]
    [InlineData(Gem, -1, 1)]
    [InlineData(Gem, int.MinValue, 1)]
    [InlineData(Gem, Big, Big)]
    [InlineData(Stone, 5, 5)]
    [InlineData(Ghost, Big, 1)]
    [InlineData(Ghost, 3, 1)]
    [InlineData(Ghost, 0, 1)]
    public void The_count_follows_the_stackable_answer_for_both_item_sources(int itemId, int data, int expectedCount)
    {
        OnlineSettlementSummary summary = Build(
            quest: new[] { Kit.Quest(itemId, data) },
            slots: new[] { Kit.Slot(2, 0, itemId, data) },
            isStackable: Answers());

        Assert.Equal(2, summary.Drops.Count);
        Assert.Equal((itemId, expectedCount, true), (summary.Drops[0].ItemId, summary.Drops[0].Count, summary.Drops[0].IsQuestItem));
        Assert.Equal((itemId, expectedCount, false), (summary.Drops[1].ItemId, summary.Drops[1].Count, summary.Drops[1].IsQuestItem));
        foreach (OnlineSettlementDropItem drop in summary.Drops)
        {
            // 数量 1 的标签不带 " x":大整数一类绝不会被画出来
            Assert.Equal(expectedCount > 1, drop.DisplayLabel(true).Contains(" x", StringComparison.Ordinal));
            Assert.Equal(expectedCount > 1, drop.DisplayLabel(false).Contains(" x", StringComparison.Ordinal));
        }
    }

    // 保护的行为(R-14 复现):奖励槽位里的一件装备,附加信息是 10 位大整数 → 以前画成 "Synth Belt x1234567890",现在只有名字;
    // 画面行(BuildResultLines)是 "奖励物品: Synth Belt"(有字体)/ "DROP: Synth Belt"(无字体),不含 " x"。
    [Fact]
    public void An_equipment_reward_with_a_ten_digit_additional_info_is_listed_by_name_only()
    {
        OnlineSettlementSummary summary = Build(slots: new[] { Kit.Slot(2, 520, Belt, Big) }, isStackable: Answers());

        OnlineSettlementDropItem drop = Assert.Single(summary.Drops);
        Assert.Equal((Belt, 1, false, "Synth Belt"), (drop.ItemId, drop.Count, drop.IsQuestItem, drop.Name));
        Assert.Equal("Synth Belt", drop.DisplayLabel(true));
        Assert.Equal("Synth Belt", drop.DisplayLabel(false));

        List<string> zh = OnlineSettlementOverlay.BuildResultLines(summary, hasFonts: true, rankLetterDrawn: false);
        List<string> en = OnlineSettlementOverlay.BuildResultLines(summary, hasFonts: false, rankLetterDrawn: false);
        Assert.Single(zh, l => l == "奖励物品: Synth Belt");
        Assert.Single(en, l => l == "DROP: Synth Belt");
        Assert.DoesNotContain(zh, l => l.Contains("1234567890", StringComparison.Ordinal));
        Assert.DoesNotContain(en, l => l.Contains("1234567890", StringComparison.Ordinal));
    }

    // 保护的行为:可叠加物品仍按附加信息显示数量(规则的另一侧没有被一并砍掉)。期望值:
    // 任务清图物品 Gem 附加信息 3 → "任务道具: Synth Gem x3";奖励槽位 Stone 附加信息 5 → "奖励物品: Synth Stone x5"。
    [Fact]
    public void A_stackable_item_still_shows_its_additional_info_as_the_count()
    {
        OnlineSettlementSummary summary = Build(
            quest: new[] { Kit.Quest(Gem, 3) },
            slots: new[] { Kit.Slot(2, 0, Stone, 5) },
            isStackable: Answers());

        Assert.Equal(2, summary.Drops.Count);
        Assert.Equal((Gem, 3, true), (summary.Drops[0].ItemId, summary.Drops[0].Count, summary.Drops[0].IsQuestItem));
        Assert.Equal((Stone, 5, false), (summary.Drops[1].ItemId, summary.Drops[1].Count, summary.Drops[1].IsQuestItem));
        Assert.Equal("Synth Gem x3", summary.Drops[0].DisplayLabel(true));
        Assert.Equal("Synth Stone x5", summary.Drops[1].DisplayLabel(false));

        List<string> zh = OnlineSettlementOverlay.BuildResultLines(summary, hasFonts: true, rankLetterDrawn: false);
        Assert.Single(zh, l => l == "任务道具: Synth Gem x3");
        Assert.Single(zh, l => l == "奖励物品: Synth Stone x5");
    }

    // 保护的行为:同一次结算里装备与可叠加物品并存,各按各的答案;物品表里查不到的数量 1;
    // 状态 1 与状态 0 的奖励槽位(HasItem == false)即使带着物品号与附加信息也不产生掉落(既有行为,有查询器时照旧)。
    // 期望值手算:任务 [Belt(Big)→1, Gem(5)→5];奖励槽 [Stone(7)→7, 状态 1 的 Gem 不算, Ring(Big)→1, 状态 0 的 Belt 不算, Ghost(9)→1]。
    [Fact]
    public void Equipment_and_stackables_in_one_settlement_each_follow_their_own_answer()
    {
        OnlineSettlementSummary summary = Build(
            quest: new[] { Kit.Quest(Belt, Big), Kit.Quest(Gem, 5) },
            slots: new[]
            {
                Kit.Slot(2, 10, Stone, 7),
                Kit.Slot(1, 20, Gem, 9),
                Kit.Slot(2, 30, Ring, Big),
                Kit.Slot(0, 40, Belt, 9),
                Kit.Slot(2, 50, Ghost, 9),
            },
            isStackable: Answers());

        string[] labels = summary.Drops.Select(d => d.DisplayLabel(true)).ToArray();
        Assert.Equal(
            new[] { "Synth Belt", "Synth Gem x5", "Synth Stone x7", "Synth Ring", "未知道具" },
            labels);
        Assert.Equal(new[] { 1, 5, 7, 1, 1 }, summary.Drops.Select(d => d.Count).ToArray());
        Assert.Equal(new[] { true, true, false, false, false }, summary.Drops.Select(d => d.IsQuestItem).ToArray());
    }

    // 保护的行为:没有查询器(null)时保持旧行为——附加信息大于 0 就当数量,否则 1;装备也一样(这正是旧缺陷,这里钉住"没查询器就不改")。
    // 既有测试(Drops_list_quest_items_first_then_reward_slot_items…)走的就是这条路。三种写法等价:不传、传 null、位置参数缺省。
    [Fact]
    public void Without_a_stackable_resolver_the_additional_info_is_the_count_as_before()
    {
        OnlineSettlementItemData[] quest = { Kit.Quest(Belt, Big), Kit.Quest(Gem, 2), Kit.Quest(Ring, 0) };
        OnlineSettlementRewardSlotData[] slots = { Kit.Slot(2, 0, Stone, 4), Kit.Slot(2, 0, Ghost, -3) };

        OnlineSettlementSummary explicitNull = Build(quest, slots, isStackable: null);
        OnlineSettlementSummary omitted = OnlineSettlementSummaryBuilder.Build(Kit.Data(Kit.Reward(questItems: quest, rewards: slots)), null, Name);
        OnlineSettlementSummary bare = OnlineSettlementSummaryBuilder.Build(Kit.Data(Kit.Reward(questItems: quest, rewards: slots)));

        foreach (OnlineSettlementSummary summary in new[] { explicitNull, omitted, bare })
        {
            // 期望:Belt(Big)→Big、Gem(2)→2、Ring(0)→1、Stone(4)→4、Ghost(-3)→1
            Assert.Equal(new[] { Big, 2, 1, 4, 1 }, summary.Drops.Select(d => d.Count).ToArray());
        }
        Assert.Equal("Synth Belt x1234567890", explicitNull.Drops[0].DisplayLabel(true));
    }

    // 保护的行为:是否可叠加的查询器与物品名查询器互相独立——没有名字查询器(名字全是"未知道具")时数量照样按答案取。
    [Fact]
    public void The_stackable_resolver_works_without_an_item_name_resolver()
    {
        OnlineSettlementSummary summary = OnlineSettlementSummaryBuilder.Build(
            Kit.Data(Kit.Reward(questItems: new[] { Kit.Quest(Belt, Big), Kit.Quest(Gem, 3) })),
            local: null,
            resolveItemName: null,
            isStackable: Answers());

        Assert.Equal(new[] { 1, 3 }, summary.Drops.Select(d => d.Count).ToArray());
        Assert.All(summary.Drops, d => Assert.False(d.NameResolved));
        Assert.Equal(new[] { "未知道具", "未知道具 x3" }, summary.Drops.Select(d => d.DisplayLabel(true)).ToArray());
    }

    // 保护的行为:查询器抛异常(任何异常类型)时与名字查询器同样被吞掉,当作"查不到",数量 1;
    // 别的条目不受影响,列表的次序与条数不变,Build 本身不抛。期望值:Gem 抛 → 1(附加信息 5 不采用),Stone 照常 → 7,Belt 抛 → 1。
    [Fact]
    public void A_throwing_stackable_resolver_is_treated_as_unknown_and_never_escapes_build()
    {
        Func<int, bool?> throwing = id =>
        {
            if (id == Gem)
            {
                throw new InvalidOperationException("synthetic fault");
            }
            if (id == Belt)
            {
                throw new NullReferenceException("synthetic fault");
            }
            return id == Stone;
        };

        OnlineSettlementSummary summary = default;
        Exception error = Record.Exception(() => summary = Build(
            quest: new[] { Kit.Quest(Gem, 5), Kit.Quest(Stone, 7) },
            slots: new[] { Kit.Slot(2, 0, Gem, 5), Kit.Slot(2, 0, Belt, Big), Kit.Slot(2, 0, Stone, 7) },
            isStackable: throwing));

        Assert.Null(error);
        Assert.Equal(new[] { Gem, Stone, Gem, Belt, Stone }, summary.Drops.Select(d => d.ItemId).ToArray());
        Assert.Equal(new[] { 1, 7, 1, 1, 7 }, summary.Drops.Select(d => d.Count).ToArray());
        // 名字不受影响
        Assert.Equal(new[] { "Synth Gem", "Synth Stone x7", "Synth Gem", "Synth Belt", "Synth Stone x7" }, summary.Drops.Select(d => d.DisplayLabel(true)).ToArray());
    }

    // 保护的行为:物品号 ≤ 0 不崩溃,也不去问查询器(与名字查询器同一条守卫):有查询器时数量 1、名字未知;
    // 没有查询器时按旧行为取附加信息。期望值:有查询器 → 全 1,调用序列为空;没有查询器 → 4、4、4。
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void Non_positive_item_ids_do_not_crash_and_the_resolver_is_not_asked(int itemId)
    {
        var calls = new List<int>();
        Func<int, bool?> recording = id =>
        {
            calls.Add(id);
            return true;
        };

        OnlineSettlementSummary withResolver = Build(
            quest: new[] { Kit.Quest(itemId, 4) },
            slots: new[] { Kit.Slot(2, 0, itemId, 4) },
            isStackable: recording);
        Assert.Empty(calls);
        Assert.Equal(new[] { 1, 1 }, withResolver.Drops.Select(d => d.Count).ToArray());
        Assert.All(withResolver.Drops, d => Assert.False(d.NameResolved));

        OnlineSettlementSummary withoutResolver = Build(
            quest: new[] { Kit.Quest(itemId, 4) },
            slots: new[] { Kit.Slot(2, 0, itemId, 4) });
        Assert.Equal(new[] { 4, 4 }, withoutResolver.Drops.Select(d => d.Count).ToArray());
    }

    // 保护的行为:最小的正数物品号 1 照样去问查询器(物品号 ≤ 0 才不问,守卫的边界在 0 与 1 之间),两处来源都是。
    // 期望值手算:查询器只认 1(可叠加),任务清图物品 1 与奖励槽位物品 1 的附加信息各 7 → 数量 7、7,查询器被问两次(各一次,物品号都是 1)。
    [Fact]
    public void The_smallest_positive_item_id_is_still_asked_for_both_sources()
    {
        var calls = new List<int>();
        Func<int, bool?> onlyOne = id =>
        {
            calls.Add(id);
            return id == 1 ? true : (bool?)null;
        };

        OnlineSettlementSummary summary = Build(
            quest: new[] { Kit.Quest(1, 7) },
            slots: new[] { Kit.Slot(2, 0, 1, 7) },
            isStackable: onlyOne);

        Assert.Equal(new[] { 1, 1 }, calls);
        Assert.Equal(new[] { 7, 7 }, summary.Drops.Select(d => d.Count).ToArray());
    }

    // 保护的行为:每个有物品的掉落恰好问一次,次序与掉落列表一致(任务清图物品在前,奖励槽位物品在后);
    // 没有物品的奖励槽位不问;没有奖励段(Data(null))时一次都不问。期望值手算:[Belt, Gem] + [Stone] → 调用序列 [Belt, Gem, Stone]。
    [Fact]
    public void The_resolver_is_asked_once_per_listed_drop_in_list_order()
    {
        var calls = new List<int>();
        Func<int, bool?> recording = id =>
        {
            calls.Add(id);
            return Answers()(id);
        };

        Build(
            quest: new[] { Kit.Quest(Belt, Big), Kit.Quest(Gem, 2) },
            slots: new[] { Kit.Slot(2, 0, Stone, 3), Kit.Slot(1, 0, Ring, Big), Kit.Slot(0, 0, Ghost, 1) },
            isStackable: recording);
        Assert.Equal(new[] { Belt, Gem, Stone }, calls);

        calls.Clear();
        OnlineSettlementSummary noReward = OnlineSettlementSummaryBuilder.Build(Kit.Data(null), local: null, resolveItemName: Name, isStackable: recording);
        Assert.Empty(calls);
        Assert.Empty(noReward.Drops);
    }
}
