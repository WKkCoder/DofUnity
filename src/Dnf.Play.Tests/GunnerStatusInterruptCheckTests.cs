using Dnf.Cli.Analysis;
using Dnf.Game;
using static Dnf.Cli.Analysis.GunnerStatusCheck;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check status</c> 里"出招被打断"一组(MS-1-F2 R4)的两个纯函数——<see cref="GunnerStatusCheck.CheckAttackInterrupt"/> 判据与 <see cref="GunnerStatusCheck.InterruptAttachStep"/> 选挂状态的那一步——
/// 用合成采样直接驱动:好样本全绿(并钉住判据条数);改坏一处,恰好对应那一条判据变红(按提示文字里的关键字认,不是只数红了几条);每个比较位置两侧都有失败样例(含边界步)。
/// 数字全是编的(阶段计时、AI 时钟、出招次数与原版数据无关)。
/// 判据读的是怪物行为(出招途中被控住 → 受控第一步回到站立、受控期间冻结、到期后重新决定、新一招从头起),采样来源另见 <c>GunnerStatusCheckWorldTests.Interrupt</c>(合成世界整条跑通)。
/// </summary>
public sealed class GunnerStatusInterruptCheckTests
{
    /// <summary>受控步数(采样短一点,边界步一眼看清;判据本身对任意 controlSteps 成立)。</summary>
    private const int C = 5;

    private static List<string> Reds(List<(bool Ok, string What)> checks) => checks.Where(c => !c.Ok).Select(c => c.What).ToList();

    private static void Green(List<(bool Ok, string What)> checks)
    {
        List<string> reds = Reds(checks);
        Assert.True(reds.Count == 0, "不该红:" + string.Join(" / ", reds));
    }

    private static void RedWith(List<(bool Ok, string What)> checks, string fragment)
    {
        Assert.True(checks.Any(c => !c.Ok && c.What.Contains(fragment)), "应当有一条含\"" + fragment + "\"的判据变红;实际红的:" + string.Join(" / ", Reds(checks)));
    }

    /// <summary>可改的观察:挂上受控的那只怪的逐步采样与出招次数,加对照(挂不上的槽)的两步。</summary>
    private sealed class Trace
    {
        public List<MonsterSample> Held = new();
        public List<long> HeldSwings = new();
        public List<MonsterSample> Missed = new();
        public List<long> MissedSwings = new();
        public ActiveStatusApply Result = ActiveStatusApply.Missed;

        public InterruptObs Obs() => new(Held, HeldSwings, Missed, MissedSwings, Result);

        public List<(bool Ok, string What)> Check(int controlSteps = C) => CheckAttackInterrupt(Obs(), controlSteps, "x");
    }

    private static MonsterSample Attack(double phaseMs, double ai, bool locked = false) => new(10, 20, 0, MonsterPhase.Attack, phaseMs, ai, 1, 2, "atk", locked, locked ? 10 : 0);

    private static MonsterSample Stand(double ai, bool locked) => new(10, 20, 0, MonsterPhase.Wait, 0, ai, 1, 0, "wait", locked, locked ? 10 : 0);

    /// <summary>
    /// 合格的观察(受控 <paramref name="c"/> 步,到期后再走 <paramref name="after"/> 步):[0] 挂上受控那一刻怪物在出招(出招次数 7);第一步结束时已回到站立、出招次数不变;
    /// 受控期间进度冻结在站立起点;到期那一步结束时不再受控、之后第一步怪物自己的时钟走了,重新决定出招:新的一招(出招次数 8)从阶段计时 0 起。
    /// 对照:同一时刻挂不上的槽(施加结果"没掷中"),怪物接着出招(出招次数不变,阶段计时往前走)。
    /// </summary>
    private static Trace Good(int c = C, int after = 6)
    {
        var t = new Trace();
        t.Held.Add(Attack(30, 500, locked: true));
        t.HeldSwings.Add(7);
        for (int k = 1; k <= c; k++)
        {
            t.Held.Add(Stand(500, locked: k < c));
            t.HeldSwings.Add(7);
        }
        for (int j = 0; j < after; j++)
        {
            t.Held.Add(Attack(10 * j, 510 + 10 * j));
            t.HeldSwings.Add(8);
        }
        t.Missed.Add(Attack(30, 500));
        t.MissedSwings.Add(7);
        t.Missed.Add(Attack(40, 510));
        t.MissedSwings.Add(7);
        return t;
    }

