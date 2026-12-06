using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 地面开枪链"特殊射击"的起手前提、取消闸门、打断与残留(神枪手线 M5c-1,<c>TownHero.BeginSpecialShot</c> / <c>CanBeginSkillFor</c> / <c>GroundShotSpecialActive</c>):
/// 什么状态下能起、起不了时什么都不动、特殊链里取消闸门整条关闭、外力打断后下一轮普通链与全新的一轮逐位相同。
/// 时间轴数字沿用 <see cref="GunnerSpecialChainTests"/> 的手算底稿(方案 5、40、60、1000、1000):特殊链(因子 1.0)起手后第 19 步进终结弹、第 23 步放行、第 39 步进换弹、第 61 步回站立;
/// 普通链(第 0 步按下攻击键起手):挥击 1 第 0 到 18 步、连发三发各十步(第 19、29、39 步进入,各自 4 步后放行)、第 49 步进挥击 2、第 99 步进终结弹(第 103 步放行)、第 119 步进换弹、第 141 步回站立。
/// </summary>
public class GunnerSpecialStateTests : IDisposable
{
    private readonly GunnerLookWorld _w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);

    public void Dispose()
    {
        _w.Dispose();
    }

    private static GroundShotPlan Plan()
    {
        return new GroundShotPlan(5, 40, 60, 1000, 1000);
    }

    private static SpecialShotPlan Special(double factor = 1.0, int? baseValue = null, bool endsStanding = false, int skill = SpecialChainRig.Skill)
    {
        return new SpecialShotPlan(skill, factor, baseValue, endsStanding);
    }

    private SpecialChainRig NewRig(bool facingLeft = false, bool attachGate = true, string attackChr = null, bool attachPlan = true)
    {
        return new SpecialChainRig(_w, Plan(), facingLeft, attachGate, attackChr, attachPlan);
    }

    /// <summary>一步的"形状"(去掉累计量):链所处的步、在走、特殊、计数器、缓冲、动作、帧、近战起算帧、动画文件。</summary>
    private static (GroundShotStep, bool, bool, int, int, HeroMotion, int, int, string) Shape(SpecialChainRig.Snap s)
    {
        return (s.Gs, s.Active, s.Special, s.Count, s.Buffer, s.Motion, s.Frame, s.StrikeFrom, s.File);
    }

    // ------------------------------------------------------------------ 起手时的转身

    [Theory]
    [InlineData(true, 1, false)]     // 朝左、按右:转右
    [InlineData(false, -1, true)]    // 朝右、按左:转左
    [InlineData(true, -1, true)]     // 同向:不变
    [InlineData(false, 1, false)]
    [InlineData(true, 0, true)]      // 没按方向键:保持
    [InlineData(false, 0, false)]
    public void StartingFromAFreeStateTurnsTowardsTheDirectionKeyAndOtherwiseKeepsTheFacing(bool startLeft, int dirX, bool expectLeft)
    {
        var rig = NewRig(facingLeft: startLeft);
        Assert.True(rig.Hero.BeginSpecialShot(Special(), dirX, 0));
        Assert.Equal(expectLeft, rig.Hero.FacingLeft);
        rig.Run(70);
        Assert.All(rig.Log, s => Assert.Equal(expectLeft, s.FacingLeft));      // 链里朝向锁定
    }

    // ------------------------------------------------------------------ 起手的状态:站立、行走、冲刺

    [Fact]
    public void StartingFromWalkingEndsTheWalkAndTheChainNeitherMovesNorTurnsTheHero()
    {
        var rig = NewRig();
        for (int i = 0; i < 5; i++)
        {
            rig.Step(dirX: 1);
        }
        Assert.Equal(HeroMotion.Move, rig.Hero.Motion);
        double x0 = rig.Hero.X;
        Assert.True(x0 > 500.0);                                                 // 走出去了一段

        Assert.True(rig.Hero.BeginSpecialShot(Special(), 1, 0));
        int s0 = rig.NextStep;
        for (int i = 0; i < 70; i++)
        {
            rig.Step(dirX: i < 35 ? -1 : 1);                                     // 链里一会儿按反方向、一会儿按同方向:既不走也不转
        }

        Assert.All(rig.Log.Skip(s0).Take(61), s => Assert.Equal((x0, false, HeroMotion.Attack), (s.X, s.FacingLeft, s.Motion)));
        Assert.Equal(s0 + 19, rig.FirstStepIn(GroundShotStep.Finisher));
        Assert.Equal(s0 + 61, rig.StandStep());
    }

    [Fact]
    public void StartingFromADashEndsTheDashAndRunsTheSameChain()
    {
        var rig = NewRig();
        rig.Step(deltaMs: 50, dirX: 1);
        rig.Step(deltaMs: 50);
        rig.Step(deltaMs: 50, dirX: 1);
        Assert.Equal(HeroMotion.Dash, rig.Hero.Motion);
        double x0 = rig.Hero.X;

        Assert.True(rig.Hero.BeginSpecialShot(Special(), 1, 0));
        Assert.Equal((HeroMotion.Attack, GroundShotStep.Swing2), (rig.Hero.Motion, rig.Hero.GroundShotStep));
        int s0 = rig.NextStep;
        for (int i = 0; i < 70; i++)
        {
            rig.Step(dirX: 1);
        }

        Assert.All(rig.Log.Skip(s0).Take(61), s => Assert.Equal(x0, s.X));        // 冲刺的惯性随链一起停了
        Assert.Equal(s0 + 19, rig.FirstStepIn(GroundShotStep.Finisher));
        Assert.Equal(new[] { s0 + 23 }, rig.ReleaseSteps());
        Assert.Equal(s0 + 61, rig.StandStep());
    }

    // ------------------------------------------------------------------ 在普通链里取消出来

    [Theory]
    [InlineData(GroundShotStep.Swing1, 3)]       // 起手后第 3 步:挥击 1 里(计数器 1,放行 0 次)
    [InlineData(GroundShotStep.Burst, 21)]       // 第 19 步进第一发,第 21 步:第一发连发里还没放(计数器 2,放行 0 次)
    [InlineData(GroundShotStep.Swing2, 52)]      // 第 49 步进挥击 2(计数器 5,放行 3 次)
    [InlineData(GroundShotStep.Finisher, 101)]   // 第 99 步进终结弹,第 101 步:还没放终结弹
    [InlineData(GroundShotStep.Reload, 122)]     // 第 119 步进换弹(放行 4 次)
    public void CancellingOutOfTheNormalChainReplacesItWithAFreshSpecialChain(GroundShotStep inStep, int atStep)
    {
        var rig = NewRig();
        rig.StartNormalChain();
        rig.Run(atStep, held: true);
        Assert.Equal(inStep, rig.Log[atStep].Gs);
        long releasesBefore = rig.Hero.GroundShotReleases;
        long swingBefore = rig.Hero.SwingNumber;
        int planAskedBefore = rig.PlanAsked;
        Assert.Equal(1, planAskedBefore);

        // 取消闸门(缺省全放行)被问到这个技能号一次;起手时方向键按反方向:链里取消出来不转身
        Assert.True(rig.Hero.BeginSpecialShot(Special(), -1, 0));
        Assert.Equal(new[] { SpecialChainRig.Skill }, rig.GateAsked);
        Assert.Equal(planAskedBefore + 1, rig.PlanAsked);                          // 特殊链也问玩法层要方案(与普通链起手一样一次)
        Assert.Equal((true, true, GroundShotStep.Swing2, 1, 0), (rig.Hero.GroundShotActive, rig.Hero.GroundShotSpecialActive, rig.Hero.GroundShotStep, rig.Hero.GroundShotCount, rig.Hero.GroundShotBuffered));
        Assert.Equal((HeroMotion.Attack, 2, false), (rig.Hero.Motion, rig.Hero.StrikeFirstFrame, rig.Hero.FacingLeft));
        Assert.Equal(swingBefore + 1, rig.Hero.SwingNumber);                       // 新开一击(挥击 2),旧链的挥击号不再用

        int s0 = rig.NextStep;
        rig.Run(70);                                                               // 之后不按键:特殊链自己走完

        // 特殊链的时间轴与站立起手一样(相对起手步),旧链在这一刻作废:除了这一发特殊的终结弹再没有任何放行
        Assert.Equal(s0 + 19, rig.FirstStepIn(GroundShotStep.Finisher, s0));
        Assert.Equal(new[] { s0 + 23 }, rig.ReleaseSteps().Where(r => r >= s0).ToArray());
        Assert.Equal(releasesBefore + 1, rig.Hero.GroundShotReleases);
        Assert.Equal((SpecialChainRig.Skill, GroundShotStep.Finisher, 2), (rig.Log[s0 + 23].ReleaseSkill, rig.Log[s0 + 23].ReleaseStep, rig.Log[s0 + 23].ReleaseNumber));
        Assert.Equal(s0 + 61, rig.StandStep());
        Assert.Equal(-1, rig.FirstStepIn(GroundShotStep.Swing1, s0));
        Assert.Equal(-1, rig.FirstStepIn(GroundShotStep.Burst, s0));
        Assert.All(rig.Log.Skip(s0), s => Assert.False(s.FacingLeft));
    }

    /// <summary>链里取消进特殊链:上一段链(普通链)存下的偏航与俯仰修正在起手这一刻作废,特殊链自己的第一次选择(进终结弹)之前读到的是 0;进终结弹时再存下选择的值。</summary>
    [Fact]
    public void CancellingIntoTheSpecialShotClearsTheStoredAimCorrectionsUntilItsOwnFirstSelection()
    {
        var rig = NewRig();
        rig.StanceYaw = 7;
        rig.StancePitch = -5;
        rig.StartNormalChain();
        rig.Held = true;
        for (int guard = 0; rig.Hero.GroundShotStep != GroundShotStep.Burst && guard < 200; guard++)
        {
            rig.Step();
        }
        Assert.Equal((GroundShotStep.Burst, 7, -5), (rig.Hero.GroundShotStep, rig.Hero.GroundShotAimYaw, rig.Hero.GroundShotAimPitch));      // 进连发时选姿势存下了两个修正

        Assert.True(rig.Hero.BeginSpecialShot(Special(), 0, 0));

        Assert.Equal((GroundShotStep.Swing2, 0, 0), (rig.Hero.GroundShotStep, rig.Hero.GroundShotAimYaw, rig.Hero.GroundShotAimPitch));    // 起手作废旧存值,挥击步不选
        rig.Held = false;
        for (int guard = 0; rig.Hero.GroundShotStep != GroundShotStep.Finisher && guard < 200; guard++)
        {
            rig.Step();
        }
        Assert.Equal((GroundShotStep.Finisher, 7, -5), (rig.Hero.GroundShotStep, rig.Hero.GroundShotAimYaw, rig.Hero.GroundShotAimPitch));   // 进终结弹的选择再存下新值
    }

    [Fact]
    public void CancellingOutOfABufferedNormalChainDropsTheBuffer()
    {
        var rig = NewRig();
        rig.StartNormalChain();
        rig.RunWithPresses(21, i => i == 20 || i == 21, held: false);             // 第一发连发(第 19 步进入)里按了两下,离 tB(第 29 步)还早:缓冲攒到 2
        Assert.Equal((GroundShotStep.Burst, 2), (rig.Hero.GroundShotStep, rig.Hero.GroundShotBuffered));

        Assert.True(rig.Hero.BeginSpecialShot(Special(), 0, 0));

        Assert.Equal(0, rig.Hero.GroundShotBuffered);
    }

    [Fact]
    public void TheRefusalByTheGateInTheNormalChainLeavesTheChainAndTheBufferAlone()
    {
        var rig = NewRig();
        rig.GateAnswer = _ => false;
        rig.StartNormalChain();
        rig.RunWithPresses(21, i => i == 10 || i == 12, held: true);
        var before = Shape(rig.Log[^1]);
        int planAsked = rig.PlanAsked;
        Assert.Equal((GroundShotStep.Burst, 2, 2), (before.Item1, before.Item4, before.Item5));

        Assert.False(rig.Hero.BeginSpecialShot(Special(), 0, 0));

        Assert.Equal(new[] { SpecialChainRig.Skill }, rig.GateAsked);              // 问了一次、被拒
        Assert.Equal(planAsked, rig.PlanAsked);                                    // 被拒就不再去问玩法层要方案
        Assert.Equal((GroundShotStep.Burst, 2, 2, false), (rig.Hero.GroundShotStep, rig.Hero.GroundShotCount, rig.Hero.GroundShotBuffered, rig.Hero.GroundShotSpecialActive));
        // 链接着照常走:第 23 步普通放行(没有技能号)
        rig.Run(10, held: true);
        Assert.Equal((1L, 0, GroundShotStep.Burst), (rig.Log[23].Releases, rig.Log[23].ReleaseSkill, rig.Log[23].ReleaseStep));
    }

    [Fact]
    public void TheGateIsAskedWithTheSpecialShotsOwnSkillNumber()
    {
        var rig = NewRig();
        rig.GateAnswer = id => id == 91;
        rig.StartNormalChain();
        rig.Run(21, held: true);

        Assert.False(rig.Hero.BeginSpecialShot(Special(skill: 92), 0, 0));
        Assert.True(rig.Hero.BeginSpecialShot(Special(skill: 91), 0, 0));

        Assert.Equal(new[] { 92, 91 }, rig.GateAsked);
        Assert.True(rig.Hero.GroundShotSpecialActive);
    }

    [Fact]
    public void WithoutAGateNothingCancelsOutOfTheNormalChain()
    {
        var rig = NewRig(attachGate: false);
        rig.StartNormalChain();
        rig.Run(21, held: true);

        Assert.False(rig.Hero.BeginSpecialShot(Special(), 0, 0));

        Assert.Equal((GroundShotStep.Burst, 2, false), (rig.Hero.GroundShotStep, rig.Hero.GroundShotCount, rig.Hero.GroundShotSpecialActive));
        Assert.Equal(1, rig.PlanAsked);
    }

    [Theory]
    [InlineData(GroundShotStep.Swing1, 3)]
    [InlineData(GroundShotStep.Burst, 21)]
    [InlineData(GroundShotStep.Swing2, 52)]
    [InlineData(GroundShotStep.Finisher, 101)]
    [InlineData(GroundShotStep.Reload, 122)]
    public void TheGateAlsoHasToAgreeAtEveryStepOfTheNormalChain(GroundShotStep inStep, int atStep)
    {
        var no = NewRig();
        no.GateAnswer = _ => false;
        no.StartNormalChain();
        no.Run(atStep, held: true);
        Assert.Equal(inStep, no.Log[atStep].Gs);
        Assert.False(no.Hero.BeginSpecialShot(Special(), 0, 0));

        var yes = NewRig();
        yes.StartNormalChain();
        yes.Run(atStep, held: true);
        Assert.Equal(inStep, yes.Log[atStep].Gs);
        Assert.True(yes.Hero.BeginSpecialShot(Special(), 0, 0));
    }

    // ------------------------------------------------------------------ 起不了:返回假、什么也不动、不去问玩法层要方案

    [Fact]
    public void WithoutAPlanSourceTheSpecialShotCannotStart()
    {
        var rig = NewRig(attachPlan: false);
        Assert.False(rig.Hero.BeginSpecialShot(Special(), 1, 0));
        Assert.Equal((HeroMotion.Rest, false, false, 0), (rig.Hero.Motion, rig.Hero.GroundShotActive, rig.Hero.GroundShotSpecialActive, rig.PlanAsked));
    }

    [Fact]
    public void ANullSpecialPlanCannotStartAndDoesNotAskForAPlanEither()
    {
        var rig = NewRig();
        Assert.False(rig.Hero.BeginSpecialShot(null, 1, 0));
        Assert.Equal((HeroMotion.Rest, false, 0, 0), (rig.Hero.Motion, rig.Hero.GroundShotActive, rig.PlanAsked, rig.GateAsked.Count));
    }

    [Fact]
    public void WhenThePlanSourceHasNoPlanTheSpecialShotCannotStartButTheDelegateWasAskedOnce()
    {
        var rig = NewRig();
        rig.Plan = null;
        Assert.False(rig.Hero.BeginSpecialShot(Special(), 1, 0));
        Assert.Equal((HeroMotion.Rest, false, false, 1), (rig.Hero.Motion, rig.Hero.GroundShotActive, rig.Hero.GroundShotSpecialActive, rig.PlanAsked));
        Assert.False(rig.Hero.FacingLeft);                                           // 没起成,转身也不算
    }

    [Theory]
    [InlineData(0, "burst-up")]
    [InlineData(1, "burst-down")]
    [InlineData(2, "finisher-up")]
    [InlineData(3, "finisher-down")]
    [InlineData(4, "reload")]
    public void AnUnreadableGroundMotionKeepsTheSpecialShotFromStartingAndTheDelegateIsNotAsked(int etcIndex, string name)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithoutGroundMotion(etcIndex), 2);
        var rig = new SpecialChainRig(w, Plan());
        Assert.Equal(new[] { name }, rig.Hero.MissingGroundShotMotions());

        Assert.False(rig.Hero.BeginSpecialShot(Special(), -1, 0));

        Assert.Equal((HeroMotion.Rest, false, 0, false), (rig.Hero.Motion, rig.Hero.GroundShotActive, rig.PlanAsked, rig.Hero.FacingLeft));
    }

    /// <summary>特殊链刚起手(还在挥击 2、近战判定起算帧是第 2 帧)就被打断(受击):链不算活了,命中起算帧回到 0,不带着特殊链的值。</summary>
    [Fact]
    public void TheStrikeStartFrameOfTheSpecialChainIsOnlyReportedWhileTheChainIsActive()
    {
        var rig = NewRig();
        Assert.True(rig.Hero.BeginSpecialShot(Special(), 0, 0));
        Assert.Equal((true, 2), (rig.Hero.GroundShotActive, rig.Hero.StrikeFirstFrame));

        Assert.True(rig.Hero.BeginHurt(100, 0, 100, false));

        Assert.Equal((false, 0), (rig.Hero.GroundShotActive, rig.Hero.StrikeFirstFrame));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void AHeroWithFewerThanTwoMeleeSegmentsCannotStartTheSpecialShot(int segments)
    {
        string chr = segments == 0 ? _w.Fx.NoAttackChrPath : _w.Fx.OneAttackChrPath;
        var rig = NewRig(attackChr: chr);

        Assert.False(rig.Hero.BeginSpecialShot(Special(), 1, 0));

        Assert.Equal((HeroMotion.Rest, false, 0), (rig.Hero.Motion, rig.Hero.GroundShotActive, rig.PlanAsked));
    }

    /// <summary>普攻多于两段(这里三段)的角色照样能放:闸门只要求"至少两段",挥击 2 取第二段;把条件写成"不等于两段"就会把它挡掉。</summary>
    [Fact]
    public void AHeroWithMoreThanTwoMeleeSegmentsStillStartsTheSpecialShotFromItsSecondSegment()
    {
        var rig = NewRig(attackChr: _w.Fx.ThreeAttackChrPath);
        Assert.Equal(3, rig.Hero.AttackCount);

        Assert.True(rig.Hero.BeginSpecialShot(Special(), 1, 0));

        Assert.Equal((HeroMotion.Attack, GroundShotStep.Swing2, true, 1), (rig.Hero.Motion, rig.Hero.GroundShotStep, rig.Hero.GroundShotSpecialActive, rig.PlanAsked));
    }

    /// <summary>每种"腾不出手"的状态:起手被拒、动作不变、不去问方案、取消闸门不被问。</summary>
    [Theory]
    [InlineData("jump")]
    [InlineData("hurt")]
    [InlineData("down")]
    [InlineData("melee")]
    [InlineData("dashattack")]
    public void AHeroThatCannotUseASkillCannotStartTheSpecialShotEitherAndNothingChanges(string state)
    {
        var rig = NewRig();
        switch (state)
        {
            case "jump":
                rig.Step(jump: true);
                break;
            case "hurt":
                Assert.True(rig.Hero.BeginHurt(100, 0, 100, false));
                break;
            case "down":
                Assert.True(rig.Hero.BeginDown());
                break;
            case "melee":
                rig.Plan = null;                                                   // 方案委托没有方案:攻击键走近战普攻
                rig.Step(attack: true);
                break;
            case "dashattack":
                rig.Step(deltaMs: 50, dirX: 1);
                rig.Step(deltaMs: 50);
                rig.Step(deltaMs: 50, dirX: 1);
                rig.Step(dirX: 1, attack: true);
                break;
        }
        HeroMotion motion = rig.Hero.Motion;
        int planAsked = rig.PlanAsked;
        Assert.NotEqual(HeroMotion.Rest, motion);
        rig.Plan = Plan();

        Assert.False(rig.Hero.BeginSpecialShot(Special(), -1, 0));

        Assert.Equal((motion, false, false, planAsked), (rig.Hero.Motion, rig.Hero.GroundShotActive, rig.Hero.GroundShotSpecialActive, rig.PlanAsked));
        Assert.Empty(rig.GateAsked);                                               // 不在开枪链里:闸门不被问
        Assert.False(rig.Hero.FacingLeft);
    }

    // ------------------------------------------------------------------ 特殊链里:取消闸门整条关闭

    [Theory]
    [InlineData(10, GroundShotStep.Swing2)]
    [InlineData(25, GroundShotStep.Finisher)]
    [InlineData(45, GroundShotStep.Reload)]
    public void InsideTheSpecialChainEverySkillIsRefusedAndTheGateIsNeverAsked(int atStep, GroundShotStep inStep)
    {
        var rig = NewRig();
        Assert.True(rig.Hero.BeginSpecialShot(Special(), 0, 0));
        rig.Run(atStep + 1);
        Assert.Equal(inStep, rig.Log[atStep].Gs);

        Assert.False(rig.Hero.CanBeginSkillFor(0));                                // 主角不校验技能号:零号也一样关
        foreach (int id in new[] { 1, SpecialChainRig.Skill, SpecialChainRig.OtherSkill, 5, 47, 1000 })
        {
            Assert.False(rig.Hero.CanBeginSkillFor(id));
            Assert.False(rig.Hero.BeginSpecialShot(Special(skill: id), 0, 0));
        }
        Assert.Empty(rig.GateAsked);                                               // 特殊链里闸门根本不被问(普通链里每次都问)
        Assert.Equal(1, rig.PlanAsked);                                            // 被拒的起手也不去问方案
        Assert.True(rig.Hero.GroundShotSpecialActive);
    }

    [Fact]
    public void ARefusedSkillInsideTheSpecialChainDoesNotDisturbItsTimelineAtAll()
    {
        var calm = NewRig();
        Assert.True(calm.Hero.BeginSpecialShot(Special(), 0, 0));
        calm.Run(70);

        var poked = NewRig();
        Assert.True(poked.Hero.BeginSpecialShot(Special(), 0, 0));
        for (int i = 0; i < 70; i++)
        {
            if (i <= 61)                                                           // 第 61 步走完才回站立:这一步开头链还在,之后腾得出手就起得来了
            {
                Assert.False(poked.Hero.BeginSpecialShot(Special(skill: SpecialChainRig.OtherSkill), 0, 0));
                Assert.False(poked.Hero.CanBeginSkillFor(SpecialChainRig.OtherSkill));
                Assert.False(poked.Hero.BeginSkillMotion(SpecialChainRig.OtherSkill, 0, 0.0, 0.0));
            }
            poked.Step();
        }

        Assert.Equal(calm.Log, poked.Log);
    }

    [Fact]
    public void TheNormalChainsGateStaysOpenForTheSameSkillWhereTheSpecialChainsIsClosed()
    {
        var normal = NewRig();
        normal.StartNormalChain();
        normal.Run(21, held: true);
        Assert.True(normal.Hero.CanBeginSkillFor(SpecialChainRig.OtherSkill));         // 普通链:闸门认就能放

        var special = NewRig();
        Assert.True(special.Hero.BeginSpecialShot(Special(), 0, 0));
        special.Run(21);
        Assert.False(special.Hero.CanBeginSkillFor(SpecialChainRig.OtherSkill));       // 特殊链:同一个闸门(同样的回答)也关了

        special.Run(50);                                                               // 链走完回站立:腾得出手,闸门回到"站立"的规则
        Assert.False(special.Hero.GroundShotActive);
        Assert.True(special.Hero.CanBeginSkillFor(SpecialChainRig.OtherSkill));
    }

    // ------------------------------------------------------------------ 被外力打断

    [Theory]
    [InlineData("hurt")]
    [InlineData("down")]
    [InlineData("place-rest")]
    [InlineData("place-attack")]
    [InlineData("place-melee")]
    public void AnInterruptDropsTheSpecialChainAtOnceAndNoBulletComesAfterwards(string how)
    {
        var rig = NewRig();
        Assert.True(rig.Hero.BeginSpecialShot(Special(), 0, 0));
        rig.Run(10);
        Assert.True(rig.Hero.GroundShotSpecialActive);
        switch (how)
        {
            case "hurt":
                Assert.True(rig.Hero.BeginHurt(100, 0, 100, false));
                break;
            case "down":
                Assert.True(rig.Hero.BeginDown());
                break;
            case "place-rest":
                rig.Hero.Place(300, 100, false, HeroMotion.Rest, 0);
                break;
            case "place-attack":
                rig.Hero.Place(300, 60, false, HeroMotion.Attack, 0);
                break;
            case "place-melee":
                rig.Hero.PlaceAttack(300, 60, true, 1, 0);
                break;
        }

        Assert.False(rig.Hero.GroundShotActive);
        Assert.False(rig.Hero.GroundShotSpecialActive);
        Assert.Equal(0, rig.Hero.GroundShotBuffered);
        long releases = rig.Hero.GroundShotReleases;
        rig.Run(90);                                                                // 放行本该在第 23 步;被打断以后一直没有
        Assert.Equal(releases, rig.Hero.GroundShotReleases);
        Assert.Equal(0L, rig.Hero.GroundShotReleases);
        Assert.False(rig.Hero.GroundShotSpecialActive);
    }

    [Fact]
    public void ASpecialChainInterruptedByAHitDoesNotLeakItsPlanIntoTheNextNormalChain()
    {
        // 特殊链(因子 2.0、底数 150、收尾站立)被打断,键还按着:受击结束后起的是一轮全新的普通链——不是特殊链、挥击与终结弹步都是普通的长度、有换弹。
        // 受击在一步中间结束,新一轮的第一步只走了一部分时间,所以起手步到各事件的步数差可能差一步;各事件之间的步数差与起手时刻无关,是手算的 50、20、22。
        var rig = NewRig();
        Assert.True(rig.Hero.BeginSpecialShot(Special(2.0, 150, true, 91), 0, 0));
        rig.Run(10);
        Assert.True(rig.Hero.BeginHurt(100, 0, 100, false));
        rig.Run(40, held: true);
        int r = rig.Log.Skip(10).First(s => s.Active).Step;                        // 受击结束后键按着起新一轮的步号
        Assert.Equal((GroundShotStep.Swing1, false, 1), (rig.Log[r].Gs, rig.Log[r].Special, rig.Log[r].Count));
        rig.Run(160, held: true);

        Assert.All(rig.Log.Skip(r).Take(142), s => Assert.False(s.Special));
        Assert.All(rig.Log.Skip(r).Take(142), s => Assert.Equal(0, s.StrikeFrom));
        int swing2 = rig.FirstStepIn(GroundShotStep.Swing2, r);
        int finisher = rig.FirstStepIn(GroundShotStep.Finisher, r);
        int reload = rig.FirstStepIn(GroundShotStep.Reload, r);
        int stand = rig.Log.Skip(reload).First(s => !s.Active).Step;
        Assert.InRange(swing2 - r, 49, 50);
        Assert.Equal(50, finisher - swing2);                                       // 挥击 2 是普通的 500 毫秒(因子 2.0 没有残留:否则只有 25 步)
        Assert.Equal(20, reload - finisher);                                       // 终结弹步 200 毫秒,然后进换弹(底数 150 与"收尾站立"没有残留:否则是 25 步、没有换弹)
        Assert.Equal(22, stand - reload);
        int firstNormalRelease = rig.ReleaseSteps().First(step => step >= r);
        Assert.Equal((0, GroundShotStep.Burst), (rig.Log[firstNormalRelease].ReleaseSkill, rig.Log[firstNormalRelease].ReleaseStep));
    }

    [Fact]
    public void ASpecialChainStartedAfterAnInterruptedOneRunsTheSameTimelineAsAFreshOne()
    {
        var rig = NewRig();
        Assert.True(rig.Hero.BeginSpecialShot(Special(2.0, 150, true, 91), 0, 0));
        rig.Run(10);
        Assert.True(rig.Hero.BeginDown());
        rig.Hero.EndDown();
        rig.Run(5);
        Assert.Equal(HeroMotion.Rest, rig.Hero.Motion);

        Assert.True(rig.Hero.BeginSpecialShot(Special(), 0, 0));                  // 因子 1.0、没有底数、进换弹
        int s0 = rig.NextStep;
        rig.Run(70);

        Assert.Equal(s0 + 19, rig.FirstStepIn(GroundShotStep.Finisher, s0));
        Assert.Equal(new[] { s0 + 23 }, rig.ReleaseSteps());
        Assert.Equal(s0 + 39, rig.FirstStepIn(GroundShotStep.Reload, s0));
        Assert.Equal(s0 + 61, rig.Log.Skip(s0).First(s => !s.Active).Step);
    }

    // ------------------------------------------------------------------ 特殊链之后:键、缓冲、跳跃键、下一轮普通链

    [Fact]
    public void PressesDuringTheSpecialChainBufferUpButNeverChangeItAndAreDroppedWhenItEnds()
    {
        var calm = NewRig();
        Assert.True(calm.Hero.BeginSpecialShot(Special(), 0, 0));
        calm.Run(70);

        var rig = NewRig();
        Assert.True(rig.Hero.BeginSpecialShot(Special(), 0, 0));
        rig.RunWithPresses(70, i => i == 5 || i == 6 || i == 25 || i == 45, held: false);

        Assert.Equal(1, rig.Log[5].Buffer);                                         // 缓冲照常数(不起作用)
        Assert.Equal(2, rig.Log[6].Buffer);
        Assert.Equal(4, rig.Log[45].Buffer);
        Assert.Equal(0, rig.Log[61].Buffer);                                        // 回站立时清掉
        Assert.Equal(calm.Log.Select(s => (s.Gs, s.Active, s.Releases, s.Count)), rig.Log.Select(s => (s.Gs, s.Active, s.Releases, s.Count)));
        Assert.Equal(new[] { 23 }, rig.ReleaseSteps());
        Assert.All(rig.Log.Skip(61), s => Assert.False(s.Active));                  // 回站立之后缓冲里的按键没有起新一轮
    }

    [Fact]
    public void AJumpPressDuringTheSpecialChainDoesNotJumpAndDoesNotChangeTheTimeline()
    {
        var calm = NewRig();
        Assert.True(calm.Hero.BeginSpecialShot(Special(), 0, 0));
        calm.Run(70);

        var rig = NewRig();
        Assert.True(rig.Hero.BeginSpecialShot(Special(), 0, 0));
        for (int i = 0; i < 70; i++)
        {
            rig.Step(jump: i <= 61 && i % 7 == 3);                                // 链走完(第 61 步)之后不再按:站立时按跳跃当然会跳
        }

        Assert.Equal(calm.Log.Select(Shape), rig.Log.Select(Shape));
        Assert.Equal(calm.Log.Select(s => s.Releases), rig.Log.Select(s => s.Releases));
    }

    [Fact]
    public void WithTheKeyHeldTheChainAfterASpecialChainIsAFreshNormalChainBitIdenticalToTheFirstOne()
    {
        var fresh = NewRig();
        fresh.StartNormalChain();
        fresh.Run(150, held: true);

        var rig = NewRig();
        Assert.True(rig.Hero.BeginSpecialShot(Special(1.5, 150, false, 91), 0, 0));
        rig.Run(62);                                                               // 特殊链走完(含换弹)回站立
        long releasesBase = rig.Hero.GroundShotReleases;
        long swingBase = rig.Hero.SwingNumber;
        Assert.Equal((1L, 1L), (releasesBase, swingBase));
        int r = rig.NextStep;
        rig.StartNormalChain();
        rig.Run(150, held: true);

        var a = fresh.Log.Take(151).ToArray();
        var b = rig.Log.Skip(r).Take(151).ToArray();
        Assert.Equal(a.Select(Shape), b.Select(Shape));
        Assert.Equal(a.Select(s => s.Releases), b.Select(s => s.Releases - releasesBase));
        Assert.Equal(a.Select(s => s.Swing), b.Select(s => s.Swing - swingBase));
        // 放行快照:每次普通放行都不带技能号;只有在第一次普通放行之前,快照里还是上一轮特殊链的技能号
        Assert.Equal(a.Select(s => s.Releases == 0 ? -1 : s.ReleaseSkill), b.Select(s => s.Releases - releasesBase == 0 ? -1 : s.ReleaseSkill));
        Assert.Equal(new[] { 91 }, b.Where(s => s.Releases - releasesBase == 0).Select(s => s.ReleaseSkill).Distinct().ToArray());
    }

    [Fact]
    public void ASpecialChainCanStartTheStepAfterTheLastOneEndedAndRunsTheSameTimeline()
    {
        var rig = NewRig();
        Assert.True(rig.Hero.BeginSpecialShot(Special(), 0, 0));
        rig.Run(62);
        Assert.Equal(61, rig.StandStep());

        Assert.True(rig.Hero.BeginSpecialShot(Special(), 0, 0));
        int s0 = rig.NextStep;
        rig.Run(70);

        Assert.Equal(s0 + 19, rig.FirstStepIn(GroundShotStep.Finisher, s0));
        Assert.Equal(new[] { 23, s0 + 23 }, rig.ReleaseSteps());
        Assert.Equal(2L, rig.Hero.GroundShotReleases);
    }
}
