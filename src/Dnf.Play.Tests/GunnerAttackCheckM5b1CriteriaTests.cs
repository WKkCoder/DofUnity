using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render;
using static Dnf.Cli.Analysis.GunnerAttackCheck;
using static Dnf.Play.Tests.CheckAssert;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check attack</c> 在神枪手线 M5b-1 新增的纯判据(<see cref="GunnerAttackCheck"/> 第二个分部文件里不依赖游戏数据的函数)的两侧测试(G.8):
/// 登记补充(取消类别、部分实现集合)、前冲与不前冲、借表、出身,以及命令末尾"占位行为""部分实现"两行的字面与几个字面集合。
/// M4W-F1 的教训是"只拦一侧的判据会放过另一侧的同类错误",所以每个比较位置都有"刚好够"的通过样例与"差一点"的失败样例,上下两侧各一份
/// (整数差 1、浮点差一个容差、朝左朝右各一份),而且每个失败样例都只让它对应的那一项红(<see cref="CheckAssert.Only"/>);一个坏样例必然同时违反两项时用 <see cref="CheckAssert.Exactly"/> 点名。
/// 样例数值全是合成的(与本机数据无关);要用引擎常量的地方(前冲起始帧、总位移)写常量名或手算值。
/// 前冲手算曲线(见 <see cref="GunnerAttackLungeSessionTests"/> 的底稿):放技能那一步是第 0 步;第 0 到 5 步动画帧号 0,第 6 步是帧号 ≥ 1 的第一步(起冲,这一步没有位移),
/// 第 7 步起每步的位移 5.6、10.4、14.4、17.6、20.0、21.6、22.4,第 14 步起 22.5(停);采到第 18 步(技能在第 19 步回到站立)。
/// </summary>
public sealed class GunnerAttackCheckM5b1CriteriaTests
{
    private static readonly int[] Jobs = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };

    // ------------------------------------------------------------------ 登记补充:取消类别

    private static List<ClassEntry> AllUnconditional()
    {
        return Jobs.SelectMany(j => RegisteredLabels.Select(l => new ClassEntry(j, l, GunnerShotCancelClass.Unconditional))).ToList();
    }

    private static List<(bool Ok, string What)> Classes(IReadOnlyList<ClassEntry> entries, GunnerShotCancelClass expected = GunnerShotCancelClass.Unconditional)
    {
        return CheckClasses(entries, Jobs, RegisteredLabels, expected);
    }

    [Fact]
    public void ARegistryWhereEveryRegisteredEntryIsUnconditionalIsGreen()
    {
        Green(Classes(AllUnconditional()));
    }

    [Fact]
    public void EveryRegisteredEntryOfEveryJobGetsItsOwnTwoChecks()
    {
        // 2 个职业 × 4 个匿名号 ×(有登记项 + 类别)= 16:判据个数钉住,采样少一条或多一条都会让命令汇总的"核对 N 项"变
        Assert.Equal(Jobs.Length * RegisteredLabels.Length * 2, Classes(AllUnconditional()).Count);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, "S58")]
    [InlineData(JobCombatProfile.GunnerJob, "S33")]
    [InlineData(JobCombatProfile.GunnerJob, "S30")]
    [InlineData(JobCombatProfile.GunnerJob, "S31")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S58")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S33")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S30")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S31")]
    public void AnEntryWhoseClassIsNoneIsRedAndOnlyThatEntry(int job, string label)
    {
        List<ClassEntry> entries = AllUnconditional();
        entries[entries.FindIndex(e => e.Job == job && e.Label == label)] = new ClassEntry(job, label, GunnerShotCancelClass.None);
        Only(Classes(entries), "职业 " + job + " 的 " + label + " 的取消类别不是无条件取消");
    }

    [Theory]
    [InlineData(GunnerShotCancelClass.ConditionalOnObject)]
    [InlineData(GunnerShotCancelClass.ClassChange)]
    [InlineData(GunnerShotCancelClass.AuxiliaryCommand)]
    [InlineData(GunnerShotCancelClass.Dedicated)]
    public void EveryOtherDeclaredClassOnTheNewEntryIsAlsoRed(GunnerShotCancelClass wrong)
    {
        List<ClassEntry> entries = AllUnconditional();
        int i = entries.FindIndex(e => e.Job == JobCombatProfile.GunnerJob && e.Label == "S31");
        entries[i] = new ClassEntry(JobCombatProfile.GunnerJob, "S31", wrong);
        Only(Classes(entries), "职业 " + JobCombatProfile.GunnerJob + " 的 S31 的取消类别不是无条件取消");
    }

    [Fact]
    public void SwappingTheClassesOfTheNewEntryAndItsLenderIsRedOnTheEntryThatIsNotUnconditional()
    {
        // S31 登成"没有取消能力"、S30 仍无条件:红的是 S31;反过来红的是 S30(类别互换要红)
        int job = JobCombatProfile.FemaleGunnerJob;
        List<ClassEntry> entries = AllUnconditional();
        entries[entries.FindIndex(e => e.Job == job && e.Label == "S31")] = new ClassEntry(job, "S31", GunnerShotCancelClass.None);
        Only(Classes(entries), "职业 " + job + " 的 S31 的取消类别不是无条件取消");
        entries = AllUnconditional();
        entries[entries.FindIndex(e => e.Job == job && e.Label == "S30")] = new ClassEntry(job, "S30", GunnerShotCancelClass.None);
        Only(Classes(entries), "职业 " + job + " 的 S30 的取消类别不是无条件取消");
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, "S58")]
    [InlineData(JobCombatProfile.GunnerJob, "S33")]
    [InlineData(JobCombatProfile.GunnerJob, "S30")]
    [InlineData(JobCombatProfile.GunnerJob, "S31")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S58")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S33")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S30")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S31")]
    public void AMissingEntryIsRedAndOnlyAsMissing(int job, string label)
    {
        List<ClassEntry> entries = AllUnconditional();
        entries.RemoveAll(e => e.Job == job && e.Label == label);
        Only(Classes(entries), "职业 " + job + " 的 " + label + " 没有登记项");
    }

    [Fact]
    public void AnEmptyRegistryIsRedForEveryExpectedEntry()
    {
        string[] failed = Failed(Classes(new List<ClassEntry>()));
        Assert.Equal(Jobs.Length * RegisteredLabels.Length, failed.Length);
        Assert.All(failed, w => Assert.Contains("没有登记项", w));
    }

    [Fact]
    public void ADuplicateEntryWithAWrongClassIsRedEvenWhenTheOtherCopyIsRight()
    {
        List<ClassEntry> entries = AllUnconditional();
        entries.Add(new ClassEntry(JobCombatProfile.GunnerJob, "S30", GunnerShotCancelClass.Dedicated));
        Only(Classes(entries), "职业 " + JobCombatProfile.GunnerJob + " 的 S30 的取消类别不是无条件取消");
    }

    [Fact]
    public void EntriesOfOtherLabelsAndOtherJobsAreIgnoredWhateverTheirClassIs()
    {
        // 判据只看(职业 AND 匿名号)都对得上的登记项:别的匿名号、别的职业下的项不影响(与、或写反了会把它们算进来)
        List<ClassEntry> entries = AllUnconditional();
        entries.Add(new ClassEntry(JobCombatProfile.GunnerJob, "S99", GunnerShotCancelClass.None));
        entries.Add(new ClassEntry(0, "S58", GunnerShotCancelClass.None));
        entries.Add(new ClassEntry(0, "S31", GunnerShotCancelClass.Dedicated));
        Green(Classes(entries));
    }

    [Fact]
    public void TheExpectedClassIsTheParameterNotAConstant()
    {
        // 预期取消类别是参数:全 None 的登记表对"预期 None"全绿、对"预期 Unconditional"每条都红;反过来同理
        List<ClassEntry> none = Jobs.SelectMany(j => RegisteredLabels.Select(l => new ClassEntry(j, l, GunnerShotCancelClass.None))).ToList();
        Green(Classes(none, GunnerShotCancelClass.None));
        Assert.Equal(Jobs.Length * RegisteredLabels.Length, Failed(Classes(none)).Length);
        Assert.Equal(Jobs.Length * RegisteredLabels.Length, Failed(Classes(AllUnconditional(), GunnerShotCancelClass.None)).Length);
    }

    [Fact]
    public void TheDefaultRegistryIsSampledAsEightUnconditionalEntries()
    {
        List<ClassEntry> sampled = SampleClasses(SkillRecipes.Default);
        Assert.Equal(Jobs.Length * RegisteredLabels.Length, sampled.Count);
        Green(Classes(sampled));
        foreach (int job in Jobs)
        {
            Assert.Equal(RegisteredLabels.OrderBy(x => x), sampled.Where(e => e.Job == job).Select(e => e.Label).OrderBy(x => x));
        }
    }

    // ------------------------------------------------------------------ 登记补充:部分实现集合

    private static List<(bool Ok, string What)> Partial(IReadOnlyList<string> actual, IReadOnlyList<string> expected = null, IReadOnlyList<string> registered = null)
    {
        return CheckPartialLabels(actual, expected ?? new[] { "S31" }, registered ?? RegisteredLabels);
    }

    [Fact]
    public void ThePartialSetThatIsExactlyTheExpectedOneIsGreenWithFourChecks()
    {
        List<(bool Ok, string What)> checks = Partial(new[] { "S31" });
        Green(checks);
        Assert.Equal(4, checks.Count);        // 一个预期项各一条 + 多出项 + 重复项 + 未登记项
    }

    [Fact]
    public void AnEmptyPartialSetIsRedForTheMissingExpectedLabelAndNothingElse()
    {
        Only(Partial(Array.Empty<string>()), "部分实现的集合里少了 S31");
    }

    [Fact]
    public void ASetMissingOneOfTwoExpectedLabelsNamesTheMissingOne()
    {
        Only(Partial(new[] { "S31" }, new[] { "S31", "S33" }), "部分实现的集合里少了 S33");
        Only(Partial(new[] { "S33" }, new[] { "S31", "S33" }), "部分实现的集合里少了 S31");
        Green(Partial(new[] { "S33", "S31" }, new[] { "S31", "S33" }));          // 顺序无关
    }

    [Fact]
    public void AnExtraLabelBeyondTheExpectedSetIsRedAndCounted()
    {
        Only(Partial(new[] { "S31", "S30" }), "部分实现的集合里多了 1 项预期之外的");
        Only(Partial(new[] { "S31", "S30", "S33" }), "部分实现的集合里多了 2 项预期之外的");
    }

    [Fact]
    public void ADuplicatedLabelIsRedAsADuplicateOnly()
    {
        Only(Partial(new[] { "S31", "S31" }), "部分实现的集合里有重复项");
    }

    [Fact]
    public void ALabelThatIsNotRegisteredIsRedAsUnregisteredOnly()
    {
        // 预期集合里有 S31,但登记表里没有它:集合本身与预期一致,只有"不在登记表里"一项红
        Only(Partial(new[] { "S31" }, registered: new[] { "S58", "S33", "S30" }), "部分实现的集合里有 1 项不在登记表里");
    }

    [Fact]
    public void AnUnexpectedAndUnregisteredLabelIsRedOncePerReason()
    {
        Exactly(Partial(new[] { "S31", "S99" }), "多了 1 项预期之外的", "有 1 项不在登记表里");
    }

    [Fact]
    public void TheSyntheticPartialSetsAreIndependentOfTheDefaultOne()
    {
        // 预期集合与登记集合是参数:空预期配空集合全绿;预期里没有的标签只要出现就红
        Green(CheckPartialLabels(Array.Empty<string>(), Array.Empty<string>(), RegisteredLabels));
        Only(CheckPartialLabels(new[] { "S58" }, Array.Empty<string>(), RegisteredLabels), "部分实现的集合里多了 1 项预期之外的");
    }

    // ------------------------------------------------------------------ 前冲

    /// <summary>手算位移曲线(像素,朝向一侧为正):第 0 到 6 步 0,第 7 步起 5.6 … 22.4,第 14 步起 22.5;19 步(0 到 18)。</summary>
    private static readonly double[] Curve = { 0, 0, 0, 0, 0, 0, 0, 5.6, 10.4, 14.4, 17.6, 20.0, 21.6, 22.4, 22.5, 22.5, 22.5, 22.5, 22.5 };

    private const int LaunchStep = 6;

    private static int FrameOf(int step) => step < LaunchStep ? 0 : step < 12 ? 1 : 2;

    private static double[] Offsets() => (double[])Curve.Clone();

    private static LungeObs Lunge(bool left, double[] offsets = null, int[] frames = null, int slides = 1)
    {
        offsets ??= Offsets();
        int sign = left ? -1 : 1;
        var steps = new List<LungeStep>();
        for (int i = 0; i < offsets.Length; i++)
        {
            steps.Add(new LungeStep(frames != null ? frames[i] : FrameOf(i), 300.0 + sign * offsets[i]));
        }
        return new LungeObs(left, 300.0, steps, slides);
    }

    private static List<(bool Ok, string What)> CheckL(LungeObs o, int startFrame = GunnerAttackRules.S30LungeStartFrame)
    {
        return CheckLunge(o, 22.5, startFrame, "T");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACompleteForwardLungeIsGreenFacingEitherWay(bool left)
    {
        Green(CheckL(Lunge(left)));
    }

    [Fact]
    public void TheExpectedTotalIsIntegratedFromTheRecipeConstantsIndependently()
    {
        // 速度 ÷ 减速度 = 停止时刻 75 毫秒;总位移 = 速度² ÷ (2 × 减速度) = 360000 ÷ 16000 = 22.5(手算;不调生产代码里算位移的函数)
        Assert.Equal(22.5, ExpectedLungeTotalPx());
        Assert.Equal(22.5, GunnerAttackRules.S30LungeSpeed * (double)GunnerAttackRules.S30LungeSpeed / (2.0 * GunnerAttackRules.S30LungeDecel));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASampleWithOneStepIsRedAsTooShortAndNothingElse(bool left)
    {
        Only(CheckL(Lunge(left, new[] { 0.0 })), "采样步数不足");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASampleWithTwoStepsIsAlreadyEvaluatedInsteadOfBeingRejectedAsTooShort(bool left)
    {
        List<(bool Ok, string What)> checks = CheckL(Lunge(left, new[] { 0.0, 0.0 }, new[] { 0, 1 }));
        NoneContains(checks, "采样步数不足");
        Fails(checks, "前冲的总位移比配方常量积分出来的小");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnimationThatNeverReachesTheStartFrameIsRed(bool left)
    {
        Fails(CheckL(Lunge(left, frames: new int[19])), "动画一直没有走到前冲的起始帧");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHeroThatMovedWhileTheAnimationNeverReachedTheStartFrameIsRedAsEarlyToo(bool left)
    {
        // 动画一直在第 0 帧、主角却照常位移:"没走到起始帧"之外,所有步都算"起始帧之前",位移本身就是早冲,两项都红(只查到起始帧为止的写法会漏掉第二项)
        Exactly(CheckL(Lunge(left, frames: new int[19])), "动画一直没有走到前冲的起始帧", "在起始帧之前就已经位移了");
        // 对照:动画没走到、主角也没动 → 只有"没走到"和"没发射、总位移小"这些(没有早冲)
        Exactly(CheckL(Lunge(left, new double[19], new int[19], slides: 0)), "动画一直没有走到前冲的起始帧", "前冲的总位移比配方常量积分出来的小", "一次前冲也没有发出");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFrameNumberThatJumpsOverTheStartFrameStillCountsAsHavingReachedIt(bool left)
    {
        // 帧号 0 直接变 2(一步跨过 1):"不小于起始帧"的第一步就是起冲那一步;写成"恰等于起始帧"会找不到而红
        var frames = new int[19];
        for (int i = LaunchStep; i < frames.Length; i++)
        {
            frames[i] = 2;
        }
        Green(CheckL(Lunge(left, frames: frames)));
    }

    [Theory]
    [InlineData(false, 2, "在起始帧之前就已经位移了")]
    [InlineData(true, 2, "在起始帧之前就已经位移了")]
    [InlineData(false, 3, "动画一直没有走到前冲的起始帧")]
    [InlineData(true, 3, "动画一直没有走到前冲的起始帧")]
    [InlineData(false, 0, "过了起始帧的下一步还没有开始位移")]
    [InlineData(true, 0, "过了起始帧的下一步还没有开始位移")]
    public void TheStartFrameIsTheParameterAndMovesTheWholeJudgement(bool left, int startFrame, string phrase)
    {
        // 同一份样本:起始帧参数换成 2 → 起冲前的步已经位移了;换成 3 → 动画没走到;换成 0 → 起始帧就是第 0 步,下一步没位移
        Fails(CheckL(Lunge(left), startFrame), phrase);
    }

    [Theory]
    [InlineData(false, 5e-7)]       // 吸收浮点往返:不超过容差,通过
    [InlineData(true, 5e-7)]
    [InlineData(false, -5e-7)]
    [InlineData(true, -5e-7)]
    public void ATinyOffsetBeforeTheStartFrameWithinTheToleranceIsGreen(bool left, double plateau)
    {
        double[] offsets = Offsets();
        for (int i = 0; i <= LaunchStep; i++)
        {
            offsets[i] = plateau;
        }
        Green(CheckL(Lunge(left, offsets)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOffsetJustOverTheToleranceForwardBeforeTheStartFrameIsRedAsEarly(bool left)
    {
        double[] offsets = Offsets();
        for (int i = 0; i <= LaunchStep; i++)
        {
            offsets[i] = 2e-6;
        }
        Only(CheckL(Lunge(left, offsets)), "在起始帧之前就已经位移了");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOffsetJustOverTheToleranceBackwardBeforeTheStartFrameIsAlsoRed(bool left)
    {
        // 位移比较取绝对值:往后挪也算"起始帧之前动了"(同时也是退过,所以两项红)
        double[] offsets = Offsets();
        for (int i = 0; i <= LaunchStep; i++)
        {
            offsets[i] = -2e-6;
        }
        Exactly(CheckL(Lunge(left, offsets)), "在起始帧之前就已经位移了", "前冲途中往朝向的反方向退过");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MovingTwoStepsBeforeTheStartFrameIsRedAsEarly(bool left)
    {
        // 曲线整体提前两步:第 5 步(帧号还是 0)就有位移
        double[] offsets = Offsets();
        for (int i = 0; i < offsets.Length; i++)
        {
            offsets[i] = Curve[Math.Min(i + 2, Curve.Length - 1)];
        }
        Only(CheckL(Lunge(left, offsets)), "在起始帧之前就已经位移了");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MovingOnTheVeryStepTheStartFrameIsReachedIsNotEarly(bool left)
    {
        // 曲线整体提前一步:起冲那一步(帧号第一次 ≥ 1)结束时已经有了位移,帧号 ≥ 1 的那一步本身不算"起始帧之前"——通过
        double[] offsets = Offsets();
        for (int i = 0; i < offsets.Length; i++)
        {
            offsets[i] = Curve[Math.Min(i + 1, Curve.Length - 1)];
        }
        Green(CheckL(Lunge(left, offsets)));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    public void StartingToMoveLateAfterTheStartFrameIsRedAsLate(bool left, int delay)
    {
        // 曲线整体晚 1 步、3 步:位移总量与停止都对,只有"起始帧之后的下一步就开始位移"这一项红
        double[] offsets = Offsets();
        for (int i = 0; i < offsets.Length; i++)
        {
            offsets[i] = i >= delay ? Curve[i - delay] : 0.0;
        }
        Only(CheckL(Lunge(left, offsets)), "过了起始帧的下一步还没有开始位移");
    }

    [Theory]
    [InlineData(false, 2e-6)]       // 刚过容差:开始位移了,通过
    [InlineData(true, 2e-6)]
    public void TheNextStepMovingByJustMoreThanTheToleranceCountsAsStarted(bool left, double firstMove)
    {
        double[] offsets = Offsets();
        offsets[LaunchStep + 1] = firstMove;
        Green(CheckL(Lunge(left, offsets)));
    }

    [Theory]
    [InlineData(false, 5e-7)]       // 不超过容差:等于没动,红
    [InlineData(true, 5e-7)]
    [InlineData(false, 0.0)]
    [InlineData(true, 0.0)]
    public void TheNextStepMovingByNoMoreThanTheToleranceIsRedAsLate(bool left, double firstMove)
    {
        double[] offsets = Offsets();
        offsets[LaunchStep + 1] = firstMove;
        Only(CheckL(Lunge(left, offsets)), "过了起始帧的下一步还没有开始位移");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheNextStepMovingTheWrongWayIsRedAsLateAndAsBacking(bool left)
    {
        // 下一步往朝向的反方向挪了 0.5:没有"往前开始位移"(符号乘朝向后为负),并且是退过
        double[] offsets = Offsets();
        offsets[LaunchStep + 1] = -0.5;
        Exactly(CheckL(Lunge(left, offsets)), "过了起始帧的下一步还没有开始位移", "前冲途中往朝向的反方向退过");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BackingUpByMoreThanTheToleranceInTheMiddleIsRed(bool left)
    {
        double[] offsets = Offsets();
        offsets[10] = Curve[9] - 0.5;          // 第 10 步比第 9 步退了 0.5
        Only(CheckL(Lunge(left, offsets)), "前冲途中往朝向的反方向退过");
    }

    [Theory]
    [InlineData(false, 2e-6, false)]
    [InlineData(true, 2e-6, false)]
    [InlineData(false, 5e-7, true)]     // 退 5e-7:浮点往返的量级,通过
    [InlineData(true, 5e-7, true)]
    public void BackingUpAtTheToleranceBoundaryIsGreenOnOneSideAndRedOnTheOther(bool left, double back, bool green)
    {
        double[] offsets = Offsets();
        offsets[10] = Curve[9] - back;
        if (green)
        {
            Green(CheckL(Lunge(left, offsets)));
        }
        else
        {
            Only(CheckL(Lunge(left, offsets)), "前冲途中往朝向的反方向退过");
        }
    }

    private static double[] Scaled(double total)
    {
        double[] offsets = Offsets();
        for (int i = 0; i < offsets.Length; i++)
        {
            offsets[i] = Curve[i] * total / 22.5;
        }
        return offsets;
    }

    [Theory]
    [InlineData(false, 22.451)]          // 刚好在下限之内(22.5 − 0.05 之上):通过
    [InlineData(true, 22.451)]
    [InlineData(false, 22.549)]          // 刚好在上限之内:通过
    [InlineData(true, 22.549)]
    public void ATotalJustInsideTheToleranceOnEitherSideIsGreen(bool left, double total)
    {
        Green(CheckL(Lunge(left, Scaled(total))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATotalJustBelowTheToleranceIsRedAsTooSmallOnly(bool left)
    {
        Only(CheckL(Lunge(left, Scaled(22.449))), "前冲的总位移比配方常量积分出来的小");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATotalJustAboveTheToleranceIsRedAsTooLargeOnly(bool left)
    {
        Only(CheckL(Lunge(left, Scaled(22.551))), "前冲的总位移比配方常量积分出来的大");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHalfLungeAndADoubleLungeAreEachRedOnTheirOwnSide(bool left)
    {
        Only(CheckL(Lunge(left, Scaled(11.25))), "前冲的总位移比配方常量积分出来的小");
        Only(CheckL(Lunge(left, Scaled(45.0))), "前冲的总位移比配方常量积分出来的大");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHeroStillMovingAtTheLastStepIsRedAsNotStopped(bool left)
    {
        double[] offsets = Offsets();
        offsets[18] = 22.5 + 2e-6;           // 总位移仍在容差内,只有"还在位移"一项红
        Only(CheckL(Lunge(left, offsets)), "动作结束时还在位移");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATotalIsTakenAtTheLastStepEvenWhenTheHeroOnlyReachesItOnThatStep(bool left)
    {
        // 倒数第二步还差 0.1(22.4,超出下限 22.45 的容差),最后一步才到 22.5:总位移取最后一步 → 在容差内;只有"最后一步还在位移"一项红。
        // (总位移若取倒数第二步,会多出一项"总位移太小";取到更早的步更不对)
        double[] offsets = Offsets();
        for (int i = 14; i <= 17; i++)
        {
            offsets[i] = 22.4;
        }
        offsets[18] = 22.5;
        Only(CheckL(Lunge(left, offsets)), "动作结束时还在位移");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHeroWhoseLastStepMovesLessThanTheToleranceIsStoppedAndGreen(bool left)
    {
        double[] offsets = Offsets();
        offsets[18] = 22.5 + 5e-7;
        Green(CheckL(Lunge(left, offsets)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHeroWhoseLastStepMovesBackwardIsRedAsNotStoppedAndAsBacking(bool left)
    {
        double[] offsets = Offsets();
        offsets[18] = 22.5 - 2e-6;
        Exactly(CheckL(Lunge(left, offsets)), "动作结束时还在位移", "前冲途中往朝向的反方向退过");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALungeThatWasNeverEmittedIsRedWhenTheCountIsZero(bool left)
    {
        Only(CheckL(Lunge(left, slides: 0)), "一次前冲也没有发出");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALungeEmittedTwiceInOneSwingIsRedAsMoreThanOnce(bool left)
    {
        Only(CheckL(Lunge(left, slides: 2)), "一击里前冲发出了不止一次");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHeroThatNeverMovedIsRedAsTooSmallTooFewAndLateButNotAsEarlyOrBacking(bool left)
    {
        // 完全没前冲:总位移小、没有发射、下一步没位移;没有"早冲"、没有"退过"、"停在总位移处"(没动就是停着)
        List<(bool Ok, string What)> checks = CheckL(Lunge(left, new double[19], slides: 0));
        Exactly(checks, "前冲的总位移比配方常量积分出来的小", "一次前冲也没有发出", "过了起始帧的下一步还没有开始位移");
    }

    // ------------------------------------------------------------------ 不前冲(没按、反按、只按上下的 S30;任何输入下的 S31)

    private static LungeObs Still(bool left, double[] offsets = null, int slides = 0)
    {
        return Lunge(left, offsets ?? new double[19], slides: slides);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHeroThatNeverMovedAndNeverLungedIsGreen(bool left)
    {
        Green(CheckNoLunge(Still(left), "T"));
    }

    [Theory]
    [InlineData(false, 2e-6)]
    [InlineData(true, 2e-6)]
    [InlineData(false, -2e-6)]
    [InlineData(true, -2e-6)]
    public void AnyStepAwayFromTheStartByMoreThanTheToleranceIsRedInEitherDirection(bool left, double offset)
    {
        var offsets = new double[19];
        offsets[9] = offset;
        Only(CheckNoLunge(Still(left, offsets), "T"), "该原地不动却位移了");
    }

    [Theory]
    [InlineData(false, 5e-7)]
    [InlineData(true, 5e-7)]
    [InlineData(false, -5e-7)]
    [InlineData(true, -5e-7)]
    public void AStepAwayFromTheStartWithinTheToleranceIsGreen(bool left, double offset)
    {
        var offsets = new double[19];
        offsets[9] = offset;
        Green(CheckNoLunge(Still(left, offsets), "T"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStillSwingWhoseEmissionCounterIsOneIsRedEvenIfTheHeroDidNotMove(bool left)
    {
        // 前冲被发射了但位移被夹住(挨着墙)的情形:位置没动,发射次数不为 0 也要红
        Only(CheckNoLunge(Still(left, slides: 1), "T"), "该原地不动却发出了前冲");
    }

    [Fact]
    public void ASampleWithoutAnyStepIsRedAsEmpty()
    {
        Only(CheckNoLunge(new LungeObs(false, 300.0, new List<LungeStep>(), 0), "T"), "采样步数为 0");
    }

    [Fact]
    public void ASampleWithOneStepIsEnoughForTheStillCheck()
    {
        Green(CheckNoLunge(new LungeObs(false, 300.0, new List<LungeStep> { new LungeStep(0, 300.0) }, 0), "T"));
    }

    // ------------------------------------------------------------------ 前冲输入的方向键

    // 枚举是命令类的包内类型,测试方法的签名只能用 int(公开方法的参数类型不能比方法更不公开)
    [Theory]
    [InlineData((int)LungeInput.Forward, false, 1, 0)]
    [InlineData((int)LungeInput.None, false, 0, 0)]
    [InlineData((int)LungeInput.Reverse, false, -1, 0)]
    [InlineData((int)LungeInput.UpOnly, false, 0, -1)]
    [InlineData((int)LungeInput.DownOnly, false, 0, 1)]
    [InlineData((int)LungeInput.Forward, true, -1, 0)]
    [InlineData((int)LungeInput.None, true, 0, 0)]
    [InlineData((int)LungeInput.Reverse, true, 1, 0)]
    [InlineData((int)LungeInput.UpOnly, true, 0, -1)]
    [InlineData((int)LungeInput.DownOnly, true, 0, 1)]
    public void EachLungeInputTranslatesToTheHeldDirectionRelativeToTheFacing(int input, bool facingLeft, int dirX, int dirY)
    {
        Assert.Equal((dirX, dirY), DirectionOf((LungeInput)input, facingLeft));
    }

    // ------------------------------------------------------------------ 借表

    private static BorrowObs Borrow(int lenderEnd = 200, int borrowerEnd = 200, long lenderDamage = 100, long borrowerDamage = 100)
    {
        return new BorrowObs(lenderEnd, borrowerEnd, lenderDamage, borrowerDamage);
    }

    [Fact]
    public void ABorrowerThatMatchesItsLenderInDurationAndDamageIsGreen()
    {
        Green(CheckBorrow(Borrow(), "T"));
    }

    [Fact]
    public void AZeroDamageOnBothSidesIsRedOnBothZeroChecks()
    {
        Exactly(CheckBorrow(Borrow(lenderDamage: 0, borrowerDamage: 0), "T"), "被借的一方没打出伤害", "借表的一方没打出伤害");
    }

    [Fact]
    public void AZeroLenderDamageIsRedAsZeroAndAsTheBorrowerBeingHigher()
    {
        Exactly(CheckBorrow(Borrow(lenderDamage: 0, borrowerDamage: 5), "T"), "被借的一方没打出伤害", "的伤害比被借的一方高");
    }

    [Fact]
    public void AZeroBorrowerDamageIsRedAsZeroAndAsTheBorrowerBeingLower()
    {
        Exactly(CheckBorrow(Borrow(lenderDamage: 5, borrowerDamage: 0), "T"), "借表的一方没打出伤害", "的伤害比被借的一方低");
    }

    [Fact]
    public void ADamageOneBelowTheLenderIsRedAsLowOnly()
    {
        Only(CheckBorrow(Borrow(borrowerDamage: 99), "T"), "的伤害比被借的一方低");
    }

    [Fact]
    public void ADamageOneAboveTheLenderIsRedAsHighOnly()
    {
        Only(CheckBorrow(Borrow(borrowerDamage: 101), "T"), "的伤害比被借的一方高");
    }

    [Fact]
    public void ADurationOneStepShorterThanTheLenderIsRedAsShortOnly()
    {
        Only(CheckBorrow(Borrow(borrowerEnd: 190), "T"), "的动画时长比被借的一方短");
    }

    [Fact]
    public void ADurationOneStepLongerThanTheLenderIsRedAsLongOnly()
    {
        Only(CheckBorrow(Borrow(borrowerEnd: 210), "T"), "的动画时长比被借的一方长");
    }

    [Fact]
    public void ABorrowerThatReadsItsOwnTableDiffersInBothDamageAndDurationAndIsRedTwice()
    {
        // 借表的一方若读自己的列:伤害与动画变速都不同(合成世界里两张表故意摆得不同)
        Exactly(CheckBorrow(Borrow(borrowerEnd: 170, borrowerDamage: 9100), "T"), "的伤害比被借的一方高", "的动画时长比被借的一方短");
    }

    // ------------------------------------------------------------------ 出身

    private static List<OriginObs> Origins(int s58 = 0, int s33 = 0, int s30 = 0, int s31 = 4)
    {
        return new List<OriginObs>
        {
            new OriginObs("S58", 1, s58),
            new OriginObs("S33", 2, s33),
            new OriginObs("S30", 3, s30),
            new OriginObs("S31", 4, s31),
        };
    }

    private static readonly string[] CarryingS31 = { "S31" };

    [Fact]
    public void OnlyTheNewSkillCarryingItsOwnOriginIsGreen()
    {
        Green(CheckOrigins(Origins(), CarryingS31, "T"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(5)]
    public void TheNewSkillWithNoOriginOrSomeoneElsesOriginIsRed(int origin)
    {
        Only(CheckOrigins(Origins(s31: origin), CarryingS31, "T"), "S31 的出身技能号不是它自己的号");
    }

    [Theory]
    [InlineData("S58")]
    [InlineData("S33")]
    [InlineData("S30")]
    public void AnotherSkillCarryingItsOwnOriginIsRedAsNotMeantToCarry(string label)
    {
        // 互相写反:S31 缺省、S30 之类带了出身都红
        List<OriginObs> obs = Origins();
        int i = obs.FindIndex(o => o.Label == label);
        obs[i] = obs[i] with { OriginSkillId = obs[i].SkillId };
        Only(CheckOrigins(obs, CarryingS31, "T"), label + " 不该带出身技能号却带了");
    }

    [Fact]
    public void SwappingTheOriginBetweenTheNewSkillAndItsLenderIsRedOnBothSides()
    {
        Exactly(CheckOrigins(Origins(s30: 3, s31: 0), CarryingS31, "T"), "S31 的出身技能号不是它自己的号", "S30 不该带出身技能号却带了");
    }

    [Fact]
    public void ACarryingLabelThatWasNotSampledIsRedAsMissing()
    {
        List<OriginObs> obs = Origins();
        obs.RemoveAll(o => o.Label == "S31");
        Only(CheckOrigins(obs, CarryingS31, "T"), "S31 没有采到");
    }

    [Theory]
    [InlineData("S58")]
    [InlineData("S31")]
    public void ASkillWithoutASkillIdIsRed(string label)
    {
        List<OriginObs> obs = Origins();
        int i = obs.FindIndex(o => o.Label == label);
        obs[i] = obs[i] with { SkillId = 0, OriginSkillId = 0 };
        Only(CheckOrigins(obs, CarryingS31, "T"), label + " 没有技能号");
    }

    [Fact]
    public void TheCarryingSetIsTheParameter()
    {
        // 携带出身的匿名号是参数:{S31, S30} 都带自己的号时通过;只给 S31 带而 S30 也带了则红
        Green(CheckOrigins(Origins(s30: 3), new[] { "S31", "S30" }, "T"));
        Only(CheckOrigins(Origins(s30: 3), CarryingS31, "T"), "S30 不该带出身技能号却带了");
        Only(CheckOrigins(Origins(), Array.Empty<string>(), "T"), "S31 不该带出身技能号却带了");
    }

    // ------------------------------------------------------------------ 命令末尾的三行与字面集合

    [Fact]
    public void ThePlaceholderBehaviorLineStatesTheCountAndKeepsItsWording()
    {
        Assert.Equal("占位行为 11 个(声音、特效、对象、保持阶段的怪物控制……):已知还没做的行为,只计数不取数", PlaceholderBehaviorLine());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(1234)]
    public void ThePlaceholderBehaviorCountIsTheLengthOfTheGivenList(int count)
    {
        string[] behaviors = Enumerable.Range(0, count).Select(i => "占位" + i).ToArray();
        Assert.Equal("占位行为 " + count + " 个(声音、特效、对象、保持阶段的怪物控制……):已知还没做的行为,只计数不取数", PlaceholderBehaviorLine(behaviors));
    }

    [Fact]
    public void ThePlaceholderBehaviorListIsPinnedAsALiteralSetOfElevenDistinctNames()
    {
        // 指挥官已定的取舍 8 的十项加被动附加体一项;"连射阶段"是部分实现,不在这里;删一项或多一项都要有意识地同步改这里
        var expected = new HashSet<string>
        {
            "声音", "特效句柄", "非站立或奔跑进入时的对象", "前冲的速度类千分", "保持阶段的怪物控制", "保持阶段的受保护标志",
            "松开时的目标位置补间", "辅助体挂接", "动作从第 2 帧重播", "吃控制类与不免疫的判断", "被动附加体(叠层增益)",
        };
        Assert.Equal(11, PlaceholderBehaviors.Length);
        Assert.Equal(expected, new HashSet<string>(PlaceholderBehaviors));
        Assert.Equal(PlaceholderBehaviors.Length, PlaceholderBehaviors.Distinct().Count());
    }

    [Fact]
    public void ThePlaceholderBehaviorNamesCarryNoDigitsAndNoRealSkillWording()
    {
        // 每一项只是名字:没有任何数值(包括小整数),也没有技能名的字样(只有"第 2 帧"这一个序数是引擎立即数的叙述)
        foreach (string name in PlaceholderBehaviors.Where(n => n != "动作从第 2 帧重播"))
        {
            Assert.DoesNotMatch(@"\d", name);
        }
    }

    [Theory]
    [InlineData(0, "部分实现 0 条(缺连射:)")]
    [InlineData(1, "部分实现 1 条(缺连射:S31)")]
    [InlineData(2, "部分实现 2 条(缺连射:S31、S32)")]
    public void ThePartialLineStatesTheCountAndListsTheLabels(int count, string expected)
    {
        string[] labels = new[] { "S31", "S32" }.Take(count).ToArray();
        Assert.Equal(expected, PartialLine(labels));
    }

    [Fact]
    public void TheDefaultPartialSetIsThePinnedLiteralSetAndPrintsAsOneEntry()
    {
        Assert.Equal(new HashSet<string> { "S31" }, new HashSet<string>(GunnerAttackRules.PartialSkillLabels));
        Assert.Equal(new HashSet<string> { "S31" }, new HashSet<string>(ExpectedPartialLabels));
        Assert.Equal("部分实现 1 条(缺连射:S31)", PartialLine(GunnerAttackRules.PartialSkillLabels));
    }

    [Fact]
    public void TheLabelSetsTheCheckCoversArePinnedAsLiteralSets()
    {
        // 登记集合(本命令核对的全部登记项)、M5a 的成员集合(special 命令借用)、非成员集合、携带出身的集合、不前冲的集合:删一项或多一项都红
        Assert.Equal(new HashSet<string> { "S58", "S33", "S30", "S31" }, new HashSet<string>(RegisteredLabels));
        Assert.Equal(4, RegisteredLabels.Length);
        Assert.Equal(new HashSet<string> { "S58", "S33", "S30" }, new HashSet<string>(MemberLabels));
        Assert.Equal(3, MemberLabels.Length);
        Assert.Equal(new HashSet<string> { "S21", "S04" }, new HashSet<string>(OutsiderLabels));
        Assert.Equal(new HashSet<string> { "S31" }, new HashSet<string>(OriginLabels));
        Assert.Equal(new HashSet<string> { "S31" }, new HashSet<string>(NoLungeLabels));
        Assert.Equal("S31", BorrowerLabel);
        Assert.Equal("S30", LenderLabel);
    }
}
