using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5b-1(E-593)帧触发前冲在<b>合成配方</b>上的房间会话行为。<see cref="GunnerAttackLungeSessionTests"/> 只有 S30 一条真技能(单段、前冲挂在第 0 段、起始帧 1),
/// 够不着下面几处接线:前冲挂在后面某一段、起始帧 0 的前冲起在状态计时器还是 0 的那一步、换段(按键接段)时上一段没滑完的前冲要停、
/// 以及"这一击开始"(<see cref="TownHero.SwingNumber"/> 变了)的判定在主角被摆进技能(<see cref="TownHero.PlaceSkillMotion"/>,不换挥击号)时的几种边界。
/// <para>
/// 世界:没有怪物、主角在 (300, 100) 朝右、可走区域很大(<c>(0, 0, 4000, 400)</c>);技能是 <see cref="AvatarFixture.ChainSkill"/> 的合成配方,动作 2 是 400 毫秒、动作 3 是 300 毫秒(各帧 100 毫秒);
/// 前冲统一取引擎常量(速度 600、减速度 8000):起冲那一步不位移,之后第 k 步的累计位移 5.6、10.4、14.4、17.6、20.0、21.6、22.4、22.5(停),与 S30 的手算同一条曲线。
/// 每步 10 毫秒,施放那一步算第 0 步(这一步结束时状态计时器是 10 毫秒);自动接段发生在动画播完那一步里,接上之后状态计时器归 0。
/// </para>
/// </summary>
public class GunnerAttackLungeRoomTests
{
    /// <summary>起冲之后第 k 步(k = 1 起)相对起点的累计位移(像素)。</summary>
    private static readonly double[] Offsets = { 5.6, 10.4, 14.4, 17.6, 20.0, 21.6, 22.4, 22.5 };

    private const int LungeSpeed = 600;

    private const int LungeDecel = 8000;

    private static SkillStageSpec Plain(int motion)
    {
        return new SkillStageSpec(motionIndex: motion, attackInfoIndex: -1, damageRateColumn: -1, damageFixedColumn: -1, effectIndex: -1, effectFrame: 0);
    }

    private static SkillFrameLunge Lunge(int stage, int startFrame) => new SkillFrameLunge(stage, startFrame, LungeSpeed, LungeDecel);

    private static SkillRecipes Recipes(SkillStageSpec[] stages, SkillBodyHitSpec body, bool autoChain = false)
    {
        return new SkillRecipes(new[]
        {
            new SkillRecipe(AvatarFixture.ChainSkill, stages, slideSpeedIndex: -1, slideAccelIndex: -1, forwardSpeedIndex: -1, forwardAccelIndex: -1, chainFromFrame: int.MaxValue,
                slideFollowsHeldDirection: false, autoChain: autoChain, bodyHit: body),
        });
    }

    private static HeroSkills Load(GameData data, SkillRecipes recipes)
    {
        CharacterDef chr = data.GetCharacter(0);
        var book = new SkillBook(SkillCatalog.Load(data, 0));
        book.SetGiven(SkillGrants.Read(chr.Tags.Lines, 0));
        var levels = book.Learned.ToList();
        levels.Add(new KeyValuePair<int, int>(AvatarFixture.ChainSkill, 1));
        book.Restore(levels, new[] { new KeyValuePair<int, int>(0, AvatarFixture.ChainSkill) }, 0, 0);   // 技能放在第 1 格(键 A)
        return HeroSkills.Create(data, chr, 0, book, recipes);
    }

    private static RoomCombatTests.Arena Open(SkillRecipes recipes)
    {
        var arena = new RoomCombatTests.Arena(new (int X, int Y)[0], hp: 100000, chr: AvatarFixture.ActionChrPath,
            walkArea: new List<WorldRect> { new WorldRect(0, 0, 4000, 400) }, skillsFactory: data => Load(data, recipes));
        arena.Session.AttachActs(new ActLibrary(arena.Assets, new GameData(new PvfScriptSource(arena.Assets.Pvf))));
        return arena;
    }

