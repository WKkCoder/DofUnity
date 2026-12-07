using Dnf.Data;

namespace Dnf.Render.Tests;

/// <summary>
/// 玩法层"按住"一次放技能(神枪手线 M5b-1,S31 的保持阶段):<see cref="TownHero.HoldSkill"/> / <see cref="TownHero.ReleaseSkill"/> / <see cref="TownHero.SkillHeld"/>。
/// 按住只改一件事——动画自然播完时不再结束技能(也不再问 <see cref="TownHero.SkillFollowUp"/>),主角停在末帧;放下就和动画播完时的结束走同一条路。
/// 数据是合成的(<see cref="AvatarFixture.ChainSkill"/>:第一段 400 毫秒、四帧;防御姿态、俯冲、起手阶段都用各自的合成技能)。
/// </summary>
public class HeroSkillHoldTests
{
    private static readonly IReadOnlyList<WorldRect> Unrestricted = new List<WorldRect>();

    private static TownHero NewHero(DnfAssets assets, double x = 100, bool facingLeft = false)
    {
        AvatarClass cls = AvatarClass.FromChr(assets, AvatarFixture.ChrPath, AvatarFixture.JobTag);
        AvatarOutfit outfit = AvatarOutfit.CreateDefault(assets, cls, AvatarFixture.EquipRoot, AvatarFixture.WeaponEqu);
        return TownHero.Create(assets, AvatarFixture.ActionChrPath, outfit, Unrestricted, x, 50, facingLeft, TownHero.DungeonRestTag);
    }

    /// <summary>起跳并推进 <paramref name="steps"/> 个 10 毫秒(第一步按下跳跃键;前 10 步是蹲姿,之后腾空)。</summary>
    private static void Jump(TownHero hero, int steps)
    {
        hero.Update(10, 0, 0, false, true);
        for (int i = 1; i < steps; i++)
        {
            hero.Update(10, 0, 0);
        }
    }

    [Fact]
    public void AHeldSkillStaysInTheSkillAtTheLastFrameAndTheFollowUpHookIsNeverAsked()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        TownHero hero = NewHero(assets);
        int a = hero.EtcMotionIndexOf("chaina.ani");
        int asked = 0;
        hero.SkillFollowUp = _ =>
        {
            asked++;
            return false;
        };
        Assert.True(hero.BeginSkillMotion(AvatarFixture.ChainSkill, a, 0, 0));
        Assert.False(hero.SkillHeld);                                         // 没按住时就是没按住
        Assert.True(hero.HoldSkill());
        Assert.True(hero.SkillHeld);

        hero.Update(399, 0, 0);                                               // 第一段 400 毫秒:还没播完
        int lastFrame = hero.CurrentFrame;
        Assert.Equal((HeroMotion.Skill, 0), (hero.Motion, asked));

        hero.Update(1, 0, 0);                                                 // 400 毫秒:没按住的话这一刻技能结束(见 WithoutAHold…)
        Assert.Equal((HeroMotion.Skill, true, 0, lastFrame), (hero.Motion, hero.SkillHeld, asked, hero.CurrentFrame));

