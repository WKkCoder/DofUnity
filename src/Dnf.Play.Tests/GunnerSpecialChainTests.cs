using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 地面开枪链的"特殊射击"(神枪手线 M5c-1,<c>TownHero.BeginSpecialShot</c>;规则来自研究线 N-8、N-8b,台账条目随 M5c-1 入账)的时间轴与形状:
/// 从挥击 2 的第 <see cref="SpecialShotPlan.StartFrame"/> 帧开头起手(跳过挥击 1 与连发)→ 一发终结弹 → 换弹一步再站立,或直接站立;
/// 挥击速度 = 方案挥击速度 × 技能因子,终结弹步的 tEnd 可以按技能自己的底数算。
/// <para>
/// 手算的底稿(方案 <c>GroundShotPlan(5, 40, 60, 1000, 1000)</c>:tA = 40、tB = 100、挥击与换弹速度 1.0,于是普通终结弹尾巴 tEnd = 100 + 100000 ÷ 1000 = 200 毫秒;
/// 世界里挥击 2 七帧、起点 0、100、300、350、400、450、500 毫秒,换弹两帧共 220 毫秒;每步 10 毫秒,<c>BeginSpecialShot</c> 起手那一步不耗时间):
/// 挥击 2 从第 2 帧(300 毫秒)起放,到最后一帧(500 毫秒)换步,所以因子 1.0 时挥击 2 是 200 毫秒:第 0 到 18 步在挥击 2,第 19 步结束时进终结弹;
/// 终结弹 tA = 40 毫秒后放行(第 23 步),tEnd = 200 毫秒后(第 39 步)进换弹,换弹 220 毫秒后(第 61 步)回站立。
/// 一般地:某事件的绝对时刻 T(毫秒,从起手算)落在第 ⌈T ÷ 10⌉ − 1 步。进终结弹的时刻 = 200 ÷ 因子,放行 = 那个时刻 + 40,进换弹 = 那个时刻 + 200,回站立 = 那个时刻 + 420。
/// </para>
/// </summary>
public class GunnerSpecialChainTests : IDisposable
{
    private readonly GunnerLookWorld _w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);

    public void Dispose()
    {
        _w.Dispose();
    }

    private static GroundShotPlan Plan(int burst = 5, int delay = 40, int gap = 60, int swing = 1000, int reload = 1000)
    {
        return new GroundShotPlan(burst, delay, gap, swing, reload);
    }

    private static SpecialShotPlan Special(double factor = 1.0, int? baseValue = null, bool endsStanding = false, int skill = SpecialChainRig.Skill)
    {
        return new SpecialShotPlan(skill, factor, baseValue, endsStanding);
    }

    /// <summary>起一轮特殊链(站立起手)并跑 <paramref name="steps"/> 步,返回台子。</summary>
    private SpecialChainRig Run(SpecialShotPlan special, int steps, GroundShotPlan plan = null, string attackChr = null, bool held = false, double deltaMs = 10)
    {
        var rig = new SpecialChainRig(_w, plan ?? Plan(), attackChr: attackChr);
        Assert.True(rig.Hero.BeginSpecialShot(special, 0, 0));
        rig.Held = held;
        for (int i = 0; i < steps; i++)
        {
            rig.Step(deltaMs: deltaMs);
        }
        return rig;
    }

    // ------------------------------------------------------------------ 链的形状:S46 型(进换弹)与 S49 型(直接站立)

    [Fact]
    public void AnS46TypeChainRunsSwingTwoThenTheFinisherThenTheReloadAndThenStands()
    {
        var rig = new SpecialChainRig(_w, Plan());
        Assert.True(rig.Hero.BeginSpecialShot(Special(), 0, 0));
        // 起手这一刻(还没走任何一步):已经在挥击 2、计数器 1、特殊链、近战判定从第 2 帧起算
        Assert.Equal((true, true, GroundShotStep.Swing2, 1), (rig.Hero.GroundShotActive, rig.Hero.GroundShotSpecialActive, rig.Hero.GroundShotStep, rig.Hero.GroundShotCount));
        Assert.Equal((HeroMotion.Attack, 2, 0L), (rig.Hero.Motion, rig.Hero.StrikeFirstFrame, rig.Hero.GroundShotReleases));

        rig.Run(70);

        // 挥击 2:第 0 到 18 步;第 19 步结束进终结弹(计数器 2);终结弹第 19 到 38 步;第 39 步进换弹(计数器 3);换弹第 39 到 60 步;第 61 步回站立
        Assert.All(rig.Log.Take(19), s => Assert.Equal((GroundShotStep.Swing2, 1), (s.Gs, s.Count)));
        Assert.All(rig.Log.Skip(19).Take(20), s => Assert.Equal((GroundShotStep.Finisher, 2), (s.Gs, s.Count)));
        Assert.All(rig.Log.Skip(39).Take(22), s => Assert.Equal((GroundShotStep.Reload, 3), (s.Gs, s.Count)));
        Assert.Equal((false, false, GroundShotStep.None, HeroMotion.Rest), (rig.Log[61].Active, rig.Log[61].Special, rig.Log[61].Gs, rig.Log[61].Motion));
        Assert.Equal(61, rig.StandStep());
        Assert.All(rig.Log.Skip(61), s => Assert.Equal((false, HeroMotion.Rest), (s.Active, s.Motion)));
        // 特殊链全程是特殊链(到回站立为止)
        Assert.All(rig.Log.Take(61), s => Assert.True(s.Special));
        // 从头到尾没有挥击 1,也没有连发步;挥击号只在起手(挥击 2)记了一次(普通链有挥击 1、挥击 2 两次)
        Assert.Equal(-1, rig.FirstStepIn(GroundShotStep.Swing1));
        Assert.Equal(-1, rig.FirstStepIn(GroundShotStep.Burst));
        Assert.All(rig.Log, s => Assert.Equal(1L, s.Swing));
        // 恰好放行一次,在终结弹步(进终结弹后 40 毫秒:第 23 步),计数器 2,快照里记着技能号
        Assert.Equal(new[] { 23 }, rig.ReleaseSteps());
        Assert.Equal((GroundShotStep.Finisher, 2, SpecialChainRig.Skill), (rig.Log[23].ReleaseStep, rig.Log[23].ReleaseNumber, rig.Log[23].ReleaseSkill));
        Assert.Equal((0L, 0), (rig.Log[22].Releases, rig.Log[22].ReleaseSkill));
    }

    [Fact]
    public void AnS49TypeChainRunsSwingTwoThenTheFinisherAndStandsWithoutAReload()
    {
        // 终结弹 tEnd = tB + 150 × 1000 ÷ 1000 = 250 毫秒:第 19 步进终结弹,第 44 步(19 + 25)回站立;没有换弹步
        var rig = Run(Special(baseValue: 150, endsStanding: true), 60);

        Assert.Equal((GroundShotStep.Swing2, GroundShotStep.Finisher), (rig.Log[18].Gs, rig.Log[19].Gs));
        Assert.Equal(GroundShotStep.Finisher, rig.Log[43].Gs);
        Assert.Equal((false, GroundShotStep.None, HeroMotion.Rest), (rig.Log[44].Active, rig.Log[44].Gs, rig.Log[44].Motion));
        Assert.Equal(44, rig.StandStep());
        Assert.Equal(-1, rig.FirstStepIn(GroundShotStep.Reload));
        Assert.Equal(new[] { 23 }, rig.ReleaseSteps());
    }

    [Theory]
    [InlineData(null, false, 61)]      // 没有底数、进换弹:普通 tEnd 200,第 39 步进换弹,第 61 步回站立
    [InlineData(null, true, 39)]       // 没有底数、直接站立:普通 tEnd 200,第 39 步回站立
    [InlineData(100, true, 39)]        // 底数取 100 与普通尾量(100000 ÷ 1000)逐位相同:同样第 39 步
    [InlineData(100, false, 61)]
    [InlineData(150, true, 44)]        // tEnd = 100 + 150 = 250:进终结弹(200)后 250 毫秒 = 450 毫秒:第 44 步
    [InlineData(150, false, 66)]       // tEnd 250 进换弹(670 毫秒时回站立):第 66 步
    [InlineData(0, true, 29)]          // 底数 0:tEnd = tB = 100,300 毫秒:第 29 步
    [InlineData(0, false, 51)]         // 520 毫秒:第 51 步
    [InlineData(300, true, 59)]        // tEnd = 400:600 毫秒:第 59 步
    [InlineData(300, false, 81)]       // 820 毫秒:第 81 步
    public void TheFinisherStepLengthComesFromTheBaseWhenOneIsGivenAndTheEndingModePicksTheStandOrTheReload(int? baseValue, bool endsStanding, int standStep)
    {
        var rig = Run(Special(baseValue: baseValue, endsStanding: endsStanding), 120);

        Assert.Equal(standStep, rig.StandStep());
        Assert.Equal(endsStanding, rig.FirstStepIn(GroundShotStep.Reload) < 0);
        Assert.Equal(new[] { 23 }, rig.ReleaseSteps());
    }

    // ------------------------------------------------------------------ 挥击因子:只伸缩挥击 2 这一步

    [Theory]
    [InlineData(1.0, 19, 23, 39, 61)]
    [InlineData(1.25, 15, 19, 35, 57)]      // 挥击 2 = 200 ÷ 1.25 = 160 毫秒;放行 +40、进换弹 +200、站立 +420,毫秒再换成步号
    [InlineData(1.5, 13, 17, 33, 55)]       // 133.3 毫秒:第 13 步(⌈13.33⌉ − 1)进终结弹;173.3 → 17;333.3 → 33;553.3 → 55
    [InlineData(2.0, 9, 13, 29, 51)]        // 100 毫秒
    [InlineData(0.5, 39, 43, 59, 81)]       // 因子小于 1:慢放,400 毫秒
    [InlineData(4.0, 4, 8, 24, 46)]         // 50 毫秒
    public void TheSwingFactorOnlyStretchesOrShrinksTheSwingTwoStepAndMovesEverythingAfterItRigidly(double factor, int finisherStep, int releaseStep, int reloadStep, int standStep)
    {
        var rig = Run(Special(factor), 100);

        Assert.Equal(GroundShotStep.Swing2, rig.Log[finisherStep - 1].Gs);
        Assert.Equal(GroundShotStep.Finisher, rig.Log[finisherStep].Gs);
        Assert.Equal(new[] { releaseStep }, rig.ReleaseSteps());
        Assert.Equal(GroundShotStep.Finisher, rig.Log[reloadStep - 1].Gs);
        Assert.Equal(GroundShotStep.Reload, rig.Log[reloadStep].Gs);
        Assert.Equal(standStep, rig.StandStep());
        // 终结弹步与换弹步的长度不随因子变:放行总在进终结弹后 40 毫秒、换弹总在后 200 毫秒、换弹 220 毫秒(这里按各自的步号差核对到 10 毫秒一步的精度)
        Assert.InRange(releaseStep - finisherStep, 3, 4);
        Assert.InRange(reloadStep - finisherStep, 19, 20);
        Assert.InRange(standStep - reloadStep, 21, 22);
    }

    [Theory]
    [InlineData(1000, 1.0, 19)]     // 枪的挥击速度千分 × 因子:有效速度 1.0 → 200 毫秒
    [InlineData(500, 2.0, 19)]      // 0.5 × 2.0 = 1.0:乘法而不是替换(因子单独当速度会是 2.0,第 9 步)
    [InlineData(250, 4.0, 19)]
    [InlineData(2000, 1.0, 9)]      // 2.0 → 100 毫秒
    [InlineData(2000, 1.25, 7)]     // 2.5 → 80 毫秒:第 7 步
    [InlineData(2000, 2.0, 4)]      // 4.0 → 50 毫秒
    [InlineData(500, 1.0, 39)]      // 0.5 → 400 毫秒
    public void TheSwingFactorMultipliesOnTopOfTheGunSwingSpeed(int swingPermille, double factor, int finisherStep)
    {
        var rig = Run(Special(factor), 60, Plan(swing: swingPermille));

        Assert.Equal(GroundShotStep.Swing2, rig.Log[finisherStep - 1].Gs);
        Assert.Equal(GroundShotStep.Finisher, rig.Log[finisherStep].Gs);
    }

    [Theory]
    [InlineData(0.82)]
    [InlineData(1.25)]
    [InlineData(0.5)]
    public void TheHeroOwnAttackAnimationRateDoesNotTouchTheSpecialChainOrTheOrdinaryOne(double heroRate)
    {
        // 方案的挥击千分已含攻速,所以链的挥击速度 = 方案挥击速度 × 技能因子,不再乘主角的攻击动画倍率(算两遍,N-8【推】):同一条链在任何倍率下逐步一致
        SpecialChainRig baseline = Run(Special(1.5), 80);
        var rig = new SpecialChainRig(_w, Plan());
        rig.Hero.AttackAnimationRate = heroRate;
        Assert.True(rig.Hero.BeginSpecialShot(Special(1.5), 0, 0));
        rig.Run(80);
        Assert.Equal(baseline.Log, rig.Log);

        var normalBaseline = new SpecialChainRig(_w, Plan());
        normalBaseline.StartNormalChain();
        normalBaseline.Run(160, held: true);
        var normal = new SpecialChainRig(_w, Plan());
        normal.Hero.AttackAnimationRate = heroRate;
        normal.StartNormalChain();
        normal.Run(160, held: true);
        Assert.Equal(normalBaseline.Log, normal.Log);
    }

    [Fact]
    public void ANonPositiveOrNonFiniteFactorInThePlanIsOneAndTheChainRunsAtTheGunSpeed()
    {
        foreach (double bad in new[] { 0.0, -1.0, -0.25, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            var rig = Run(Special(bad), 30);
            Assert.Equal(1.0, Special(bad).SwingFactor);
            Assert.Equal(GroundShotStep.Finisher, rig.Log[19].Gs);          // 与因子 1.0 一样第 19 步进终结弹
            Assert.Equal(GroundShotStep.Swing2, rig.Log[18].Gs);
        }
    }

    [Fact]
    public void TheSwingFactorOfOneIsBitIdenticalToTheOrdinaryChainSwingTwoSpeed()
    {
        // 同方案同动画:普通链的挥击 2 与特殊链(因子 1.0)的挥击 2 同一条动画、同一个速度;特殊链从第 2 帧(300 毫秒)起,
        // 所以特殊链第 k 步结束时动画在 300 + 10 × (k + 1) 毫秒 = 普通链挥击 2 里第 31 + k 个观测(普通链第 49 步进挥击 2,那一步结束时动画在 0,之后每步加 10 毫秒)
        var normal = new SpecialChainRig(_w, Plan());
        normal.StartNormalChain();
        normal.Run(120, held: true);
        int swing2At = normal.FirstStepIn(GroundShotStep.Swing2);
        Assert.Equal(49, swing2At);                                       // 手算:挥击 1 是第 0 到 18 步,连发第 19 到 48 步,第 49 步进挥击 2
        int[] normalFrames = normal.Log.Where(s => s.Step >= swing2At && s.Gs == GroundShotStep.Swing2).Select(s => s.Frame).ToArray();
        Assert.Equal(50, normalFrames.Length);                            // 500 毫秒 = 50 个观测(第 49 到 98 步)

        var special = Run(Special(), 30);
        int[] specialFrames = special.Log.Where(s => s.Gs == GroundShotStep.Swing2).Select(s => s.Frame).ToArray();
        Assert.Equal(19, specialFrames.Length);
        Assert.Equal(normalFrames.Skip(31).Take(19), specialFrames);
    }

    // ------------------------------------------------------------------ 起手帧与近战判定的起算帧

    [Fact]
    public void TheSwingTwoFramesPlayedAreTheOnesFromFrameTwoOn()
    {
        // 因子 1.0:第 k 步结束时动画在 300 + 10 × (k + 1) 毫秒;帧 2 是 [300, 350)、帧 3 是 [350, 400)、帧 4 是 [400, 450)、帧 5 是 [450, 500)
        var rig = Run(Special(), 20);
        int[] expected = { 2, 2, 2, 2, 3, 3, 3, 3, 3, 4, 4, 4, 4, 4, 5, 5, 5, 5, 5 };
        Assert.Equal(expected, rig.Log.Take(19).Select(s => s.Frame).ToArray());
        Assert.All(rig.Log.Take(19), s => Assert.Equal("attack2.ani", s.File));
        Assert.All(rig.Log.Skip(19), s => Assert.Null(s.File));              // 射击步与换弹步的"近战动画文件"是空
    }

    [Fact]
    public void WithAFactorOfTwoTheFramesAdvanceTwiceAsFast()
    {
        // 第 k 步结束时动画在 300 + 20 × (k + 1) 毫秒:320、340 → 帧 2;360、380 → 帧 3;400、420、440 → 帧 4;460、480 → 帧 5;第 9 步进终结弹
        var rig = Run(Special(2.0), 12);
        Assert.Equal(new[] { 2, 2, 3, 3, 4, 4, 4, 5, 5 }, rig.Log.Take(9).Select(s => s.Frame).ToArray());
        Assert.Equal(GroundShotStep.Finisher, rig.Log[9].Gs);
    }

    [Fact]
    public void TheMeleeJudgementStartsFromFrameTwoOnlyDuringTheSpecialSwingAndNeverInTheOrdinaryChain()
    {
        var rig = Run(Special(), 70);
        Assert.All(rig.Log.Take(19), s => Assert.Equal(2, s.StrikeFrom));
        Assert.All(rig.Log.Skip(19), s => Assert.Equal(0, s.StrikeFrom));       // 终结弹步、换弹步、站立:0(每进一步清零)

        var normal = new SpecialChainRig(_w, Plan());
        normal.StartNormalChain();
        normal.Run(150, held: true);
        Assert.All(normal.Log, s => Assert.Equal(0, s.StrikeFrom));              // 普通链(含它的挥击 2)从头判
    }

    [Fact]
    public void ASwingTwoAnimationOfThreeFramesStartsOnItsLastFrameAndTheSwingStepTakesNoTime()
    {
        // 两段对调的角色脚本:挥击 2 播三帧的那段(起点 0、100、200 毫秒,最后一帧就是第 2 帧):起点帧 min(2, 2) = 2,到最后一帧即换步,挥击 2 不占时间
        // 第 0 步:进终结弹(10 毫秒记在终结弹里);放行 tA = 40:第 3 步;tEnd = 200:第 19 步进换弹;换弹 220 毫秒:第 41 步回站立
        var rig = new SpecialChainRig(_w, Plan(), attackChr: _w.Fx.SwappedAttackChrPath);
        Assert.True(rig.Hero.BeginSpecialShot(Special(), 0, 0));
        Assert.Equal((GroundShotStep.Swing2, 2), (rig.Hero.GroundShotStep, rig.Hero.StrikeFirstFrame));
        rig.Run(50);
        Assert.Equal((GroundShotStep.Finisher, 2), (rig.Log[0].Gs, rig.Log[0].Count));
        Assert.Equal(new[] { 3 }, rig.ReleaseSteps());
        Assert.Equal(19, rig.FirstStepIn(GroundShotStep.Reload));
        Assert.Equal(41, rig.StandStep());
    }

    [Fact]
    public void ASwingTwoAnimationOfTwoFramesStartsOnItsLastFrameWhichIsFrameOne()
    {
        // 第二段普攻只有两帧(起点 0、100 毫秒):起点帧取最后一帧 = 第 1 帧(推断:帧数不足取最后一帧),近战判定从第 1 帧起;挥击 2 同样不占时间
        var rig = new SpecialChainRig(_w, Plan(), attackChr: _w.Fx.TwoFrameSecondSwingChrPath);
        Assert.True(rig.Hero.BeginSpecialShot(Special(), 0, 0));
        Assert.Equal((GroundShotStep.Swing2, 1), (rig.Hero.GroundShotStep, rig.Hero.StrikeFirstFrame));
        rig.Run(50);
        Assert.Equal(GroundShotStep.Finisher, rig.Log[0].Gs);
        Assert.Equal(new[] { 3 }, rig.ReleaseSteps());
        Assert.Equal(19, rig.FirstStepIn(GroundShotStep.Reload));
        Assert.Equal(41, rig.StandStep());
        Assert.All(rig.Log, s => Assert.Equal(0, s.StrikeFrom));
    }

    // ------------------------------------------------------------------ 固定声:抓枪(全新进入)、挥枪(挥击 2 到第 2 帧)、抓枪(进终结弹)

    private static List<(int Step, GunnerFixedSound Sound)> Sounds(SpecialChainRig rig, int steps)
    {
        var heard = new List<(int, GunnerFixedSound)>();
        var drained = new List<GunnerFixedSound>();
        for (int i = 0; i < steps; i++)
        {
            int step = rig.NextStep;
            rig.Step();
            drained.Clear();
            rig.Hero.DrainGunSounds(drained);
            foreach (GunnerFixedSound s in drained)
            {
                heard.Add((step, s));
            }
        }
        return heard;
    }

    [Fact]
    public void TheSpecialChainPlaysTheGrabSoundOnEntryTheSwingSoundAtFrameTwoAndTheGrabSoundAgainAtTheFinisher()
    {
        var rig = new SpecialChainRig(_w, Plan());
        Assert.True(rig.Hero.BeginSpecialShot(Special(), 0, 0));

        // 抓枪(链全新进入,计数器清零后进挥击 2)在起手时入队、挥枪在第 0 步(起点已经是第 2 帧)、抓枪(进终结弹)在第 19 步;其余没有声音
        Assert.Equal(new[] { (0, GunnerFixedSound.Grab), (0, GunnerFixedSound.Swing), (19, GunnerFixedSound.Grab) }, Sounds(rig, 70));
    }

    [Fact]
    public void TheSwingSoundComesWithTheFirstStepEvenWhenThreeFramesLeaveNoTimeInTheSwing()
    {
        var rig = new SpecialChainRig(_w, Plan(), attackChr: _w.Fx.SwappedAttackChrPath);
        Assert.True(rig.Hero.BeginSpecialShot(Special(), 0, 0));
        Assert.Equal(new[] { (0, GunnerFixedSound.Grab), (0, GunnerFixedSound.Swing), (0, GunnerFixedSound.Grab) }, Sounds(rig, 50));
    }

    [Fact]
    public void ATwoFrameSwingTwoHasNoFrameTwoSoAsksForNoSwingSound()
    {
        var rig = new SpecialChainRig(_w, Plan(), attackChr: _w.Fx.TwoFrameSecondSwingChrPath);
        Assert.True(rig.Hero.BeginSpecialShot(Special(), 0, 0));
        Assert.Equal(new[] { (0, GunnerFixedSound.Grab), (0, GunnerFixedSound.Grab) }, Sounds(rig, 50));
    }

    [Fact]
    public void TheEndsStandingChainPlaysTheSameThreeSounds()
    {
        var rig = new SpecialChainRig(_w, Plan());
        Assert.True(rig.Hero.BeginSpecialShot(Special(baseValue: 150, endsStanding: true), 0, 0));
        Assert.Equal(new[] { (0, GunnerFixedSound.Grab), (0, GunnerFixedSound.Swing), (19, GunnerFixedSound.Grab) }, Sounds(rig, 70));
    }

    // ------------------------------------------------------------------ 毫秒精度的边界:tA、tEnd 与挥击 2 的时长两侧各一步

    /// <summary>每步 1 毫秒走 <paramref name="ms"/> 步。</summary>
    private static void Millis(SpecialChainRig rig, int ms)
    {
        for (int i = 0; i < ms; i++)
        {
            rig.Step(deltaMs: 1);
        }
    }

    [Fact]
    public void TheSwingTwoStepEndsExactlyAtTwoHundredMillisecondsAtFactorOne()
    {
        var rig = new SpecialChainRig(_w, Plan());
        Assert.True(rig.Hero.BeginSpecialShot(Special(), 0, 0));
        Millis(rig, 199);
        Assert.Equal(GroundShotStep.Swing2, rig.Hero.GroundShotStep);        // 199 毫秒:差一毫秒,不转
        Millis(rig, 1);
        Assert.Equal(GroundShotStep.Finisher, rig.Hero.GroundShotStep);      // 200 毫秒:到点转(与 tEnd 同一个"到点即转"的比较,等于也转)
    }

    [Fact]
    public void TheSwingTwoLengthIsNotRoundedToWholeMilliseconds()
    {
        // 因子 1.5:挥击 2 = 133.33 毫秒。每步 1 毫秒:第 133 步结束(过了 134 毫秒)才转;第 132 步结束(133 毫秒)还在挥击 2。取整成 133 或 134 都会差一步。
        var rig = new SpecialChainRig(_w, Plan());
        Assert.True(rig.Hero.BeginSpecialShot(Special(1.5), 0, 0));
        Millis(rig, 133);
        Assert.Equal(GroundShotStep.Swing2, rig.Hero.GroundShotStep);
        Millis(rig, 1);
        Assert.Equal(GroundShotStep.Finisher, rig.Hero.GroundShotStep);
    }

    [Fact]
    public void TheReleaseComesAtTheDelayAfterTheFinisherStartsToTheMillisecond()
    {
        var rig = new SpecialChainRig(_w, Plan());
        Assert.True(rig.Hero.BeginSpecialShot(Special(), 0, 0));
        Millis(rig, 200 + 39);                                               // 进终结弹后 39 毫秒:tA = 40,还没放
        Assert.Equal(0L, rig.Hero.GroundShotReleases);
        Millis(rig, 1);
        Assert.Equal(1L, rig.Hero.GroundShotReleases);                       // 40 毫秒:放行
        Assert.Equal(SpecialChainRig.Skill, rig.Hero.GroundShotReleaseSpecialSkillId);
    }

    // 换弹速度千分 3000:ReloadSpeed = 3.0;普通尾量 100000 ÷ 3000 = 33(整数除法向零取整,33.33 → 33),tEnd = 100 + 33 = 133;换弹动画 220 ÷ 3.0 = 73.33 毫秒
    [Theory]
    [InlineData(null, 133)]       // 没有底数:普通尾量
    [InlineData(100, 133)]        // 底数 100:与普通尾量逐位相同
    [InlineData(150, 150)]        // 150 × 1000 ÷ 3000 = 50:tEnd = 150
    [InlineData(0, 100)]          // 底数 0:tEnd = tB
    [InlineData(7, 102)]          // 7000 ÷ 3000 = 2.33 → 2(向零取整,不四舍五入):tEnd = 102
    [InlineData(10, 103)]         // 3.33 → 3
    [InlineData(20, 106)]         // 6.67 → 6(四舍五入会是 7)
    public void TheFinisherEndsAtTheFormulaEndToTheMillisecondWithIntegerDivisionTowardZero(int? baseValue, int tEnd)
    {
        var rig = new SpecialChainRig(_w, Plan(reload: 3000));
        Assert.True(rig.Hero.BeginSpecialShot(Special(baseValue: baseValue), 0, 0));
        Millis(rig, 200 + tEnd - 1);                                         // 进终结弹(200 毫秒)之后 tEnd − 1 毫秒:还在终结弹
        Assert.Equal(GroundShotStep.Finisher, rig.Hero.GroundShotStep);
        Millis(rig, 1);
        Assert.Equal(GroundShotStep.Reload, rig.Hero.GroundShotStep);        // 恰好 tEnd 毫秒:进换弹
    }

    [Theory]
    [InlineData(null, 133)]
    [InlineData(150, 150)]
    [InlineData(7, 102)]
    public void TheEndsStandingChainStandsAtTheSameInstantTheReloadWouldHaveStarted(int? baseValue, int tEnd)
    {
        var rig = new SpecialChainRig(_w, Plan(reload: 3000));
        Assert.True(rig.Hero.BeginSpecialShot(Special(baseValue: baseValue, endsStanding: true), 0, 0));
        Millis(rig, 200 + tEnd - 1);
        Assert.True(rig.Hero.GroundShotActive);
        Assert.Equal(GroundShotStep.Finisher, rig.Hero.GroundShotStep);
        Millis(rig, 1);
        Assert.False(rig.Hero.GroundShotActive);
        Assert.Equal((GroundShotStep.None, HeroMotion.Rest), (rig.Hero.GroundShotStep, rig.Hero.Motion));
    }

    [Fact]
    public void TheReloadStepStillRunsTheReloadAnimationAtTheReloadSpeedAfterASpecialFinisher()
    {
        // 换弹动画 220 毫秒 ÷ 3.0 = 73.33 毫秒:进换弹之后第 73 毫秒结束还在换弹,第 74 毫秒结束回站立(73.33 向上)
        var rig = new SpecialChainRig(_w, Plan(reload: 3000));
        Assert.True(rig.Hero.BeginSpecialShot(Special(), 0, 0));
        Millis(rig, 200 + 133);
        Assert.Equal(GroundShotStep.Reload, rig.Hero.GroundShotStep);
        Millis(rig, 73);
        Assert.Equal(GroundShotStep.Reload, rig.Hero.GroundShotStep);
        Millis(rig, 1);
        Assert.False(rig.Hero.GroundShotActive);
    }

    // ------------------------------------------------------------------ 放行快照:技能号只在特殊链放行时有,普通放行是 0

    [Fact]
    public void TheReleaseSnapshotCarriesTheSpecialSkillOnlyForTheSpecialReleaseAndANormalReleaseAfterwardsIsZero()
    {
        var rig = new SpecialChainRig(_w, Plan());
        Assert.True(rig.Hero.BeginSpecialShot(Special(skill: 91), 0, 0));
        rig.Run(62);
        Assert.Equal((1L, 91), (rig.Log[61].Releases, rig.Log[61].ReleaseSkill));
        Assert.Equal(61, rig.StandStep());

        // 键一直按着:第 62 步起新一轮普通链(挥击 1 第 62 到 80 步,第 81 步进第一发,第 85 步放行)
        rig.Run(40, held: true);
        Assert.Equal(GroundShotStep.Swing1, rig.Log[62].Gs);
        Assert.Equal((1L, 91), (rig.Log[84].Releases, rig.Log[84].ReleaseSkill));
        Assert.Equal((2L, 0, GroundShotStep.Burst), (rig.Log[85].Releases, rig.Log[85].ReleaseSkill, rig.Log[85].ReleaseStep));
    }

    [Fact]
    public void TheSkillNumberOfASpecialReleaseIsThePlansOwnNumber()
    {
        foreach (int skill in new[] { 1, 5, 47, 91, 1234 })
        {
            var rig = Run(Special(skill: skill), 30);
            Assert.Equal(skill, rig.Hero.GroundShotReleaseSpecialSkillId);
        }
        var fresh = new SpecialChainRig(_w, Plan());
        Assert.Equal(0, fresh.Hero.GroundShotReleaseSpecialSkillId);          // 没放过:0
    }

    // ------------------------------------------------------------------ 终结弹的选姿势只有一次(终结弹步),方向取进终结弹那一步的输入

    [Fact]
    public void TheStanceIsChosenOnceAtTheFinisherEntryAndNeverForTheSwingOrBurst()
    {
        var rig = new SpecialChainRig(_w, Plan());
        Assert.True(rig.Hero.BeginSpecialShot(Special(), 1, 1));
        for (int i = 0; i < 70; i++)
        {
            rig.Step(dirX: i == 19 ? -1 : 0, dirY: i == 19 ? 1 : 0);          // 只在进终结弹的那一步(第 19 步)按着左下
        }
        // 终结弹进入时问一次(终结弹旗为真),方向是那一步的输入(左、下);起手时的方向没有用来选姿势
        Assert.Equal(new[] { (-1, 1, true) }, rig.StanceAsked);
    }
}
