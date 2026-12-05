using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4X(件 B):增益图标栏在战斗会话里的整条链。联网枪手按职业档案进副本(<see cref="DungeonSkillRig.Profiled"/>)时,
/// 会话此刻的限时增益与弹药制持有物画在左上角;别的会话(联网鬼剑士、没开职业战斗的联网枪手)不画、画面一个精灵也不变。
/// 数据是 <see cref="DungeonSkillWorld"/> 与 <see cref="DungeonSkillRig"/> 的合成数据(技能图标的标记色 = 技能号)。没有在窗口里看过。
/// </summary>
public sealed class BuffBarSessionTests
{
    private static List<SceneSprite> Bar(IEnumerable<SceneSprite> scene)
    {
        return scene.Where(s => s.AnimationPath.StartsWith("hud-buff", StringComparison.Ordinal)).ToList();
    }

    private static List<SceneSprite> Scene(RoomCombatSession s) => DungeonSkillRig.Scene(s);

    private static (RoomCombatSession Session, int[] Ids) Gunner(DungeonSkillRig rig, int job, params int[] monsterXs)
    {
        HeroProgress hero = rig.World.HeroWith(job, DungeonSkillWorld.MixedSync());
        RoomCombatSession s = rig.Profiled(hero, true, monsterXs);
        return (s, s.Skills.Slots.Select(x => x.SkillId).ToArray());
    }

    // ------------------------------------------------------------------ 枪手会话