        hero.Update(5000, 0, 0);                                              // 再久也不结束、不问、停在末帧
        Assert.Equal((HeroMotion.Skill, true, 0, lastFrame), (hero.Motion, hero.SkillHeld, asked, hero.CurrentFrame));
    }

    [Fact]
    public void WithoutAHoldTheAnimationEndStillAsksTheHookAndReleaseDoesNothing()
    {
        // 对照(上一条的另一侧):没按住的技能动画播完就问钩子、结束;没按住时 ReleaseSkill 什么也不做
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        TownHero hero = NewHero(assets);
        int a = hero.EtcMotionIndexOf("chaina.ani");
        int asked = 0;
        hero.SkillFollowUp = _ =>
        {
            asked++;
            return false;
        };
        Assert.True(hero.BeginSkillMotion(AvatarFixture.ChainSkill, a, 0, 0));
        hero.Update(100, 0, 0);
        Assert.False(hero.ReleaseSkill());
        Assert.Equal((HeroMotion.Skill, false), (hero.Motion, hero.SkillHeld));

        hero.Update(300, 0, 0);
        Assert.Equal((HeroMotion.Rest, 0, 1), (hero.Motion, hero.SkillId, asked));
        Assert.False(hero.ReleaseSkill());                                    // 站立时放下也什么都不做
        Assert.Equal(HeroMotion.Rest, hero.Motion);
    }

    [Fact]
    public void ReleasingEndsTheSkillAtOnceEvenMidAnimationAndOnlyOnce()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        TownHero hero = NewHero(assets);
        int a = hero.EtcMotionIndexOf("chaina.ani");
        int asked = 0;
        hero.SkillFollowUp = _ =>
        {
            asked++;
            return true;
        };
        Assert.True(hero.BeginSkillMotion(AvatarFixture.ChainSkill, a, 0, 0));
        Assert.True(hero.HoldSkill());
        hero.Update(100, 0, 0);                                               // 动画才播了 100 毫秒

        Assert.True(hero.ReleaseSkill());
        Assert.Equal((HeroMotion.Rest, 0, 0, false, 0), (hero.Motion, hero.SkillId, hero.SkillStage, hero.SkillHeld, asked));       // 马上站定,不问钩子
        Assert.False(hero.ReleaseSkill());                                    // 第二次:已经没有按住的技能了
        Assert.Equal(HeroMotion.Rest, hero.Motion);
    }

    [Fact]
    public void HoldingIsIdempotent()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        TownHero hero = NewHero(assets);
        int a = hero.EtcMotionIndexOf("chaina.ani");
        Assert.True(hero.BeginSkillMotion(AvatarFixture.ChainSkill, a, 0, 0));
        Assert.True(hero.HoldSkill());
        Assert.True(hero.HoldSkill());
        Assert.True(hero.SkillHeld);
        Assert.True(hero.ReleaseSkill());                                     // 按两次也只要放一次
        Assert.Equal((HeroMotion.Rest, false), (hero.Motion, hero.SkillHeld));
    }

    [Fact]
    public void HoldingChangesNeitherTheAnimationNorTheSlideBeforeTheNaturalEnd()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        TownHero held = NewHero(assets);
        TownHero plain = NewHero(assets);
        int a = held.EtcMotionIndexOf("chaina.ani");
        Assert.True(held.BeginSkillMotion(AvatarFixture.ChainSkill, a, 120, 0));        // 带一段向前的滑行
        Assert.True(plain.BeginSkillMotion(AvatarFixture.ChainSkill, a, 120, 0));
        Assert.True(held.HoldSkill());

        for (int i = 1; i <= 7; i++)                                          // 每步 50 毫秒,走到 350 毫秒:动画与位移逐步一致
        {
            held.Update(50, 0, 0);
            plain.Update(50, 0, 0);
            Assert.Equal((plain.Motion, plain.CurrentFrame, plain.MotionMs, plain.X), (held.Motion, held.CurrentFrame, held.MotionMs, held.X));
        }
        Assert.True(held.X > 100);                                            // 前提:确实滑动了

        held.Update(50, 0, 0);
        plain.Update(50, 0, 0);
        Assert.Equal(HeroMotion.Rest, plain.Motion);                          // 400 毫秒:没按住的结束
        Assert.Equal(HeroMotion.Skill, held.Motion);                          // 按住的停在末帧
    }

    [Theory]
    [InlineData("release")]
    [InlineData("hurt")]
    [InlineData("place")]
    public void TheHeldFlagNeverLeaksIntoALaterSkill(string how)
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        TownHero hero = NewHero(assets);
        int a = hero.EtcMotionIndexOf("chaina.ani");
        int asked = 0;
        hero.SkillFollowUp = _ =>
        {
            asked++;
            return false;
        };
        Assert.True(hero.BeginSkillMotion(AvatarFixture.ChainSkill, a, 0, 0));
        Assert.True(hero.HoldSkill());

        switch (how)
        {
            case "release":
                Assert.True(hero.ReleaseSkill());
                break;
            case "hurt":
                Assert.True(hero.BeginHurt(200, 0, 0, true));
                Assert.False(hero.SkillHeld);                                 // 受击姿势里不再算按住
                hero.Update(2000, 0, 0);                                      // 受击姿势播完回到站立
                break;
            default:
                hero.Place(hero.X, hero.Y, hero.FacingLeft, HeroMotion.Rest, 0);
                break;
        }
        Assert.Equal((HeroMotion.Rest, false), (hero.Motion, hero.SkillHeld));
        Assert.False(hero.ReleaseSkill());

        Assert.True(hero.BeginSkillMotion(AvatarFixture.ChainSkill, a, 0, 0));          // 新的一次放技能:没有按住,动画播完照常结束
        Assert.False(hero.SkillHeld);
        hero.Update(400, 0, 0);
        Assert.Equal((HeroMotion.Rest, 1), (hero.Motion, asked));
    }

    [Fact]
    public void ForcedSwitchToAnotherSkillMotionPutsTheHoldDown()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        TownHero hero = NewHero(assets);
        int a = hero.EtcMotionIndexOf("chaina.ani");
        int b = hero.EtcMotionIndexOf("chainb.ani");
        Assert.True(hero.BeginSkillMotion(AvatarFixture.ChainSkill, a, 0, 0));
        Assert.True(hero.HoldSkill());

        hero.PlaceSkillMotion(hero.X, hero.Y, hero.FacingLeft, AvatarFixture.ChainSkill + 1, b, 0);       // 被强制换成另一个技能的动作(联网回放那条路)
        Assert.Equal((HeroMotion.Skill, false), (hero.Motion, hero.SkillHeld));
        Assert.False(hero.ReleaseSkill());                                    // 没有按住的了:不会把这个新技能一并结束
        Assert.Equal(HeroMotion.Skill, hero.Motion);
    }

    [Fact]
    public void HoldingIsRefusedWithoutASkillInAWindupInAGuardOrInADive()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);

        // 站着:没有技能可按
        TownHero standing = NewHero(assets);
        Assert.False(standing.HoldSkill());
        Assert.Equal((HeroMotion.Rest, false), (standing.Motion, standing.SkillHeld));

        // 起手阶段(先挥普攻再换动画):不按
        TownHero windup = NewHero(assets);
        int b = windup.EtcMotionIndexOf("chainb.ani");
        Assert.True(windup.BeginSkillWindup(AvatarFixture.UpperSlashSkill, 0, 99, b, 0, 0));
        Assert.True(windup.SkillWindingUp);
        Assert.False(windup.HoldSkill());
        Assert.False(windup.SkillHeld);

        // 防御姿态:有自己的"按住直到松键"
        TownHero guard = NewHero(assets);
        Assert.True(guard.BeginGuard(AvatarFixture.GuardSkill, AvatarFixture.GuardEtcIndex, 0));
        Assert.True(guard.Guarding);
        Assert.False(guard.HoldSkill());
        Assert.False(guard.SkillHeld);

        // 悬停俯冲:有自己的四个相位
        TownHero dive = NewHero(assets);
        Jump(dive, 30);
        Assert.True(dive.BeginSkillDive(AvatarFixture.DiveSkill, new SkillDivePlan(200, 470, -900, AvatarFixture.DiveImpactMinHeight)));
        Assert.Equal(HeroMotion.Skill, dive.Motion);
        Assert.False(dive.HoldSkill());
        Assert.False(dive.SkillHeld);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void HoldingIsRefusedInAWindupWhicheverComboStageTheWindupPlays(int windupStage)
    {
        // 起手阶段的"阶段号"是借用连招里的第几段普攻动画(0 起,夹具里有三段):第二、第三段上起手同样不按——
        // 只拒阶段 0 的话,借第三段的技能(上挑一类)的起手就会被按住
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        TownHero hero = NewHero(assets);
        int b = hero.EtcMotionIndexOf("chainb.ani");
        Assert.True(hero.BeginSkillWindup(AvatarFixture.UpperSlashSkill, windupStage, 99, b, 0, 0));
        Assert.True(hero.SkillWindingUp);
        Assert.False(hero.HoldSkill());
        Assert.False(hero.SkillHeld);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void HoldingIsRefusedInASkillThatIsAWholeComboStageToo(int stage)
    {
        // 整段借用普攻动画的技能(上挑)走同一个"起手阶段"机制(没有主体动画可停),同样不按
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        TownHero hero = NewHero(assets);
        Assert.True(hero.BeginSkillStrike(AvatarFixture.UpperSlashSkill, stage));
        Assert.True(hero.SkillWindingUp);
        Assert.False(hero.HoldSkill());
        Assert.False(hero.SkillHeld);
    }
}
