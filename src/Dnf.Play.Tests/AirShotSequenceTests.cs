using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 主角的空中开枪序列(G-2b,<c>TownHero.AirShot.cs</c>;规则来自台账 E-517 第 (6) 条):起手 → 准备(等到 tA 放行)→ 放行 → 到 tB 按住键再来一发 / 没按就停在射击姿势等 / 够了发数就收枪。
/// 这里直接驱动一个自由行走的主角(<see cref="GunnerShapedFixture.CreateHero"/>)与手工给的方案(<see cref="AirShotPlan"/>),不经过会话与枪资料表;
/// 每步 10 毫秒:第 0 步按跳跃键、第 12 步按攻击键(主角已离地,空中攻击的挥击从这一步开始);期望的步号全是手算的字面数。
/// <para>
/// 手算的底稿(方案:3 发、tA = 40、间隔 = 60、起手与收枪速度 1.0):第 12 步起手,100 毫秒 = 10 步,第 21 步结束,同一步进入准备;
/// 准备 40 毫秒:第 22、23、24 步各 10,第 25 步放行(第一发,右手);放行后到 tB 共 100 毫秒:第 31 步结束,按着键就进入下一发的准备(左手),第 35 步放行(第二发),第 45 步第三发;
/// 第三发的 tB 在第 51 步,发数够了进入收枪(200 毫秒 = 20 步),第 71 步播完回到跳跃。
/// </para>
/// </summary>
public class AirShotSequenceTests : IDisposable
{
    private const int AttackStep = 12;

    private readonly GunnerLookWorld _w = new GunnerLookWorld(GunShotSpec.Standard, 2);

    public void Dispose()
    {
        _w.Dispose();
    }

    private static AirShotPlan Plan(int maxShots = 3, int delay = 40, int gap = 60, double opening = 1.0, double holster = 1.0, double impulse = 60.0)
    {
        return new AirShotPlan(maxShots, delay, gap, opening, holster, impulse);
    }

    private readonly record struct Snap(int Step, AirShotStage Stage, long Releases, int Count, int Hand, HeroMotion Motion, bool Active, double Z, double X, double Vz, double Kick, string File, int Frame);

    /// <summary>自由行走的主角 + 手工的方案;每一步记一份快照。跳得很高(腾空 2.5 秒),整套序列放得完;水平速度系数 2.0,手算好用。</summary>
    private sealed class Rig
    {
        public readonly TownHero Hero;
        public AirShotPlan Plan;
        public bool Held;
        public int PlanAsked;
        public readonly List<Snap> Log = new List<Snap>();
        private int _step = -1;

        public Rig(GunnerLookWorld w, AirShotPlan plan, bool facingLeft = false, bool tallJump = true)
        {
            Plan = plan;
            Hero = w.Fx.CreateHero(500, 100, facingLeft);
            if (tallJump)
            {
                Hero.JumpPower *= 3.0;
            }
            Hero.SpeedFactorX = 2.0;
            Hero.AirShotPlanSource = _ =>
            {
                PlanAsked++;
                return Plan;
            };
            Hero.AirShotAttackHeld = () => Held;
        }

        public Snap Step(int dirX, bool attack, bool jump)
        {
            _step++;
            Hero.Update(10, dirX, 0, attack, jump);
            var snap = new Snap(_step, Hero.AirShotStage, Hero.AirShotReleases, Hero.AirShotCount, Hero.AirShotReleaseHand, Hero.Motion, Hero.AirShotActive, Hero.Z, Hero.X,
                Hero.AirVerticalSpeed, Hero.AirShotKickSpeed, Hero.AttackMotionFile, Hero.CurrentFrame);
            Log.Add(snap);
            return snap;
        }

        /// <summary>第 0 步按跳跃键、第 <paramref name="attackAt"/> 步按攻击键(边沿);<paramref name="held"/> 给每一步攻击键是不是按着(电平)。共 <paramref name="steps"/> 步。</summary>
        public void Run(int steps, Func<int, bool> held = null, int attackAt = AttackStep)
        {
            for (int i = 0; i < steps; i++)
            {
                Held = held != null && held(i);
                Step(0, i == attackAt, i == 0);
            }
        }
    }

