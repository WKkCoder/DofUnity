using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5b-1(E-593):S30 帧触发前冲在战斗会话里的整条链——放技能那一步按着朝向一侧的方向键 → 动画帧号走到起始帧(1)的第一步起冲一次 →
/// 此后每步按已过毫秒积分(速度 600、减速度 8000,75 毫秒停,总位移 22.5 像素,朝左镜像)→ 撞可走区边缘就停在边缘前 → 换击、被打断、技能结束就清掉。
/// <para>
/// 世界:默认的合成空房通行表只有 6 行(世界 y &lt; 72),主角站的 y = 100 在表外,一步也走不动(所以 M5a 时代"S30 原地不动"的测试在那个世界里空转);
/// 本文件除特别说明外一律用 <see cref="GunnerLookWorld.WalkableMap"/>(通行表 10 行,y = 100 可走;<c>blockedColumn</c> 给的那一整列挡路)。
/// 手算底稿:S30 动画 3 帧 80 / 60 / 100 毫秒,等级 2 的变速 1.2 → 总时长 200、第 1 帧开头 80 ÷ 1.2 = 66.7 → 状态计时器 70 毫秒(第 6 步,0 起)是"帧号 ≥ 1 的第一步"(起冲这一步没有位移),
/// 下一步起每步位移 = 600 × t − 4000 × t²(t = 起冲后的秒数):第 7 步 5.6,第 8 步 10.4,第 9 步 14.4,第 10 步 17.6,第 11 步 20.0,第 12 步 21.6,第 13 步 22.4,第 14 步起 22.5(停);
/// 技能在第 19 步回到站立。主角出生点 (300, 100) 朝右。
/// </para>
/// </summary>
public class GunnerAttackLungeSessionTests
{
    /// <summary>起冲之后第 k 步(k = 1 起)主角相对起点的累计位移(像素)。</summary>
    private static readonly double[] Offsets = { 5.6, 10.4, 14.4, 17.6, 20.0, 21.6, 22.4, 22.5 };

    private readonly record struct Step(double X, double Y, int Slides, HeroMotion Motion);

    private static AttackRig Rig(int job, int[] monsterXs = null, int level30 = 2, int blockedColumn = -1, bool quickGun = false, GunShotSpec spec = null)
    {
        return AttackRig.Create(job, 0, monsterXs ?? Array.Empty<int>(), learnS30: true, level30: level30, spec: spec, quickGun: quickGun,
            map: GunnerLookWorld.WalkableMap(blockedColumn));
    }

    /// <summary>第 0 步按 F 并按住 (<paramref name="castX"/>, <paramref name="castY"/>),之后每步按住 <paramref name="afterX"/>;逐步记下位置、前冲计数与动作。</summary>
    private static Step[] Trace(AttackRig rig, int castX, int afterX, int steps, int castY = 0)
    {
        var trace = new Step[steps];
        for (int i = 0; i < steps; i++)
        {
            rig.Tick(i == 0 ? SkillKeys.F : SkillKeys.None, dirX: i == 0 ? castX : afterX, dirY: i == 0 ? castY : 0);
            trace[i] = new Step(rig.Hero.X, rig.Hero.Y, rig.S.BodySlides, rig.Hero.Motion);
        }
        return trace;
    }

    /// <summary>起冲步号是 <paramref name="launch"/> 时第 <paramref name="step"/> 步应有的 x(起点 <paramref name="startX"/>,朝向 <paramref name="sign"/>:右 +1、左 -1)。</summary>
    private static double ExpectedX(double startX, int sign, int launch, int step)
    {
        if (step <= launch)
        {
            return startX;
        }
        return startX + sign * Offsets[Math.Min(step - launch - 1, Offsets.Length - 1)];
    }

    // ------------------------------------------------------------------ 朝前按着:逐步位移的整条曲线

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void HoldingForwardWhenCastingLungesAlongTheHandComputedCurveAndStopsAtTwentyTwoPointFive(int job)
    {
        using var rig = Rig(job);
        Step[] trace = Trace(rig, castX: 1, afterX: 1, steps: 19);        // 0..18 都还在技能状态里(第 19 步回站立)
        for (int i = 0; i < trace.Length; i++)
        {
            Assert.Equal(HeroMotion.Skill, trace[i].Motion);
            Assert.Equal(ExpectedX(300, 1, 6, i), trace[i].X, 9);
            Assert.Equal(100.0, trace[i].Y);                             // 纵向不动
        }
        Assert.Equal(322.5, trace[18].X, 9);
        Assert.Equal(1, rig.S.BodySlides);                               // 一击只冲一次
    }

