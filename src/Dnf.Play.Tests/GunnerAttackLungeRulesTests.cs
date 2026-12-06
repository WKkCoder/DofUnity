using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5b-1(E-593,E-598):S30 帧触发前冲的纯规则,不起会话——
/// 上弦判定 <see cref="SkillBodyHitRules.LungeArmed"/> 的真值表、中性速度类下位移器的数值(速度 600、减速度 8000:75 毫秒停、总位移 22.5 像素,朝左镜像)、
/// <see cref="SkillFrameLunge"/> 的取值边界、<see cref="SkillBodyHitSpec"/> 上的前冲登记与配方里的字面常数。
/// <para>
/// 手算底稿:位移(像素)= 速度 × t − ½ × 减速度 × t²,t 是起冲之后的秒数,到 600 ÷ 8000 = 0.075 秒速度减到 0 就停:
/// t = 0.01 → 6 − 0.4 = 5.6;0.02 → 12 − 1.6 = 10.4;0.03 → 18 − 3.6 = 14.4;0.04 → 24 − 6.4 = 17.6;0.05 → 30 − 10 = 20;0.06 → 36 − 14.4 = 21.6;
/// 0.07 → 42 − 19.6 = 22.4;0.075 → 45 − 22.5 = 22.5,之后不再增加。
/// </para>
/// </summary>
public class GunnerAttackLungeRulesTests
{
    // ------------------------------------------------------------------ 上弦判定的真值表

