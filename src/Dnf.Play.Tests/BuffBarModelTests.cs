using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4X(件 B):增益图标栏的数据模型(<see cref="BuffBarModel"/>)。技能号、帧号、时长全是虚构的,与原版数据无关;
/// 匿名号与配方只通过公开的工厂方法取用。技能表里"位置次序与技能号次序相反"(位置 0 的技能号最大),这样"按位置排"与"按技能号排"一定排出不同的结果。
/// 时间用 <see cref="HeroBuffs.Advance"/> 一步步走,期望值全是手算。
/// </summary>
public class BuffBarModelTests
{
    internal const string IconImage = "Character/Gunner/Test/BuffIcon.img";

    // 快捷栏位置 0 到 5(A S D F G H)的技能号:969 968 967 966 965 964
    internal static readonly int[] Ids = { 969, 968, 967, 966, 965, 964 };

    private static readonly SkillKeys[] Keys = { SkillKeys.A, SkillKeys.S, SkillKeys.D, SkillKeys.F, SkillKeys.G, SkillKeys.H };

    /// <summary>六格技能表:位置 n 的技能号是 <see cref="Ids"/>[n],图标帧 = 10 + n(亮)与 11 + n(灰),增益配方的匿名号 = "S" + (21 + n)。</summary>
    internal static HeroSkills Skills()
    {
        var slots = new List<HeroSkillSlot>();
        for (int n = 0; n < 6; n++)
        {
            SkillDef def = HudArtTests.SkillWithIcon(Ids[n], IconImage, 10 + n, 11 + n);
            slots.Add(new HeroSkillSlot(Keys[n], Ids[n], 1, def) { Buff = SkillRecipes.GunnerBuffS21(Ids[n]).WithLabel("S" + (21 + n)) });
        }
        return new HeroSkills(slots);
    }

    private static HeroBuff Timed(HeroBuffs buffs, int skillId, double durationMs = 10000.0)
    {
        return buffs.Apply(skillId, BuffStat.JumpPower, 1.0, durationMs);
    }

    private static int[] IdsOf(IEnumerable<BuffBarEntry> entries) => entries.Select(e => e.SkillId).ToArray();

    // ------------------------------------------------------------------ 空

    [Fact]
    public void Nothing_in_nothing_out_and_null_inputs_are_fine()
    {
        Assert.Empty(BuffBarModel.Build(new HeroBuffs(), Skills()));
        Assert.Empty(BuffBarModel.Build(new HeroBuffs(), null));
        Assert.Empty(BuffBarModel.Build((HeroBuffs)null, Skills()));
        Assert.Empty(BuffBarModel.Build((IReadOnlyList<HeroBuff>)null, null, null));
    }

    // ------------------------------------------------------------------ 限时增益

    [Fact]
    public void A_timed_buff_is_one_entry_with_icon_label_position_and_a_full_fraction()
    {
        var buffs = new HeroBuffs();
        Timed(buffs, Ids[2]);

        BuffBarEntry e = Assert.Single(BuffBarModel.Build(buffs, Skills()));

        Assert.Equal(BuffBarKind.Timed, e.Kind);
        Assert.Equal(Ids[2], e.SkillId);
        Assert.Equal(2, e.Position);
        Assert.Equal(IconImage, e.IconImage);
        Assert.Equal(12, e.IconFrame);
        Assert.Equal("S23", e.Label);
        Assert.Equal(1.0, e.Fraction);
        Assert.Equal(0, e.Shots);
        Assert.False(e.Fading);
    }

    [Fact]
    public void The_fraction_falls_with_the_time_and_the_entry_goes_in_the_very_step_it_runs_out()
    {
        var buffs = new HeroBuffs();
        Timed(buffs, Ids[0]);
        HeroSkills skills = Skills();

        // 总长 10000:走 2500 剩 0.75,再走 2500 剩 0.5,再走 4999 只剩 1 毫秒(还在),再走 1 毫秒恰好到点(没了)
        var seen = new List<double>();
        foreach (double step in new[] { 2500.0, 2500.0, 4999.0 })
        {
            buffs.Advance(step);
            seen.Add(Assert.Single(BuffBarModel.Build(buffs, skills)).Fraction);
        }
        Assert.Equal(new[] { 0.75, 0.5, 0.0001 }, seen);

        buffs.Advance(1.0);
        Assert.Empty(BuffBarModel.Build(buffs, skills));
    }