    /// <summary>一步(10 毫秒):按住横向 <paramref name="dirX"/>,可选地按下技能键与攻击键。</summary>
    private static void Step(RoomCombatSession s, int dirX, SkillKeys keys = SkillKeys.None, bool attack = false)
    {
        s.Update(10, dirX, 0, attack, false, keys);
    }

    /// <summary>起冲步号是 <paramref name="launch"/> 时第 <paramref name="step"/> 步应有的 x(起点 300,朝右)。</summary>
    private static double ExpectedX(int launch, int step)
    {
        return step <= launch ? 300.0 : 300.0 + Offsets[Math.Min(step - launch - 1, Offsets.Length - 1)];
    }

    // ------------------------------------------------------------------ 前冲挂在后面的段、起始帧 0:接段那一步(状态计时器 0)起冲

    [Fact]
    public void ALungeOnALaterStageAtFrameZeroFiresInTheStepTheAutoChainEntersItAndMovesFromTheNextStep()
    {
        // 两段自动接续(各 300 毫秒),前冲只挂在第 1 段、起始帧 0,全程按住朝前。第 29 步:第 0 段播完、接上第 1 段(状态计时器归 0),这一步新一击开始 → 按第 1 段的规则上弦,
        // 帧号 0 ≥ 起始帧 0 当步起冲(计数 +1)、起点时刻 0,这一步不位移;第 30 步起按已过毫秒积分,与 S30 同一条曲线,22.5 像素停。
        // 前冲起点在 0 毫秒也要算"有起点"(判成"大于 0"就永远不位移);上弦要看当前段(第 1 段)的规则而不是第 0 段的
        using var arena = Open(Recipes(new[] { Plain(3), Plain(3) }, new SkillBodyHitSpec(frameLunges: new[] { Lunge(1, 0) }), autoChain: true));
        RoomCombatSession s = arena.Session;
        var xs = new List<double>();
        int launch = -1;
        for (int i = 0; i < 60; i++)
        {
            Step(s, 1, i == 0 ? SkillKeys.A : SkillKeys.None);
            xs.Add(s.Hero.X);
            if (launch < 0 && s.BodySlides == 1)
            {
                launch = i;
                Assert.Equal(1, s.Hero.SkillStage);                          // 起冲发生在第 1 段
                Assert.Equal(0L, s.Hero.MotionMs);                           // 前提:这一步状态计时器还是 0(零计时器的起冲)
            }
        }
        Assert.Equal(29, launch);
        for (int i = 0; i < xs.Count; i++)
        {
            Assert.Equal(ExpectedX(launch, i), xs[i], 9);
        }
        Assert.Equal(322.5, xs[^1], 9);
        Assert.Equal(1, s.BodySlides);                                       // 一击只冲一次
    }

    [Fact]
    public void TheSameLaterStageLungeDoesNotFireWhenForwardIsNotHeldWhereTheStageBegins()
    {
        using var arena = Open(Recipes(new[] { Plain(3), Plain(3) }, new SkillBodyHitSpec(frameLunges: new[] { Lunge(1, 0) }), autoChain: true));
        RoomCombatSession s = arena.Session;
        for (int i = 0; i < 60; i++)
        {
            Step(s, i < 29 ? 1 : 0, i == 0 ? SkillKeys.A : SkillKeys.None);      // 前面按着、接段那一步松开:上弦只看新一击开始的那一刻
            Assert.Equal(300.0, s.Hero.X);
        }
        Assert.Equal(0, s.BodySlides);
    }

    // ------------------------------------------------------------------ 换段:上一段没滑完的前冲要停