    [Theory]
    [InlineData(DungeonSkillWorld.GunnerJob)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob)]
    public void A_gunner_session_without_buffs_has_an_empty_bar_and_draws_nothing_of_it(int job)
    {
        using var rig = new DungeonSkillRig(job);
        (RoomCombatSession s, _) = Gunner(rig, job);

        Assert.Empty(s.BuffBarEntries());
        Assert.Empty(Bar(Scene(s)));
    }

    [Theory]
    [InlineData(DungeonSkillWorld.GunnerJob)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob)]
    public void A_gunner_session_draws_a_timed_buff_in_the_top_left_with_the_skill_icon_and_a_shade_that_follows_the_time(int job)
    {
        using var rig = new DungeonSkillRig(job);
        (RoomCombatSession s, int[] ids) = Gunner(rig, job);
        int id = ids[2];

        s.Buffs.Apply(id, BuffStat.JumpPower, 1.0, 10000.0);

        BuffBarEntry entry = Assert.Single(s.BuffBarEntries());
        Assert.Equal((BuffBarKind.Timed, id, 2), (entry.Kind, entry.SkillId, entry.Position));
        Assert.NotNull(entry.IconImage);
        List<SceneSprite> bar = Bar(Scene(s));
        SceneSprite icon = Assert.Single(DungeonSkillRig.Of(bar, "hud-buff-icon"));
        Assert.Equal((6, 8, id), (icon.ScreenX, icon.ScreenY, DungeonSkillRig.Tag(icon)));      // 图标是这个技能的(合成图集里标记色 = 技能号)
        Assert.Single(DungeonSkillRig.Of(bar, "hud-buff-slot"));
        Assert.Empty(DungeonSkillRig.Of(bar, "hud-buff-shade"));
        Assert.Empty(DungeonSkillRig.Of(bar, "hud-buff-count"));

        s.Buffs.Advance(5000.0);
        SceneSprite shade = Assert.Single(DungeonSkillRig.Of(Bar(Scene(s)), "hud-buff-shade"));
        Assert.Equal((6, 8, 14), (shade.ScreenX, shade.ScreenY, shade.Frame.Height));

        s.Buffs.Advance(5000.0);                                                                 // 恰好到点:整排没了
        Assert.Empty(s.BuffBarEntries());
        Assert.Empty(Bar(Scene(s)));
    }

    [Theory]
    [InlineData(DungeonSkillWorld.GunnerJob)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob)]
    public void A_gunner_session_draws_the_holding_with_its_shots_and_keeps_it_for_the_fade_window(int job)
    {
        using var rig = new DungeonSkillRig(job);
        (RoomCombatSession s, int[] ids) = Gunner(rig, job);
        s.Buffs.LoadHolding(GunnerWireKit.Holding(2, 0, 0, ids[1]));

        List<SceneSprite> bar = Bar(Scene(s));
        Assert.Equal(new[] { "hud-buff-slot", "hud-buff-icon", "hud-buff-count" }, bar.Select(x => x.AnimationPath).ToArray());
        Assert.Equal(ids[1], DungeonSkillRig.Tag(bar[1]));

        Assert.True(s.HeroFiredOneShot());
        Assert.True(s.HeroFiredOneShot());                                                       // 打光,进淡出窗口
        BuffBarEntry fading = Assert.Single(s.BuffBarEntries());
        Assert.Equal((0, true), (fading.Shots, fading.Fading));
        Assert.Equal(new[] { "hud-buff-slot", "hud-buff-icon", "hud-buff-count" }, Bar(Scene(s)).Select(x => x.AnimationPath).ToArray());

        s.Buffs.Advance(600.0);
        Assert.Equal(14, Assert.Single(DungeonSkillRig.Of(Bar(Scene(s)), "hud-buff-shade")).Frame.Height);

        s.Buffs.Advance(600.0);                                                                  // 窗口走完
        Assert.Empty(Bar(Scene(s)));
    }

    [Fact]
    public void Entries_follow_the_quick_bar_order_with_the_holding_last_and_clearing_the_buffs_empties_the_bar()
    {
        using var rig = new DungeonSkillRig(DungeonSkillWorld.GunnerJob);
        (RoomCombatSession s, int[] ids) = Gunner(rig, DungeonSkillWorld.GunnerJob);
        s.Buffs.LoadHolding(GunnerWireKit.Holding(4, 0, 0, ids[0]));
        s.Buffs.Apply(ids[4], BuffStat.JumpPower, 1.0, 10000.0);
        s.Buffs.Apply(ids[1], BuffStat.JumpPower, 1.0, 10000.0);

        List<SceneSprite> icons = DungeonSkillRig.Of(Bar(Scene(s)), "hud-buff-icon");

        Assert.Equal(new[] { ids[1], ids[4], ids[0] }, icons.Select(DungeonSkillRig.Tag).ToArray());
        Assert.Equal(new[] { 6, 38, 70 }, icons.Select(x => x.ScreenX).ToArray());

        s.Buffs.Clear();                                                                         // 主角倒下时会话清掉增益用的就是这个
        Assert.Empty(Bar(Scene(s)));
    }

    [Fact]
    public void The_bar_overlaps_neither_the_bottom_bar_nor_any_other_overlay_in_the_scene()
    {
        using var rig = new DungeonSkillRig(DungeonSkillWorld.GunnerJob);
        (RoomCombatSession s, int[] ids) = Gunner(rig, DungeonSkillWorld.GunnerJob, 340);
        s.Buffs.LoadHolding(GunnerWireKit.Holding(4, 0, 0, ids[0]));
        foreach (int id in ids.Skip(1))
        {
            s.Buffs.Apply(id, BuffStat.JumpPower, 1.0, 10000.0);
        }
        s.Buffs.Advance(4000.0);

        List<SceneSprite> scene = Scene(s);
        List<SceneSprite> bar = Bar(scene);
        List<SceneSprite> others = scene.Where(x => !x.AnimationPath.StartsWith("hud-buff", StringComparison.Ordinal)
            && (x.AnimationPath.StartsWith("hud-", StringComparison.Ordinal) || x.AnimationPath.StartsWith("mhp-", StringComparison.Ordinal)
                || x.AnimationPath.StartsWith("target-", StringComparison.Ordinal) || x.AnimationPath.StartsWith("hero-", StringComparison.Ordinal))).ToList();

        Assert.True(bar.Count >= 6 * 2);
        Assert.NotEmpty(others);
        foreach (SceneSprite b in bar)
        {
            Assert.DoesNotContain(others, o => DungeonSkillRig.Overlaps(b, o));
        }
    }

    // ------------------------------------------------------------------ 别的会话:一个精灵也不多

    [Fact]
    public void An_online_slayer_session_never_draws_the_bar_and_buffs_change_nothing_in_the_scene()
    {
        using var rig = new DungeonSkillRig(DungeonSkillWorld.GunnerJob);
        HeroProgress slayer = rig.World.HeroWith(DungeonSkillWorld.SlayerJob, DungeonSkillWorld.SlayerSync());
        RoomCombatSession s = rig.Default(slayer);
        var before = DungeonSkillRig.Prints(Scene(s));
        int id = s.Skills.Slots[0].SkillId;

        s.Buffs.Apply(id, BuffStat.JumpPower, 1.0, 10000.0);
        s.Buffs.LoadHolding(GunnerWireKit.Holding(4, 0, 0, id));

        Assert.Empty(s.BuffBarEntries());
        Assert.Empty(Bar(Scene(s)));
        Assert.Equal(before, DungeonSkillRig.Prints(Scene(s)));
    }

    [Fact]
    public void A_gunner_hero_without_the_job_combat_profile_is_the_default_path_and_draws_no_bar()
    {
        using var rig = new DungeonSkillRig(DungeonSkillWorld.GunnerJob);
        HeroProgress switchedOff = rig.World.HeroWith(DungeonSkillWorld.GunnerJob, DungeonSkillWorld.MixedSync());
        RoomCombatSession s = rig.Default(switchedOff);
        Assert.Equal(JobCombatGate.None, s.CombatJob);
        var before = DungeonSkillRig.Prints(Scene(s));

        s.Buffs.Apply(900, BuffStat.JumpPower, 1.0, 10000.0);

        Assert.Equal(1, s.Buffs.Count);
        Assert.Empty(s.BuffBarEntries());
        Assert.Equal(before, DungeonSkillRig.Prints(Scene(s)));
    }

    [Fact]
    public void In_a_gunner_session_everything_but_the_bar_is_drawn_exactly_as_without_buffs()
    {
        using var rig = new DungeonSkillRig(DungeonSkillWorld.GunnerJob);
        (RoomCombatSession s, int[] ids) = Gunner(rig, DungeonSkillWorld.GunnerJob, 340);
        var without = DungeonSkillRig.Prints(Scene(s));

        s.Buffs.Apply(ids[3], BuffStat.JumpPower, 1.0, 10000.0);
        s.Buffs.LoadHolding(GunnerWireKit.Holding(4, 0, 0, ids[0]));
        List<SceneSprite> scene = Scene(s);

        Assert.NotEmpty(Bar(scene));
        Assert.Equal(without, DungeonSkillRig.Prints(scene.Where(x => !x.AnimationPath.StartsWith("hud-buff", StringComparison.Ordinal))));
    }
}
