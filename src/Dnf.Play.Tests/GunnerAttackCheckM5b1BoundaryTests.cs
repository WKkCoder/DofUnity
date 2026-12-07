using Dnf.Cli.Analysis;
using static Dnf.Cli.Analysis.GunnerAttackCheck;
using static Dnf.Play.Tests.CheckAssert;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check attack</c> 的前冲与借表判据在"刚好等于门槛"的取值上的两侧测试(神枪手线 M5b-1 接力二补):
/// 机械生成的比较符变异(<c>&lt;=</c> 换成 <c>&lt;</c>、<c>&gt;</c> 换成 <c>&gt;=</c> 一类)只有在取值恰好落在门槛上才分得出,而前面各处的样例都离门槛有一段距离。
/// 这里每一个门槛都配"恰好在门槛上"与"过门槛一点点"两个样例:恰好在门槛上的那个按判据的写法过关(<c>&lt;=</c> 过、<c>&gt;</c> 不过),过一点点的那个红且只红这一项。
/// 取值要精确地落在门槛上,所以位移全部用"起点为 0 或终点为 0"的坐标摆(0 与门槛常量之间的差在浮点里是精确的),门槛常量直接引用 <see cref="MotionEpsilonPx"/>、<see cref="LungeTolerancePx"/>;
/// 手算曲线与 <see cref="GunnerAttackCheckM5b1CriteriaTests"/> 的相同(放技能那一步是第 0 步;第 6 步是帧号 ≥ 起始帧的第一步,这一步没有位移,第 7 步起位移)。
/// 另有几处是"计数 / 编号读数恰好是 0 / 不是 0"的判据:判据是纯函数,病态数(负数)也得按判据的写法判(负数的伤害、前冲次数、出身号都不等于 0)。
/// </summary>
public sealed class GunnerAttackCheckM5b1BoundaryTests
{
    private const double Eps = MotionEpsilonPx;
    private const double Total = 22.5;
    private const double Tol = LungeTolerancePx;
    private const int LaunchStep = 6;

    /// <summary>手算位移曲线(像素,朝向一侧为正):第 0 到 6 步 0,第 7 步起 5.6 … 22.4,第 14 步起 22.5;19 步(0 到 18)。</summary>
    private static readonly double[] Curve = { 0, 0, 0, 0, 0, 0, 0, 5.6, 10.4, 14.4, 17.6, 20.0, 21.6, 22.4, 22.5, 22.5, 22.5, 22.5, 22.5 };

    private static int FrameOf(int step) => step < LaunchStep ? 0 : step < 12 ? 1 : 2;

    /// <summary>
    /// 用"朝向一侧为正"的位置 <paramref name="p"/>(像素)摆一个观察:起点位置 <paramref name="startP"/>,每步横坐标 = 朝向符号 × 位置(朝左时符号为负);
    /// 起点是 0 或终点是 0 时,减法的结果与门槛常量逐位相等。
    /// </summary>
    private static LungeObs Obs(bool left, double startP, double[] p, int[] frames = null, int slides = 1)
    {
        int sign = left ? -1 : 1;
        var steps = new List<LungeStep>();
        for (int i = 0; i < p.Length; i++)
        {
            steps.Add(new LungeStep(frames != null ? frames[i] : FrameOf(i), sign * p[i]));
        }
        return new LungeObs(left, sign * startP, steps, slides);
    }

    private static List<(bool Ok, string What)> CheckL(LungeObs o)
    {
        return CheckLunge(o, Total, GunnerAttackRules.S30LungeStartFrame, "T");
    }

    // ------------------------------------------------------------------ 起始帧之前的位移门槛