    [Fact]
    public void AKeyChainIntoTheNextStageStopsTheLungeThatWasStillSlidingInThePreviousStage()
    {
        // 第 0 段(动作 2)有前冲(起始帧 0),按攻击键接第 1 段(动作 3,没有前冲)。第 0 步起冲(计时器 10),之后 5.6、10.4、14.4;第 4 步按攻击键接段:
        // 新一击开始 → 前冲起点清掉,主角停在 314.4 不再往前挪(不清的话,计时器重新数到上一次积分时刻之后,又会接着滑到 322.5)
        var chains = new[] { new SkillKeyChain(0, 0, 1, 0, SkillChainKeys.AttackKey) };
        using var arena = Open(Recipes(new[] { Plain(2), Plain(3) }, new SkillBodyHitSpec(chains: chains, frameLunges: new[] { Lunge(0, 0) })));
        RoomCombatSession s = arena.Session;
        for (int i = 0; i < 4; i++)
        {
            Step(s, 1, i == 0 ? SkillKeys.A : SkillKeys.None);
        }
        Assert.Equal(300.0 + Offsets[2], s.Hero.X, 9);                       // 第 3 步:14.4,前冲正在滑
        Assert.Equal((0, 1), (s.Hero.SkillStage, s.BodySlides));
        Step(s, 1, SkillKeys.None, attack: true);                            // 第 4 步:接段
        Assert.Equal((1, 1), (s.Hero.SkillStage, s.SkillChains));
        for (int i = 0; i < 20; i++)
        {
            Assert.Equal(300.0 + Offsets[2], s.Hero.X, 9);                   // 停在接段时的位置
            Step(s, 1);
        }
        Assert.Equal(1, s.BodySlides);
        Assert.Equal(HeroMotion.Skill, s.Hero.Motion);                       // 前提:第 1 段还在放(没有因为别的原因让主角动不了)
    }

    // ------------------------------------------------------------------ 一击的上弦是锁在这一击上的:换段重判,摆回别的段不重判

    [Fact]
    public void AnArmedLungeNeverFiresInAStageWithoutALungeAndNeverFailsThere()
    {
        // 前冲只挂在第 1 段(起始帧 2,播不到);第 0 段没有。按住朝前走到接段那一步(第 29 步)已为第 1 段上弦;此时把主角摆回第 0 段(同一个挥击号,不是新一击):
        // 第 0 段没有前冲规则 → 不起冲、不出错,位置不动
        using var arena = Open(Recipes(new[] { Plain(3), Plain(3) }, new SkillBodyHitSpec(frameLunges: new[] { Lunge(1, 2) }), autoChain: true));
        RoomCombatSession s = arena.Session;
        for (int i = 0; i < 30; i++)
        {
            Step(s, 1, i == 0 ? SkillKeys.A : SkillKeys.None);
        }
        TownHero hero = s.Hero;
        Assert.Equal(1, hero.SkillStage);                                    // 前提:已接上第 1 段(上弦、还没到起始帧 2)
        Assert.Equal(0, s.BodySlides);
        hero.PlaceSkillMotion(hero.X, hero.Y, hero.FacingLeft, AvatarFixture.ChainSkill, 3, 0);
        Assert.Equal((HeroMotion.Skill, 0), (hero.Motion, hero.SkillStage));
        for (int i = 0; i < 20; i++)
        {
            Step(s, 1);
            Assert.Equal(300.0, hero.X);
            Assert.Equal(0, s.BodySlides);
        }
    }

    [Fact]
    public void ASwingThatBeginsInAStageWithoutALungeIsNotArmedSoAReplacementIntoALungeStageDoesNotFire()
    {
        // 前冲只挂在第 0 段(起始帧 0)。第 0 段开始时没按方向键(不冲),接段那一步(第 29 步)才按住朝前:第 1 段没有前冲规则,这一击不上弦。
        // 此时把主角摆回第 0 段(同一个挥击号):第 0 段有规则、帧号 0 ≥ 0,但这一击没上弦 → 一步也不冲
        using var arena = Open(Recipes(new[] { Plain(3), Plain(3) }, new SkillBodyHitSpec(frameLunges: new[] { Lunge(0, 0) }), autoChain: true));
        RoomCombatSession s = arena.Session;
        for (int i = 0; i < 30; i++)
        {
            Step(s, i < 29 ? 0 : 1, i == 0 ? SkillKeys.A : SkillKeys.None);
        }
        TownHero hero = s.Hero;
        Assert.Equal(1, hero.SkillStage);
        Assert.Equal(0, s.BodySlides);
        hero.PlaceSkillMotion(hero.X, hero.Y, hero.FacingLeft, AvatarFixture.ChainSkill, 3, 0);
        Assert.Equal((HeroMotion.Skill, 0), (hero.Motion, hero.SkillStage));
        for (int i = 0; i < 20; i++)
        {
            Step(s, 1);
            Assert.Equal(300.0, hero.X);
            Assert.Equal(0, s.BodySlides);
        }
    }

