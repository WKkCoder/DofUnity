using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5a(枪手主动技能第一批)里技能簿一侧"每一段的变速系数与状态结束时刻"(<see cref="SkillRecipe.RateSource"/>、<see cref="SkillHoldKind.FromFrameStart"/>)
/// 在合成配方上的行为:只有"从某帧起算"这一种保持才设状态结束时刻、读不到技能定义时不设也不抛、接段入口与起手入口一样带上这两个数、
/// 变速系数不为正时状态结束时刻与主角动画一样按 1 兜底。
/// 数据全是合成的:动作 2 是 400 毫秒(四帧各 100)、动作 3 是 300 毫秒(三帧各 100)(<see cref="AvatarFixture.ChainSkill"/>);
/// 技能定义用 <see cref="GunnerBuffKit.Def"/> 造的虚构数([static data] 第 0 项 200 是"恢复毫秒"),主角站在 x = 100。
/// </summary>
public class GunnerAttackStageEndTests
{
    private const int Skill = AvatarFixture.ChainSkill;

    private static SkillStageSpec Strike(int motion, int attackInfo)
    {
        return new SkillStageSpec(motionIndex: motion, attackInfoIndex: attackInfo, damageRateColumn: 0, damageFixedColumn: -1, effectIndex: -1, effectFrame: 0, requiresSkill: 0);
    }

    private static SkillStageSpec Plain(int motion)
    {
        return new SkillStageSpec(motionIndex: motion, attackInfoIndex: -1, damageRateColumn: -1, damageFixedColumn: -1, effectIndex: -1, effectFrame: 0, requiresSkill: 0);
    }

    private static SkillRecipe Recipe(SkillStageSpec[] stages, SkillBodyHitSpec body)
    {
        return new SkillRecipe(Skill, stages, slideSpeedIndex: -1, slideAccelIndex: -1, forwardSpeedIndex: -1, forwardAccelIndex: -1, chainFromFrame: int.MaxValue, bodyHit: body);
    }

    /// <summary>虚构的技能定义:[static data] 只有一项恢复毫秒 200;[level info] 一行,<paramref name="levelRow"/> 就是那一行的各列。</summary>
    private static SkillDef Def(params int[] levelRow)
    {
        return GunnerBuffKit.Def(Skill, 1, new[] { 1000, 1000 }, new[] { 0, 0 }, null, new[] { 200 }, new[] { levelRow });
    }

    private static TownHero NewHero(DnfAssets assets)
    {
        AvatarClass cls = AvatarClass.FromChr(assets, AvatarFixture.ChrPath, AvatarFixture.JobTag);
        AvatarOutfit outfit = AvatarOutfit.CreateDefault(assets, cls, AvatarFixture.EquipRoot, AvatarFixture.WeaponEqu);
        return TownHero.Create(assets, AvatarFixture.ActionChrPath, outfit, new List<WorldRect>(), 100, 50, false, TownHero.DungeonRestTag);
    }

    /// <summary>一个放在 A 键上的槽(配方直接挂上,可以没有技能定义)与只有它的技能表(枪手职业号,与登记表无关)。</summary>
    private static (HeroSkills Skills, HeroSkillSlot Slot) Book(SkillRecipe recipe, SkillDef def)
    {
        var slot = new HeroSkillSlot(SkillKeys.A, Skill, 1, def) { Recipe = recipe };
        return (new HeroSkills(new[] { slot }, null, JobCombatProfile.GunnerJob), slot);
    }

    private static SkillBodyHitSpec HoldFromFrame(int stage, SkillHoldKind kind, int frame, params SkillKeyChain[] chains)
    {
        return new SkillBodyHitSpec(chains: chains, holds: new[] { new SkillStageHold(stage: stage, kind: kind, staticIndex: 0, frame: frame) });
    }

    // ------------------------------------------------------------------ 只有"从某帧起算"才设状态结束时刻

