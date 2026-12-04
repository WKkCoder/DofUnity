using Dnf.Data;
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

    /// <summary><c>MotionMs</c> 与 <c>AnimMs</c> 是主角的动作时钟(<see cref="TownHero.MotionMs"/>)与乘了播放倍率的动画时钟(<see cref="TownHero.AttackAnimationMs"/>);<c>AniFrames</c>、<c>AniDelay</c> 是此刻动画对象的帧数与第 0 帧的延时(区分是哪个 .ani)。</summary>
    private readonly record struct Snap(int Step, AirShotStage Stage, long Releases, int Count, int Hand, HeroMotion Motion, bool Active, double Z, double X, double Vz, double Kick, string File, int Frame,
        long MotionMs = 0, long AnimMs = 0, int AniFrames = 0, int AniDelay = 0, double Y = 0.0, bool Left = false);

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

        public Snap Step(int dirX, bool attack, bool jump, double deltaMs = 10, int dirY = 0)
        {
            _step++;
            Hero.Update(deltaMs, dirX, dirY, attack, jump);
            AniFile ani = Hero.CurrentAni;
            var snap = new Snap(_step, Hero.AirShotStage, Hero.AirShotReleases, Hero.AirShotCount, Hero.AirShotReleaseHand, Hero.Motion, Hero.AirShotActive, Hero.Z, Hero.X,
                Hero.AirVerticalSpeed, Hero.AirShotKickSpeed, Hero.AttackMotionFile, Hero.CurrentFrame,
                Hero.MotionMs, Hero.AttackAnimationMs, ani == null ? 0 : ani.Frames.Length, ani == null || ani.Frames.Length == 0 ? 0 : ani.Frames[0].DelayMs, Hero.Y, Hero.FacingLeft);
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

    // ------------------------------------------------------------------ 变异测试补的缺口(G-2b 步 8):动作时钟、等待姿势、长步、上一跳的残留、读不到的动作、跳跃姿势的记账

    [Fact]
    public void TheMotionClockOfEachStageIsItsStageClockTimesTheStageSpeedOverTheAttackAnimationRateWhereThatApplies()
    {
        // 攻速倍率 4.0,起手与收枪速度 2.0,一发(tA = 40、间隔 60):起手 100 ÷ 2.0 = 50 毫秒(第 12 到 16 步),第 20 步放行,第 26 步到 tB 进入收枪(200 ÷ 2.0 = 100 毫秒),第 36 步播完。
        // 动作时钟(_motionMs):起手与收枪 = 阶段墙钟 × 阶段速度 ÷ 倍率;准备按墙钟;射击从放行(墙钟 tA)起算;动画时钟 = 动作时钟 × 倍率
        var rig = new Rig(_w, Plan(1, 40, 60, 2.0, 2.0, 60.0));
        rig.Hero.AttackAnimationRate = 4.0;

        rig.Run(40, held: i => i >= AttackStep);

        Assert.Equal(new[] { 20 }, ReleaseSteps(rig));
        Assert.Equal(AirShotStage.Holster, rig.Log[26].Stage);
        Assert.Equal(AirShotStage.None, rig.Log[36].Stage);
        // 起手:第 14 步墙钟 30 毫秒 → 动作时钟 30 × 2.0 ÷ 4.0 = 15、动画时钟 15 × 4.0 = 60(= 墙钟 × 起手速度);第 15 步 40 毫秒 → 20 / 80
        Assert.Equal((15L, 60L), (rig.Log[14].MotionMs, rig.Log[14].AnimMs));
        Assert.Equal((20L, 80L), (rig.Log[15].MotionMs, rig.Log[15].AnimMs));
        // 准备:第 18 步准备了 20 毫秒 → 动作时钟 20、动画时钟 80;第 19 步 30 → 30 / 120
        Assert.Equal((20L, 80L), (rig.Log[18].MotionMs, rig.Log[18].AnimMs));
        Assert.Equal((30L, 120L), (rig.Log[19].MotionMs, rig.Log[19].AnimMs));
        // 射击:第 22 步放行后 20 毫秒(墙钟 60 − tA 40)→ 20 / 80
        Assert.Equal((20L, 80L), (rig.Log[22].MotionMs, rig.Log[22].AnimMs));
        // 收枪:第 30 步收枪 40 毫秒 → 动作时钟 40 × 2.0 ÷ 4.0 = 20、动画时钟 80;第 33 步 70 毫秒 → 35 / 140
        Assert.Equal((20L, 80L), (rig.Log[30].MotionMs, rig.Log[30].AnimMs));
        Assert.Equal((35L, 140L), (rig.Log[33].MotionMs, rig.Log[33].AnimMs));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-2.0)]
    public void ANonPositiveAttackAnimationRateIsTreatedAsNormalWhenSettingTheMotionClock(double rate)
    {
        // 倍率不是正数:动作时钟按 1.0 算(除零、反向都不行)。起手速度 2.0:第 14 步墙钟 30 毫秒 → 60;收枪速度 2.0:第 30 步收枪 40 毫秒 → 80
        var rig = new Rig(_w, Plan(1, 40, 60, 2.0, 2.0, 60.0));
        rig.Hero.AttackAnimationRate = rate;

        rig.Run(40, held: i => i >= AttackStep);

        Assert.Equal(60L, rig.Log[14].MotionMs);
        Assert.Equal(30L, rig.Log[19].MotionMs);
        Assert.Equal(80L, rig.Log[30].MotionMs);
    }

    [Fact]
    public void WhileWaitingForTheKeyTheHandsShotAnimationKeepsPlayingAndItsClockKeepsRunning()
    {
        var rig = new Rig(_w, Plan());                                    // 3 发,tA 40、tB 100

        rig.Run(60, held: _ => false);                                    // 第 12 步只是边沿按下,之后一直松着:第 25 步放行右手,第 31 步到 tB 没按键,停在射击姿势

        Assert.Equal(new[] { 25 }, ReleaseSteps(rig));
        Assert.Equal(("gs_right.ani", 1), (rig.Log[31].File, rig.Log[31].Frame));        // 放行后 60 毫秒:第 1 帧
        for (int i = 31; i < 60; i++)
        {
            Snap s = rig.Log[i];
            Assert.Equal(AirShotStage.Waiting, s.Stage);
            Assert.Equal("gs_right.ani", s.File);
            Assert.Equal(60L + (i - 31) * 10L, s.MotionMs);               // 射击动作的时钟从放行(墙钟 tA = 40)起算,等待时接着走
        }
    }

    [Fact]
    public void WithoutAHeldDelegateOnlyAnEdgePressOnTheStepOfTheGapsEndContinuesTheSequence()
    {
        var rig = new Rig(_w, Plan());
        rig.Hero.AirShotAttackHeld = null;                                // 宿主没挂"按住"委托:只认这一步的边沿按下

        for (int i = 0; i < 60; i++)
        {
            rig.Step(0, i == AttackStep || i == 31, i == 0);              // 第 12 步挥击开始;第 31 步(第一发的 tB)再按一下
        }

        Assert.Equal(new[] { 25, 35 }, ReleaseSteps(rig));                // 第 31 步的边沿算按着:接第二发;第二发的 tB(第 41 步)没有按键:停在射击姿势
        Assert.Equal(AirShotStage.Waiting, rig.Log[41].Stage);
        Assert.Equal(AirShotStage.Waiting, rig.Log[59].Stage);
        Assert.Equal(2L, rig.Hero.AirShotReleases);
    }

    [Fact]
    public void ALongStepReleasesOnlyOnceAndTheNextShotIsDueAtTheStartOfTheNextStep()
    {
        var rig = new Rig(_w, Plan());                                    // 3 发,tA 40、间隔 60、起手 100
        rig.Held = true;
        for (int i = 0; i < AttackStep; i++)
        {
            rig.Step(0, false, i == 0);                                   // 起跳、离地(第 12 步之前不按攻击键)
        }
        rig.Step(0, true, false);                                         // 第 12 步:挥击开始,起手走了 10 毫秒

        // 第 13 步一步走 260 毫秒:起手余 90 → 第一发的准备 40 → 放行(这一步唯一的一次)→ 到 tB 再 60 → 按着键进入第二发的准备;
        // 准备 40 的时间够了,可是这一步已经放过,时钟定在 tA、余下的 30 毫秒不要
        Snap big = rig.Step(0, false, false, deltaMs: 260);

        Assert.Equal((AirShotStage.Ready, 2, 1L, 1), (big.Stage, big.Count, big.Releases, big.Hand));
        Assert.Equal(40L, big.MotionMs);
        // 下一步(10 毫秒)开头就放第二发(左手)
        Snap next = rig.Step(0, false, false);
        Assert.Equal((AirShotStage.Fired, 2L, 2), (next.Stage, next.Releases, next.Hand));
    }

    [Fact]
    public void ACrawlingHolsterEndsTheSequenceRightWhenItsAnimationIsDoneAndTheHeroGoesBackToJumping()
    {
        // 收枪速度 20:200 ÷ 20 = 10 毫秒。第 31 步到 tB 进入收枪,第 32 步播完——此刻主角就回到跳跃,不再是空中攻击
        // (动作时钟只有 10 × 20 = 200 的百分之几,不到空中攻击自己的 100 毫秒:靠"回到跳跃"这一行本身,而不是靠普通空中攻击的播完判断)
        var rig = new Rig(_w, Plan(1, 40, 60, 1.0, 20.0, 60.0));

        rig.Run(60, held: i => i >= AttackStep);

        Assert.Equal(AirShotStage.Fired, rig.Log[30].Stage);
        Assert.Equal((AirShotStage.Holster, HeroMotion.JumpAttack), (rig.Log[31].Stage, rig.Log[31].Motion));
        Assert.Equal((AirShotStage.None, HeroMotion.Jump, false), (rig.Log[32].Stage, rig.Log[32].Motion, rig.Log[32].Active));
        Assert.DoesNotContain(rig.Log.Skip(32), s => s.Motion == HeroMotion.JumpAttack);
    }

    /// <summary>再起跳一次(第 0 步跳、第 12 步攻击、攻击键一直按着),跑 <paramref name="steps"/> 步;返回这一跳的 Log 起点。</summary>
    private static int JumpOnce(Rig rig, int steps)
    {
        int start = rig.Log.Count;
        rig.Run(steps, held: i => i >= AttackStep);
        return start;
    }

    [Fact]
    public void AnInterruptedSequenceLeavesNoKickAndNoHandBehindForTheNextJump()
    {
        // 第一跳:第 25 步放行右手(反冲 −120),间隔 5 秒:一直停在射击姿势里,落地把序列打断(手停在右手、反冲速度还是 −120)
        var rig = new Rig(_w, Plan(gap: 5000), tallJump: false);
        JumpOnce(rig, 300);
        Assert.Equal(new[] { 25 }, ReleaseSteps(rig));
        Assert.Equal(HeroMotion.Rest, rig.Hero.Motion);
        double standingAt = rig.Hero.X;

        // 第二跳:正常的节奏(3 发,tA 40、间隔 60)
        rig.Plan = Plan();
        int start = JumpOnce(rig, 40);

        // 起手与准备里没有反冲(上一跳留下的 −120 不能带过来),主角一动不动
        for (int j = 0; j < 25; j++)
        {
            Assert.Equal(0.0, rig.Log[start + j].Kick);
            Assert.Equal(standingAt, rig.Log[start + j].X, 9);
        }
        // 第二跳的第一发(第 25 步)是右手、计数从 1 数(上一跳停在右手,手与计数都不能带过来)
        Snap first = rig.Log[start + 25];
        Assert.Equal((AirShotStage.Fired, 2L, 1, 1), (first.Stage, first.Releases, first.Hand, first.Count));
        Assert.Equal(-120.0, first.Kick);
    }

    [Fact]
    public void AnInterruptedSequenceDoesNotKeepRunningIntoANextJumpWhoseAirAttackHasNoPlan()
    {
        var rig = new Rig(_w, Plan(gap: 5000), tallJump: false);
        JumpOnce(rig, 300);
        Assert.Equal(1L, rig.Hero.AirShotReleases);

        rig.Plan = null;                                                  // 第二跳:方案委托返回 null(这一击没有序列)
        int start = JumpOnce(rig, 40);

        Assert.Equal(1L, rig.Hero.AirShotReleases);
        Assert.DoesNotContain(rig.Log.Skip(start), s => s.Active || s.Stage != AirShotStage.None || s.Kick != 0.0);
        Assert.Equal(("jumpattack.ani", HeroMotion.JumpAttack), (rig.Log[start + 12].File, rig.Log[start + 12].Motion));      // 普通的空中攻击
        Assert.Equal(HeroMotion.Jump, rig.Log[start + 21].Motion);        // 一帧 100 毫秒:第 21 步播完回到跳跃
    }

    [Fact]
    public void AfterTheSequenceIsInterruptedTheAirAttackDurationIsTheOrdinaryOneAgain()
    {
        // 准备要 5 秒、一跳只有 0.85 秒:落地时序列还停在"准备"(准备动画是一帧定住 10 秒)
        var rig = new Rig(_w, Plan(delay: 5000), tallJump: false);

        JumpOnce(rig, 300);

        Assert.Contains(rig.Log, s => s.Active && s.Stage == AirShotStage.Ready);        // 前提:序列确实停在过"准备"
        Assert.False(rig.Hero.AirShotActive);
        Assert.Equal((double)GunShots.OpeningAniMs, rig.Hero.JumpAttackDurationMs);      // 空中攻击自己的动画一帧 100 毫秒,不是准备动画的 10 秒
    }

    [Theory]
    [InlineData(TownHero.EtcJumpAttackReady)]
    [InlineData(TownHero.EtcJumpAttackRight)]
    [InlineData(TownHero.EtcJumpAttackLeft)]
    [InlineData(TownHero.EtcJumpAttackEnd)]
    public void IfAnyOneOfTheFourEtcMotionsIsUnreadableThePlanIsIgnoredAndTheAirAttackIsThePlainOne(int missing)
    {
        // 另外三个都读得到:序列要四个动作齐了才走(只缺一个也不行)
        using var world = new GunnerLookWorld(GunShotSpec.WithoutAirMotion(missing), 2);
        var rig = new Rig(world, Plan());

        rig.Run(60, held: i => i >= AttackStep);

        Assert.Equal(1, rig.PlanAsked);
        Assert.Equal(0L, rig.Hero.AirShotReleases);
        Assert.DoesNotContain(rig.Log, s => s.Active || s.Stage != AirShotStage.None);
        Assert.Equal(("jumpattack.ani", HeroMotion.JumpAttack), (rig.Log[12].File, rig.Log[12].Motion));
        Assert.Equal(HeroMotion.Jump, rig.Log[21].Motion);
    }

    [Fact]
    public void EachStageDrawsItsOwnAnimationObject()
    {
        var rig = new Rig(_w, Plan(2, 40, 60, 1.0, 0.5, 60.0));

        rig.Run(100, held: i => i >= AttackStep);

        // (帧数, 第 0 帧延时):空中攻击自己 (1, 100)、准备 (1, 10000)、右手与左手 (2, 50)、收枪 (2, 100)
        Assert.Equal((1, GunShots.OpeningAniMs), (rig.Log[12].AniFrames, rig.Log[12].AniDelay));
        Assert.Equal((1, GunShots.ReadyHoldMs), (rig.Log[21].AniFrames, rig.Log[21].AniDelay));
        Assert.Equal((2, GunShots.HandFrameMs), (rig.Log[25].AniFrames, rig.Log[25].AniDelay));
        Assert.Equal((2, GunShots.HandFrameMs), (rig.Log[35].AniFrames, rig.Log[35].AniDelay));
        Assert.Equal((2, GunShots.EndFrameMs), (rig.Log[41].AniFrames, rig.Log[41].AniDelay));
    }

    [Theory]
    [InlineData(0.0)]       // 放行时在下落,冲量 0:垂直速度减半、仍在下落——下落姿势的循环接着最高点以来的时间走
    [InlineData(900.0)]     // 冲量 900:被顶回上升(再过一个最高点才又下落):上升的姿势(停留帧),新的最高点以来的时间重新算
    public void AReleaseWhileFallingNeverUpsetsTheJumpPoseBookkeeping(double impulse)
    {
        // 高跳,准备 1500 毫秒:放行在第 171 步,主角早已过了最高点(第 137 步);序列在第 197 步结束,回到跳跃姿势
        var rig = new Rig(_w, Plan(1, 1500, 60, 1.0, 1.0, impulse));

        rig.Run(300, held: i => i >= AttackStep);

        Assert.Equal(new[] { 171 }, ReleaseSteps(rig));
        Assert.Equal(HeroMotion.Jump, rig.Log[197].Motion);
        // 跳跃姿势的参照(只用每步记下的垂直速度):过了最高点(垂直速度 ≤ 0)就在下落,下落姿势按"最高点以来的时间"在两帧间循环(一圈 180 毫秒,前 100 毫秒是下落第 1 帧);
        // 被顶回上升(垂直速度又为正)就不在下落,姿势是上升的停留帧
        double g = rig.Hero.JumpGravity;
        int fallFrame = rig.Hero.JumpFallFrame;
        bool descending = false;
        int apexStep = 0;
        double sinceApex = 0.0;
        int checkedSteps = 0;
        int risingSteps = 0;
        foreach (Snap s in rig.Log.Where(x => x.Z > 0.0))
        {
            if (!descending && s.Vz <= 0.0)
            {
                descending = true;
                apexStep = s.Step;
                sinceApex = -s.Vz / g * 1000.0;
            }
            else if (descending && s.Vz > 0.0)
            {
                descending = false;
            }
            if (s.Motion != HeroMotion.Jump || s.Step < 197)
            {
                continue;
            }
            int expected = descending
                ? (((long)(sinceApex + 10.0 * (s.Step - apexStep))) % 180 < 100 ? fallFrame : fallFrame + 1)
                : fallFrame - 1;
            Assert.True(expected == s.Frame, "第 " + s.Step + " 步的姿势帧 " + s.Frame + ",参照 " + expected + (descending ? "(下落)" : "(上升)"));
            checkedSteps++;
            risingSteps += descending ? 0 : 1;
        }
        Assert.True(checkedSteps > 50, "核对了 " + checkedSteps + " 步");
        Assert.Equal(impulse > 0.0, risingSteps > 0);
    }

    // ------------------------------------------------------------------ 序列期间的键使能(M3a D2:原版状态 7 只使能攻击键)

    /// <summary>从第 12 步(起手那一步)起按住指定的方向键、攻击键一直按着,跑 <paramref name="steps"/> 步;第 0 步起跳。</summary>
    private static void RunHoldingDirection(Rig rig, int steps, int dirX, int dirY)
    {
        for (int i = 0; i < steps; i++)
        {
            bool on = i >= AttackStep;
            rig.Held = on;
            rig.Step(on ? dirX : 0, i == AttackStep, i == 0, dirY: on ? dirY : 0);
        }
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    [InlineData(0, -1)]
    [InlineData(-1, 1)]
    [InlineData(1, -1)]
    public void DirectionKeysNeitherMoveNorTurnTheHeroWhileTheSequenceRuns(int dirX, int dirY)
    {
        // 一发、冲量 0(没有反冲):第 12 步起手、第 25 步放行、第 31 步到 tB 进收枪、第 51 步收枪播完回跳跃(节奏同上面的反冲测试)。
        // 第 12 到 51 步一直按着方向键:位置与朝向一点不动(起手那一步也不走:起手在同一步的位移之前);第 52 步序列已结束,方向键又管用:按引擎常量走一步、转向
        var rig = new Rig(_w, Plan(1, 40, 60, 1.0, 1.0, 0.0));

        RunHoldingDirection(rig, 53, dirX, dirY);

        Assert.Equal(1L, rig.Hero.AirShotReleases);
        Assert.True(rig.Log[50].Active);
        Assert.Equal((false, HeroMotion.Jump), (rig.Log[51].Active, rig.Log[51].Motion));
        Assert.All(rig.Log.Take(52), s => Assert.Equal((500.0, 100.0, false), (s.X, s.Y, s.Left)));
        bool diagonal = dirX != 0 && dirY != 0;
        double stepX = dirX * (diagonal ? TownHero.EngineWalkDiagonalX : TownHero.EngineWalkX) * rig.Hero.SpeedFactorX * 0.01;
        double stepY = dirY * (diagonal ? TownHero.EngineAirDiagonalY : TownHero.EngineAirY) * rig.Hero.SpeedFactorY * 0.01;
        Assert.Equal(500.0 + stepX, rig.Log[52].X, 9);
        Assert.Equal(100.0 + stepY, rig.Log[52].Y, 9);
        Assert.Equal(dirX < 0, rig.Log[52].Left);
    }

    [Theory]
    [InlineData(false, 1, 0.0)]         // 面朝右,整段按着 →:放行那一刻按着朝向方向键,反冲 0(G-2b 已有的规则,保持)
    [InlineData(false, -1, -120.0)]     // 面朝右,整段按着 ←:按反向(规格里没有对应物,与没按一样):反冲 −60 × 2.0
    [InlineData(true, -1, 0.0)]
    [InlineData(true, 1, 120.0)]
    public void TheKickStillReadsTheDirectionKeysAtTheReleaseInstantWhileTheyAreHeldThroughTheWholeSequence(bool facingLeft, int dirX, double expectedKick)
    {
        // 位置只来自反冲(每步 kick × 0.01),方向键不再叠加位移;朝向也不被方向键改
        var rig = new Rig(_w, Plan(1, 40, 60, 1.0, 1.0, 60.0), facingLeft);

        RunHoldingDirection(rig, 52, dirX, 0);

        Assert.Equal(1L, rig.Hero.AirShotReleases);
        Assert.Equal(expectedKick, rig.Log[25].Kick, 9);
        Assert.Equal(500.0, rig.Log[25].X, 9);                           // 放行那一步 x 没动:反冲从下一步起作用
        for (int k = 26; k <= 50; k++)
        {
            Assert.Equal(500.0 + expectedKick * 0.01 * (k - 25), rig.Log[k].X, 9);
        }
        Assert.Equal(500.0 + expectedKick * 0.01 * 26, rig.Log[51].X, 9);   // 第 51 步开头还推一步,这一步序列结束
        Assert.All(rig.Log, s => Assert.Equal(facingLeft, s.Left));
    }

    [Theory]
    [InlineData(true)]      // 方案委托挂着但这一击没有方案(返回 null)
    [InlineData(false)]     // 方案委托没挂
    public void AnOrdinaryAirAttackStillMovesWithTheDirectionKeysAndTurnsAfterTheSwing(bool sourceAttached)
    {
        // 普通空中攻击(不是序列)一字不变:第 12 到 20 步是挥击(一帧 100 毫秒,第 21 步播完回跳跃),方向键 ← 照常走位(每步 −143 × 2.0 × 0.01 = −2.86)、挥击中不转身;
        // 第 22 步起 Jump 状态才转向左
        var rig = new Rig(_w, null);
        if (!sourceAttached)
        {
            rig.Hero.AirShotPlanSource = null;
        }

        RunHoldingDirection(rig, 24, -1, 0);

        Assert.Equal(sourceAttached ? 1 : 0, rig.PlanAsked);
        Assert.DoesNotContain(rig.Log, s => s.Active || s.Stage != AirShotStage.None);
        for (int k = 12; k <= 20; k++)
        {
            Assert.Equal((HeroMotion.JumpAttack, false), (rig.Log[k].Motion, rig.Log[k].Left));
        }
        for (int k = 12; k <= 22; k++)
        {
            Assert.Equal(500.0 - 2.86 * (k - 11), rig.Log[k].X, 9);
        }
        Assert.Equal((HeroMotion.Jump, false), (rig.Log[21].Motion, rig.Log[21].Left));
        Assert.Equal((HeroMotion.Jump, true), (rig.Log[22].Motion, rig.Log[22].Left));
    }

    [Fact]
    public void TheJumpKeyIsMeaninglessWhileTheSequenceRuns()
    {
        // 同样的输入,只多在序列期间反复按跳跃键:每一步的快照(位置、速度、阶段、放行、动画)逐项相同
        var plain = new Rig(_w, Plan());
        var pressed = new Rig(_w, Plan());
        for (int i = 0; i < 80; i++)
        {
            bool on = i >= AttackStep;
            plain.Held = on;
            pressed.Held = on;
            plain.Step(0, i == AttackStep, i == 0);
            pressed.Step(0, i == AttackStep, i == 0 || (i >= 14 && i % 3 == 0));
        }

        Assert.Equal(new[] { 25, 35, 45 }, ReleaseSteps(pressed));
        Assert.Equal(plain.Log, pressed.Log);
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