    [Fact]
    public void An_input_already_at_or_past_its_end_is_not_an_entry_but_one_millisecond_left_is()
    {
        var gone = new HeroBuff(Ids[0], BuffStat.JumpPower, 1.0, 1000.0) { RemainingMs = 0.0 };
        var past = new HeroBuff(Ids[1], BuffStat.JumpPower, 1.0, 1000.0) { RemainingMs = -5.0 };
        var last = new HeroBuff(Ids[2], BuffStat.JumpPower, 1.0, 1000.0) { RemainingMs = 1.0 };

        List<BuffBarEntry> entries = BuffBarModel.Build(new[] { gone, past, last }, null, Skills());

        BuffBarEntry e = Assert.Single(entries);
        Assert.Equal(Ids[2], e.SkillId);
        Assert.Equal(0.001, e.Fraction);
    }

    [Fact]
    public void A_null_in_the_list_is_skipped()
    {
        var one = new HeroBuff(Ids[0], BuffStat.JumpPower, 1.0, 1000.0);

        List<BuffBarEntry> entries = BuffBarModel.Build(new HeroBuff[] { null, one, null }, null, Skills());

        Assert.Equal(new[] { Ids[0] }, IdsOf(entries));
    }

    [Fact]
    public void Recasting_the_same_skill_is_still_one_entry_and_the_fraction_starts_over()
    {
        var buffs = new HeroBuffs();
        HeroSkills skills = Skills();
        Timed(buffs, Ids[1]);
        buffs.Advance(5000.0);
        Assert.Equal(0.5, Assert.Single(BuffBarModel.Build(buffs, skills)).Fraction);

        Timed(buffs, Ids[1]);

        BuffBarEntry e = Assert.Single(BuffBarModel.Build(buffs, skills));
        Assert.Equal(1.0, e.Fraction);
    }

    [Fact]
    public void A_recast_in_the_step_the_old_one_would_have_ended_leaves_exactly_the_new_one()
    {
        var buffs = new HeroBuffs();
        HeroSkills skills = Skills();
        Timed(buffs, Ids[1], 1000.0);
        buffs.Advance(1000.0);                       // 旧的刚好到点
        Assert.Empty(BuffBarModel.Build(buffs, skills));

        Timed(buffs, Ids[1], 4000.0);                // 同一步里重新放

        BuffBarEntry e = Assert.Single(BuffBarModel.Build(buffs, skills));
        Assert.Equal(1.0, e.Fraction);
        buffs.Advance(1000.0);
        Assert.Equal(0.75, Assert.Single(BuffBarModel.Build(buffs, skills)).Fraction);
    }

    [Fact]
    public void Duplicate_inputs_of_one_skill_keep_the_later_one_whichever_order_they_come_in()
    {
        var low = new HeroBuff(Ids[0], BuffStat.JumpPower, 1.0, 1000.0) { RemainingMs = 100.0 };     // 0.1
        var high = new HeroBuff(Ids[0], BuffStat.JumpPower, 1.0, 1000.0) { RemainingMs = 900.0 };    // 0.9

        Assert.Equal(0.9, Assert.Single(BuffBarModel.Build(new[] { low, high }, null, Skills())).Fraction);
        Assert.Equal(0.1, Assert.Single(BuffBarModel.Build(new[] { high, low }, null, Skills())).Fraction);
    }

    // ------------------------------------------------------------------ 排序

    [Fact]
    public void Entries_sit_in_quick_bar_order_and_a_recast_does_not_move_them()
    {
        var buffs = new HeroBuffs();
        HeroSkills skills = Skills();
        Timed(buffs, Ids[3]);                         // F,位置 3
        Timed(buffs, Ids[0]);                         // A,位置 0
        Timed(buffs, Ids[5]);                         // H,位置 5

        Assert.Equal(new[] { Ids[0], Ids[3], Ids[5] }, IdsOf(BuffBarModel.Build(buffs, skills)));       // 位置次序,不是挂上的先后,也不是技能号次序(那会是 964 966 969)

        Timed(buffs, Ids[0]);                         // 重放:在 Active 里挪到了最后
        Assert.Equal(new[] { Ids[0], Ids[3], Ids[5] }, IdsOf(BuffBarModel.Build(buffs, skills)));
    }