    [Fact]
    public void TheLungeLaunchesAtTheFirstStepOfFrameOneWithoutMovingThenMovesFromTheNextStep()
    {
        using var rig = Rig(2);
        Step[] trace = Trace(rig, 1, 0, 12);
        for (int i = 0; i <= 5; i++)
        {
            Assert.Equal((300.0, 0), (trace[i].X, trace[i].Slides));      // 帧号还是 0:没起冲
        }
        Assert.Equal((300.0, 1), (trace[6].X, trace[6].Slides));          // 帧号 ≥ 1 的第一步:起冲(计数 +1),这一步还没位移
        Assert.Equal(300.0 + 5.6, trace[7].X, 9);                        // 下一步起按已过毫秒积分
    }

    [Theory]
    [InlineData(1, 7)]       // r = 1.1:第 1 帧开头 80 ÷ 1.1 = 72.7 → 计时器 80,第 7 步
    [InlineData(2, 6)]       // r = 1.2:66.7 → 70,第 6 步
    [InlineData(3, 5)]       // r = 1.4:57.1 → 60,第 5 步
    public void TheLaunchFollowsTheAnimationFrameSoItMovesWithTheSkillLevel(int level, int launch)
    {
        using var rig = Rig(2, level30: level);
        Step[] trace = Trace(rig, 1, 0, 19);
        for (int i = 0; i < trace.Length; i++)
        {
            Assert.Equal(i >= launch ? 1 : 0, trace[i].Slides);
            Assert.Equal(ExpectedX(300, 1, launch, i), trace[i].X, 9);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void TheTotalDistanceDoesNotDependOnTheSkillLevelBecauseTheSpeedClassFactorIsAPlaceholder(int level)
    {
        using var rig = Rig(5, level30: level);
        Step[] trace = Trace(rig, 1, 0, 40);
        Assert.Equal(322.5, trace[^1].X, 9);
        Assert.Equal(HeroMotion.Rest, trace[^1].Motion);                  // 技能早已放完,位移是在技能状态里完成的
    }

    [Fact]
    public void TheHeroOwnAttackRateDoesNotChangeTheDistanceEither()
    {
        // 快枪:主角动画倍率 0.82,等级 2 的技能因子 1.2 → 有效 0.984,第 1 帧开头 80 ÷ 0.984 = 81.3 → 计时器 90,第 8 步起冲;总位移照样 22.5
        using var rig = Rig(2, quickGun: true, spec: GunShotSpec.WithAttackSkillsAndAttackSpeed(733));
        rig.Idle(2);
        Assert.Equal(0.82, rig.Hero.AttackAnimationRate, 9);
        Step[] trace = Trace(rig, 1, 0, 40);
        Assert.Equal(0, trace[7].Slides);
        Assert.Equal(1, trace[8].Slides);
        Assert.Equal(300.0, trace[8].X);
        Assert.Equal(300.0 + 5.6, trace[9].X, 9);
        Assert.Equal(322.5, trace[^1].X, 9);
    }

    [Theory]
    [InlineData(12000)]
    [InlineData(14000)]
    public void AnAnimationFastEnoughToSkipFrameOneStillLaunchesTheLungeInTheFirstStepPastTheStartFrame(int attackSpeedBase)
    {
        // 动画快到一步(10 毫秒)跨过整个第 1 帧(60 毫秒 ÷ 有效倍率 < 10 毫秒):技能里的帧号从 0 直接跳到 2。起冲的判据是"帧号 ≥ 起始帧"(不是"恰等于"),
        // 所以帧 1 被跳过时在第一个帧号 ≥ 1 的那一步照样起冲、一击一次;判成"恰等于"的话这一击永远不冲
        using var rig = Rig(2, quickGun: true, spec: GunShotSpec.WithAttackSkillsAndAttackSpeed(attackSpeedBase));
        rig.Idle(2);
        var skillFrames = new List<int>();
        var slidesAtSkillSteps = new List<int>();
        for (int i = 0; i < 12; i++)
        {
            rig.Tick(i == 0 ? SkillKeys.F : SkillKeys.None, dirX: 1);
            if (rig.Hero.Motion == HeroMotion.Skill)
            {
                skillFrames.Add(rig.Hero.CurrentFrame);
                slidesAtSkillSteps.Add(rig.S.BodySlides);
            }
        }
        Assert.NotEmpty(skillFrames);                            // 前提:技能至少在一步里还在放
        Assert.DoesNotContain(1, skillFrames);                   // 前提:帧 1 真的被跳过了(技能状态里的帧号序列里没有 1)
        Assert.Contains(2, skillFrames);                         // 前提:动画确实走到了帧 2
        Assert.Equal(1, rig.S.BodySlides);                       // 起冲了一次
        Assert.Equal(1, slidesAtSkillSteps[^1]);                 // 而且是在技能还在放的时候起冲的
    }

    [Fact]
    public void ReleasingTheKeyRightAfterTheCastStepStillLungesBecauseTheArmingIsDecidedWhenTheSwingBegins()
    {
        using var rig = Rig(2);
        Step[] trace = Trace(rig, castX: 1, afterX: 0, steps: 40);
        Assert.Equal(300.0, trace[5].X);
        Assert.Equal(322.5, trace[^1].X, 9);
        Assert.Equal(1, trace[^1].Slides);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void HoldingForwardTogetherWithAVerticalKeyStillLungesBecauseHorizontalWins(int castY)
    {
        using var rig = Rig(2);
        Step[] trace = Trace(rig, castX: 1, afterX: 0, steps: 40, castY: castY);
        Assert.Equal(322.5, trace[^1].X, 9);
        Assert.Equal(100.0, trace[^1].Y);                                 // 横向冲,纵向不动
        Assert.Equal(1, trace[^1].Slides);
    }

    // ------------------------------------------------------------------ 没按、反着按、只按上下、技能放出之后才按:都原地

    [Theory]
    [InlineData(0, 0, 0)]        // 什么也没按
    [InlineData(-1, 0, 0)]       // 朝右、按左(反着按,放技能那一步不先转向)
    [InlineData(0, 1, 0)]        // 放技能那一步没按,之后才按前:上弦只在一击开始那一刻定,事后按不算
    [InlineData(0, -1, 0)]       // 之后按反向:同样不冲
    [InlineData(0, 0, 1)]        // 只按上
    [InlineData(0, 0, -1)]       // 只按下
    public void WithoutHoldingForwardAtTheCastStepTheHeroDoesNotMove(int castX, int afterX, int castY)
    {
        using var rig = Rig(2);
        Step[] trace = Trace(rig, castX, afterX, 19, castY);              // 0..18 都在技能状态里,方向键对技能中的主角不起作用
        foreach (Step step in trace)
        {
            Assert.Equal(HeroMotion.Skill, step.Motion);
            Assert.Equal((300.0, 100.0, 0), (step.X, step.Y, step.Slides));
        }
    }

    // ------------------------------------------------------------------ 朝左:镜像

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void FacingLeftAndHoldingLeftLungesTheMirroredDistanceToTheLeft(int job)
    {
        using var rig = Rig(job);
        rig.Tick(dirX: -1);                                               // 往左走一步,朝向转左
        rig.Idle(5);
        Assert.True(rig.Hero.FacingLeft);
        double x0 = rig.Hero.X;
        Assert.True(x0 < 300);
        Step[] trace = Trace(rig, castX: -1, afterX: 0, steps: 40);
        for (int i = 0; i < 19; i++)
        {
            Assert.Equal(ExpectedX(x0, -1, 6, i), trace[i].X, 9);
        }
        Assert.Equal(x0 - 22.5, trace[^1].X, 9);
        Assert.Equal(1, trace[^1].Slides);
    }

    [Fact]
    public void FacingLeftAndHoldingRightIsTheReverseKeyAndDoesNotLunge()
    {
        using var rig = Rig(2);
        rig.Tick(dirX: -1);
        rig.Idle(5);
        double x0 = rig.Hero.X;
        Step[] trace = Trace(rig, castX: 1, afterX: 0, steps: 40);
        Assert.All(trace, step => Assert.Equal(x0, step.X));
        Assert.Equal(0, trace[^1].Slides);
        Assert.True(rig.Hero.FacingLeft);
    }

    // ------------------------------------------------------------------ 一击一次、下一击重新判定

    [Theory]
    [InlineData(true, true, 2, 45.0)]
    [InlineData(true, false, 1, 22.5)]
    [InlineData(false, true, 1, 22.5)]
    [InlineData(false, false, 0, 0.0)]
    public void EachSwingDecidesItsOwnLungeFromTheKeyHeldWhenItBegins(bool firstForward, bool secondForward, int slides, double distance)
    {
        using var rig = Rig(2);
        Trace(rig, firstForward ? 1 : 0, 0, 30);
        Assert.Equal(300.0 + (firstForward ? 22.5 : 0.0), rig.Hero.X, 9);
        rig.Idle(380);                                                    // 冷却 4000 毫秒从起手那一步起算,第 400 步开头走完;这里已是第 410 步
        Step[] second = Trace(rig, secondForward ? 1 : 0, 0, 30);
        Assert.Equal(HeroMotion.Rest, second[^1].Motion);
        Assert.Equal(slides, rig.S.BodySlides);
        Assert.Equal(300.0 + distance, rig.Hero.X, 9);
    }

    [Fact]
    public void AFinishedLungeIsNotFiredAgainWhileTheAnimationStaysAtFramesOneAndTwo()
    {
        using var rig = Rig(2);
        Step[] trace = Trace(rig, 1, 0, 19);
        Assert.Equal(13, trace.Count(s => s.Slides == 1));                // 第 6 步到第 18 步计数都是 1
        Assert.Equal(0, trace.Count(s => s.Slides > 1));                  // 没有第二次起冲
        for (int i = 14; i <= 18; i++)
        {
            Assert.Equal(322.5, trace[i].X, 9);                           // 冲完之后位置不再变
        }
    }

    // ------------------------------------------------------------------ 可走区边缘

    [Fact]
    public void TheLungeStopsRightBeforeAWallOnTheForwardSide()
    {
        // 第 19 列整列挡路(世界 x ∈ [304, 320)):从 300 起一像素一像素往前挪,第 7 步目标 305.6,挪到 303 之后下一像素 304 进墙就停在 303;
        // 之后几步目标仍在墙里(位移 4.8、4.0、3.2、2.4、1.6 都 ≥ 1 像素)原地不动;最后两步位移只剩 0.8 与 0.1,目标 303.8、303.9 还在墙前,这两步照样挪过去。
        // 整个过程 x 从不进入 [304, 320),冲完停在 303.9。
        using var rig = Rig(2, blockedColumn: 19);
        Step[] trace = Trace(rig, 1, 0, 40);
        Assert.All(trace, step => Assert.True(step.X < 304.0, "进了墙:x = " + step.X));
        Assert.Equal(300.0, trace[6].X);
        Assert.Equal(303.0, trace[7].X);
        Assert.Equal(303.0, trace[12].X);
        Assert.Equal(303.9, trace[^1].X, 9);
        Assert.Equal(1, trace[^1].Slides);                                // 撞墙不会让它再冲一次
    }

    [Fact]
    public void TheLungeStopsRightBeforeAWallOnTheLeftSideToo()
    {
        // 往左的镜像:第 17 列整列挡路(世界 x ∈ [272, 288)),可走的边缘在 288;主角往左挪,停在 [288, 289) 里,不进墙。
        using var rig = Rig(2, blockedColumn: 17);
        rig.Tick(dirX: -1);
        rig.Idle(5);
        Step[] trace = Trace(rig, castX: -1, afterX: 0, steps: 40);
        Assert.All(trace, step => Assert.True(step.X >= 288.0, "进了墙:x = " + step.X));
        Assert.InRange(trace[^1].X, 288.0, 288.999);
        Assert.Equal(1, trace[^1].Slides);
    }

    [Fact]
    public void AWallBeyondTheReachOfTheLungeChangesNothing()
    {
        // 第 22 列整列挡路(世界 x ∈ [352, 368)):22.5 像素的前冲只到 322.5,够不着墙,位移与没有墙时完全一样。
        using var rig = Rig(2, blockedColumn: 22);
        Step[] trace = Trace(rig, 1, 0, 19);
        for (int i = 0; i < trace.Length; i++)
        {
            Assert.Equal(ExpectedX(300, 1, 6, i), trace[i].X, 9);
        }
    }

    // ------------------------------------------------------------------ 被打断、技能没放出:不冲、不留残余

    [Fact]
    public void AHurtInTheMiddleOfTheLungeStopsItAndLeavesNothingBehindForTheNextCast()
    {
        using var rig = Rig(2);
        Step[] early = Trace(rig, 1, 0, 9);                               // 0..8:第 8 步 x = 310.4
        Assert.Equal(300.0 + 10.4, early[8].X, 9);
        Assert.True(rig.Hero.BeginHurt(300, 0, 0, pushToLeft: false));
        for (int i = 0; i < 30; i++)
        {
            rig.Tick();
            Assert.Equal(300.0 + 10.4, rig.Hero.X, 9);                    // 受击里不再往前冲
        }
        Assert.Equal(1, rig.S.BodySlides);
        rig.Idle(380);                                                    // 冷却走完(此时是第 419 步)
        double x1 = rig.Hero.X;
        Trace(rig, 0, 0, 40);                                             // 这次没按方向:不能被上一次没冲完的残余带着走
        Assert.Equal(x1, rig.Hero.X);
        Assert.Equal(1, rig.S.BodySlides);
    }

    [Fact]
    public void AHurtBeforeTheLaunchFrameMeansTheArmedLungeIsNeverFiredAndTheNextSwingDecidesAnew()
    {
        using var rig = Rig(2);
        Trace(rig, 1, 0, 3);                                              // 0..2:已上弦、还没到起冲帧
        Assert.True(rig.Hero.BeginHurt(300, 0, 0, pushToLeft: false));
        rig.Idle(40);
        Assert.Equal(300.0, rig.Hero.X);
        Assert.Equal(0, rig.S.BodySlides);
        rig.Idle(360);                                                    // 冷却走完(此时是第 403 步)
        Trace(rig, 0, 0, 40);                                             // 新一击没按方向:上弦在新一击开始那一刻重新定,不继承上一击的"已上弦"
        Assert.Equal(300.0, rig.Hero.X);
        Assert.Equal(0, rig.S.BodySlides);
    }

    [Fact]
    public void ACastThatIsRefusedDoesNotLunge()
    {
        using var rig = Rig(2);
        Assert.True(rig.S.Vitals.TrySpendMp(95));                         // MP 剩 5,不够 9
        rig.Tick(SkillKeys.F, dirX: 1);
        Assert.Equal(SkillCastResult.NoMp, rig.S.Skills.LastCastResult);
        Assert.Equal(0, rig.S.BodySlides);
        rig.Idle(30);
        Assert.Equal(0, rig.S.BodySlides);
    }

    // ------------------------------------------------------------------ 别的技能不冲

    [Theory]
    [InlineData(SkillKeys.S)]       // S33:同属身体命中,没有前冲规则
    [InlineData(SkillKeys.A)]       // S58:定点放对象
    public void TheOtherGunnerSkillsDoNotLungeWhateverIsHeld(SkillKeys key)
    {
        using var rig = AttackRig.Create(2, 0, Array.Empty<int>(), learnS30: true, map: GunnerLookWorld.WalkableMap());
        for (int i = 0; i < 20; i++)
        {
            rig.Tick(i == 0 ? key : SkillKeys.None, dirX: i == 0 ? 1 : 0);
            Assert.Equal(300.0, rig.Hero.X);
        }
        Assert.Equal(0, rig.S.BodySlides);
    }

    // ------------------------------------------------------------------ S30 挂上身体命中规格之后,命中结算与旧写法逐位一致(位移除外)

    /// <summary>M5a 时的 S30 配方:没有身体命中规格(不进每步身体命中通道),其余与登记的完全相同。</summary>
    private static SkillRecipe OldShapeS30(int skillId)
    {
        return new SkillRecipe(skillId,
                new[]
                {
                    new SkillStageSpec(motionIndex: GunnerAttackRules.S30MotionIndex, attackInfoIndex: GunnerAttackRules.S30AttackInfoIndex,
                        damageRateColumn: GunnerAttackRules.S30DamageRateColumn, damageFixedColumn: GunnerAttackRules.S30DamageFixedColumn,
                        effectIndex: -1, effectFrame: 0, slides: false),
                },
                slideSpeedIndex: -1, slideAccelIndex: -1, forwardSpeedIndex: -1, forwardAccelIndex: -1, chainFromFrame: int.MaxValue, slideFollowsHeldDirection: false)
            .WithRateSource(SkillRateSource.FromLevelColumn(GunnerAttackRules.S30RateColumn))
            .WithUnwired(new UnwiredColumn(false, GunnerAttackRules.S30ReservedColumn, UnwiredCategory.ReservedColumn));
    }

    /// <summary>命中结算的视图:命中数、对象命中数、放出的对象数,以及每个怪物的血量、是否倒地(不含位置与阶段:位置会随主角前冲与怪物被推而变)。</summary>
    private static string Settlement(AttackRig rig)
    {
        return string.Join("|", rig.S.Hits, rig.S.HeroObjectHits, rig.S.HeroObjectsSpawned, string.Join(",", rig.S.Monsters.Select(m => m.Hp + ":" + m.IsKnockedDown)));
    }

    private static (List<string> Signatures, List<string> Settlements, int Slides, double HeroX) RunWorld(bool oldShape, bool walkable, int castX, int[] monsterXs, int steps)
    {
        using var rig = AttackRig.Create(2, 0, monsterXs, learnS30: true, map: walkable ? GunnerLookWorld.WalkableMap() : null);
        if (oldShape)
        {
            rig.Slot30.Recipe = OldShapeS30(rig.Slot30.Recipe.SkillId);
        }
        var signatures = new List<string>();
        var settlements = new List<string>();
        for (int i = 0; i < steps; i++)
        {
            rig.Tick(i == 0 ? SkillKeys.F : SkillKeys.None, dirX: i == 0 ? castX : 0);
            signatures.Add(rig.Signature());
            settlements.Add(Settlement(rig));
        }
        return (signatures, settlements, rig.S.BodySlides, rig.Hero.X);
    }

    [Theory]
    [InlineData(false, 0)]      // 默认房(主角走不动)、没按键
    [InlineData(false, 1)]      // 默认房、按前:起冲照样发(计数 +1)但主角一步也走不动 → 其余逐步逐位一致
    [InlineData(true, 0)]       // 可走房、没按键
    public void GivingS30ABodyHitSpecChangesNothingStepByStepWhenTheLungeMovesNothing(bool walkable, int castX)
    {
        int[] monsters = { 200, 340, 380, 560 };
        var old = RunWorld(true, walkable, castX, monsters, 80);
        var current = RunWorld(false, walkable, castX, monsters, 80);
        Assert.Equal(old.Signatures, current.Signatures);                 // 主角动作、动画帧、各怪物位置 / 血量 / 阶段、命中数,每一步逐位相同
        Assert.Equal(old.Settlements, current.Settlements);
        Assert.Equal(old.HeroX, current.HeroX);
        Assert.Equal(0, old.Slides);
        Assert.Equal(!walkable && castX != 0 ? 1 : 0, current.Slides);    // 唯一的差别:按前时起冲发过一次(默认房里被可走区挡住,没有位移)
    }

    [Fact]
    public void WhenTheHeroActuallyLungesTheHitsDamageAndTargetsAreStillTheSameAsWithoutIt()
    {
        // 可走房、按前:新写法主角前冲 22.5 像素,旧写法原地;怪物 350 与 380 在两个位置的攻击框里都够得着,
        // 第 1 帧开头(第 6 步)结算时主角还没动,所以命中步号、每个怪物挨的伤害、命中次数都一样。
        var old = RunWorld(true, true, 1, new[] { 350, 380 }, 40);
        var current = RunWorld(false, true, 1, new[] { 350, 380 }, 40);
        Assert.Equal(300.0, old.HeroX);
        Assert.Equal(300.0 + 22.5, current.HeroX, 9);
        Assert.Equal((0, 1), (old.Slides, current.Slides));
        Assert.Equal(old.Settlements, current.Settlements);               // 命中数、每个怪物的血量与倒地,每一步逐位相同
        Assert.StartsWith("2|0|0|", current.Settlements[^1]);             // 两个怪物各挨一次(命中数 2),没放对象
        string[] monsters = current.Settlements[^1].Split('|')[3].Split(',');
        Assert.All(monsters, m => Assert.True(int.Parse(m.Split(':')[0]) < AttackSkillData.MonsterHp, "每个怪物都该挨到打"));
    }
}
