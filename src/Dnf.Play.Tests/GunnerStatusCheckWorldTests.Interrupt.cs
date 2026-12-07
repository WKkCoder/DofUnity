using System.Text.RegularExpressions;
using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render;
using static Dnf.Cli.Analysis.GunnerStatusCheck;

namespace Dnf.Play.Tests;

/// <summary>
/// MS-1-F2 R4 的采样器在合成世界里整条跑通:出招被打断(<see cref="GunnerStatusCheck.SampleInterrupt"/> 与 <see cref="GunnerStatusCheck.CheckAttackInterrupt"/>)
/// 以及"近处受控的采样只取挂状态时不在出招的"(<see cref="GunnerStatusCheck.RunTwin"/> 的 notAttacking)。
/// 合成世界里怪物离主角 70 像素之内第 1 步就出招(出招 24 步、第 25 步收招、第 175 步再出招),更远的走不动(不出招)——
/// 所以默认的近处距离取在 60、66,另造"迟出招"的世界(怪物一出生被眩晕若干步,到期后的下一步才出招),放到预热结束时它正在出招中途,出招的起点也能往后挪。
/// 判据与选步函数本身的纯函数测试见 <see cref="GunnerStatusInterruptCheckTests"/>。
/// </summary>
public sealed partial class GunnerStatusCheckWorldTests
{
    /// <summary>"迟出招"世界的两个近处距离:与别的取样用到的距离(远 200、旁观 300、载荷 60/100/160/500)都不重合,只有这两个距离的单只怪物会话才被挂开局眩晕。</summary>
    private static readonly int[] LateNear = { 61, 67 };

    /// <summary>
    /// 合成世界,但近处(<see cref="LateNear"/>)的单只怪物会话里怪物一出生就被挂上 <paramref name="holdMs"/> 毫秒的眩晕:它站着不动,到期的下一步才出招
    /// (眩晕 N 步 = N × 10 毫秒,出招的第一步是第 N + 1 步);别的取样会话里的怪物不受影响。
    /// </summary>
    private StatusWorld LateAttackerWorld(int job, int holdMs)
    {
        StatusWorld world = World(job);
        world.Near = LateNear;
        Func<StatusSessionRequest, RoomCombatSession> make = world.Make;
        world.Make = request =>
        {
            RoomCombatSession s = make(request);
            if (request.MonsterDx.Count == 1 && LateNear.Contains(request.MonsterDx[0]))
            {
                foreach (MonsterActor m in s.Monsters)
                {
                    ActiveStatusApply r = m.ApplyStatus(ActiveStatusEntry.Create(ActiveStatusKind.Stun, ActiveStatusFormulas.CertainProbability, 1, holdMs), Table(), 0.0);
                    Assert.Equal(ActiveStatusApply.Applied, r);
                }
            }
            return s;
        };
        return world;
    }

    private static readonly ActiveStatusKind[] BothKinds = { ActiveStatusKind.Freeze, ActiveStatusKind.Stun };

    private static void AllGreen(List<(bool Ok, string What)> checks)
    {
        Assert.All(checks, c => Assert.True(c.Ok, c.What));
    }