    [Fact]
    public void Skills_outside_the_quick_bar_come_after_the_known_ones_in_skill_id_order_whichever_order_they_were_cast()
    {
        HeroSkills skills = Skills();
        foreach (int[] castOrder in new[] { new[] { 950, 951 }, new[] { 951, 950 } })
        {
            var buffs = new HeroBuffs();
            foreach (int id in castOrder)
            {
                Timed(buffs, id);
            }
            Timed(buffs, Ids[0]);                     // 位置 0,技能号最大(969)——也得排在不认得的前面

            List<BuffBarEntry> entries = BuffBarModel.Build(buffs, skills);

            Assert.Equal(new[] { Ids[0], 950, 951 }, IdsOf(entries));
            Assert.Equal(new[] { 0, -1, -1 }, entries.Select(e => e.Position).ToArray());
        }
    }

    [Fact]
    public void A_missing_skill_table_gives_entries_without_icons_in_skill_id_order()
    {
        var buffs = new HeroBuffs();
        Timed(buffs, Ids[0]);
        Timed(buffs, Ids[5]);

        List<BuffBarEntry> entries = BuffBarModel.Build(buffs, null);

        Assert.Equal(new[] { Ids[5], Ids[0] }, IdsOf(entries));
        Assert.All(entries, e =>
        {
            Assert.Equal(-1, e.Position);
            Assert.Null(e.IconImage);
            Assert.Equal(-1, e.IconFrame);
            Assert.Equal("", e.Label);
        });
    }

    [Fact]
    public void A_skill_without_an_icon_or_without_a_buff_recipe_still_gets_its_entry()
    {
        // 位置 0 的技能没有 [icon](技能数据里没写),位置 1 的技能槽上没挂增益配方
        SkillDef bare = GunnerBuffKit.Def(Ids[0], 1, new[] { 1000 }, new[] { 1 }, null, null, null);
        var noIcon = new HeroSkillSlot(SkillKeys.A, Ids[0], 1, bare) { Buff = SkillRecipes.GunnerBuffS21(Ids[0]).WithLabel("S21") };
        var noRecipe = new HeroSkillSlot(SkillKeys.S, Ids[1], 1, HudArtTests.SkillWithIcon(Ids[1], IconImage, 3, 4));
        var skills = new HeroSkills(new[] { noIcon, noRecipe });
        var buffs = new HeroBuffs();
        Timed(buffs, Ids[0]);
        Timed(buffs, Ids[1]);

        List<BuffBarEntry> entries = BuffBarModel.Build(buffs, skills);

        Assert.Equal(2, entries.Count);
        Assert.Equal((Ids[0], 0, (string)null, -1, "S21"), (entries[0].SkillId, entries[0].Position, entries[0].IconImage, entries[0].IconFrame, entries[0].Label));
        Assert.Equal((Ids[1], 1, (string)IconImage, 3, ""), (entries[1].SkillId, entries[1].Position, entries[1].IconImage, entries[1].IconFrame, entries[1].Label));
    }

    [Fact]
    public void A_null_label_in_the_entry_constructor_becomes_the_empty_string()
    {
        Assert.Equal("", new BuffBarEntry(BuffBarKind.Timed, 1, 0, null, -1, null, 1.0, 0, false).Label);
        Assert.Equal("S21", new BuffBarEntry(BuffBarKind.Timed, 1, 0, null, -1, "S21", 1.0, 0, false).Label);
    }

    // ------------------------------------------------------------------ 弹药制

    [Fact]
    public void A_holding_is_an_ammo_entry_with_the_shots_left_and_it_follows_every_shot()
    {
        var buffs = new HeroBuffs();
        GunnerHolding holding = GunnerWireKit.Holding(5, 0, 0, Ids[4]);
        buffs.LoadHolding(holding);
        HeroSkills skills = Skills();

        BuffBarEntry e = Assert.Single(BuffBarModel.Build(buffs, skills));
        Assert.Equal(BuffBarKind.Ammo, e.Kind);
        Assert.Equal(Ids[4], e.SkillId);
        Assert.Equal(4, e.Position);
        Assert.Equal(IconImage, e.IconImage);
        Assert.Equal(14, e.IconFrame);
        Assert.Equal("X1", e.Label);                  // 持有物规格自己的匿名号,不是技能槽上配方的
        Assert.Equal(5, e.Shots);
        Assert.Equal(1.0, e.Fraction);
        Assert.False(e.Fading);

        Assert.True(holding.Consume());
        Assert.True(holding.Consume());
        Assert.Equal(3, Assert.Single(BuffBarModel.Build(buffs, skills)).Shots);
    }