    [Fact]
    public void TheControlOfTheReplacementTestsALungeStageHeldForwardFromTheStartDoesFireAndReachesTheFullDistance()
    {
        // 对照:同一份"前冲只挂第 0 段"的配方,第 0 段开始时就按着朝前:正常起冲,走满 22.5 像素(上面两个"不冲"的测试不是配方挂不上)
        using var arena = Open(Recipes(new[] { Plain(3), Plain(3) }, new SkillBodyHitSpec(frameLunges: new[] { Lunge(0, 0) }), autoChain: true));
        RoomCombatSession s = arena.Session;
        for (int i = 0; i < 20; i++)
        {
            Step(s, 1, i == 0 ? SkillKeys.A : SkillKeys.None);
        }
        Assert.Equal(1, s.BodySlides);
        Assert.Equal(322.5, s.Hero.X, 9);
    }

    // ------------------------------------------------------------------ 主角被摆进技能(不换挥击号)也是新一击

    private static SkillBodyHitSpec LungeAtStageZero() => new SkillBodyHitSpec(frameLunges: new[] { Lunge(0, 0) });

    private static void PlaceIntoTheSkill(TownHero hero)
    {
        hero.PlaceSkillMotion(hero.X, hero.Y, hero.FacingLeft, AvatarFixture.ChainSkill, 2, 0);
        Assert.Equal((HeroMotion.Skill, 0), (hero.Motion, hero.SkillStage));
    }

    [Theory]
    [InlineData(0)]       // 一步都没走过就摆(挥击号的初值要认出第一击)
    [InlineData(1)]       // 走过一步站立(技能不在:每一步都把"上一击"清成无)
    [InlineData(7)]
    public void AFreshHeroPlacedIntoTheSkillWithoutACastBeginsANewSwingAndLungesWhenForwardIsHeld(int idleSteps)
    {
        using var arena = Open(Recipes(new[] { Plain(2) }, LungeAtStageZero()));
        RoomCombatSession s = arena.Session;
        for (int i = 0; i < idleSteps; i++)
        {
            Step(s, 0);
        }
        Assert.Equal(0L, s.Hero.SwingNumber);                                // 前提:从没起过手,挥击号还是 0(摆姿势不加号)
        PlaceIntoTheSkill(s.Hero);
        Assert.Equal(0L, s.Hero.SwingNumber);
        for (int i = 0; i < 12; i++)
        {
            Step(s, 1);
        }
        Assert.Equal(1, s.BodySlides);                                       // 摆进来的这一击按住朝前:上弦、起冲
        Assert.Equal(322.5, s.Hero.X, 9);
    }

    [Fact]
    public void ASkillPlacedAfterANormalCastEndedKeepsTheSameSwingNumberYetStillBeginsANewSwing()
    {
        // 先正常放一次(没按方向,不冲),放完回站立;再把主角摆进技能(挥击号没变),按住朝前:技能结束时"上一击"被清成无,所以摆进来的这一击照样是新一击 → 起冲
        using var arena = Open(Recipes(new[] { Plain(2) }, LungeAtStageZero()));
        RoomCombatSession s = arena.Session;
        for (int i = 0; i < 45; i++)
        {
            Step(s, 0, i == 0 ? SkillKeys.A : SkillKeys.None);
        }
        Assert.Equal((HeroMotion.Rest, 0), (s.Hero.Motion, s.BodySlides));      // 前提:技能(400 毫秒)早已结束,没有冲过
        long swing = s.Hero.SwingNumber;
        Assert.True(swing > 0);
        PlaceIntoTheSkill(s.Hero);
        Assert.Equal(swing, s.Hero.SwingNumber);                             // 前提:摆姿势不换挥击号
        for (int i = 0; i < 12; i++)
        {
            Step(s, 1);
        }
        Assert.Equal(1, s.BodySlides);
        Assert.Equal(322.5, s.Hero.X, 9);
    }
}