    // ------------------------------------------------------------------ 出招取样本身

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, ActiveStatusKind.Freeze, 60)]
    [InlineData(JobCombatProfile.GunnerJob, ActiveStatusKind.Freeze, 66)]
    [InlineData(JobCombatProfile.GunnerJob, ActiveStatusKind.Stun, 60)]
    [InlineData(JobCombatProfile.GunnerJob, ActiveStatusKind.Stun, 66)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, ActiveStatusKind.Freeze, 60)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, ActiveStatusKind.Stun, 66)]
    public void TheInterruptSamplerStatusLandsMidSwingAndTheObservationShowsTheInterruptionAndTheContrast(int job, ActiveStatusKind kind, int near)
    {
        StatusWorld world = World(job);
        InterruptObs o = SampleInterrupt(world, kind, near);
        Assert.NotNull(o);
        Assert.Equal(ControlSteps + AfterSteps + 1, o.Held.Count);                     // 挂上那一刻 + 受控期 + 到期之后
        Assert.Equal(o.Held.Count, o.HeldSwings.Count);
        Assert.Equal(3, o.Missed.Count);                                               // 对照只记挂槽那一刻与之后两步
        Assert.Equal(3, o.MissedSwings.Count);
        Assert.Equal(MonsterPhase.Attack, o.Held[0].Phase);
        Assert.Equal(30.0, o.Held[0].PhaseMs);                                         // 合成世界里第 1 步出招、挂在第 4 步:出招阶段已放了 3 步 = AttackLead × StepMs
        Assert.True(o.Held[0].Locked);                                                 // 挂的是必中的槽:那一刻已受控
        Assert.Equal(MonsterPhase.Wait, o.Held[1].Phase);                              // 受控的第一步就被打断
        Assert.Equal(o.HeldSwings[0], o.HeldSwings[1]);
        Assert.Equal(ActiveStatusApply.Missed, o.MissResult);                          // 对照的槽几率 0
        Assert.Equal(MonsterPhase.Attack, o.Missed[0].Phase);
        Assert.Equal(MonsterPhase.Attack, o.Missed[1].Phase);                          // 没挂上的槽之后怪物接着出招
        Assert.Equal(o.MissedSwings[0], o.MissedSwings[1]);
        Assert.False(o.Missed[1].Locked);
        Assert.Equal(AttackLead * StepMs, 30);                                         // 上面的 30.0 是 AttackLead(3)× StepMs(10),常量动了这里要同步
        AllGreen(CheckAttackInterrupt(o, ControlSteps, "x"));
    }

    [Fact]
    public void TheInterruptSamplerIsDeterministic()
    {
        StatusWorld a = World(JobCombatProfile.GunnerJob);
        StatusWorld b = World(JobCombatProfile.GunnerJob);
        InterruptObs first = SampleInterrupt(a, ActiveStatusKind.Stun, 60);
        InterruptObs second = SampleInterrupt(b, ActiveStatusKind.Stun, 60);
        Assert.Equal(first.Held, second.Held);
        Assert.Equal(first.HeldSwings, second.HeldSwings);
        Assert.Equal(first.Missed, second.Missed);
        Assert.Equal(first.MissedSwings, second.MissedSwings);
    }

    [Theory]
    [InlineData(380)]          // 眩晕 38 步:第 39 步起出招(预热结束的第 40 步正在出招中途)
    [InlineData(1000)]         // 第 101 步起出招(出招也不会因为晚而取不到)
    [InlineData(2500)]         // 第 251 步起出招
    public void AScoutThatHasToWaitForTheFirstSwingStillAttachesThreeStepsIntoIt(int holdMs)
    {
        foreach (ActiveStatusKind kind in BothKinds)
        {
            StatusWorld world = LateAttackerWorld(JobCombatProfile.GunnerJob, holdMs);
            InterruptObs o = SampleInterrupt(world, kind, LateNear[0]);
            Assert.NotNull(o);                                                         // 固定在第 4 步挂是挂不到出招的:要靠侦察找到这一招
            Assert.Equal(MonsterPhase.Attack, o.Held[0].Phase);
            Assert.Equal(30.0, o.Held[0].PhaseMs);
            AllGreen(CheckAttackInterrupt(o, ControlSteps, "x"));
        }
    }

    [Theory]
    [InlineData(5950, true)]       // 眩晕 595 步 → 第 596 步起出招 → 第 600 步凑够 5 步连续出招,恰在上限之内:取得到
    [InlineData(5960, false)]      // 眩晕 596 步 → 第 601 步才凑够:超过上限,取不到(返回 null,不是失败)
    public void TheScoutLooksForExactlyTheCatchCapStepsAndNoMore(int holdMs, bool found)
    {
        StatusWorld world = LateAttackerWorld(JobCombatProfile.GunnerJob, holdMs);
        InterruptObs o = SampleInterrupt(world, ActiveStatusKind.Stun, LateNear[0]);
        Assert.Equal(found, o != null);
        Assert.Equal(600, AttackCatchCap);                                              // 上面两行的 595/596 是照 600 算的
    }

    [Fact]
    public void AMonsterThatNeverGetsToAttackGivesNoSampleAndNoFailure()
    {
        StatusWorld world = World(JobCombatProfile.GunnerJob);
        foreach (ActiveStatusKind kind in BothKinds)
        {
            Assert.Null(SampleInterrupt(world, kind, 300));                            // 合成世界里 70 像素之外的怪物走不动,侦察到上限也等不到出招
        }
    }

    [Fact]
    public void TheSamplerFailsLoudlyIfTheTwinSessionsAreNotTheSameAsTheScout()
    {
        // 会话按"侦察、被挂状态的、对照的"三个顺序造:把第二个(被挂状态的)挪到出招距离之外,同一步它不在出招——必须是采样失败,不能悄悄用错样本
        StatusWorld heldShifted = World(JobCombatProfile.GunnerJob, (request, call) => call == 1 ? request with { MonsterDx = request.MonsterDx.Select(d => d + 200).ToList() } : request);
        SampleFailed held = Assert.Throws<SampleFailed>(() => SampleInterrupt(heldShifted, ActiveStatusKind.Stun, 60));
        Assert.Contains("同种子的会话没有走到同一个出招时刻", held.Message);
        // 第三个(对照的)挪远:同样失败
        StatusWorld missShifted = World(JobCombatProfile.GunnerJob, (request, call) => call == 2 ? request with { MonsterDx = request.MonsterDx.Select(d => d + 200).ToList() } : request);
        SampleFailed miss = Assert.Throws<SampleFailed>(() => SampleInterrupt(missShifted, ActiveStatusKind.Stun, 60));
        Assert.Contains("同种子的会话没有走到同一个出招时刻", miss.Message);
        // 第一个(侦察的)挪远:侦察等不到出招,返回 null(没取到样本),也不是失败
        StatusWorld scoutShifted = World(JobCombatProfile.GunnerJob, (request, call) => call == 0 ? request with { MonsterDx = request.MonsterDx.Select(d => d + 200).ToList() } : request);
        Assert.Null(SampleInterrupt(scoutShifted, ActiveStatusKind.Stun, 60));
    }

    [Fact]
    public void EachOfTheThreeSameMomentConditionsIsEnoughOnItsOwnToMakeTheSamplerFailLoudly()
    {
        // 同一时刻的三个条件:被挂状态的怪物在出招、对照的怪物在出招、两边出招次数相同。这里让其中一个单独不成立:
        // 那一边的怪物寿命只有 20 毫秒,在侦察选定的那一步(第 4 步)之前就被杀了——不在出招,出招次数却停在死前那一招(与活着的一边相同)
        foreach (int deadCall in new[] { 1, 2 })                                      // 会话按"侦察、被挂状态的、对照的"三个顺序造
        {
            var made = new List<RoomCombatSession>();
            int calls = 0;
            StatusWorld world = World(JobCombatProfile.GunnerJob);
            world.Make = ShortLived(world.Make, _ => calls++ == deadCall, 20);
            Func<StatusSessionRequest, RoomCombatSession> shortLived = world.Make;
            world.Make = request =>
            {
                RoomCombatSession s = shortLived(request);
                made.Add(s);
                return s;
            };
            SampleFailed e = Assert.Throws<SampleFailed>(() => SampleInterrupt(world, ActiveStatusKind.Stun, 60));
            Assert.Contains("同种子的会话没有走到同一个出招时刻", e.Message);
            Assert.Equal(3, made.Count);
            MonsterActor held = made[1].Monsters[0];
            MonsterActor missed = made[2].Monsters[0];
            static bool Attacking(MonsterActor m) => m.IsAlive && !m.IsGone && m.Phase == MonsterPhase.Attack;
            Assert.Equal(deadCall != 1, Attacking(held));                             // 前提:只有死了的那一边不在出招
            Assert.Equal(deadCall != 2, Attacking(missed));
            Assert.Equal(held.SwingNumber, missed.SwingNumber);                       // 且出招次数相同:三个条件里只有一个成立
        }
    }

    [Fact]
    public void AMismatchOfTheSwingCountAloneIsEnoughToMakeTheSamplerFailLoudlyInBothDirections()
    {
        // 两边都在出招、出招次数不同:侦察会话与"没被放开的"那一边开局被眩晕 1740 毫秒(怪物出招 24 步、第 25 步收招、第 175 步再出招),
        // 到选定的那一步(第 178 步)正在放第 1 招;放开的那一边没被眩晕,早已出过第 1 招,此刻正在放第 2 招。两个方向各来一次(出招次数大的是被挂的、或是对照的)
        foreach (int freeCall in new[] { 1, 2 })                                      // 会话按"侦察、被挂状态的、对照的"三个顺序造;freeCall 是不被眩晕的那个
        {
            var made = new List<RoomCombatSession>();
            int calls = 0;
            StatusWorld world = World(JobCombatProfile.GunnerJob);
            Func<StatusSessionRequest, RoomCombatSession> make = world.Make;
            world.Make = request =>
            {
                RoomCombatSession s = make(request);
                made.Add(s);
                if (calls++ != freeCall)
                {
                    foreach (MonsterActor m in s.Monsters)
                    {
                        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(ActiveStatusEntry.Create(ActiveStatusKind.Stun, ActiveStatusFormulas.CertainProbability, 1, 1740), Table(), 0.0));
                    }
                }
                return s;
            };
            SampleFailed e = Assert.Throws<SampleFailed>(() => SampleInterrupt(world, ActiveStatusKind.Stun, 60));
            Assert.Contains("同种子的会话没有走到同一个出招时刻", e.Message);
            Assert.Equal(3, made.Count);
            MonsterActor held = made[1].Monsters[0];
            MonsterActor missed = made[2].Monsters[0];
            static bool Attacking(MonsterActor m) => m.IsAlive && !m.IsGone && m.Phase == MonsterPhase.Attack;
            Assert.True(Attacking(held));                                             // 前提:两边都在出招,只有出招次数不同(差一招,放开的那一边大)
            Assert.True(Attacking(missed));
            Assert.Equal(1, Math.Abs(held.SwingNumber - missed.SwingNumber));
            Assert.Equal(freeCall == 1, held.SwingNumber > missed.SwingNumber);
        }
    }

    // ------------------------------------------------------------------ 整套里的出招被打断那一组

    [Fact]
    public void TheInterruptGroupAddsFifteenChecksForEachKindAndNearDistanceAndOnlyWhenTheSampleIsThere()
    {
        // 近处全在出招距离之内:每个(种类、近处距离)一组 15 条 = 60 条;默认的合成世界总项数 247 在别处钉住,这里钉"这一组的增量"
        (GunnerShoot.Tally all, _) = Run(World(JobCombatProfile.GunnerJob));
        StatusWorld halfWorld = World(JobCombatProfile.GunnerJob);
        halfWorld.Near = new[] { 60, 300 };                                             // 300 像素那个取不到出招样本
        (GunnerShoot.Tally half, string halfOutput) = Run(halfWorld);
        Assert.True(half.Failures == 0, halfOutput);
        Assert.Equal(all.Checks - 30, half.Checks);                                    // 少了两个种类各一个距离的 15 条
        Assert.Contains("未取到出招样本 2 个:出招被打断只核对取到样本的", halfWorld.Notes);

        StatusWorld noneWorld = World(JobCombatProfile.GunnerJob);
        noneWorld.Near = new[] { 300, 340 };
        (GunnerShoot.Tally none, string noneOutput) = Run(noneWorld);
        Assert.True(none.Failures == 0, noneOutput);                                   // 没取到样本不是失败
        Assert.Equal(all.Checks - 60, none.Checks);
        Assert.Equal(1, noneWorld.Notes.Count(n => n.StartsWith("未取到出招样本", StringComparison.Ordinal)));
        Assert.Contains("未取到出招样本 4 个:出招被打断只核对取到样本的", noneWorld.Notes);
        Assert.Equal(187, none.Checks);                                                // 与 R4 之前的合成世界总项数相同(R4 只多了这一组)
    }

    [Fact]
    public void TheNoSampleNoteIsOnlyWrittenWhenSomeSampleIsMissing()
    {
        StatusWorld world = World(JobCombatProfile.GunnerJob);
        Run(world);
        Assert.DoesNotContain(world.Notes, n => n.Contains("未取到出招样本"));
    }

    [Fact]
    public void ASecondMonsterKindIsTriedWhenTheFirstNeverAttacksAndTheGroupStillRuns()
    {
        // 种类 0 的近处会话里怪物被挪到出招距离之外(不出招),种类 1 是正常的:只要有一个种类取得到样本,这一组就照常核对、不记"未取到"
        StatusWorld world = World(JobCombatProfile.GunnerJob, (request, call) => request.Kind == 0 && request.MonsterDx.Count == 1 && LateNear.Contains(request.MonsterDx[0])
            ? request with { MonsterDx = new[] { request.MonsterDx[0] + 300 } }
            : request);
        world.Near = LateNear;
        world.FlowKinds = 2;
        Assert.Null(SampleInterrupt(world, ActiveStatusKind.Stun, LateNear[0], 0));
        Assert.NotNull(SampleInterrupt(world, ActiveStatusKind.Stun, LateNear[0], 1));
        (GunnerShoot.Tally tally, string output) = Run(world);
        Assert.True(tally.Failures == 0, output);
        Assert.DoesNotContain(world.Notes, n => n.Contains("未取到出招样本"));
        Assert.Equal(247, tally.Checks);                                                // 取到样本的种类换了,判据的组数不变

        StatusWorld onlyFirst = World(JobCombatProfile.GunnerJob, (request, call) => request.Kind == 0 && request.MonsterDx.Count == 1 && LateNear.Contains(request.MonsterDx[0])
            ? request with { MonsterDx = new[] { request.MonsterDx[0] + 300 } }
            : request);
        onlyFirst.Near = LateNear;
        onlyFirst.FlowKinds = 1;                                                        // 只有种类 0 可试:取不到,记一条"未取到"
        (GunnerShoot.Tally single, string singleOutput) = Run(onlyFirst);
        Assert.True(single.Failures == 0, singleOutput);
        Assert.Contains("未取到出招样本 4 个:出招被打断只核对取到样本的", onlyFirst.Notes);
        Assert.Equal(187, single.Checks);
    }

    [Fact]
    public void AWorldWithAZeroFlowKindCountStillTriesTheFirstMonsterKind()
    {
        StatusWorld world = World(JobCombatProfile.GunnerJob);
        world.FlowKinds = 0;                                                            // Math.Max(1, …):至少试种类 0
        (GunnerShoot.Tally tally, _) = Run(world, full: true);
        Assert.DoesNotContain(world.Notes, n => n.Contains("未取到出招样本"));
        Assert.True(tally.Checks > 0);
    }

    [Fact]
    public void AWorldThatCannotBuildASessionReportsTheInterruptGroupAsMissingSamples()
    {
        StatusWorld world = World(JobCombatProfile.GunnerJob);
        world.Make = _ => null;
        (_, string output) = Run(world);
        Assert.Equal(4, Regex.Matches(output, "出招被打断 没有取到样本").Count);      // 两个种类 × 两个近处距离,各记一条(不抛异常、不静默通过)
    }

    // ------------------------------------------------------------------ 近处受控的采样只取挂状态时不在出招的

    [Fact]
    public void TheLateAttackerIsMidSwingWhenTheWarmUpEndsAndTheGuardWaitsForItToFinishWithBothTwinsInStep()
    {
        StatusWorld world = LateAttackerWorld(JobCombatProfile.GunnerJob, 380);
        foreach (ActiveStatusKind kind in BothKinds)
        {
            TwinRun unguarded = RunTwin(world, kind, new[] { LateNear[0] }, 0, ControlSteps + 2);
            Assert.Equal(MonsterPhase.Attack, unguarded.Held[0][0].Phase);              // 预热结束(第 40 步)怪物正在出招中途——这个世界就是为了造这一刻
            Assert.Equal(MonsterPhase.Attack, unguarded.Free[0][0].Phase);

            TwinRun guarded = RunTwin(world, kind, new[] { LateNear[0] }, 0, ControlSteps + 2, notAttacking: true);
            Assert.NotEqual(MonsterPhase.Attack, guarded.Held[0][0].Phase);             // 等它出完这一招才挂状态
            Assert.NotEqual(MonsterPhase.Attack, guarded.Free[0][0].Phase);             // 自由孪生一起往前走了同样的步数(两个会话仍是同一时刻)
            Assert.Equal(guarded.Free[0][0].PhaseMs, guarded.Held[0][0].PhaseMs);
            Assert.Equal(guarded.Free[0][0].AiClockMs, guarded.Held[0][0].AiClockMs);
        }
    }

    [Fact]
    public void WithoutTheGuardAMidSwingMonsterWouldMakeTheFrozenCheckRedAndWithTheGuardItIsGreen()
    {
        // R4:出招途中被控住的怪物受控的第一步就被打断(阶段变了)——"受控期间进度字段一个也不变"只对不在出招的采样成立,采样器要保证喂进来的是后者
        StatusWorld world = LateAttackerWorld(JobCombatProfile.GunnerJob, 380);
        foreach (ActiveStatusKind kind in BothKinds)
        {
            TwinRun unguarded = RunTwin(world, kind, new[] { LateNear[0] }, 0, ControlSteps + 2);
            Assert.Contains(CheckControlled(unguarded.Held[0], ControlSteps, "x"), c => !c.Ok);
            TwinRun guarded = RunTwin(world, kind, new[] { LateNear[0] }, 0, ControlSteps + 2, notAttacking: true);
            AllGreen(CheckControlled(guarded.Held[0], ControlSteps, "x"));
        }
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void TheWholeRunOnTheLateAttackerWorldStaysGreenWithTheSameNumberOfChecks(int job)
    {
        StatusWorld world = LateAttackerWorld(job, 380);
        (GunnerShoot.Tally tally, string output) = Run(world);
        Assert.True(tally.Failures == 0, output);                                       // 近处受控的采样经过"不在出招"的保护,出招被打断那一组也取得到(出招起点在第 39 步)
        Assert.Equal(247, tally.Checks);
        Assert.DoesNotContain(world.Notes, n => n.Contains("未取到出招样本"));
    }

    // ------------------------------------------------------------------ 等怪物走出出招(纯函数)

    [Fact]
    public void WaitingForAMonsterThatIsNotAttackingTakesNoStepsAndATwinStepCountsOneTickPerStep()
    {
        int ticks = 0;
        Assert.Equal(0, StepsUntilNotAttacking(() => false, () => ticks++, 600));
        Assert.Equal(0, ticks);                                                         // 一开始就不在出招:一步也不走

        ticks = 0;
        Assert.Equal(7, StepsUntilNotAttacking(() => ticks < 7, () => ticks++, 600));   // 出招 7 步:走 7 步,每步恰一次 tick
        Assert.Equal(7, ticks);
    }

    [Theory]
    [InlineData(23, 23, true)]          // 恰好走 cap 步之后不在出招:成功
    [InlineData(23, 22, false)]         // 差一步:采样失败
    [InlineData(23, 24, true)]
    [InlineData(1, 0, false)]           // cap 为 0 而它还在出招:失败
    [InlineData(0, 0, true)]            // 一开始就不在出招:cap 为 0 也成功
    public void TheWaitForTheMonsterToLeaveItsSwingGivesUpExactlyAfterTheCapAndOnlyThen(int attackingSteps, int cap, bool succeeds)
    {
        int ticks = 0;
        if (succeeds)
        {
            Assert.Equal(attackingSteps, StepsUntilNotAttacking(() => ticks < attackingSteps, () => ticks++, cap));
        }
        else
        {
            SampleFailed e = Assert.Throws<SampleFailed>(() => StepsUntilNotAttacking(() => ticks < attackingSteps, () => ticks++, cap));
            Assert.Contains("怪物一直在出招", e.Message);
            Assert.Equal(cap, ticks);                                                   // 数到 cap + 1 才失败:之前已经走了 cap 步
        }
    }
}