    [Fact]
    public void An_emptied_holding_stays_with_zero_shots_for_the_fade_window_and_goes_when_it_ends()
    {
        var buffs = new HeroBuffs();
        GunnerHolding holding = GunnerWireKit.Holding(2, 0, 0, Ids[1]);
        buffs.LoadHolding(holding);
        HeroSkills skills = Skills();
        holding.Consume();
        holding.Consume();                            // 打光,淡出倒计时 1200 毫秒开始

        BuffBarEntry start = Assert.Single(BuffBarModel.Build(buffs, skills));
        Assert.Equal((0, true, 1.0), (start.Shots, start.Fading, start.Fraction));

        buffs.Advance(600.0);
        BuffBarEntry half = Assert.Single(BuffBarModel.Build(buffs, skills));
        Assert.Equal((0, true, 0.5), (half.Shots, half.Fading, half.Fraction));

        buffs.Advance(599.0);                         // 只剩 1 毫秒
        BuffBarEntry last = Assert.Single(BuffBarModel.Build(buffs, skills));
        Assert.Equal(1.0 / 1200.0, last.Fraction);

        buffs.Advance(1.0);                           // 恰好走完:没了
        Assert.Empty(BuffBarModel.Build(buffs, skills));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void A_holding_loaded_with_no_ammo_shows_zero_shots_and_is_not_fading_until_it_is_shot(int ammo)
    {
        var buffs = new HeroBuffs();
        buffs.LoadHolding(GunnerWireKit.Holding(ammo, 0, 0, Ids[0]));

        BuffBarEntry e = Assert.Single(BuffBarModel.Build(buffs, Skills()));

        Assert.Equal((0, false, 1.0), (e.Shots, e.Fading, e.Fraction));
    }

    [Fact]
    public void A_new_holding_replaces_the_old_one_and_a_cleared_or_removed_holding_is_gone()
    {
        var buffs = new HeroBuffs();
        HeroSkills skills = Skills();
        buffs.LoadHolding(GunnerWireKit.Holding(5, 0, 0, Ids[0]));
        buffs.LoadHolding(GunnerWireKit.Holding(7, 0, 0, Ids[1]));

        BuffBarEntry e = Assert.Single(BuffBarModel.Build(buffs, skills));
        Assert.Equal((Ids[1], 7), (e.SkillId, e.Shots));

        buffs.Clear();
        Assert.Empty(BuffBarModel.Build(buffs, skills));

        // 摘掉后对象还在、只是不再生效:也不出现(淡出走完之后同理,上一条已经走过)
        GunnerHolding removed = GunnerWireKit.Holding(5, 0, 0, Ids[0]);
        var direct = BuffBarModel.Build(Array.Empty<HeroBuff>(), removed, skills);
        Assert.Single(direct);
        buffs.LoadHolding(removed);
        buffs.LoadHolding(GunnerWireKit.Holding(4, 0, 0, Ids[2]));                 // 顶掉 removed(把它置为不生效)
        Assert.False(removed.Active);
        Assert.Empty(BuffBarModel.Build(Array.Empty<HeroBuff>(), removed, skills));
    }

    [Fact]
    public void Timed_entries_come_before_the_ammo_entry_and_one_skill_may_have_both()
    {
        var buffs = new HeroBuffs();
        HeroSkills skills = Skills();
        buffs.LoadHolding(GunnerWireKit.Holding(5, 0, 0, Ids[0]));                  // 位置 0
        Timed(buffs, Ids[5]);                                                       // 位置 5
        Timed(buffs, Ids[0]);                                                       // 与持有物同一个技能号:两种格子各一格

        List<BuffBarEntry> entries = BuffBarModel.Build(buffs, skills);

        Assert.Equal(new[] { BuffBarKind.Timed, BuffBarKind.Timed, BuffBarKind.Ammo }, entries.Select(e => e.Kind).ToArray());
        Assert.Equal(new[] { Ids[0], Ids[5], Ids[0] }, IdsOf(entries));
    }

    [Fact]
    public void The_model_is_a_pure_function_of_the_state_so_two_calls_agree_and_the_state_is_untouched()
    {
        var buffs = new HeroBuffs();
        HeroSkills skills = Skills();
        Timed(buffs, Ids[2]);
        buffs.LoadHolding(GunnerWireKit.Holding(3, 0, 0, Ids[3]));
        buffs.Advance(250.0);

        List<BuffBarEntry> first = BuffBarModel.Build(buffs, skills);
        List<BuffBarEntry> second = BuffBarModel.Build(buffs, skills);

        Assert.Equal(first, second);
        Assert.Equal(1, buffs.Count);
        Assert.Equal(3, buffs.Holding!.Ammo);
        Assert.Equal(9750.0, buffs.Active[0].RemainingMs);
    }
}