    private static double[] EarlyMove(double early)
    {
        // 第 3 到 6 步停在 early 处(第 6 步是起冲那一步,不在"起始帧之前"的范围里,但它得停在原处,否则下一步的位移会被算成别的数),第 7 步起整条曲线平移 early
        double[] p = (double[])Curve.Clone();
        for (int i = 3; i <= LaunchStep; i++)
        {
            p[i] = early;
        }
        for (int i = LaunchStep + 1; i < p.Length; i++)
        {
            p[i] += early;
        }
        return p;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMoveBeforeTheStartFrameOfExactlyTheMotionEpsilonIsStillGreen(bool left)
    {
        Green(CheckL(Obs(left, 0.0, EarlyMove(Eps))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMoveBeforeTheStartFrameOfTwiceTheMotionEpsilonIsRedAndOnlyThat(bool left)
    {
        Only(CheckL(Obs(left, 0.0, EarlyMove(2 * Eps))), "在起始帧之前就已经位移了");
    }

    // ------------------------------------------------------------------ 起始帧的下一步必须开始位移

    private static double[] FirstMoveOf(double first)
    {
        double[] p = (double[])Curve.Clone();
        p[LaunchStep + 1] = first;
        return p;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFirstMoveAfterTheLaunchStepOfExactlyTheMotionEpsilonIsStillRedAsLate(bool left)
    {
        // 判据是"位移大于容差"(严格):恰好等于容差还不算开始位移
        Only(CheckL(Obs(left, 0.0, FirstMoveOf(Eps))), "过了起始帧的下一步还没有开始位移");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFirstMoveAfterTheLaunchStepOfTwiceTheMotionEpsilonIsGreen(bool left)
    {
        Green(CheckL(Obs(left, 0.0, FirstMoveOf(2 * Eps))));
    }

    // ------------------------------------------------------------------ 起冲发生在采样窗口的第一步

    /// <summary>采样窗口从起冲那一步开始(动画快得第一步就已经过了起始帧):第 0 步帧号就 ≥ 起始帧,第 1 步起位移。</summary>
    private static (double[] P, int[] Frames) FromTheLaunchStep(bool late)
    {
        var p = new List<double>();
        var frames = new List<int>();
        if (late)
        {
            // 起冲那一步之后又多停一步才开始位移:发晚了
            p.Add(0);
            frames.Add(FrameOf(LaunchStep));
        }
        for (int s = LaunchStep; s < Curve.Length; s++)
        {
            p.Add(Curve[s]);
            frames.Add(FrameOf(s));
        }
        return (p.ToArray(), frames.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAnimationAlreadyPastTheStartFrameAtTheFirstSampledStepIsGreenAndNothingBeforeItIsLookedAt(bool left)
    {
        // 第一步的帧号就 ≥ 起始帧:起冲在第 0 步,"起始帧之前"没有任何一步,下一步(第 1 步)位移 5.6;整条全绿
        (double[] p, int[] frames) = FromTheLaunchStep(late: false);
        Assert.True(frames[0] >= GunnerAttackRules.S30LungeStartFrame);
        Green(CheckL(Obs(left, 0.0, p, frames)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAnimationAlreadyPastTheStartFrameAtTheFirstStepWhoseNextStepDoesNotMoveIsRedAsLate(bool left)
    {
        (double[] p, int[] frames) = FromTheLaunchStep(late: true);
        Only(CheckL(Obs(left, 0.0, p, frames)), "过了起始帧的下一步还没有开始位移");
    }

    // ------------------------------------------------------------------ 往回退与动作结束时还在位移的门槛(终点为 0 的坐标)

    /// <summary>终点在 0 处的位置曲线:起点 -22.5,第 7 步起 -22.5 加曲线值,第 14 步起 0;<paramref name="tail"/> 把第 14 到 17 步的位置换掉(第 18 步仍是 0)。</summary>
    private static double[] EndAtZero(params double[] tail)
    {
        double[] p = new double[Curve.Length];
        for (int i = 0; i < p.Length; i++)
        {
            p[i] = -Total + Curve[i];
        }
        Assert.Equal(0.0, p[Curve.Length - 1]);
        for (int i = 0; i < tail.Length; i++)
        {
            p[14 + i] = tail[i];
        }
        return p;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABackwardStepOfExactlyTheMotionEpsilonIsStillGreen(bool left)
    {
        // 第 14、15 步在终点 0,第 16 步退到 -Eps(退了恰好一个容差),第 17、18 步回到 0
        Green(CheckL(Obs(left, -Total, EndAtZero(0.0, 0.0, -Eps, 0.0))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABackwardStepOfTwiceTheMotionEpsilonIsRedAndOnlyThat(bool left)
    {
        Only(CheckL(Obs(left, -Total, EndAtZero(0.0, 0.0, -2 * Eps, 0.0))), "前冲途中往朝向的反方向退过");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALastStepThatStillMovesExactlyTheMotionEpsilonIsStillGreen(bool left)
    {
        // 第 14 到 17 步停在 -Eps,第 18 步到 0:最后一步位移恰好一个容差,仍算"已经停下"
        Green(CheckL(Obs(left, -Total, EndAtZero(-Eps, -Eps, -Eps, -Eps))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALastStepThatStillMovesTwiceTheMotionEpsilonIsRedAndOnlyThat(bool left)
    {
        Only(CheckL(Obs(left, -Total, EndAtZero(-2 * Eps, -2 * Eps, -2 * Eps, -2 * Eps))), "动作结束时还在位移");
    }

    // ------------------------------------------------------------------ 总位移的容差两侧

    private static double[] EndAt(double end)
    {
        double[] p = (double[])Curve.Clone();
        for (int i = 14; i < p.Length; i++)
        {
            p[i] = end;
        }
        return p;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATotalExactlyTheToleranceBelowTheExpectedOneIsStillGreen(bool left)
    {
        Green(CheckL(Obs(left, 0.0, EndAt(Total - Tol))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATotalJustPastTheToleranceBelowTheExpectedOneIsRedAndOnlyThat(bool left)
    {
        Only(CheckL(Obs(left, 0.0, EndAt(Total - Tol - 1e-9))), "前冲的总位移比配方常量积分出来的小");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATotalExactlyTheToleranceAboveTheExpectedOneIsStillGreen(bool left)
    {
        Green(CheckL(Obs(left, 0.0, EndAt(Total + Tol))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATotalJustPastTheToleranceAboveTheExpectedOneIsRedAndOnlyThat(bool left)
    {
        Only(CheckL(Obs(left, 0.0, EndAt(Total + Tol + 1e-9))), "前冲的总位移比配方常量积分出来的大");
    }

    // ------------------------------------------------------------------ 不前冲的位移门槛

    private static LungeObs StaysPut(bool left, double displaced)
    {
        // 10 步里第 4 步偏了 displaced,其余都在起点 0;没有前冲发出
        double[] p = new double[10];
        p[4] = displaced;
        return Obs(left, 0.0, p, new int[10], slides: 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHeroThatStaysWithinExactlyTheMotionEpsilonOfTheStartIsGreenWhenNoLungeIsExpected(bool left)
    {
        Green(CheckNoLunge(StaysPut(left, Eps), "T"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHeroThatDriftsTwiceTheMotionEpsilonIsRedWhenNoLungeIsExpected(bool left)
    {
        Only(CheckNoLunge(StaysPut(left, 2 * Eps), "T"), "该原地不动却位移了");
    }

    // ------------------------------------------------------------------ 借表:伤害是负数也算"没打出伤害"

    // ------------------------------------------------------------------ 计数与编号读数的"恰好"口径(病态数也要按判据的写法判)

    [Theory]
    [InlineData(false, -1)]
    [InlineData(true, -1)]
    [InlineData(false, -7)]
    [InlineData(true, -7)]
    public void ANegativeLungeCountIsNotTheExpectedZeroEitherWhenNoLungeIsExpected(bool left, int slides)
    {
        Only(CheckNoLunge(Obs(left, 0.0, new double[10], new int[10], slides), "T"), "该原地不动却发出了前冲");
    }

    [Fact]
    public void ANegativeSkillIdStillCountsAsHavingOneAndTheOriginIsComparedAgainstIt()
    {
        // 判据是"技能号不为 0":负数号也是号(只写"> 0"的判据会把它判成没有技能号)
        var obs = new List<OriginObs> { new OriginObs("S58", 1, 0), new OriginObs("S31", -4, -4) };
        Green(CheckOrigins(obs, new[] { "S31" }, "T"));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-4)]
    public void ANegativeOriginIdOnASkillThatMustNotCarryOneIsRed(int origin)
    {
        // 判据是"出身技能号恰好为 0":负数也红(只写"≤ 0"的判据会放过)
        var obs = new List<OriginObs> { new OriginObs("S58", 1, origin), new OriginObs("S31", 4, 4) };
        Only(CheckOrigins(obs, new[] { "S31" }, "T"), "S58 不该带出身技能号却带了");
    }

    [Fact]
    public void ANegativeDamageOnBothSidesIsRedAsNotDealtOnBothSidesAndTheyStillCompareEqual()
    {
        // 两边都是 -5:"伤害 > 0"两项各红,相等的两项仍绿(只写"不等于 0"的判据会放过负数)
        Exactly(CheckBorrow(new BorrowObs(1000, 1000, -5, -5), "T"), "被借的一方没打出伤害", "借表的一方没打出伤害");
    }

    [Fact]
    public void ANegativeDamageOnTheLenderAloneIsRedAsNotDealtAndAsLowerThanTheBorrower()
    {
        Exactly(CheckBorrow(new BorrowObs(1000, 1000, -5, 100), "T"), "被借的一方没打出伤害", "的伤害比被借的一方高");
    }

    [Fact]
    public void ANegativeDamageOnTheBorrowerAloneIsRedAsNotDealtAndAsLowerThanTheLender()
    {
        Exactly(CheckBorrow(new BorrowObs(1000, 1000, 100, -5), "T"), "借表的一方没打出伤害", "的伤害比被借的一方低");
    }
}