    [Theory]
    [InlineData(1, false, true)]        // 朝右、按右:冲
    [InlineData(-1, true, true)]        // 朝左、按左:冲
    [InlineData(-1, false, false)]      // 朝右、按左(反着按):不冲
    [InlineData(1, true, false)]        // 朝左、按右(反着按):不冲
    [InlineData(0, false, false)]       // 没按横向键(没按,或只按了上下):不冲——挡住"没按算同向"的写法(朝右时 (0 < 0) == false 成立)
    [InlineData(0, true, false)]        // 朝左没按:不冲——挡住"没按算往左"的写法(heldX <= 0)
    [InlineData(5, false, true)]        // 横向输入量不一定是 ±1,只看符号
    [InlineData(-5, true, true)]
    [InlineData(5, true, false)]
    [InlineData(-5, false, false)]
    public void TheLungeIsArmedOnlyWhenTheHeldHorizontalDirectionIsTheFacing(int heldX, bool facingLeft, bool armed)
    {
        Assert.Equal(armed, SkillBodyHitRules.LungeArmed(heldX, facingLeft));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(-1, true)]
    [InlineData(1, true)]
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(0, true)]
    public void TheLungeRuleIsStrictlyNarrowerThanTheScriptSlideRule(int heldX, bool facingLeft)
    {
        // 关键帧起滑规则(ScriptSlideStarts)是"没按反方向",所以没按也滑;前冲规则要"按着同方向"。两条规则不通用:
        // 凡是前冲会上弦的组合,起滑规则一定也放行;反过来没按横向键时起滑放行、前冲不上弦。
        bool lunge = SkillBodyHitRules.LungeArmed(heldX, facingLeft);
        bool slide = SkillBodyHitRules.ScriptSlideStarts(heldX, facingLeft);
        Assert.True(!lunge || slide);
        Assert.Equal(heldX == 0, slide && !lunge);
    }

    // ------------------------------------------------------------------ 位移器:中性速度类下的前冲数值

    [Theory]
    [InlineData(0, 0.0)]            // 起冲那一刻还没位移
    [InlineData(10, 5.6)]
    [InlineData(20, 10.4)]
    [InlineData(30, 14.4)]
    [InlineData(40, 17.6)]
    [InlineData(50, 20.0)]
    [InlineData(60, 21.6)]
    [InlineData(70, 22.4)]
    [InlineData(75, 22.5)]          // 速度正好减到 0
    [InlineData(76, 22.5)]          // 之后不再增加(不会倒着退)
    [InlineData(1000, 22.5)]
    public void TheNeutralLungeCoversTwentyTwoPointFivePixelsAndStopsAtSeventyFiveMilliseconds(int ms, double distance)
    {
        Assert.Equal(distance, TownHero.SlideDistance(GunnerAttackRules.S30LungeSpeed, -GunnerAttackRules.S30LungeDecel, 0, ms), 9);
    }

    [Theory]
    [InlineData(10, -5.6)]
    [InlineData(50, -20.0)]
    [InlineData(75, -22.5)]
    [InlineData(1000, -22.5)]
    public void TheMirroredLungeToTheLeftIsTheSameDistanceWithTheOppositeSign(int ms, double distance)
    {
        Assert.Equal(distance, TownHero.SlideDistance(-GunnerAttackRules.S30LungeSpeed, GunnerAttackRules.S30LungeDecel, 0, ms), 9);
    }

    [Fact]
    public void TheStepwiseIntegrationOfTenMillisecondStepsAddsUpToTheSameTotal()
    {
        // 会话按 10 毫秒一步分段积分(每步取"上次积分时刻到此刻"的位移):逐步相加必须等于一次算完。
        double sum = 0.0;
        for (int ms = 0; ms < 200; ms += 10)
        {
            sum += TownHero.SlideDistance(GunnerAttackRules.S30LungeSpeed, -GunnerAttackRules.S30LungeDecel, ms, ms + 10);
        }
        Assert.Equal(22.5, sum, 9);
    }

    // ------------------------------------------------------------------ SkillFrameLunge 的取值边界

    [Theory]
    [InlineData(0, 0, 1, 1)]            // 每一项的下界:段号 0、起始帧 0 合法;速度与减速度要正数,1 合法
    [InlineData(2, 5, 600, 8000)]
    [InlineData(0, 1, 600, 8000)]
    public void AValidLungeKeepsEveryField(int stage, int startFrame, int speed, int decel)
    {
        var lunge = new SkillFrameLunge(stage, startFrame, speed, decel);
        Assert.Equal((stage, startFrame, speed, decel), (lunge.Stage, lunge.StartFrame, lunge.Speed, lunge.Decel));
    }

    [Theory]
    [InlineData(-1, 1, 600, 8000, "stage")]
    [InlineData(0, -1, 600, 8000, "startFrame")]
    [InlineData(0, 1, 0, 8000, "speed")]        // 速度存无符号:0 与负数都不合法(符号由发射处按朝向取)
    [InlineData(0, 1, -600, 8000, "speed")]
    [InlineData(0, 1, 600, 0, "decel")]         // 减速度同样存无符号
    [InlineData(0, 1, 600, -8000, "decel")]
    public void AnInvalidLungeIsRefusedAtConstructionNamingTheField(int stage, int startFrame, int speed, int decel, string field)
    {
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => new SkillFrameLunge(stage, startFrame, speed, decel));
        Assert.Equal(field, e.ParamName);
    }

    // ------------------------------------------------------------------ SkillBodyHitSpec 上的前冲登记

    [Fact]
    public void ASpecWithoutLungesHasNoneAndFindsNone()
    {
        var spec = new SkillBodyHitSpec();
        Assert.Empty(spec.FrameLunges);
        Assert.Null(spec.LungeOf(0));
        Assert.Null(spec.LungeOf(3));
    }

    [Fact]
    public void LungeOfFindsTheLungeOfThatStageOnly()
    {
        var first = new SkillFrameLunge(0, 1, 600, 8000);
        var third = new SkillFrameLunge(2, 4, 300, 4000);
        var spec = new SkillBodyHitSpec(frameLunges: new[] { first, third });
        Assert.Equal(2, spec.FrameLunges.Count);
        Assert.Same(first, spec.LungeOf(0));
        Assert.Null(spec.LungeOf(1));
        Assert.Same(third, spec.LungeOf(2));
        Assert.Null(spec.LungeOf(3));
        Assert.Null(spec.LungeOf(-1));
    }

    [Theory]
    [InlineData(0, true)]       // 单段配方:段号 0 在 [0, 1) 里
    [InlineData(1, false)]      // 段号 1 超出单段配方:造配方时就抛,不留到运行时才发现
    public void ARecipeRefusesALungeWhoseStageIsOutsideItsStages(int lungeStage, bool accepted)
    {
        SkillRecipe Make() => new SkillRecipe(901,
            new[] { new SkillStageSpec(motionIndex: 0, attackInfoIndex: -1, damageRateColumn: -1, damageFixedColumn: -1, effectIndex: -1, effectFrame: 0) },
            slideSpeedIndex: -1, slideAccelIndex: -1, forwardSpeedIndex: -1, forwardAccelIndex: -1, chainFromFrame: int.MaxValue, slideFollowsHeldDirection: false,
            bodyHit: new SkillBodyHitSpec(frameLunges: new[] { new SkillFrameLunge(lungeStage, 1, 600, 8000) }));
        if (accepted)
        {
            Assert.Equal(lungeStage, Make().BodyHit.FrameLunges[0].Stage);
        }
        else
        {
            Assert.Throws<ArgumentException>(Make);
        }
    }

    // ------------------------------------------------------------------ 登记表里的字面常数与"只有 S30 有前冲"

    [Fact]
    public void TheLungeConstantsAreTheEngineLiteralsFromTheClientCode()
    {
        // 字面钉死:改任何一个都要有意识地同步改这里(它们是客户端代码里的立即数,不是技能数据)。
        Assert.Equal((0, 1, 600, 8000), (GunnerAttackRules.S30LungeStage, GunnerAttackRules.S30LungeStartFrame, GunnerAttackRules.S30LungeSpeed, GunnerAttackRules.S30LungeDecel));
        Assert.Equal(75.0, 1000.0 * GunnerAttackRules.S30LungeSpeed / GunnerAttackRules.S30LungeDecel, 9);      // 停止时刻 = 速度 ÷ 减速度 = 75 毫秒
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void TheRegisteredS30RecipeCarriesExactlyTheOneLungeAndNothingElseOfTheBodyHitFamily(int job)
    {
        SkillRecipe s30 = SkillRecipes.Default.AllJobRecipes.Single(e => e.Job == job && e.Label == "S30").Recipe;
        Assert.NotNull(s30.BodyHit);
        SkillFrameLunge lunge = Assert.Single(s30.BodyHit.FrameLunges);
        Assert.Equal((0, 1, 600, 8000), (lunge.Stage, lunge.StartFrame, lunge.Speed, lunge.Decel));
        // 身体命中那一族的其余规则一条都没有:前冲不借道起滑、旋转、保持、重武装、接续
        Assert.Empty(s30.BodyHit.ScriptSlides);
        Assert.Empty(s30.BodyHit.Travels);
        Assert.Empty(s30.BodyHit.Rearms);
        Assert.Empty(s30.BodyHit.Holds);
        Assert.Empty(s30.BodyHit.Scales);
        Assert.Empty(s30.BodyHit.Chains);
        Assert.False(s30.Stages[0].Slides);                          // 通用起滑照旧关着
    }

    [Fact]
    public void OnlyTheS30RecipesOfTheTwoGunnerJobsCarryALungeAmongAllRegisteredRecipes()
    {
        var carriers = new List<string>();
        foreach (JobRecipeEntry entry in SkillRecipes.Default.AllJobRecipes)
        {
            if (entry.Recipe.BodyHit != null && entry.Recipe.BodyHit.FrameLunges.Count > 0)
            {
                carriers.Add(entry.Job + ":" + entry.Label);
            }
        }
        Assert.Equal(new[] { "2:S30", "5:S30" }, carriers.OrderBy(c => c, StringComparer.Ordinal).ToArray());
        foreach (SkillRecipe recipe in SkillRecipes.Default.All)
        {
            Assert.True(recipe.BodyHit == null || recipe.BodyHit.FrameLunges.Count == 0, "按技能号登记的旧专属配方里不应有前冲");
        }
    }
}