    // ------------------------------------------------------------------ 好样本与采样不足

    [Fact]
    public void AGoodTraceIsGreenHasExactlyFifteenChecksAndEveryMessageCarriesTheName()
    {
        List<(bool Ok, string What)> checks = Good().Check();
        Green(checks);
        Assert.Equal(15, checks.Count);                                             // 条数钉死:删掉一条判据(或加一条)要有意识地同步改这里
        Assert.All(checks, c => Assert.StartsWith("x:", c.What));
    }

    [Fact]
    public void TheShortestTracesTheCriterionAcceptsAreGreen()
    {
        Green(Good(C, 1).Check());                                                  // 受控期之后只有 1 个样本(Count == controlSteps + 2 是下限)
        Green(Good(1, 3).Check(1));                                                 // 受控 1 步:[0] 出招、[1] 站立且到期、之后重新出招
        Trace shortMiss = Good();                                                   // 对照只有 2 个样本(下限)
        Assert.Equal(2, shortMiss.Missed.Count);
        Green(shortMiss.Check());
        Trace longMiss = Good();                                                    // 对照多于 2 个也不碍事(只看前两个)
        longMiss.Missed.Add(Attack(50, 520));
        longMiss.MissedSwings.Add(7);
        Green(longMiss.Check());
    }

    [Fact]
    public void ATraceTooShortForTheControlStepsIsRedAndOnlyTheSampleCountCheckIsReturned()
    {
        Trace t = Good();
        List<(bool Ok, string What)> checks = t.Check(0);                           // 受控 0 步:没有意义
        Assert.Single(checks);
        RedWith(checks, "采样不足");

        t = Good(C, 1);
        t.Held.RemoveAt(t.Held.Count - 1);                                          // Count == controlSteps + 1(差一个)
        t.HeldSwings.RemoveAt(t.HeldSwings.Count - 1);
        checks = t.Check();
        Assert.Single(checks);
        RedWith(checks, "采样不足");

        RedWith(Good(C, 3).Check(C + 3), "采样不足");                               // 同一份采样按更长的受控步数核对:不够

        t = Good();
        t.Missed.RemoveAt(1);                                                       // 对照只有 1 个
        t.MissedSwings.RemoveAt(1);
        checks = t.Check();
        Assert.Single(checks);
        RedWith(checks, "采样不足");
    }

    [Fact]
    public void SwingCountsThatDoNotLineUpWithTheSamplesAreRedOnBothSides()
    {
        Trace fewerHeld = Good();
        fewerHeld.HeldSwings.RemoveAt(fewerHeld.HeldSwings.Count - 1);
        RedWith(fewerHeld.Check(), "出招次数与逐步采样的个数对不上");

        Trace moreHeld = Good();
        moreHeld.HeldSwings.Add(8);
        RedWith(moreHeld.Check(), "出招次数与逐步采样的个数对不上");

        Trace fewerMissed = Good();
        fewerMissed.MissedSwings.RemoveAt(1);
        RedWith(fewerMissed.Check(), "出招次数与逐步采样的个数对不上");

        Trace moreMissed = Good();
        moreMissed.MissedSwings.Add(7);
        RedWith(moreMissed.Check(), "出招次数与逐步采样的个数对不上");
    }

    // ------------------------------------------------------------------ 取样前提与受控第一步

    [Theory]
    [InlineData(MonsterPhase.Wait)]
    [InlineData(MonsterPhase.Walk)]
    [InlineData(MonsterPhase.Hurt)]
    public void IfTheMonsterIsNotAttackingWhenTheStatusLandsTheSampleIsRedAsAPrecondition(MonsterPhase phase)
    {
        Trace t = Good();
        t.Held[0] = t.Held[0] with { Phase = phase };
        RedWith(t.Check(), "取样前提不成立(挂上状态的那一刻怪物应在出招)");
    }