    private static List<int> ReleaseSteps(Rig rig)
    {
        var steps = new List<int>();
        long previous = 0;
        foreach (Snap s in rig.Log)
        {
            if (s.Releases > previous)
            {
                steps.Add(s.Step);
            }
            previous = s.Releases;
        }
        return steps;
    }

    // ------------------------------------------------------------------ 节奏

    [Fact]
    public void WhileTheKeyIsHeldTheSequenceRunsOpeningReadyReleaseThreeTimesThenTheHolster()
    {
        var rig = new Rig(_w, Plan());

        rig.Run(100, held: i => i >= AttackStep);

        Assert.Equal(new[] { 25, 35, 45 }, ReleaseSteps(rig));
        // 起手:第 12 步开始,100 毫秒,第 21 步结束、同一步进入第一发的准备
        Assert.Equal(AirShotStage.None, rig.Log[11].Stage);
        Assert.Equal(AirShotStage.Opening, rig.Log[12].Stage);
        Assert.Equal(AirShotStage.Opening, rig.Log[20].Stage);
        Assert.Equal((AirShotStage.Ready, 1), (rig.Log[21].Stage, rig.Log[21].Count));
        Assert.Equal(AirShotStage.Ready, rig.Log[24].Stage);
        // 第 25 步放行(第一发,右手)
        Assert.Equal((AirShotStage.Fired, 1L, 1), (rig.Log[25].Stage, rig.Log[25].Releases, rig.Log[25].Hand));
        Assert.Equal(AirShotStage.Fired, rig.Log[30].Stage);
        // 第 31 步到 tB(放行后 100 毫秒):按着键,进入第二发的准备
        Assert.Equal((AirShotStage.Ready, 2), (rig.Log[31].Stage, rig.Log[31].Count));
        Assert.Equal((AirShotStage.Fired, 2L, 2), (rig.Log[35].Stage, rig.Log[35].Releases, rig.Log[35].Hand));
        Assert.Equal((AirShotStage.Ready, 3), (rig.Log[41].Stage, rig.Log[41].Count));
        Assert.Equal((AirShotStage.Fired, 3L, 1), (rig.Log[45].Stage, rig.Log[45].Releases, rig.Log[45].Hand));
        // 第三发的 tB 在第 51 步:发数够了,不看按键,进入收枪;200 毫秒后(第 71 步)播完回到跳跃
        Assert.Equal(AirShotStage.Fired, rig.Log[50].Stage);
        Assert.Equal(AirShotStage.Holster, rig.Log[51].Stage);
        Assert.Equal(AirShotStage.Holster, rig.Log[70].Stage);
        Assert.Equal((AirShotStage.None, HeroMotion.Jump, false), (rig.Log[71].Stage, rig.Log[71].Motion, rig.Log[71].Active));
        Assert.Equal(3, rig.Log[71].Count);
        Assert.Equal(3L, rig.Hero.AirShotReleases);
        Assert.Equal(3, rig.Hero.AirShotReleaseNumber);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void TheReleaseComesAtTheSameStepWhetherOrNotTheKeyIsHeld(int pattern)
    {
        // 放行只看时间:攻击键一直没按住(只在第 12 步按下一次)、只按到第 20 步、一直按着,第一发都在第 25 步
        var rig = new Rig(_w, Plan());

        rig.Run(40, held: i => pattern == 0 ? false : pattern == 1 ? i >= AttackStep && i <= 20 : i >= AttackStep);

        Assert.Equal(25, ReleaseSteps(rig).First());
        Assert.Equal(AirShotStage.Ready, rig.Log[24].Stage);
        Assert.Equal(AirShotStage.Fired, rig.Log[25].Stage);
    }

    [Theory]
    [InlineData(0, 21)]     // 开火延迟 0:准备一进入就放行,与起手结束同一步
    [InlineData(5, 22)]     // 5 毫秒:第 22 步放行,这一步还剩 5 毫秒带到下一阶段
    [InlineData(40, 25)]
    [InlineData(45, 26)]    // 45 毫秒不是 10 的倍数:第 25 步只攒到 40,第 26 步放行
    [InlineData(100, 31)]
    public void TheReleaseStepFollowsTheDelayInMilliseconds(int delay, int step)
    {
        var rig = new Rig(_w, Plan(delay: delay));

        rig.Run(60, held: i => i >= AttackStep);

        Assert.Equal(step, ReleaseSteps(rig).First());
    }

    [Theory]
    [InlineData(0.5, 35)]   // 起手 100 ÷ 0.5 = 200 毫秒:第 31 步结束,准备 40 毫秒到第 35 步
    [InlineData(1.0, 25)]
    [InlineData(2.0, 20)]   // 起手 50 毫秒:第 16 步结束,第 20 步放行
    [InlineData(4.0, 18)]   // 起手 25 毫秒:第 14 步结束(这一步多出的 5 毫秒带进准备),再攒 35 毫秒,第 18 步放行
    public void TheOpeningAnimationRunsAtTheOpeningSpeed(double opening, int step)
    {
        var rig = new Rig(_w, Plan(opening: opening));

        rig.Run(60, held: i => i >= AttackStep);

        Assert.Equal(step, ReleaseSteps(rig).First());
    }

    [Fact]
    public void WithoutTheKeyTheHeroStaysInTheFiringPoseAndAnyLaterPressContinuesTheSequence()
    {
        var rig = new Rig(_w, Plan());

        rig.Run(100, held: i => i >= 60);                               // 第 12 步只是边沿按下(挥击开始),之后一直松着,到第 60 步才又按住

        Assert.Equal(new[] { 25, 63, 73 }, ReleaseSteps(rig));
        for (int i = 31; i < 60; i++)
        {
            Assert.Equal((AirShotStage.Waiting, 1, 1L), (rig.Log[i].Stage, rig.Log[i].Count, rig.Log[i].Releases));   // 过了 tB 没按键:停在右手的射击姿势
        }
        // 第 60 步按下:这一步就进入第二发的准备(10 毫秒算进去),准备 40 毫秒,第 63 步放行(左手)
        Assert.Equal((AirShotStage.Ready, 2), (rig.Log[60].Stage, rig.Log[60].Count));
        Assert.Equal((AirShotStage.Fired, 2), (rig.Log[63].Stage, rig.Log[63].Hand));
        // 第二发之后 tB 在第 69 步,键还按着:第三发的准备,第 73 步放行(右手)
        Assert.Equal((AirShotStage.Ready, 3), (rig.Log[69].Stage, rig.Log[69].Count));
        Assert.Equal((AirShotStage.Fired, 1), (rig.Log[73].Stage, rig.Log[73].Hand));
    }

    [Theory]
    [InlineData(30, 1)]
    [InlineData(31, 2)]
    public void OnlyAKeyHeldAtOrAfterTheEndOfTheGapCountsAndAnEarlierPressIsNotRemembered(int lastHeldStep, int releases)
    {
        // tB 在第 31 步:第 31 步还按着(同一步检查)就接下一发;第 30 步松开、第 31 步没按,就停在射击姿势
        var rig = new Rig(_w, Plan());

        rig.Run(100, held: i => i >= AttackStep && i <= lastHeldStep);

        Assert.Equal(releases, (int)rig.Hero.AirShotReleases);
        Assert.Equal(releases == 1 ? new[] { 25 } : new[] { 25, 35 }, ReleaseSteps(rig).ToArray());
        Assert.Equal(AirShotStage.Waiting, rig.Log[99].Stage);
    }

    [Theory]
    [InlineData(1, 31, 51)]
    [InlineData(2, 41, 61)]
    [InlineData(3, 51, 71)]
    public void TheShotCapEndsTheSequenceWithTheHolsterEvenWhileTheKeyStaysHeld(int maxShots, int holsterAt, int endsAt)
    {
        var rig = new Rig(_w, Plan(maxShots));

        rig.Run(120, held: i => i >= AttackStep);

        Assert.Equal(maxShots, (int)rig.Hero.AirShotReleases);
        Assert.Equal(AirShotStage.Fired, rig.Log[holsterAt - 1].Stage);
        Assert.Equal(AirShotStage.Holster, rig.Log[holsterAt].Stage);
        Assert.Equal(AirShotStage.Holster, rig.Log[endsAt - 1].Stage);
        Assert.Equal((AirShotStage.None, HeroMotion.Jump), (rig.Log[endsAt].Stage, rig.Log[endsAt].Motion));
        Assert.DoesNotContain(rig.Log.Skip(endsAt), s => s.Active || s.Stage != AirShotStage.None);
    }

    [Fact]
    public void ZeroDelayAndZeroGapStillReleaseAtMostOncePerStep()
    {
        // tA = 0、间隔 = 0:准备一进入就放行、放行就到 tB、按着键又进入下一发——要是不限制,一步里会连放三次。限制后每步一次:第 21、22、23 步
        var rig = new Rig(_w, Plan(3, 0, 0));

        rig.Run(40, held: i => i >= AttackStep);

        Assert.Equal(new[] { 21, 22, 23 }, ReleaseSteps(rig));
        Assert.Equal(new[] { 1, 2, 1 }, new[] { 21, 22, 23 }.Select(i => rig.Log[i].Hand).ToArray());
        Assert.Equal(3L, rig.Hero.AirShotReleases);
        Assert.Equal(AirShotStage.Holster, rig.Log[23].Stage);          // 第三发之后发数够了,同一步进入收枪
    }

    [Fact]
    public void TheCounterIsClearedForEachJumpAndEachJumpGetsItsFullShotCount()
    {
        var rig = new Rig(_w, Plan(2));

        for (int jump = 0; jump < 2; jump++)
        {
            long before = rig.Hero.AirShotReleases;
            for (int i = 0; i < 600; i++)
            {
                rig.Held = i >= AttackStep;
                rig.Step(0, i == AttackStep, i == 0);
                if (i > AttackStep + 100 && rig.Hero.Motion == HeroMotion.Rest)
                {
                    break;                                              // 落地站稳了
                }
            }

            Assert.Equal(2L, rig.Hero.AirShotReleases - before);        // 每次起跳都是 2 发(计数器没有留到下一跳)
            Assert.Equal(2, rig.Hero.AirShotCount);
            Assert.Equal(2, rig.Hero.AirShotReleaseNumber);
        }
        Assert.Equal(2, rig.PlanAsked);                                 // 每次空中攻击开始问一次方案
    }

    // ------------------------------------------------------------------ 打断

    [Fact]
    public void LandingBeforeTheReleaseInterruptsTheSequenceAndNothingIsReleasedLater()
    {
        // 准备要 5 秒,一跳只有 0.85 秒:落地时还没放行。落地后继续按着键,也不会再放
        var rig = new Rig(_w, Plan(delay: 5000), tallJump: false);

        rig.Run(300, held: i => i >= AttackStep);

        Assert.Equal(0L, rig.Hero.AirShotReleases);
        Assert.Contains(rig.Log, s => s.Active && s.Stage == AirShotStage.Ready);   // 前提:序列确实在走
        int landed = rig.Log.FindIndex(s => s.Step > AttackStep && !s.Active);
        Assert.True(landed > AttackStep + 20 && landed < 120, "落地的步号 " + landed);
        Assert.DoesNotContain(rig.Log.Skip(landed), s => s.Active || s.Stage != AirShotStage.None || s.Releases != 0);
        Assert.NotEqual(HeroMotion.JumpAttack, rig.Hero.Motion);
    }

    [Fact]
    public void LandingAfterTheFirstReleaseStopsTheKickAndNoMoreShotsComeOut()
    {
        // 第一发在第 25 步放行,可是间隔 5 秒:一直停在射击姿势里,直到落地打断
        var rig = new Rig(_w, Plan(gap: 5000), tallJump: false);

        rig.Run(300, held: i => i >= AttackStep);

        Assert.Equal(new[] { 25 }, ReleaseSteps(rig));
        int landed = rig.Log.FindIndex(s => s.Step > 25 && !s.Active);
        Assert.InRange(landed, 40, 120);
        Assert.Equal(0.0, rig.Log[landed].Kick);
        double xAtLanding = rig.Log[landed].X;
        Assert.NotEqual(500.0, xAtLanding);                              // 前提:落地之前反冲确实推动过主角
        Assert.All(rig.Log.Skip(landed), s => Assert.Equal(xAtLanding, s.X, 9));    // 落地之后一点也没有再推
        Assert.Equal(1L, rig.Hero.AirShotReleases);
    }

    [Fact]
    public void BeingKnockedDownMidSequenceEndsItAndStopsTheKick()
    {
        var rig = new Rig(_w, Plan());
        rig.Run(28, held: i => i >= AttackStep);
        Assert.Equal((AirShotStage.Fired, -120.0), (rig.Log[27].Stage, rig.Log[27].Kick));      // 前提:第一发放过了,反冲在作用

        Assert.True(rig.Hero.BeginDown());

        Assert.False(rig.Hero.AirShotActive);
        Assert.Equal((AirShotStage.None, 0.0), (rig.Hero.AirShotStage, rig.Hero.AirShotKickSpeed));
        for (int i = 0; i < 60; i++)
        {
            rig.Held = true;
            rig.Hero.Update(10, 0, 0, false, false);
        }
        Assert.Equal(1L, rig.Hero.AirShotReleases);                      // 倒地之后序列不会自己活过来
    }

    // ------------------------------------------------------------------ 反冲与垂直速度

    [Fact]
    public void TheKickPushesTheHeroBackwardsAtTheImpulseTimesTheSpeedFactorUntilTheSequenceEnds()
    {
        // 一发:第 25 步放行,第 31 步到 tB 进入收枪,第 51 步播完。水平速度系数 2.0:反冲 = −60 × 2.0 = −120 像素/秒(面朝右,向后),每步 −1.2 像素
        var rig = new Rig(_w, Plan(1, 40, 60, 1.0, 1.0, 60.0));

        rig.Run(70, held: i => i >= AttackStep);

        Assert.Equal(0.0, rig.Log[24].Kick);
        Assert.Equal(-120.0, rig.Log[25].Kick);
        Assert.Equal(500.0, rig.Log[25].X, 9);                           // 放行那一步 x 没动:反冲从下一步起作用
        Assert.Equal(500.0 - 1.2, rig.Log[26].X, 9);
        Assert.Equal(500.0 - 1.2 * 25, rig.Log[50].X, 9);                // 第 26 到第 50 步共 25 步
        Assert.Equal(500.0 - 1.2 * 26, rig.Log[51].X, 9);                // 第 51 步开头还推了一步,这一步收枪播完、序列结束
        Assert.Equal(0.0, rig.Log[51].Kick);
        Assert.Equal(500.0 - 1.2 * 26, rig.Log[69].X, 9);                // 之后一动不动
    }

    [Theory]
    [InlineData(false, 0, 60.0, 2.0, -120.0)]       // 面朝右、没按方向键:向后(左),大小 60 × 速度系数 2.0
    [InlineData(false, 1, 60.0, 2.0, 0.0)]          // 按住朝向方向(右):不反冲
    [InlineData(false, -1, 60.0, 2.0, -120.0)]      // 按住反向(左):规格还要再加一个属性项,项目里没有对应物,按 0:与没按一样
    [InlineData(true, 0, 60.0, 2.0, 120.0)]         // 面朝左:向后是右
    [InlineData(true, -1, 60.0, 2.0, 0.0)]
    [InlineData(true, 1, 60.0, 2.0, 120.0)]
    [InlineData(false, 0, 60.0, 0.5, -30.0)]        // 速度系数 0.5:60 × 0.5
    [InlineData(false, 0, -30.0, 2.0, 60.0)]        // 冲量为负:R = +30 ≥ 0,朝向前方,大小 30 × 2.0
    [InlineData(false, 1, -30.0, 2.0, 0.0)]         // 按住朝向:R 归零
    [InlineData(false, 0, 0.0, 2.0, 0.0)]
    public void TheKickDirectionAndSizeFollowFacingKeyImpulseAndSpeedFactor(bool facingLeft, int dirAtRelease, double impulse, double speedFactor, double expected)
    {
        var rig = new Rig(_w, Plan(1, 40, 60, 1.0, 1.0, impulse), facingLeft);
        rig.Hero.SpeedFactorX = speedFactor;

        for (int i = 0; i < 27; i++)
        {
            rig.Held = false;
            rig.Step(i == 25 ? dirAtRelease : 0, i == AttackStep, i == 0);       // 只在放行那一步(第 25 步)按方向键
        }

        Assert.Equal(1L, rig.Hero.AirShotReleases);
        Assert.Equal(expected, rig.Log[26].Kick, 9);
    }

    [Theory]
    [InlineData(40, 25, 60.0, false)]
    [InlineData(40, 25, -40.0, false)]
    [InlineData(40, 25, 0.0, false)]
    [InlineData(600, 81, 400.0, false)]     // 准备 600 毫秒:第 81 步放行时已过最高点(垂直速度为负),冲量 400 把它顶回正的
    public void EachReleaseSetsTheVerticalSpeedToTheImpulsePlusHalfTheSpeedBefore(int delay, int step, double impulse, bool tall)
    {
        var rig = new Rig(_w, Plan(1, delay, 60, 1.0, 1.0, impulse), tallJump: tall);

        rig.Run(step + 3, held: i => i >= AttackStep);

        Assert.Equal(new[] { step }, ReleaseSteps(rig));
        double g = rig.Hero.JumpGravity;
        double before = rig.Log[step - 1].Vz;                            // 上一步结束时的垂直速度
        Assert.Equal(impulse + 0.5 * (before - g * 0.010), rig.Log[step].Vz, 9);       // 放行这一步:先过重力,再套公式
        Assert.Equal(rig.Log[step].Vz - g * 0.010, rig.Log[step + 1].Vz, 9);             // 下一步只有重力
        if (delay == 600)
        {
            Assert.True(before < 0, "前提:放行时已经在下落,垂直速度 " + before);
            Assert.True(rig.Log[step].Vz > 0);
            Assert.True(rig.Log[step + 1].Z > rig.Log[step].Z);          // 被顶回上升
        }
    }

    [Fact]
    public void EveryReleaseOfAMultiShotSequenceAppliesTheFormulaAgain()
    {
        var rig = new Rig(_w, Plan(3, 40, 60, 1.0, 1.0, 60.0));

        rig.Run(60, held: i => i >= AttackStep);

        double g = rig.Hero.JumpGravity;
        foreach (int step in new[] { 25, 35, 45 })
        {
            Assert.Equal(60.0 + 0.5 * (rig.Log[step - 1].Vz - g * 0.010), rig.Log[step].Vz, 9);
        }
    }

    // ------------------------------------------------------------------ 画面

    [Fact]
    public void TheDisplayedMotionFollowsOpeningReadyRightLeftAndHolster()
    {
        // 两发,收枪速度 0.5(400 毫秒):第 25、35 步放行(右、左),第 41 步进入收枪,第 81 步播完
        var rig = new Rig(_w, Plan(2, 40, 60, 1.0, 0.5, 60.0));

        rig.Run(100, held: i => i >= AttackStep);

        Assert.Equal(new[] { 25, 35 }, ReleaseSteps(rig));
        Assert.Equal(("jumpattack.ani", 0), (rig.Log[12].File, rig.Log[12].Frame));
        Assert.Equal("jumpattack.ani", rig.Log[20].File);
        Assert.Equal(("gs_ready.ani", 0), (rig.Log[21].File, rig.Log[21].Frame));
        Assert.Equal("gs_ready.ani", rig.Log[24].File);
        Assert.Equal(("gs_right.ani", 0), (rig.Log[25].File, rig.Log[25].Frame));        // 右手:两帧各 50 毫秒,放行起算
        Assert.Equal(("gs_right.ani", 0), (rig.Log[29].File, rig.Log[29].Frame));        // 放行后 40 毫秒
        Assert.Equal(("gs_right.ani", 1), (rig.Log[30].File, rig.Log[30].Frame));        // 放行后 50 毫秒:第 1 帧
        Assert.Equal("gs_ready.ani", rig.Log[31].File);                                   // 第 31 步 tB:第二发的准备
        Assert.Equal(("gs_left.ani", 0), (rig.Log[35].File, rig.Log[35].Frame));         // 左手
        Assert.Equal(("gs_left.ani", 1), (rig.Log[40].File, rig.Log[40].Frame));
        Assert.Equal(("gs_end.ani", 0), (rig.Log[41].File, rig.Log[41].Frame));          // 收枪:两帧各 100 毫秒,速度 0.5 → 第 1 帧在 200 毫秒墙钟之后
        Assert.Equal(("gs_end.ani", 0), (rig.Log[60].File, rig.Log[60].Frame));          // 收枪 190 毫秒:动画 95 毫秒
        Assert.Equal(("gs_end.ani", 1), (rig.Log[61].File, rig.Log[61].Frame));          // 200 毫秒:动画 100 毫秒
        Assert.Equal("gs_end.ani", rig.Log[80].File);
        Assert.Null(rig.Log[81].File);                                                     // 400 毫秒播完:回到跳跃,不在攻击里了
        Assert.Equal(HeroMotion.Jump, rig.Log[81].Motion);
    }

    [Fact]
    public void TheAnimationClockRunsAtTheAttackAnimationRate()
    {
        // 攻速倍率 2.0(方案里的时间已经按它缩短:起手速度 2.0、tA = 20、间隔 100):墙钟每过 10 毫秒,动画走 20 毫秒
        var rig = new Rig(_w, Plan(1, 20, 100, 2.0, 2.0, 60.0));
        rig.Hero.AttackAnimationRate = 2.0;

        rig.Run(40, held: i => i >= AttackStep);

        // 起手 50 毫秒:第 16 步结束;准备 20 毫秒:第 18 步放行(右手)
        Assert.Equal(new[] { 18 }, ReleaseSteps(rig));
        Assert.Equal(("gs_right.ani", 0), (rig.Log[18].File, rig.Log[18].Frame));
        Assert.Equal(("gs_right.ani", 0), (rig.Log[20].File, rig.Log[20].Frame));         // 放行后 20 毫秒墙钟 = 动画 40 毫秒
        Assert.Equal(("gs_right.ani", 1), (rig.Log[21].File, rig.Log[21].Frame));         // 放行后 30 毫秒墙钟 = 动画 60 毫秒 ≥ 50:第 1 帧(倍率 1.0 要到第 30 步)
    }

    // ------------------------------------------------------------------ 没有序列的路径

    [Fact]
    public void WithoutAPlanTheAirAttackIsThePlainOneAndEndsAfterItsOwnAnimation()
    {
        foreach (Func<Rig, Rig> arrange in new Func<Rig, Rig>[]
        {
            r => r,                                                       // 方案委托返回 null
            r =>
            {
                r.Hero.AirShotPlanSource = null;                          // 没挂方案委托
                return r;
            },
        })
        {
            var rig = arrange(new Rig(_w, null));

            rig.Run(40, held: i => i >= AttackStep);

            Assert.Equal(0L, rig.Hero.AirShotReleases);
            Assert.DoesNotContain(rig.Log, s => s.Active || s.Stage != AirShotStage.None);
            Assert.Equal(("jumpattack.ani", HeroMotion.JumpAttack), (rig.Log[12].File, rig.Log[12].Motion));
            Assert.Equal("jumpattack.ani", rig.Log[20].File);
            Assert.Equal(HeroMotion.Jump, rig.Log[21].Motion);            // 一帧 100 毫秒:第 21 步播完回到跳跃
        }
    }

    [Fact]
    public void ThePlanIsAskedOncePerAirAttackAndNotAgainForASecondPressInTheSameJump()
    {
        var rig = new Rig(_w, null);

        rig.Run(60, held: i => i >= AttackStep);
        Assert.Equal(1, rig.PlanAsked);
        rig.Step(0, true, false);                                         // 同一跳里再按一次攻击键:这一跳的空中攻击已经用掉了
        Assert.Equal(1, rig.PlanAsked);
    }

    [Fact]
    public void WithoutTheFourEtcMotionsThePlanIsIgnoredAndTheAirAttackIsThePlainOne()
    {
        using var world = new GunnerLookWorld(GunShotSpec.WithoutAirMotions, 2);
        var rig = new Rig(world, Plan());

        rig.Run(60, held: i => i >= AttackStep);

        Assert.Equal(1, rig.PlanAsked);                                    // 问了
        Assert.Equal(0L, rig.Hero.AirShotReleases);                        // 可是动作读不到:不走序列
        Assert.DoesNotContain(rig.Log, s => s.Active || s.Stage != AirShotStage.None);
        Assert.Equal(HeroMotion.Jump, rig.Log[21].Motion);
    }

    [Fact]
    public void ASkillTakingOverTheAirAttackNeverAsksForAPlan()
    {
        var rig = new Rig(_w, Plan());
        rig.Run(AttackStep, held: _ => false);                             // 起跳、离地,还没按攻击键

        bool begun = rig.Hero.BeginJumpAttackSkill(77, TownHero.EtcJumpAttackReady);     // 直接放一个空中攻击强化类技能(借 etc 5 当它的动作)

        Assert.True(begun);
        Assert.Equal(0, rig.PlanAsked);
        Assert.False(rig.Hero.AirShotActive);
        for (int i = 0; i < 30; i++)
        {
            rig.Held = true;
            rig.Step(0, false, false);
        }
        Assert.Equal(0L, rig.Hero.AirShotReleases);
        Assert.Equal(0, rig.PlanAsked);
    }
}

/// <summary>空中开枪方案的参数校验(G-2b,<see cref="AirShotPlan"/>):越界的参数抛 <see cref="ArgumentOutOfRangeException"/>,边界值(一发、零时间、负冲量)是好的。</summary>
public class AirShotPlanTests
{
    [Fact]
    public void TheBoundaryValuesAreAccepted()
    {
        var plan = new AirShotPlan(1, 0, 0, 0.001, 0.001, -5.0);

        Assert.Equal((1, 0, 0, 0.001, 0.001, -5.0), (plan.MaxShots, plan.DelayMs, plan.GapMs, plan.OpeningSpeed, plan.HolsterSpeed, plan.Impulse));
    }

