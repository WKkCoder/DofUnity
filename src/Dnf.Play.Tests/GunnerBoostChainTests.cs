using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 地面开枪链的"挥击变速"(神枪手线 M5c-1,S47;<c>TownHero.BeginBoostedShot</c>,规则来自研究线 N-8b):起一轮从挥击 1 起手的<b>普通链</b>,
/// 两次挥击(挥击 1、挥击 2)的动画速度 = 方案挥击速度千分 + 技能的加项(<c>GroundShotPlan.SwingPermilleWith</c>),连发、终结弹、换弹的速度不变,链结束即失效;
/// 不是特殊链:取消闸门照普通链的规矩继续问,放行快照里的特殊技能号恒为 0。
/// <para>
/// 手算的底稿(方案 5、40、60、1000、1000:tA = 40、tB = 100,普通终结弹尾巴 tEnd = 200 毫秒;世界里挥击 1 三帧到 200 毫秒、挥击 2 七帧到 500 毫秒、换弹 220 毫秒;
/// 每步 10 毫秒;<c>BeginBoostedShot</c> 起手那一步不耗时间,时间由接着的第 0 步走起):
/// 普通速度(加项 0):挥击 1 = 200 毫秒,第 19 步进连发;连发(三发,每发 100 毫秒)共 300 毫秒,第 49 步进挥击 2;挥击 2 = 500 毫秒,第 99 步进终结弹;终结弹 200 毫秒,第 119 步进换弹;
/// 换弹 220 毫秒,第 141 步回站立。挥击速度 s = (1000 + 加项) ÷ 1000 时,挥击 1 = 200 ÷ s、挥击 2 = 500 ÷ s,其余时长一毫秒不变;某事件的绝对时刻 T(毫秒)落在第 ⌈T ÷ 10⌉ − 1 步。
/// 例:加项 1000(s = 2.0):进连发 100 毫秒 → 第 9 步;进挥击 2 = 100 + 300 = 400 → 第 39 步;进终结弹 = 400 + 250 = 650 → 第 64 步;进换弹 850 → 第 84 步;回站立 1070 → 第 106 步。
/// 加项 500(1.5):133.33 → 13;433.33 → 43;766.67 → 76;966.67 → 96;1186.67 → 118。加项 250(1.25):160 → 15;460 → 45;860 → 85;1060 → 105;1280 → 127。
/// 加项 300(1.3):153.85 → 15;453.85 → 45;838.46 → 83;1038.46 → 103;1258.46 → 125。加项 −500(0.5):400 → 39;700 → 69;1700 → 169;1900 → 189;2120 → 211。
/// 连发的三发各在进连发后 40、140、240 毫秒(第 +4、+14、+24 步)放行;终结弹在进终结弹后 40 毫秒(第 +4 步)放行。
/// </para>
/// </summary>
public class GunnerBoostChainTests : IDisposable
{
    private readonly GunnerLookWorld _w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);

    public void Dispose()
    {
        _w.Dispose();
    }

    private static GroundShotPlan Plan(int swing = 1000)
    {
        return new GroundShotPlan(5, 40, 60, swing, 1000);
    }

    private static SpecialShotPlan Special(int skill = SpecialChainRig.OtherSkill)
    {
        return new SpecialShotPlan(skill, 1.0, null, false);
    }

    private SpecialChainRig NewRig(int swing = 1000, bool facingLeft = false, bool attachGate = true, string attackChr = null, bool attachPlan = true)
    {
        return new SpecialChainRig(_w, Plan(swing), facingLeft, attachGate, attackChr, attachPlan);
    }

    /// <summary>站立起手一轮挥击变速链(键按着),返回台子(还没走任何一步)。</summary>
    private SpecialChainRig Boosted(int add, int swing = 1000, int dirX = 0, bool facingLeft = false)
    {
        SpecialChainRig rig = NewRig(swing, facingLeft);
        Assert.True(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, add, dirX, 0));
        rig.Held = true;
        return rig;
    }

    /// <summary>一步的"形状"(去掉累计量与步号):链所处的步、在走、特殊、计数器、缓冲、动作、帧、近战起算帧、动画文件。</summary>
    private static (GroundShotStep, bool, bool, int, int, HeroMotion, int, int, string) Shape(SpecialChainRig.Snap s)
    {
        return (s.Gs, s.Active, s.Special, s.Count, s.Buffer, s.Motion, s.Frame, s.StrikeFrom, s.File);
    }

    // ------------------------------------------------------------------ 起手的形状

    [Fact]
    public void TheBoostedChainStartsAtSwingOneAsAnOrdinaryNotSpecialChainWithoutSpendingTime()
    {
        var rig = NewRig();
        Assert.True(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, 300, 0, 0));

        // 起手这一刻(还没走任何一步):已经在挥击 1、计数器 1、不是特殊链、近战判定从第 0 帧起算、新开一击、没有放行、缓冲 0
        Assert.Equal((true, false, GroundShotStep.Swing1, 1), (rig.Hero.GroundShotActive, rig.Hero.GroundShotSpecialActive, rig.Hero.GroundShotStep, rig.Hero.GroundShotCount));
        Assert.Equal((HeroMotion.Attack, 0, 0L, 0), (rig.Hero.Motion, rig.Hero.StrikeFirstFrame, rig.Hero.GroundShotReleases, rig.Hero.GroundShotBuffered));
        Assert.Equal((1L, 0, 0), (rig.Hero.SwingNumber, rig.Hero.AttackStage, rig.Hero.GroundShotReleaseSpecialSkillId));
        Assert.Equal(1, rig.PlanAsked);                                          // 与普通链起手一样,问玩法层要一次方案
        Assert.Empty(rig.GateAsked);                                             // 站立起手:闸门不被问
    }

    /// <summary>
    /// 特殊链(因子 2.0、底数 150、收尾站立)被打断(受击;受击不走 GroundShotAbort,特殊方案还留在字段里),受击结束后起一轮挥击变速:
    /// 起手时的 GroundShotAbort 负责把残留的特殊方案清掉——这一轮是普通链,不是特殊链,放行记录不带技能号,终结弹步后有换弹("收尾站立"没有残留)。
    /// </summary>
    [Fact]
    public void ASpecialChainInterruptedByAHitDoesNotLeakItsPlanIntoTheNextBoostedChain()
    {
        var rig = NewRig();
        Assert.True(rig.Hero.BeginSpecialShot(new SpecialShotPlan(SpecialChainRig.OtherSkill, 2.0, 150, true), 0, 0));
        rig.Run(10);
        Assert.True(rig.Hero.GroundShotSpecialActive);
        Assert.True(rig.Hero.BeginHurt(100, 0, 100, false));
        rig.Run(40);
        Assert.Equal((HeroMotion.Rest, false), (rig.Hero.Motion, rig.Hero.GroundShotActive));

        Assert.True(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, 300, 0, 0));
        int s0 = rig.NextStep;

        Assert.Equal((true, false, GroundShotStep.Swing1), (rig.Hero.GroundShotActive, rig.Hero.GroundShotSpecialActive, rig.Hero.GroundShotStep));
        rig.Run(300, held: true);
        Assert.All(rig.Log.Skip(s0), s => Assert.False(s.Special));
        Assert.All(rig.Log.Skip(s0), s => Assert.Equal(0, s.ReleaseSkill));
        Assert.True(rig.FirstStepIn(GroundShotStep.Reload, s0) > s0);
    }

    [Fact]
    public void TheBoostedChainIsNeverASpecialChainAndNoReleaseCarriesASkillNumber()
    {
        var rig = Boosted(1000);
        rig.Run(300, held: true);

        Assert.All(rig.Log, s => Assert.False(s.Special));
        Assert.All(rig.Log, s => Assert.Equal(0, s.ReleaseSkill));
        Assert.All(rig.Log, s => Assert.Equal(0, s.StrikeFrom));                  // 近战判定从第 0 帧起算(只有特殊链的挥击 2 从第 2 帧起)
        Assert.True(rig.ReleaseSteps().Count >= 8);                               // 两轮的连发与终结弹都放行过
        Assert.Equal(0, rig.Hero.GroundShotReleaseSpecialSkillId);
    }

    // ------------------------------------------------------------------ 时间轴:只有两次挥击变速,其后一律刚性平移

    [Theory]
    [InlineData(0, 19, 49, 99, 119, 141)]
    [InlineData(1000, 9, 39, 64, 84, 106)]
    [InlineData(500, 13, 43, 76, 96, 118)]
    [InlineData(250, 15, 45, 85, 105, 127)]
    [InlineData(300, 15, 45, 83, 103, 125)]
    [InlineData(-500, 39, 69, 169, 189, 211)]
    public void OnlyTheTwoSwingStepsChangeSpeedAndEveryStepAfterThemMovesRigidly(int add, int burst, int swing2, int finisher, int reload, int stand)
    {
        var rig = Boosted(add);
        rig.Run(300, held: true);

        Assert.Equal(0, rig.FirstStepIn(GroundShotStep.Swing1));
        Assert.Equal(burst, rig.FirstStepIn(GroundShotStep.Burst));
        Assert.Equal(swing2, rig.FirstStepIn(GroundShotStep.Swing2));
        Assert.Equal(finisher, rig.FirstStepIn(GroundShotStep.Finisher));
        Assert.Equal(reload, rig.FirstStepIn(GroundShotStep.Reload));
        Assert.Equal(stand, rig.StandStep());
        // 每一步的前一步还在上一步里(换步恰在这些步号)
        Assert.Equal(GroundShotStep.Swing1, rig.Log[burst - 1].Gs);
        Assert.Equal(GroundShotStep.Burst, rig.Log[swing2 - 1].Gs);
        Assert.Equal(GroundShotStep.Swing2, rig.Log[finisher - 1].Gs);
        Assert.Equal(GroundShotStep.Finisher, rig.Log[reload - 1].Gs);
        Assert.Equal(GroundShotStep.Reload, rig.Log[stand - 1].Gs);
        // 连发、终结弹、换弹的长度与放行时刻不随加项变:三发各在进连发后第 4、14、24 步,终结弹在进终结弹后第 4 步;连发 30 步、终结弹 20 步、换弹 22 步
        Assert.Equal(new[] { burst + 4, burst + 14, burst + 24, finisher + 4 }, rig.ReleaseSteps().Take(4).ToArray());
        Assert.Equal(30, swing2 - burst);
        Assert.Equal(20, reload - finisher);
        Assert.Equal(22, stand - reload);
        // 计数器:挥击 1 是 1,三发连发 2、3、4,挥击 2 是 5,终结弹 6,换弹 7
        Assert.Equal(new[] { 1, 2, 5, 6, 7 }, new[] { rig.Log[burst - 1].Count, rig.Log[burst].Count, rig.Log[swing2].Count, rig.Log[finisher].Count, rig.Log[reload].Count });
    }

    [Fact]
    public void TheSwingAnimationFramesAdvanceAtTheBoostedSpeedAndTheBurstAfterThemAtTheOrdinaryOne()
    {
        // 加项 1000(速度 2.0):挥击 1 第 k 步结束时动画在 20 × (k + 1) 毫秒:帧 1 从 100 毫秒起(第 4 步),第 9 步结束时到 200 毫秒换步
        var rig = Boosted(1000);
        rig.Run(300, held: true);
        Assert.Equal(new[] { 0, 0, 0, 0, 1, 1, 1, 1, 1 }, rig.Log.Take(9).Select(s => s.Frame).ToArray());
        Assert.All(rig.Log.Take(9), s => Assert.Equal(GroundShotStep.Swing1, s.Gs));
        // 挥击 2 从第 39 步起,第 39 + j 步动画在 20 × j 毫秒(第 39 步刚进来是 0):帧 0 是 [0, 100)(j = 0 到 4)、帧 1 是 [100, 300)(j = 5 到 14)、帧 2 是 [300, 350)(j = 15 到 17)、
        // 帧 3 是 [350, 400)(j = 18、19)、帧 4 是 [400, 450)(j = 20 到 22)、帧 5 是 [450, 500)(j = 23、24);j = 25(第 64 步)到 500 毫秒进终结弹
        int[] expected = { 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 3, 3, 4, 4, 4, 5, 5 };
        Assert.Equal(expected, rig.Log.Skip(39).Take(25).Select(s => s.Frame).ToArray());
        Assert.All(rig.Log.Skip(39).Take(25), s => Assert.Equal((GroundShotStep.Swing2, "attack2.ani"), (s.Gs, s.File)));
        Assert.Equal(GroundShotStep.Finisher, rig.Log[64].Gs);
    }

    [Fact]
    public void ASlowedSwingPlaysTheFramesAtHalfSpeed()
    {
        // 加项 −500(速度 0.5):第 k 步结束时动画在 5 × (k + 1) 毫秒:帧 1 从 100 毫秒起 = 第 19 步
        var rig = Boosted(-500);
        rig.Run(60, held: true);
        Assert.Equal(0, rig.Log[18].Frame);
        Assert.Equal(1, rig.Log[19].Frame);
        Assert.Equal(1, rig.Log[38].Frame);
        Assert.Equal(GroundShotStep.Burst, rig.Log[39].Gs);
    }

    [Fact]
    public void AnAddOfZeroIsBitIdenticalToTheOrdinaryChain()
    {
        var normal = NewRig();
        normal.StartNormalChain();
        normal.Run(299, held: true);

        var rig = Boosted(0);
        rig.Run(300, held: true);

        Assert.Equal(normal.Log, rig.Log);
    }

    [Theory]
    [InlineData(1000, 0, 19)]
    [InlineData(1500, 500, 9)]       // 加在方案速度上:1500 + 500 = 2000 → 100 毫秒(把加项当成新速度会是 500 → 第 39 步)
    [InlineData(2000, 500, 7)]       // 2500 → 80 毫秒:第 7 步
    [InlineData(500, 500, 19)]       // 500 + 500 = 1000 → 第 19 步
    [InlineData(2000, -500, 13)]     // 1500 → 133.3 毫秒:第 13 步
    [InlineData(1000, 2000, 6)]      // 3000 → 66.7 毫秒:第 6 步
    [InlineData(3000, -2000, 19)]    // 3000 − 2000 = 1000 → 第 19 步(减号写成加号会是 5000 → 第 3 步)
    public void TheAddGoesOnTopOfThePlanSwingSpeedAndNotInsteadOfIt(int planSwing, int add, int burstStep)
    {
        var rig = Boosted(add, swing: planSwing);
        rig.Run(60, held: true);

        Assert.Equal(burstStep, rig.FirstStepIn(GroundShotStep.Burst));
        Assert.Equal(GroundShotStep.Swing1, rig.Log[burstStep - 1].Gs);
    }

    [Theory]
    [InlineData(-1000)]
    [InlineData(-1001)]
    [InlineData(-5000)]
    [InlineData(int.MinValue)]
    public void ASwingSpeedAtOrBelowZeroIsClampedToTheSlowestSpeedAndTheChainSimplyNeverFinishesTheSwing(int add)
    {
        // 1000 + 加项 ≤ 0:速度夹到 1 千分(0.001),挥击 1 要 20 万毫秒:不除零、不抛、不倒着播;链原地停在挥击 1 第 0 帧
        var rig = Boosted(add);
        rig.Run(300, held: true);

        Assert.All(rig.Log, s => Assert.Equal((GroundShotStep.Swing1, true, 1, 0), (s.Gs, s.Active, s.Count, s.Frame)));
        Assert.Empty(rig.ReleaseSteps());
    }

    // ------------------------------------------------------------------ 链结束即失效:下一轮普攻回到方案速度;重放与取消不叠加

    [Fact]
    public void WhenTheBoostedChainEndsTheNextOrdinaryChainIsBackAtThePlanSpeed()
    {
        // 加项 1000 的这一轮第 106 步回站立;键一直按着,第 107 步起一轮全新的普通链(方案速度:挥击 1 = 200 毫秒,第 107 + 19 步进连发,第 107 + 23 步放行第一发),
        // 与基线(没有任何加项的普通链:第 23、33、43 步放三发,第 103 步放终结弹)相比整体平移 107 步
        var rig = Boosted(1000);
        rig.Run(300, held: true);

        Assert.Equal(106, rig.StandStep());
        Assert.Equal(new[] { 13, 23, 33, 68, 130, 140, 150, 210 }, rig.ReleaseSteps().Take(8).ToArray());
        Assert.Equal(126, rig.FirstStepIn(GroundShotStep.Burst, 107));
        Assert.Equal(156, rig.FirstStepIn(GroundShotStep.Swing2, 107));
        Assert.Equal(206, rig.FirstStepIn(GroundShotStep.Finisher, 107));
        // 第二轮每一步的形状与基线普通链第一轮逐步一致(平移 107 步)
        var normal = NewRig();
        normal.StartNormalChain();
        normal.Run(140, held: true);
        Assert.Equal(normal.Log.Take(141).Select(Shape), rig.Log.Skip(107).Take(141).Select(Shape));
    }

    [Fact]
    public void ABoostedChainCutShortByAHitLeavesNothingBehindForTheNextOrdinaryChain()
    {
        var rig = Boosted(1000);
        rig.Run(30, held: true);
        Assert.True(rig.Hero.BeginHurt(100, 0, 100, false));
        Assert.False(rig.Hero.GroundShotActive);
        rig.Run(60, held: true);
        int r = rig.Log.Skip(30).First(s => s.Active).Step;                         // 受击结束后键按着起新一轮普通链
        Assert.Equal((GroundShotStep.Swing1, false, 1), (rig.Log[r].Gs, rig.Log[r].Special, rig.Log[r].Count));
        rig.Run(200, held: true);

        // 新一轮是普通速度:挥击 1 = 200 毫秒(受击在一步中间结束,起手步到各事件的步数差可能差一步:19 或 20),连发 300 毫秒(30 步)
        int burst = rig.FirstStepIn(GroundShotStep.Burst, r);
        Assert.InRange(burst - r, 19, 20);
        Assert.Equal(30, rig.FirstStepIn(GroundShotStep.Swing2, r) - burst);
        Assert.Equal(50, rig.FirstStepIn(GroundShotStep.Finisher, r) - rig.FirstStepIn(GroundShotStep.Swing2, r));
    }

    [Fact]
    public void StartingTheBoostAgainInsideTheBoostedChainRestartsItWithTheNewAddAndNeverStacks()
    {
        var rig = Boosted(1000);
        rig.Run(6, held: true);                                                      // 第 0 到 5 步,在挥击 1 里
        Assert.Equal(GroundShotStep.Swing1, rig.Log[5].Gs);

        Assert.True(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, 500, 0, 0));
        Assert.Equal((GroundShotStep.Swing1, 1, 0), (rig.Hero.GroundShotStep, rig.Hero.GroundShotCount, rig.Hero.GroundShotBuffered));
        Assert.Equal(new[] { SpecialChainRig.Skill }, rig.GateAsked);                // 在普通链里:闸门被问一次(无条件取消照放行)
        rig.Run(200, held: true);

        // 新的一轮从第 6 步起:加项 500 → 挥击 1 = 133.33 毫秒 → 第 6 + 13 步进连发(叠加 1000 + 500 会是 2500:第 6 + 7 步;沿用 1000 会是第 6 + 9 步)
        Assert.Equal(19, rig.FirstStepIn(GroundShotStep.Burst, 6));
        Assert.Equal(49, rig.FirstStepIn(GroundShotStep.Swing2, 6));
        Assert.Equal(82, rig.FirstStepIn(GroundShotStep.Finisher, 6));
        // 旧的一轮在这一刻作废:没有任何来自旧链的放行(旧链第 13 步本该放第一发)
        Assert.Equal(new[] { 23, 33, 43, 86 }, rig.ReleaseSteps().Take(4).ToArray());
    }

    // ------------------------------------------------------------------ 取消闸门:普通链的规矩

    [Theory]
    [InlineData(GroundShotStep.Swing1, 3)]
    [InlineData(GroundShotStep.Burst, 21)]
    [InlineData(GroundShotStep.Swing2, 52)]
    [InlineData(GroundShotStep.Finisher, 101)]
    [InlineData(GroundShotStep.Reload, 122)]
    public void CancellingOutOfTheOrdinaryChainStartsAFreshBoostedChainFromSwingOne(GroundShotStep inStep, int atStep)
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
        Assert.True(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, 1000, -1, 0));
        Assert.Equal(new[] { SpecialChainRig.Skill }, rig.GateAsked);
        Assert.Equal(planAskedBefore + 1, rig.PlanAsked);
        Assert.Equal((true, false, GroundShotStep.Swing1, 1, 0), (rig.Hero.GroundShotActive, rig.Hero.GroundShotSpecialActive, rig.Hero.GroundShotStep, rig.Hero.GroundShotCount, rig.Hero.GroundShotBuffered));
        Assert.Equal((HeroMotion.Attack, 0, false), (rig.Hero.Motion, rig.Hero.StrikeFirstFrame, rig.Hero.FacingLeft));
        Assert.Equal(swingBefore + 1, rig.Hero.SwingNumber);                          // 新开一击(挥击 1)

        int s0 = rig.NextStep;
        rig.Run(160, held: true);

        // 新的一轮是全新的加速链(与站立起手逐步相同,平移 s0 步):连发第 9 步、挥击 2 第 39 步、终结弹第 64 步;旧链作废,没有来自旧链的放行
        Assert.Equal(s0 + 9, rig.FirstStepIn(GroundShotStep.Burst, s0));
        Assert.Equal(s0 + 39, rig.FirstStepIn(GroundShotStep.Swing2, s0));
        Assert.Equal(s0 + 64, rig.FirstStepIn(GroundShotStep.Finisher, s0));
        Assert.Equal(new[] { s0 + 13, s0 + 23, s0 + 33, s0 + 68 }, rig.ReleaseSteps().Where(r => r >= s0).Take(4).ToArray());
        Assert.Equal(releasesBefore + 4, rig.Log[s0 + 68].Releases);
        Assert.All(rig.Log.Skip(s0), s => Assert.False(s.FacingLeft));
    }

    [Fact]
    public void CancellingOutOfABufferedOrdinaryChainDropsTheBuffer()
    {
        var rig = NewRig();
        rig.StartNormalChain();
        rig.RunWithPresses(21, i => i == 20 || i == 21, held: false);                  // 第一发连发(第 19 步进入)里按了两下:缓冲攒到 2
        Assert.Equal((GroundShotStep.Burst, 2), (rig.Hero.GroundShotStep, rig.Hero.GroundShotBuffered));

        Assert.True(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, 500, 0, 0));

        Assert.Equal(0, rig.Hero.GroundShotBuffered);
    }

    [Fact]
    public void TheRefusalByTheGateInTheOrdinaryChainLeavesTheChainAndTheBufferAlone()
    {
        var rig = NewRig();
        rig.GateAnswer = _ => false;
        rig.StartNormalChain();
        rig.RunWithPresses(21, i => i == 10 || i == 12, held: true);
        var before = Shape(rig.Log[^1]);
        int planAsked = rig.PlanAsked;
        Assert.Equal((GroundShotStep.Burst, 2, 2), (before.Item1, before.Item4, before.Item5));

        Assert.False(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, 1000, 0, 0));

        Assert.Equal(new[] { SpecialChainRig.Skill }, rig.GateAsked);                  // 问了一次、被拒
        Assert.Equal(planAsked, rig.PlanAsked);                                        // 被拒就不再去问玩法层要方案
        Assert.Equal((GroundShotStep.Burst, 2, 2, false), (rig.Hero.GroundShotStep, rig.Hero.GroundShotCount, rig.Hero.GroundShotBuffered, rig.Hero.GroundShotSpecialActive));
        rig.Run(10, held: true);
        Assert.Equal((1L, 0, GroundShotStep.Burst), (rig.Log[23].Releases, rig.Log[23].ReleaseSkill, rig.Log[23].ReleaseStep));        // 链接着照常走:第 23 步普通放行
    }

    [Fact]
    public void TheGateIsAskedWithTheBoostSkillsOwnSkillNumber()
    {
        var rig = NewRig();
        rig.GateAnswer = id => id == 91;
        rig.StartNormalChain();
        rig.Run(21, held: true);

        Assert.False(rig.Hero.BeginBoostedShot(92, 1000, 0, 0));
        Assert.True(rig.Hero.BeginBoostedShot(91, 1000, 0, 0));

        Assert.Equal(new[] { 92, 91 }, rig.GateAsked);
    }

    [Fact]
    public void WithoutAGateNothingCancelsOutOfTheOrdinaryChainIntoTheBoost()
    {
        var rig = NewRig(attachGate: false);
        rig.StartNormalChain();
        rig.Run(21, held: true);

        Assert.False(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, 1000, 0, 0));

        Assert.Equal((GroundShotStep.Burst, 2), (rig.Hero.GroundShotStep, rig.Hero.GroundShotCount));
        Assert.Equal(1, rig.PlanAsked);
    }

    [Theory]
    [InlineData(GroundShotStep.Swing1, 3)]
    [InlineData(GroundShotStep.Burst, 21)]
    [InlineData(GroundShotStep.Swing2, 52)]
    [InlineData(GroundShotStep.Finisher, 101)]
    [InlineData(GroundShotStep.Reload, 122)]
    public void TheGateHasToAgreeAtEveryStepOfTheOrdinaryChain(GroundShotStep inStep, int atStep)
    {
        var no = NewRig();
        no.GateAnswer = _ => false;
        no.StartNormalChain();
        no.Run(atStep, held: true);
        Assert.Equal(inStep, no.Log[atStep].Gs);
        Assert.False(no.Hero.BeginBoostedShot(SpecialChainRig.Skill, 1000, 0, 0));

        var yes = NewRig();
        yes.StartNormalChain();
        yes.Run(atStep, held: true);
        Assert.Equal(inStep, yes.Log[atStep].Gs);
        Assert.True(yes.Hero.BeginBoostedShot(SpecialChainRig.Skill, 1000, 0, 0));
    }

    [Theory]
    [InlineData(5, GroundShotStep.Swing1)]
    [InlineData(20, GroundShotStep.Burst)]
    [InlineData(45, GroundShotStep.Burst)]
    [InlineData(70, GroundShotStep.Swing2)]
    [InlineData(100, GroundShotStep.Finisher)]
    [InlineData(115, GroundShotStep.Finisher)]
    [InlineData(130, GroundShotStep.Reload)]
    public void InsideTheBoostedChainTheGateStaysOpenLikeInTheOrdinaryChain(int atStep, GroundShotStep inStep)
    {
        // 加项 0:与普通链同一条时间轴(第 19 步进连发、第 49 步进挥击 2、第 99 步进终结弹、第 119 步进换弹)
        var rig = Boosted(0);
        rig.Run(atStep + 1, held: true);
        Assert.Equal(inStep, rig.Log[atStep].Gs);

        Assert.True(rig.Hero.CanBeginSkillFor(SpecialChainRig.OtherSkill));          // 闸门认(缺省全认)就能放
        Assert.Equal(new[] { SpecialChainRig.OtherSkill }, rig.GateAsked);
        rig.GateAnswer = _ => false;
        Assert.False(rig.Hero.CanBeginSkillFor(SpecialChainRig.OtherSkill));         // 闸门不认就放不出
        Assert.False(rig.Hero.GroundShotSpecialActive);
    }

    [Fact]
    public void ASpecialShotCanCancelOutOfTheBoostedChainAndTheBoostIsRefusedInsideTheSpecialChain()
    {
        var rig = Boosted(1000);
        rig.Run(20, held: true);
        Assert.Equal(GroundShotStep.Burst, rig.Log[19].Gs);

        Assert.True(rig.Hero.BeginSpecialShot(Special(), 0, 0));                      // 加速链里:S46 一类的特殊射击照样取消出来
        Assert.Equal((true, true, GroundShotStep.Swing2), (rig.Hero.GroundShotActive, rig.Hero.GroundShotSpecialActive, rig.Hero.GroundShotStep));
        Assert.Equal(new[] { SpecialChainRig.OtherSkill }, rig.GateAsked);

        // 特殊链里闸门整条关闭:加速技能自己也放不出,闸门不被问,链不被打扰
        int asked = rig.GateAsked.Count;
        int planAsked = rig.PlanAsked;
        Assert.False(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, 1000, 0, 0));
        Assert.False(rig.Hero.BeginBoostedShot(SpecialChainRig.OtherSkill, 500, 0, 0));
        Assert.Equal(asked, rig.GateAsked.Count);
        Assert.Equal(planAsked, rig.PlanAsked);
        Assert.True(rig.Hero.GroundShotSpecialActive);
        Assert.Equal(GroundShotStep.Swing2, rig.Hero.GroundShotStep);
    }

    [Fact]
    public void TheBoostCanCancelOutOfAnotherBoostedChainRegardlessOfTheAdd()
    {
        var rig = Boosted(-500);
        rig.Run(10, held: true);

        Assert.True(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, 1000, 0, 0));
        rig.Run(60, held: true);

        Assert.Equal(GroundShotStep.Burst, rig.Log[10 + 9].Gs);                       // 取消出来之后只认新的加项(第 10 步起手,第 9 步进连发)
        Assert.Equal(GroundShotStep.Swing1, rig.Log[10 + 8].Gs);
    }

    // ------------------------------------------------------------------ 起手的状态:站立、行走、冲刺;转身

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
        Assert.True(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, 1000, dirX, 0));
        Assert.Equal(expectLeft, rig.Hero.FacingLeft);
        rig.Run(120, held: true);
        Assert.All(rig.Log.Take(100), s => Assert.Equal(expectLeft, s.FacingLeft));      // 链里朝向锁定
    }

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
        Assert.True(x0 > 500.0);

        Assert.True(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, 1000, 1, 0));
        int s0 = rig.NextStep;
        rig.Held = true;
        for (int i = 0; i < 120; i++)
        {
            rig.Step(dirX: i < 60 ? -1 : 1);                                             // 链里一会儿按反方向、一会儿按同方向:既不走也不转
        }

        Assert.All(rig.Log.Skip(s0).Take(106), s => Assert.Equal((x0, false, HeroMotion.Attack), (s.X, s.FacingLeft, s.Motion)));
        Assert.Equal(s0 + 9, rig.FirstStepIn(GroundShotStep.Burst, s0));
        Assert.Equal(s0 + 106, rig.StandStep());
    }

    [Fact]
    public void StartingFromADashEndsTheDashAndRunsTheSameBoostedChain()
    {
        var rig = NewRig();
        rig.Step(deltaMs: 50, dirX: 1);
        rig.Step(deltaMs: 50);
        rig.Step(deltaMs: 50, dirX: 1);
        Assert.Equal(HeroMotion.Dash, rig.Hero.Motion);
        double x0 = rig.Hero.X;

        Assert.True(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, 1000, 1, 0));
        Assert.Equal((HeroMotion.Attack, GroundShotStep.Swing1), (rig.Hero.Motion, rig.Hero.GroundShotStep));
        int s0 = rig.NextStep;
        rig.Held = true;
        for (int i = 0; i < 120; i++)
        {
            rig.Step(dirX: 1);
        }

        Assert.All(rig.Log.Skip(s0).Take(106), s => Assert.Equal(x0, s.X));              // 冲刺的惯性随链一起停了
        Assert.Equal(s0 + 9, rig.FirstStepIn(GroundShotStep.Burst, s0));
        Assert.Equal(new[] { s0 + 13, s0 + 23, s0 + 33, s0 + 68 }, rig.ReleaseSteps().Take(4).ToArray());
        Assert.Equal(s0 + 106, rig.StandStep());
    }

    // ------------------------------------------------------------------ 起不了:返回假、什么也不动、不去问玩法层要方案

    [Fact]
    public void WithoutAPlanSourceTheBoostCannotStart()
    {
        var rig = NewRig(attachPlan: false);
        Assert.False(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, 1000, 1, 0));
        Assert.Equal((HeroMotion.Rest, false, false, 0), (rig.Hero.Motion, rig.Hero.GroundShotActive, rig.Hero.GroundShotSpecialActive, rig.PlanAsked));
    }

    [Fact]
    public void WhenThePlanSourceHasNoPlanTheBoostCannotStartButTheDelegateWasAskedOnce()
    {
        var rig = NewRig();
        rig.Plan = null;
        Assert.False(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, 1000, 1, 0));
        Assert.Equal((HeroMotion.Rest, false, 1), (rig.Hero.Motion, rig.Hero.GroundShotActive, rig.PlanAsked));
        Assert.False(rig.Hero.FacingLeft);                                               // 没起成,转身也不算
    }

    [Theory]
    [InlineData(0, "burst-up")]
    [InlineData(1, "burst-down")]
    [InlineData(2, "finisher-up")]
    [InlineData(3, "finisher-down")]
    [InlineData(4, "reload")]
    public void AnUnreadableGroundMotionKeepsTheBoostFromStartingAndTheDelegateIsNotAsked(int etcIndex, string name)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithoutGroundMotion(etcIndex), 2);
        var rig = new SpecialChainRig(w, Plan());
        Assert.Equal(new[] { name }, rig.Hero.MissingGroundShotMotions());

        Assert.False(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, 1000, -1, 0));

        Assert.Equal((HeroMotion.Rest, false, 0, false), (rig.Hero.Motion, rig.Hero.GroundShotActive, rig.PlanAsked, rig.Hero.FacingLeft));
    }

    /// <summary>
    /// 挥击 1 恰在"动画长度 ÷ 速度"毫秒处结束(世界里挥击 1 的最后一帧起点是 200 毫秒):提前 0.03 毫秒还在挥击 1,再走 0.04 毫秒就进连发。
    /// 十毫秒一步的手算时间轴看不出千分之一的速度偏差(整步边界不变),这里用亚毫秒探针:速度差千分之一(加项多一或少一)都会让其中一侧提前或推后。
    /// </summary>
    [Theory]
    [InlineData(1000, 1000, 100.0)]      // 速度 2.0:200 ÷ 2.0
    [InlineData(1000, -500, 400.0)]      // 速度 0.5:200 ÷ 0.5
    [InlineData(1000, 250, 160.0)]       // 速度 1.25:200 ÷ 1.25
    public void TheFirstSwingEndsExactlyAtTheAnimationLengthDividedByTheBoostedSpeed(int swing, int add, double endMs)
    {
        var rig = NewRig(swing);
        Assert.True(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, add, 0, 0));

        rig.Step(deltaMs: endMs - 0.03);
        Assert.Equal(GroundShotStep.Swing1, rig.Hero.GroundShotStep);

        rig.Step(deltaMs: 0.04);
        Assert.Equal(GroundShotStep.Burst, rig.Hero.GroundShotStep);
    }

    /// <summary>
    /// 起手这一步不耗时间(时间由接着的 Update 走):第一段普攻只有一帧(挥击 1 没有时间可花)时,起手之后仍在挥击 1、计数器 1,下一次 Update 才换进连发;
    /// 起手后多推进一次零毫秒会让它当场换步。
    /// </summary>
    [Fact]
    public void TheBoostStartSpendsNoTimeEvenWhenTheFirstSwingHasNoTimeToSpend()
    {
        var rig = NewRig(attackChr: _w.Fx.OneFrameFirstSwingChrPath);
        Assert.True(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, 0, 0, 0));
        Assert.Equal((GroundShotStep.Swing1, 1), (rig.Hero.GroundShotStep, rig.Hero.GroundShotCount));

        rig.Step();

        Assert.Equal((GroundShotStep.Burst, 2), (rig.Hero.GroundShotStep, rig.Hero.GroundShotCount));
    }

    /// <summary>
    /// 没有技能数据的变速槽(合成的槽;产品建槽的路径里技能数据恒在)经 <c>HeroSkills.Cast</c> 放出时,速度加项按 0:速度仍是方案速度 1.0,
    /// 第一挥恰在动画长度(200 毫秒)结束;加项被误当 1 时(1001‰)第一挥会提前 0.2 毫秒结束,亚毫秒探针分得出。
    /// </summary>
    [Fact]
    public void ABoostSlotWithoutSkillDataAddsNothingToTheSwingSpeed()
    {
        var rig = NewRig();
        var spec = new GunnerSpecialShotSpec(SpecialChainRig.Skill, GunnerSpecialShotSpec.NoColumn, GunnerSpecialShotSpec.NoColumn, GunnerSpecialShotSpec.NoColumn,
            GunnerSpecialShotSpec.NoColumn, false, swingAddColumn: 0);
        var slot = new HeroSkillSlot(SkillKeys.A, SpecialChainRig.Skill, 1, null) { Shot = spec };
        var skills = new HeroSkills(new[] { slot }, null, JobCombatProfile.GunnerJob);

        Assert.Equal(SkillCastResult.Cast, skills.Cast(slot, rig.Hero));

        rig.Step(deltaMs: 199.97);
        Assert.Equal(GroundShotStep.Swing1, rig.Hero.GroundShotStep);

        rig.Step(deltaMs: 0.06);
        Assert.Equal(GroundShotStep.Burst, rig.Hero.GroundShotStep);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void AHeroWithFewerThanTwoMeleeSegmentsCannotStartTheBoost(int segments)
    {
        string chr = segments == 0 ? _w.Fx.NoAttackChrPath : _w.Fx.OneAttackChrPath;
        var rig = NewRig(attackChr: chr);

        Assert.False(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, 1000, 1, 0));

        Assert.Equal((HeroMotion.Rest, false, 0), (rig.Hero.Motion, rig.Hero.GroundShotActive, rig.PlanAsked));
    }

    /// <summary>普攻多于两段(这里三段)的角色照样能放:闸门只要求"至少两段",从挥击 1 起手;把条件写成"不等于两段"就会把它挡掉。</summary>
    [Fact]
    public void AHeroWithMoreThanTwoMeleeSegmentsStillStartsTheBoostFromTheFirstSwing()
    {
        var rig = NewRig(attackChr: _w.Fx.ThreeAttackChrPath);
        Assert.Equal(3, rig.Hero.AttackCount);

        Assert.True(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, 1000, 1, 0));

        Assert.Equal((HeroMotion.Attack, GroundShotStep.Swing1, false, 1), (rig.Hero.Motion, rig.Hero.GroundShotStep, rig.Hero.GroundShotSpecialActive, rig.PlanAsked));
    }

    /// <summary>链里取消进挥击变速:上一段链存下的偏航与俯仰修正在起手这一刻作废(新一轮从挥击 1 起手,挥击步不选姿势,读到的是 0)。</summary>
    [Fact]
    public void CancellingIntoTheBoostClearsTheStoredAimCorrectionsOfTheChainItReplaced()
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
        Assert.Equal((GroundShotStep.Burst, 7, -5), (rig.Hero.GroundShotStep, rig.Hero.GroundShotAimYaw, rig.Hero.GroundShotAimPitch));

        Assert.True(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, 1000, 0, 0));

        Assert.Equal((GroundShotStep.Swing1, 0, 0), (rig.Hero.GroundShotStep, rig.Hero.GroundShotAimYaw, rig.Hero.GroundShotAimPitch));
    }

    [Theory]
    [InlineData("jump")]
    [InlineData("hurt")]
    [InlineData("down")]
    [InlineData("melee")]
    [InlineData("dashattack")]
    public void AHeroThatCannotUseASkillCannotStartTheBoostEitherAndNothingChanges(string state)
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
                rig.Plan = null;                                                         // 方案委托没有方案:攻击键走近战普攻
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

        Assert.False(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, 1000, -1, 0));

        Assert.Equal((motion, false, false, planAsked), (rig.Hero.Motion, rig.Hero.GroundShotActive, rig.Hero.GroundShotSpecialActive, rig.PlanAsked));
        Assert.Empty(rig.GateAsked);                                                     // 不在开枪链里:闸门不被问
        Assert.False(rig.Hero.FacingLeft);
    }

    // ------------------------------------------------------------------ 固定声与普通链相同

    private static List<GunnerFixedSound> SoundNames(SpecialChainRig rig, int steps)
    {
        var heard = new List<GunnerFixedSound>();
        var drained = new List<GunnerFixedSound>();
        for (int i = 0; i < steps; i++)
        {
            rig.Step();
            drained.Clear();
            rig.Hero.DrainGunSounds(drained);
            heard.AddRange(drained);
        }
        return heard;
    }

    [Fact]
    public void TheBoostedChainPlaysTheSameGunSoundsAsTheOrdinaryChain()
    {
        // 普通链:挥枪与抓枪(起手时,挥击 1 的进入块在前、链全新进入的公共尾部在后)、挥击 2 到第 2 帧挥枪、进终结弹抓枪;回站立后键按着再起一轮,又是挥枪与抓枪。加速链一样(只是时刻更早)
        var normal = NewRig();
        normal.StartNormalChain();
        List<GunnerFixedSound> expected = SoundNames(normal, 149);
        var cycle = new[] { GunnerFixedSound.Swing, GunnerFixedSound.Grab, GunnerFixedSound.Swing, GunnerFixedSound.Grab, GunnerFixedSound.Swing, GunnerFixedSound.Grab };
        Assert.Equal(cycle, expected.Take(6).ToArray());

        var rig = NewRig();
        rig.Held = true;
        Assert.True(rig.Hero.BeginBoostedShot(SpecialChainRig.Skill, 1000, 0, 0));
        Assert.Equal(cycle, SoundNames(rig, 150).Take(6).ToArray());
    }
}