    [Theory]
    [InlineData(MonsterPhase.Attack)]
    [InlineData(MonsterPhase.Walk)]
    [InlineData(MonsterPhase.Hurt)]
    public void IfTheMonsterIsNotBackStandingAfterTheFirstControlledStepTheInterruptionIsRed(MonsterPhase phase)
    {
        Trace t = Good();
        t.Held[1] = t.Held[1] with { Phase = phase };
        RedWith(t.Check(), "受控的第一步结束时怪物应已被打断、回到站立");
    }

    [Fact]
    public void ACommonFailureTheMonsterKeepsAttackingThroughTheControlIsRedOnTheInterruptionAndOnTheFreezeChecks()
    {
        // 没有 R4 时的行为:受控的第一步里怪物仍在出招(阶段计时被定住在出招中途),到期后接着播同一招——这一份采样要在好几条上同时红
        Trace t = Good();
        for (int k = 1; k <= C; k++)
        {
            t.Held[k] = Attack(30, 500, locked: k < C);
        }
        t.Held[C + 1] = Attack(40, 510);
        t.HeldSwings[C + 1] = 7;
        List<(bool Ok, string What)> checks = t.Check();
        RedWith(checks, "受控的第一步结束时怪物应已被打断、回到站立");
        RedWith(checks, "仍在放被打断的那一招");
        Assert.Equal(2, Reds(checks).Count);                                        // 只有这两条红:阶段计时冻结、到期、出招次数都没毛病
    }

    [Fact]
    public void TheSwingCountMustNotChangeInTheFirstControlledStepInEitherDirection()
    {
        Trace up = Good();
        up.HeldSwings[1] = 8;                                                       // 被当成新的一招
        RedWith(up.Check(), "出招次数不该变");

        Trace down = Good();
        down.HeldSwings[1] = 6;
        RedWith(down.Check(), "出招次数不该变");
    }