    [Fact]
    public void ZeroImpulseIsAccepted()
    {
        Assert.Equal(0.0, new AirShotPlan(2, 10, 10, 1.0, 1.0, 0.0).Impulse);
    }

    [Theory]
    [InlineData(0, 0, 0, 1.0, 1.0, 0.0, "maxShots")]
    [InlineData(-1, 0, 0, 1.0, 1.0, 0.0, "maxShots")]
    [InlineData(1, -1, 0, 1.0, 1.0, 0.0, "delayMs")]
    [InlineData(1, 0, -1, 1.0, 1.0, 0.0, "gapMs")]
    [InlineData(1, 0, 0, 0.0, 1.0, 0.0, "openingSpeed")]
    [InlineData(1, 0, 0, -1.0, 1.0, 0.0, "openingSpeed")]
    [InlineData(1, 0, 0, double.NaN, 1.0, 0.0, "openingSpeed")]
    [InlineData(1, 0, 0, double.PositiveInfinity, 1.0, 0.0, "openingSpeed")]
    [InlineData(1, 0, 0, 1.0, 0.0, 0.0, "holsterSpeed")]
    [InlineData(1, 0, 0, 1.0, -1.0, 0.0, "holsterSpeed")]
    [InlineData(1, 0, 0, 1.0, double.NaN, 0.0, "holsterSpeed")]
    [InlineData(1, 0, 0, 1.0, double.PositiveInfinity, 0.0, "holsterSpeed")]
    [InlineData(1, 0, 0, 1.0, 1.0, double.NaN, "impulse")]
    [InlineData(1, 0, 0, 1.0, 1.0, double.PositiveInfinity, "impulse")]
    [InlineData(1, 0, 0, 1.0, 1.0, double.NegativeInfinity, "impulse")]
    public void AnOutOfRangeParameterIsRefusedByName(int maxShots, int delay, int gap, double opening, double holster, double impulse, string parameter)
    {
        var e = Assert.Throws<ArgumentOutOfRangeException>(() => new AirShotPlan(maxShots, delay, gap, opening, holster, impulse));

        Assert.Equal(parameter, e.ParamName);
    }
}