    [Fact]
    public void AFromFrameStartHoldSetsTheStateEndInstantToTheFrameStartPlusTheRecovery()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        TownHero hero = NewHero(assets);
        var (skills, slot) = Book(Recipe(new[] { Strike(2, 1) }, HoldFromFrame(0, SkillHoldKind.FromFrameStart, 1)), Def(0));
        Assert.Equal(SkillCastResult.Cast, skills.Cast(slot, hero));
        Assert.Equal(300.0, hero.SkillStateEndMs);        // 第 1 帧从 100 动画毫秒起 → 倍率 1 下墙钟 100,加恢复 200 × 1000 ÷ 1000(没有枪方案按中性)
    }

    [Theory]
    [InlineData(SkillHoldKind.AfterAnimation)]
    [InlineData(SkillHoldKind.AtLeast)]
    public void TheOtherHoldKindsNeverSetAStateEndInstant(SkillHoldKind kind)
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        TownHero hero = NewHero(assets);
        var (skills, slot) = Book(Recipe(new[] { Strike(2, 1) }, HoldFromFrame(0, kind, 1)), Def(0));
        Assert.Equal(SkillCastResult.Cast, skills.Cast(slot, hero));
        Assert.Equal(HeroMotion.Skill, hero.Motion);
        Assert.Equal(-1.0, hero.SkillStateEndMs);         // 别的种类的保持由玩法层逐步判,不进主角的"状态结束时刻"
    }

    [Fact]
    public void ARecipeWithoutAnyHoldSetsNoStateEndInstant()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        TownHero hero = NewHero(assets);
        var (skills, slot) = Book(Recipe(new[] { Strike(2, 1) }, null), Def(0));
        Assert.Equal(SkillCastResult.Cast, skills.Cast(slot, hero));
        Assert.Equal(-1.0, hero.SkillStateEndMs);
    }

    [Fact]
    public void ASlotWithoutASkillDefinitionStillCastsAndSetsNoStateEndInstantEvenWithAFromFrameStartHold()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        TownHero hero = NewHero(assets);
        var (skills, slot) = Book(Recipe(new[] { Strike(2, 1) }, HoldFromFrame(0, SkillHoldKind.FromFrameStart, 1)), null);
        Assert.Equal(SkillCastResult.Cast, skills.Cast(slot, hero));       // 读不到定义不抛
        Assert.Equal(HeroMotion.Skill, hero.Motion);
        Assert.Equal(-1.0, hero.SkillStateEndMs);                          // 没有恢复毫秒可读,就不设
    }

    // ------------------------------------------------------------------ 接段入口也带变速系数与状态结束时刻

    [Fact]
    public void AChainedStageTakesItsOwnRateScaleAndItsOwnFromFrameStartEndInstant()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        TownHero hero = NewHero(assets);
        // 两段:第 0 段什么保持也没有,第 1 段(动作 3,三帧各 100)从第 1 帧起算保持;变速取 [level info] 第 2 列(30 → 1.30)
        SkillRecipe recipe = Recipe(new[] { Strike(2, 1), Strike(3, 2) }, HoldFromFrame(1, SkillHoldKind.FromFrameStart, 1, new SkillKeyChain(0, 0, 1, 0, SkillChainKeys.SkillKey)))
            .WithRateSource(SkillRateSource.FromLevelColumn(2));
        var (skills, slot) = Book(recipe, Def(150, 250, 30, 50));

        Assert.Equal(SkillCastResult.Cast, skills.Cast(slot, hero));
        Assert.Equal(-1.0, hero.SkillStateEndMs);                          // 第 0 段没有保持
        hero.Update(100, 0, 0);
        Assert.Equal(130, hero.AttackAnimationMs);                         // 起手段也按 1.30 播:100 毫秒 → 130 动画毫秒
        Assert.NotNull(skills.TryChainBody(SkillKeys.CommandSkill, false, hero));
        Assert.Equal(1, hero.SkillStage);
        Assert.Equal(276.0, hero.SkillStateEndMs);                         // 第 1 段:第 1 帧从 100 动画毫秒起,按 1.30 折成 76 毫秒墙钟,加恢复 200
        hero.Update(100, 0, 0);
        Assert.Equal(130, hero.AttackAnimationMs);                         // 接段后的第 1 段同样按 1.30 播
    }

    [Fact]
    public void TheStateEndInstantOfAChainedStageDoesNotLeakIntoTheStageAfterIt()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        TownHero hero = NewHero(assets);
        // 第 0 段有从第 1 帧起算的保持,第 1 段没有:接段后状态结束时刻回到"没设"
        var (skills, slot) = Book(Recipe(new[] { Strike(2, 1), Strike(3, 2) }, HoldFromFrame(0, SkillHoldKind.FromFrameStart, 1, new SkillKeyChain(0, 0, 1, 0, SkillChainKeys.SkillKey))), Def(0));
        Assert.Equal(SkillCastResult.Cast, skills.Cast(slot, hero));
        Assert.Equal(300.0, hero.SkillStateEndMs);
        hero.Update(100, 0, 0);
        Assert.NotNull(skills.TryChainBody(SkillKeys.CommandSkill, false, hero));
        Assert.Equal(-1.0, hero.SkillStateEndMs);
    }

    // ------------------------------------------------------------------ 变速系数不为正

    [Fact]
    public void ANonPositiveRateScaleCountsAsOneInTheStateEndInstantJustLikeInTheHeroAnimation()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        TownHero hero = NewHero(assets);
        hero.AttackAnimationRate = 2.0;                                    // 主角自己的播放倍率 2:折算时要乘上才看得出"变速系数按 1"和"按负数"的差别
        // [level info] 第 0 列 −150 → 1 + (−150) × 0.01 = −0.5(不为正)
        SkillRecipe recipe = Recipe(new[] { Strike(2, 1) }, HoldFromFrame(0, SkillHoldKind.FromFrameStart, 1)).WithRateSource(SkillRateSource.FromLevelColumn(0));
        var (skills, slot) = Book(recipe, Def(-150));
        Assert.Equal(SkillCastResult.Cast, skills.Cast(slot, hero));
        Assert.Equal(250.0, hero.SkillStateEndMs);                         // 变速系数按 1:有效倍率 2.0 × 1 → 第 1 帧 100 动画毫秒折成 50 毫秒墙钟,加恢复 200
        hero.Update(100, 0, 0);
        Assert.Equal(200, hero.AttackAnimationMs);                         // 主角那边同样按 1(2.0 × 1 × 100 毫秒),两边一致
    }
}