    // ------------------------------------------------------------------ 受控期间冻结

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(C)]
    public void AnyChangeInTheProgressOrTheSwingCountDuringTheRestOfTheControlIsRedIncludingTheFirstAndLastComparedStep(int k)
    {
        Trace x = Good();
        x.Held[k] = x.Held[k] with { X = x.Held[k].X + 1 };
        RedWith(x.Check(), "被打断之后受控的 " + (C - 1) + " 步里有 1 步");

        Trace phaseMs = Good();
        phaseMs.Held[k] = phaseMs.Held[k] with { PhaseMs = 5 };
        RedWith(phaseMs.Check(), "被打断之后受控的");

        Trace swing = Good();
        swing.HeldSwings[k] = 8;
        RedWith(swing.Check(), "被打断之后受控的 " + (C - 1) + " 步里有 1 步");        // 只有改动的那一步算"动了"(基准是第 1 步,不是别的一步)

        Trace swingDown = Good();                                                   // 出招次数往回退也是"变了"(`!=`,不是只看变大)
        swingDown.HeldSwings[k] = 6;
        RedWith(swingDown.Check(), "被打断之后受控的 " + (C - 1) + " 步里有 1 步");
    }

    [Fact]
    public void ASwingCountThatJumpsOnTheFirstControlledStepAndStaysThereIsReportedOnTheFirstStepLineOnly()
    {
        // 基准是受控的第一步:出招次数在第 1 步就涨了、之后保持不变,"受控期间冻结"这一条不再重复报(它比的是第 1 步之后的变化)
        Trace t = Good();
        for (int k = 1; k <= C; k++)
        {
            t.HeldSwings[k] = 8;
        }
        List<(bool Ok, string What)> checks = t.Check();
        RedWith(checks, "出招次数不该变");
        Assert.DoesNotContain(Reds(checks), r => r.Contains("被打断之后受控的"));
    }

    [Fact]
    public void TheExpiryStepItselfBelongsToTheControlAndNotToWhatComesAfterIt()
    {
        // (a) 到期那一步本身还在放旧招:受控期间冻结那条红(阶段变了),但"到期之后仍在放被打断的那一招"只看到期之后的步,不重复红
        Trace stillSwinging = Good();
        stillSwinging.Held[C] = Attack(30, 500);
        stillSwinging.HeldSwings[C] = 7;
        List<(bool Ok, string What)> checks = stillSwinging.Check();
        RedWith(checks, "被打断之后受控的");
        Assert.DoesNotContain(Reds(checks), r => r.Contains("仍在放被打断的那一招"));

        // (b) 到期那一步本身出招次数就涨了、阶段计时不从 0 起:同样只算受控期间的事,不算"到期之后新的一招晚起"
        Trace newSwingOnExpiry = Good();
        newSwingOnExpiry.Held[C] = newSwingOnExpiry.Held[C] with { PhaseMs = 50 };
        newSwingOnExpiry.HeldSwings[C] = 8;
        checks = newSwingOnExpiry.Check();
        RedWith(checks, "被打断之后受控的");
        Assert.DoesNotContain(Reds(checks), r => r.Contains("新的一招没有从阶段计时 0 起"));
    }

    [Fact]
    public void ChangesBeforeAndAfterTheComparedRangeAreNotCountedAsMovement()
    {
        // 比对范围是第 2 步到第 controlSteps 步(以第 1 步为准):到期之后的一步本来就该变(重新出招),改动它不算"受控期间动了"
        Trace after = Good();
        after.Held[C + 1] = after.Held[C + 1] with { X = 99 };
        List<(bool Ok, string What)> checks = after.Check();
        Assert.DoesNotContain(Reds(checks), r => r.Contains("被打断之后受控的"));
        // 第 1 步本身是基准:它一变,之后每一步都与它不同——红(基准确实被用到了)
        Trace reference = Good();
        reference.Held[1] = reference.Held[1] with { X = 99 };
        RedWith(reference.Check(), "被打断之后受控的");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(C - 1)]
    public void ControlThatIsNotLockedBeforeTheExpiryStepIsRedForEveryStepIncludingTheFirstAndTheLastBeforeExpiry(int k)
    {
        Trace t = Good();
        t.Held[k] = t.Held[k] with { Locked = false };
        List<(bool Ok, string What)> checks = t.Check();
        RedWith(checks, "步结束时怪物不处于受控");
        Assert.DoesNotContain(Reds(checks), r => r.Contains("到期那一步"));         // 只有"到期之前"这一条红
    }

    [Fact]
    public void ControlThatIsStillLockedOnTheExpiryStepIsRedAndOneThatEndsExactlyThenIsGreen()
    {
        Trace late = Good();
        late.Held[C] = late.Held[C] with { Locked = true };
        List<(bool Ok, string What)> checks = late.Check();
        RedWith(checks, "到期那一步结束时怪物仍处于受控");
        Assert.DoesNotContain(Reds(checks), r => r.Contains("到期之前"));
        Green(Good().Check());                                                      // 对侧:到期那一步恰好不再受控
    }

    [Fact]
    public void IfTheMonstersOwnClockDoesNotRunOnTheFirstStepAfterTheExpiryTheControlLastedOneStepTooLong()
    {
        Trace t = Good();
        t.Held[C + 1] = t.Held[C] with { Locked = false };                          // 与到期那一步的进度一模一样:钟没走
        t.HeldSwings[C + 1] = t.HeldSwings[C];
        RedWith(t.Check(), "到期之后的第一步怪物自己的时钟没有走");
    }

    // ------------------------------------------------------------------ 到期之后:不接着播、新一招从头起

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(5)]
    public void AMonsterThatIsStillPlayingTheInterruptedSwingAnyTimeAfterTheExpiryIsRed(int j)
    {
        Trace t = Good();
        int k = C + 1 + j;                                                          // j = 0 是到期后的第一步,j = 5 是最后一个样本
        t.Held[k] = t.Held[k] with { Phase = MonsterPhase.Attack };
        t.HeldSwings[k] = 7;                                                        // 阶段是出招而出招次数还是被打断的那一招
        RedWith(t.Check(), "仍在放被打断的那一招");
    }

    [Fact]
    public void TheInterruptedSwingIsTheOneRunningWhenTheStatusLandedNotTheCountSeenOnTheFirstControlledStep()
    {
        // 被打断的那一招以挂上那一刻在放的为准(样本 [0]),不以受控第 1 步看到的次数为准
        Trace jumped = Good();                                                      // 第 1 步的出招次数错涨成 8(那一条自己红);到期后新的一招次数也是 8
        jumped.HeldSwings[1] = 8;
        RedWith(jumped.Check(), "出招次数不该变");
        Assert.DoesNotContain(Reds(jumped.Check()), r => r.Contains("仍在放被打断的那一招"));   // 8 不是被打断的那一招(7):到期后次数 8 的出招不算"接着播"

        Trace resumed = Good();                                                     // 同样第 1 步错涨成 8,但到期后又在放最初那一招(次数 7)
        resumed.HeldSwings[1] = 8;
        resumed.Held[C + 1] = Attack(0, 510);
        resumed.HeldSwings[C + 1] = 7;
        for (int k = C + 2; k < resumed.Held.Count; k++)
        {
            resumed.HeldSwings[k] = 9;                                              // 其余样本的次数避开 8
        }

        RedWith(resumed.Check(), "仍在放被打断的那一招");
    }

    [Fact]
    public void AMonsterThatHasNotReDecidedYetOrAlreadyStartedANewSwingIsNotTheInterruptedSwingAndStaysGreen()
    {
        Trace waiting = Good();
        waiting.Held[C + 1] = Stand(510, false);                                    // 到期后第一步还在站立(旧出招次数):不算接着播
        waiting.HeldSwings[C + 1] = 7;
        Green(waiting.Check());

        foreach (MonsterPhase phase in new[] { MonsterPhase.Walk, MonsterPhase.Hurt, MonsterPhase.Dying })
        {
            Trace other = Good();                                                   // 到期后第一步在走 / 受击 / 垂死(旧出招次数):都不是"接着播被打断的那一招"
            other.Held[C + 1] = other.Held[C + 1] with { Phase = phase };
            other.HeldSwings[C + 1] = 7;
            Assert.DoesNotContain(Reds(other.Check()), r => r.Contains("仍在放被打断的那一招"));
        }

        Trace fewerSwings = Good();                                                 // 在出招,但出招次数比被打断的那一招还小:不是"接着播被打断的那一招"(只认次数恰好相等)
        fewerSwings.Held[C + 1] = Attack(0, 510);
        fewerSwings.HeldSwings[C + 1] = 6;
        Assert.DoesNotContain(Reds(fewerSwings.Check()), r => r.Contains("仍在放被打断的那一招"));

        Trace another = Good();
        another.HeldSwings[C + 2] = 9;                                              // 之后又是一招:出招次数继续往上也不碍事(阶段计时见下一条)
        another.Held[C + 2] = Attack(0, 520);
        Green(another.Check());
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(10, false)]                                                         // 恰等于一步(StepMs):新的一招在同一步里放过一步,合格
    [InlineData(11, true)]
    [InlineData(20, true)]
    public void ANewSwingMustStartFromPhaseTimeZeroOrOneStepAndNotLaterOnTheFirstStepAfterTheExpiry(double phaseMs, bool red)
    {
        Trace t = Good();
        t.Held[C + 1] = t.Held[C + 1] with { PhaseMs = phaseMs };
        List<(bool Ok, string What)> checks = t.Check();
        if (red)
        {
            RedWith(checks, "新的一招没有从阶段计时 0 起(有 1 次)");
        }
        else
        {
            Green(checks);
        }
    }

    [Fact]
    public void ALateStartedNewSwingIsRedWhereverItBeginsAndOnlyANewSwingCounts()
    {
        Trace later = Good();
        later.Held[C + 4] = Attack(50, 540);                                        // 又一招(出招次数 9)在后面的步里起,却不是从 0 起
        later.HeldSwings[C + 4] = 9;
        RedWith(later.Check(), "新的一招没有从阶段计时 0 起(有 1 次)");

        // 同一招里阶段计时本来就在往前走,PhaseMs 大不算"晚起"——只有出招次数涨了的那一步才看
        Green(Good().Check());
        Trace sameSwing = Good();
        sameSwing.Held[C + 3] = sameSwing.Held[C + 3] with { PhaseMs = 500 };
        List<(bool Ok, string What)> checks = sameSwing.Check();
        Assert.DoesNotContain(Reds(checks), r => r.Contains("新的一招没有从阶段计时 0 起"));
    }

    // ------------------------------------------------------------------ 对照:挂不上的槽不打断

    [Theory]
    [InlineData(ActiveStatusApply.Applied)]
    [InlineData(ActiveStatusApply.Ignored)]
    [InlineData(ActiveStatusApply.Refreshed)]
    [InlineData(ActiveStatusApply.Kept)]
    public void AControlSlotThatActuallyLandedIsRedBecauseTheContrastWouldMeanNothing(ActiveStatusApply result)
    {
        Trace t = Good();
        t.Result = result;
        RedWith(t.Check(), "对照的槽(几率 0)应没有挂上");
    }

    [Theory]
    [InlineData(MonsterPhase.Wait)]
    [InlineData(MonsterPhase.Walk)]
    [InlineData(MonsterPhase.Hurt)]
    [InlineData(MonsterPhase.Dying)]
    [InlineData(MonsterPhase.Gone)]
    public void IfTheContrastMonsterIsNotAttackingWhenTheEmptySlotIsAttachedTheContrastSampleIsRedAsAPrecondition(MonsterPhase phase)
    {
        Trace t = Good();
        t.Missed[0] = t.Missed[0] with { Phase = phase };
        RedWith(t.Check(), "对照的取样前提不成立");
    }

    [Theory]
    [InlineData(MonsterPhase.Wait)]
    [InlineData(MonsterPhase.Walk)]
    [InlineData(MonsterPhase.Hurt)]
    public void AnEmptySlotThatInterruptsTheContrastMonsterIsRed(MonsterPhase phase)
    {
        Trace t = Good();
        t.Missed[1] = t.Missed[1] with { Phase = phase };
        RedWith(t.Check(), "没挂上的槽不该打断出招");
    }

    [Theory]
    [InlineData(8)]
    [InlineData(6)]
    public void AnEmptySlotThatChangesTheContrastSwingCountInEitherDirectionIsRed(long swing)
    {
        Trace t = Good();
        t.MissedSwings[1] = swing;
        RedWith(t.Check(), "没挂上的槽不该打断出招");
    }

    [Theory]
    [InlineData(30, true)]                                                          // 阶段计时没往前走
    [InlineData(20, true)]                                                          // 倒退了
    [InlineData(31, false)]                                                         // 往前走一点点就算(比较是严格大于)
    [InlineData(40, false)]
    public void TheContrastMonsterMustKeepAttackingWithItsPhaseTimeMovingForward(double secondPhaseMs, bool red)
    {
        Trace t = Good();
        t.Missed[1] = t.Missed[1] with { PhaseMs = secondPhaseMs };
        List<(bool Ok, string What)> checks = t.Check();
        if (red)
        {
            RedWith(checks, "没挂上的槽之后怪物应接着出招(阶段计时往前走)");
        }
        else
        {
            Green(checks);
        }
    }

    [Fact]
    public void TheContrastMonsterMustNotBeLockedAfterAnEmptySlot()
    {
        Trace t = Good();
        t.Missed[1] = t.Missed[1] with { Locked = true };
        RedWith(t.Check(), "没挂上的槽之后怪物不该处于受控");
        Green(Good().Check());
    }

    // ------------------------------------------------------------------ 选挂状态的那一步(纯函数)

    [Theory]
    [InlineData("", -1)]                                                            // 没有序列
    [InlineData("FFF", -1)]                                                         // 一直没出招
    [InlineData("T", -1)]                                                           // 只有一步在出招,看不到"下一步还在出招"
    [InlineData("TT", -1)]                                                          // 这一段还在长(没到够长、也没结束),先不选
    [InlineData("TTTT", -1)]                                                        // 段长 4:还不够 AttackLead + 2 = 5,也没结束
    [InlineData("TTF", 1)]                                                          // 刚好两步的一段:挂在第 1 步(挂的时候在出招、下一步仍在出招)
    [InlineData("TTTF", 2)]                                                         // 三步:晚一步
    [InlineData("TTTTF", 3)]                                                        // 四步:晚两步
    [InlineData("TTTTT", 4)]                                                        // 五步(= AttackLead + 2):够长,晚 AttackLead 步,挂在第 4 步
    [InlineData("TTTTTT", 4)]                                                       // 更长也一样(封顶 AttackLead)
    [InlineData("TTTTTTTTTTTT", 4)]
    [InlineData("TTTTTF", 4)]                                                       // 段长 5 后面跟着没出招:同样挂在第 4 步
    [InlineData("FFTTTTTT", 6)]                                                     // 出招从第 3 步起:第 3 步 + AttackLead = 6
    [InlineData("FTTTF", 3)]                                                        // 出招从第 2 步起、三步长:第 2 步 + 1 = 3
    [InlineData("TFTTF", 3)]                                                        // 第一段只有一步,不取;第二段(第 3 步起、两步长)挂在第 3 步
    [InlineData("TFTT", -1)]                                                        // 第二段还在长
    [InlineData("TFTTTTT", 6)]                                                      // 第二段够长:第 3 步 + AttackLead = 6
    [InlineData("TFTFTT", -1)]                                                      // 前两段都只有一步、最后一段还在长
    [InlineData("TFTFTTF", 5)]                                                      // 前两段都只有一步:第三段(第 5 步起、两步长)挂在第 5 步
    public void TheAttachStepIsChosenSoThatTheStatusLandsMidSwingAndTheNextStepIsStillASwingStep(string pattern, int expected)
    {
        bool[] attacking = pattern.Select(ch => ch == 'T').ToArray();
        Assert.Equal(expected, InterruptAttachStep(attacking));
    }

    [Fact]
    public void ThePickedStepAlwaysLandsOnASwingStepWhoseNextStepIsASwingStepToo()
    {
        // 随手一批序列,逐个验证选出的那一步(不依赖上面的具体数字):选定步与它的下一步都在出招
        var rng = new Random(20260612);
        int picked = 0;
        for (int round = 0; round < 400; round++)
        {
            var attacking = new bool[rng.Next(0, 40)];
            bool inRun = false;
            for (int i = 0; i < attacking.Length; i++)
            {
                inRun = rng.Next(0, 100) < (inRun ? 80 : 20);
                attacking[i] = inRun;
            }
            int step = InterruptAttachStep(attacking);
            if (step < 0)
            {
                continue;
            }
            picked++;
            Assert.True(step >= 1 && step + 1 <= attacking.Length, "选定的步要落在序列里,且下一步也在序列里");
            Assert.True(attacking[step - 1], "选定的步(走了 step 步之后)怪物应在出招");
            Assert.True(attacking[step], "选定步的下一步怪物应仍在出招");
        }
        Assert.True(picked > 30, "随机序列里应该选得出不少(" + picked + " 个),否则这一条没有测到东西");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void NoSampleMissingMeansNoNote(int missed)
    {
        Assert.Null(NoAttackNote(missed));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(8)]
    public void AnyNumberOfMissingSamplesFromOneOnIsReportedWithItsCount(int missed)
    {
        Assert.Equal("未取到出招样本 " + missed + " 个:出招被打断只核对取到样本的", NoAttackNote(missed));       // 恰好缺一个也要报(边界)
    }
}
