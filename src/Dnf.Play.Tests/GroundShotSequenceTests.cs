using Dnf.Data;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 主角的地面开枪链(M3a,<c>TownHero.GroundShot.cs</c>;规则来自台账 E-517 第 (3)(4) 条的 5 步链):挥击 1 → 连发(tA 放行、tB 看键续发)→ 挥击 2 → 终结弹 → 换弹 → 回站立,
/// 以及取消规则(方向键无效、跳跃键只清"攻击键使能"、缓冲的按下、受击等外部打断)。
/// 这里直接驱动一个站着的主角(<see cref="GunnerShapedFixture.CreateHero"/>)与手工给的方案(<see cref="GroundShotPlan"/>),不经过会话与枪资料表;
/// 每步 10 毫秒,期望的步号全是手算的字面数。
/// <para>
/// 手算的底稿(方案:连发长度 5、tA = 40、间隔 = 60、挥击与换弹速度 1.0,于是普通发 3 发、tB = 100、连发尾巴 = 100 + 250 = 350、终结弹尾巴 = 100 + 100 = 200;
/// 两段挥击的时长取自夹具:挥击 1 是最后一帧的起点 100 + 100 = 200 毫秒,挥击 2 是 100 + 200 + 50 × 4 = 500 毫秒,换弹两帧共 90 + 130 = 220 毫秒):
/// 第 0 步起手(第 0 步记入挥击 1 的第一个 10 毫秒),第 19 步结束时挥击 1 播完、同一步进入第一发(计数器 2);连发的 tA 在进入后 40 毫秒:第 20、21、22 步各 10,第 23 步放行;
/// 进入后 100 毫秒(第 29 步)到 tB,按着键就进入下一发(计数器 3)、第 33 步放行,第 39 步下一发(计数器 4)、第 43 步放行,第 49 步 tB:计数器 4 ≥ 5 − 1,
/// 这是末发,进入挥击 2(计数器 5);500 毫秒后第 99 步进入终结弹(计数器 6),第 103 步放行,终结弹进入后 200 毫秒(第 119 步)进换弹,换弹 220 毫秒后(第 141 步)回站立,
/// 键还按着,第 142 步从挥击 1 起新一轮。
/// 只点一下:第 29 步到 tB 没有键也没有缓冲,等到连发尾巴 350 毫秒(第 54 步)回站立。
/// </para>
/// </summary>
public class GroundShotSequenceTests : IDisposable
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

    /// <summary>
    /// <c>Gs</c> 是链此刻所处的步、<c>Active</c> 链在走;<c>Frame</c> 与 <c>AniDelay</c> 是此刻动画的帧号与动画对象第 0 帧的延时(射击动作的首帧延时各不相同,用来分出播的是哪一个);
    /// <c>File</c> 是 <see cref="TownHero.AttackMotionFile"/>(近战判定与武器图层找攻击动画用,射击与换弹步为 null)。
    /// </summary>
    private readonly record struct Snap(int Step, GroundShotStep Gs, bool Active, long Releases, int Count, int Buffer, bool Enabled, HeroMotion Motion, int Frame, int AniDelay, string File,
        long Swing, int Stage, double X, double Y, double Z, bool FacingLeft, bool Strikeless, GroundShotStep ReleaseStep, GroundStance ReleaseStance, int ReleaseNumber);

    /// <summary>每一步的输入:默认只在第 0 步按一下攻击键(边沿)、攻击键不按着、没有跳跃键与方向键。</summary>
    private sealed class Keys
    {
        public Func<int, bool> Press = i => i == 0;
        public Func<int, bool> Held = _ => false;
        public Func<int, bool> Jump = _ => false;
        public Func<int, int> DirX = _ => 0;
        public Func<int, int> DirY = _ => 0;
    }

    /// <summary>第 0 步按下并一直按着攻击键。</summary>
    private static Keys Hold()
    {
        return new Keys { Held = _ => true };
    }

    private sealed class Rig
    {
        public readonly TownHero Hero;
        public GroundShotPlan Plan;
        public bool Held;
        public int PlanAsked;
        public readonly List<Snap> Log = new List<Snap>();
        private int _step = -1;

        public Rig(GunnerLookWorld w, GroundShotPlan plan, bool facingLeft = false, bool attachPlan = true, string attackChr = null, bool attachHeld = true)
        {
            Plan = plan;
            Hero = w.Fx.CreateHero(500, 100, facingLeft, HoldFramePolicy.Placeholder);   // 与真会话里枪手的一致:近战普攻的定住帧按占位放行
            if (attackChr != null)
            {
                Hero.LoadAttackMotions(w.Assets, attackChr);                              // 普攻段数换成那份角色脚本的 [attack motion](etc 动作仍是主角色脚本的)
            }
            if (attachPlan)
            {
                Hero.GroundShotPlanSource = _ =>
                {
                    PlanAsked++;
                    return Plan;
                };
                if (attachHeld)
                {
                    Hero.GroundShotAttackHeld = () => Held;                               // 不挂这一个:宿主读不到攻击键的电平,只有每步的"按下的边沿"
                }
            }
        }

        public Snap Step(int dirX, int dirY, bool attack, bool jump, double deltaMs = 10)
        {
            _step++;
            Hero.Update(deltaMs, dirX, dirY, attack, jump);
            AniFile ani = Hero.CurrentAni;
            var snap = new Snap(_step, Hero.GroundShotStep, Hero.GroundShotActive, Hero.GroundShotReleases, Hero.GroundShotCount, Hero.GroundShotBuffered, Hero.GroundShotAttackEnabled,
                Hero.Motion, Hero.CurrentFrame, ani == null || ani.Frames.Length == 0 ? 0 : ani.Frames[0].DelayMs, Hero.AttackMotionFile, Hero.SwingNumber, Hero.AttackStage,
                Hero.X, Hero.Y, Hero.Z, Hero.FacingLeft, Hero.GroundShotStrikeless, Hero.GroundShotReleaseStep, Hero.GroundShotReleaseStance, Hero.GroundShotReleaseNumber);
            Log.Add(snap);
            return snap;
        }

        /// <summary>按 <paramref name="keys"/> 跑 <paramref name="steps"/> 步(接着已经跑过的步号往下数)。</summary>
        public void Run(int steps, Keys keys = null)
        {
            keys ??= new Keys();
            int start = _step + 1;
            for (int i = start; i < start + steps; i++)
            {
                Held = keys.Held(i);
                Step(keys.DirX(i), keys.DirY(i), keys.Press(i), keys.Jump(i));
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
    public void WhileTheKeyIsHeldTheChainRunsSwingBurstsSwingFinisherReloadThenStartsANewRound()
    {
        var rig = new Rig(_w, Plan());

        rig.Run(150, Hold());

        Assert.Equal(new[] { 23, 33, 43, 103 }, ReleaseSteps(rig));
        // 挥击 1:第 0 步起手,第 19 步播完、同一步进入第一发
        Assert.Equal((GroundShotStep.Swing1, 1, true), (rig.Log[0].Gs, rig.Log[0].Count, rig.Log[0].Active));
        Assert.Equal(GroundShotStep.Swing1, rig.Log[18].Gs);
        Assert.Equal((GroundShotStep.Burst, 2), (rig.Log[19].Gs, rig.Log[19].Count));
        // 第一发:第 23 步放行(哪一步、计数器是几都记下)
        Assert.Equal((GroundShotStep.None, 0L), (rig.Log[22].ReleaseStep, rig.Log[22].Releases));
        Assert.Equal((GroundShotStep.Burst, 2, 1L), (rig.Log[23].ReleaseStep, rig.Log[23].ReleaseNumber, rig.Log[23].Releases));
        Assert.Equal((GroundShotStep.Burst, 2), (rig.Log[28].Gs, rig.Log[28].Count));
        // 第 29 步到 tB:按着键,进入下一发(计数器 3),第 33 步放行;第 39 步再下一发(计数器 4),第 43 步放行
        Assert.Equal((GroundShotStep.Burst, 3), (rig.Log[29].Gs, rig.Log[29].Count));
        Assert.Equal((GroundShotStep.Burst, 3, 2L), (rig.Log[33].ReleaseStep, rig.Log[33].ReleaseNumber, rig.Log[33].Releases));
        Assert.Equal((GroundShotStep.Burst, 4), (rig.Log[39].Gs, rig.Log[39].Count));
        Assert.Equal((GroundShotStep.Burst, 4, 3L), (rig.Log[43].ReleaseStep, rig.Log[43].ReleaseNumber, rig.Log[43].Releases));
        // 第 49 步 tB:计数器 4 ≥ 5 − 1,末发,进入挥击 2(计数器 5);500 毫秒后(第 99 步)进入终结弹(计数器 6)
        Assert.Equal((GroundShotStep.Burst, 4), (rig.Log[48].Gs, rig.Log[48].Count));
        Assert.Equal((GroundShotStep.Swing2, 5), (rig.Log[49].Gs, rig.Log[49].Count));
        Assert.Equal(GroundShotStep.Swing2, rig.Log[98].Gs);
        Assert.Equal((GroundShotStep.Finisher, 6), (rig.Log[99].Gs, rig.Log[99].Count));
        // 终结弹:第 103 步放行,200 毫秒后(第 119 步)无条件进换弹(计数器 7);换弹 220 毫秒,第 141 步回站立
        Assert.Equal((GroundShotStep.Finisher, 6, 4L), (rig.Log[103].ReleaseStep, rig.Log[103].ReleaseNumber, rig.Log[103].Releases));
        Assert.Equal(GroundShotStep.Finisher, rig.Log[118].Gs);
        Assert.Equal((GroundShotStep.Reload, 7), (rig.Log[119].Gs, rig.Log[119].Count));
        Assert.Equal(GroundShotStep.Reload, rig.Log[140].Gs);
        Assert.Equal((GroundShotStep.None, false, HeroMotion.Rest), (rig.Log[141].Gs, rig.Log[141].Active, rig.Log[141].Motion));
        // 键还按着:第 142 步立刻从挥击 1 起新一轮(计数器重新数、方案重新问一次)
        Assert.Equal((GroundShotStep.Swing1, 1, true), (rig.Log[142].Gs, rig.Log[142].Count, rig.Log[142].Active));
        Assert.Equal(2, rig.PlanAsked);
        // 一轮的两次挥击各记一次新的挥击(SwingNumber):起手 1,挥击 2 进入时 2,新一轮起手 3;连发与终结弹、换弹都不加
        Assert.Equal(1, rig.Log[0].Swing);
        Assert.Equal(1, rig.Log[48].Swing);
        Assert.Equal(2, rig.Log[49].Swing);
        Assert.Equal(2, rig.Log[141].Swing);
        Assert.Equal(3, rig.Log[142].Swing);
    }

    [Fact]
    public void ASingleTapFiresOneShotThenWaitsOutTheTailBeforeStanding()
    {
        var rig = new Rig(_w, Plan());

        rig.Run(80);

        Assert.Equal(new[] { 23 }, ReleaseSteps(rig));
        // 第 29 步到 tB:没有键也没有缓冲,不续;等到连发尾巴 350 毫秒:第 53 步还在连发,第 54 步回站立
        Assert.Equal((GroundShotStep.Burst, 2), (rig.Log[29].Gs, rig.Log[29].Count));
        Assert.Equal((GroundShotStep.Burst, 2, 1L), (rig.Log[53].Gs, rig.Log[53].Count, rig.Log[53].Releases));
        Assert.Equal((GroundShotStep.None, false, HeroMotion.Rest, 0), (rig.Log[54].Gs, rig.Log[54].Active, rig.Log[54].Motion, rig.Log[54].Stage));
        // 起手的那一下按键不进缓冲;键没按着,回站立之后不会再起一轮
        Assert.All(rig.Log, s => Assert.Equal(0, s.Buffer));
        Assert.All(rig.Log.Skip(54), s => Assert.Equal((GroundShotStep.None, HeroMotion.Rest), (s.Gs, s.Motion)));
        Assert.Equal(1, rig.PlanAsked);
        Assert.Equal(1L, rig.Hero.GroundShotReleases);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void TheFirstReleaseComesAtTheSameStepWhetherOrNotTheKeyIsHeld(int pattern)
    {
        // 放行只看时间:攻击键一直没按住(只在第 0 步按下一次)、只按到第 10 步、一直按着,第一发都在第 23 步
        var rig = new Rig(_w, Plan());

        rig.Run(40, new Keys { Held = i => pattern == 0 ? false : pattern == 1 ? i <= 10 : true });

        Assert.Equal(23, ReleaseSteps(rig).First());
        Assert.Equal(GroundShotStep.Burst, rig.Log[22].Gs);
        Assert.Equal(0L, rig.Log[22].Releases);
    }

    [Theory]
    [InlineData(500, 43)]
    [InlineData(1000, 23)]
    [InlineData(2000, 13)]
    [InlineData(4000, 8)]
    public void TheSwingSpeedScalesTheFirstSwingAndSoMovesTheFirstRelease(int swingPermille, int firstRelease)
    {
        // 挥击 1 的时长 = 200 毫秒 ÷ 速度:400、200、100、50 毫秒;连发在其后 40 毫秒放行
        var rig = new Rig(_w, Plan(swing: swingPermille));

        rig.Run(100);

        Assert.Equal(firstRelease, ReleaseSteps(rig).First());
    }

    [Fact]
    public void TheSecondSwingAndTheReloadFollowTheirOwnSpeeds()
    {
        // 挥击速度 2.0:挥击 1 是 100 毫秒、挥击 2 是 250 毫秒;第 9 步进第一发(第 13 步放行),第 19 步 tB(第二发,第 23 步放行),第 29 步第三发(第 33 步放行),
        // 第 39 步 tB:计数器 4 ≥ 4,进挥击 2,250 毫秒后第 64 步进终结弹,第 68 步放行,第 84 步进换弹,换弹(220 毫秒,换弹速度 1.0)第 106 步回站立
        var rig = new Rig(_w, Plan(swing: 2000));

        rig.Run(110, Hold());

        Assert.Equal(new[] { 13, 23, 33, 68 }, ReleaseSteps(rig));
        Assert.Equal((GroundShotStep.Burst, 2), (rig.Log[9].Gs, rig.Log[9].Count));
        Assert.Equal((GroundShotStep.Swing2, 5), (rig.Log[39].Gs, rig.Log[39].Count));
        Assert.Equal(GroundShotStep.Swing2, rig.Log[63].Gs);
        Assert.Equal((GroundShotStep.Finisher, 6), (rig.Log[64].Gs, rig.Log[64].Count));
        Assert.Equal((GroundShotStep.Reload, 7), (rig.Log[84].Gs, rig.Log[84].Count));
        Assert.Equal(GroundShotStep.Reload, rig.Log[105].Gs);
        Assert.Equal((GroundShotStep.None, HeroMotion.Rest), (rig.Log[106].Gs, rig.Log[106].Motion));
    }

    [Fact]
    public void TheReloadSpeedShortensTheFinisherTailTheBurstTailAndThePlayedReload()
    {
        // 换弹速度 2.0:终结弹尾巴 = 100 + 100000 ÷ 2000 = 150 毫秒(第 99 步进终结弹,第 114 步进换弹);换弹动画 220 ÷ 2 = 110 毫秒(第 125 步回站立),
        // 动画按倍速走:第 0 帧 90 毫秒的动画时间在 45 毫秒的墙钟时间之后结束,换弹的第 5 步(第 119 步,墙钟 50)已经是第 1 帧
        var rig = new Rig(_w, Plan(reload: 2000));

        rig.Run(130, Hold());

        Assert.Equal((GroundShotStep.Finisher, 6), (rig.Log[99].Gs, rig.Log[99].Count));
        Assert.Equal(GroundShotStep.Finisher, rig.Log[113].Gs);
        Assert.Equal((GroundShotStep.Reload, 7), (rig.Log[114].Gs, rig.Log[114].Count));
        Assert.Equal((GroundShotStep.Reload, 0), (rig.Log[118].Gs, rig.Log[118].Frame));
        Assert.Equal((GroundShotStep.Reload, 1), (rig.Log[119].Gs, rig.Log[119].Frame));
        Assert.Equal(GroundShotStep.Reload, rig.Log[124].Gs);
        Assert.Equal((GroundShotStep.None, HeroMotion.Rest), (rig.Log[125].Gs, rig.Log[125].Motion));

        // 连发尾巴 = 100 + max(250000 ÷ 2000, 125) = 225 毫秒:只点一下,第 42 步(进入后 225 毫秒内的最后一个 10 毫秒)回站立
        var tap = new Rig(_w, Plan(reload: 2000));
        tap.Run(60);
        Assert.Equal(GroundShotStep.Burst, tap.Log[41].Gs);
        Assert.Equal((GroundShotStep.None, HeroMotion.Rest), (tap.Log[42].Gs, tap.Log[42].Motion));
    }

    [Theory]
    [InlineData(1, new[] { 23, 83 })]
    [InlineData(2, new[] { 23, 83 })]
    [InlineData(3, new[] { 23, 83 })]
    [InlineData(4, new[] { 23, 33, 93 })]
    [InlineData(7, new[] { 23, 33, 43, 53, 63, 123 })]
    public void TheBurstLengthDecidesHowManyNormalShotsComeBeforeTheSecondSwing(int burstLength, int[] expectedReleases)
    {
        // 普通发个数 = max(1, 长度 − 2),末发的 tB 看到的计数器 ≥ 长度 − 1:长度 1、2、3 都是 1 发(第 29 步 tB 进挥击 2,500 毫秒后第 79 步进终结弹,第 83 步放行)
        var rig = new Rig(_w, Plan(burst: burstLength));

        rig.Run(150, Hold());

        Assert.Equal(expectedReleases, ReleaseSteps(rig).Take(expectedReleases.Length));
    }

    [Fact]
    public void AHugeStepReleasesAtMostOnceAndLeavesTheNextShotWaitingAtItsRelease()
    {
        var rig = new Rig(_w, Plan());
        rig.Held = true;

        Snap big = rig.Step(0, 0, true, false, deltaMs: 100000);

        // 挥击 1、第一发放行(1 次)、tB 键按着再来一发——到了第二发的放行点就停,余下的时间不要了,不会一步放出两发
        Assert.Equal(1L, big.Releases);
        Assert.Equal((GroundShotStep.Burst, 3), (big.Gs, big.Count));
        Assert.Equal((GroundShotStep.Burst, 2), (big.ReleaseStep, big.ReleaseNumber));
        Snap next = rig.Step(0, 0, false, false);
        Assert.Equal((2L, 3), (next.Releases, next.ReleaseNumber));
    }

    // ------------------------------------------------------------------ 缓冲、跳跃键、方向键

    [Fact]
    public void ABufferedPressContinuesTheBurstWithoutTheKeyHeld()
    {
        // 第 0 步起手,第 10 步再按一下(进缓冲),键不按着:第 29 步 tB 靠缓冲续发(缓冲清零),第 33 步第二发放行;第二发的 tB(第 39 步)没缓冲没键,等到尾巴(第 64 步)回站立
        var rig = new Rig(_w, Plan());

        rig.Run(70, new Keys { Press = i => i == 0 || i == 10 });

        Assert.Equal(new[] { 23, 33 }, ReleaseSteps(rig));
        Assert.Equal(0, rig.Log[9].Buffer);
        Assert.Equal(1, rig.Log[10].Buffer);
        Assert.Equal(1, rig.Log[28].Buffer);
        Assert.Equal((GroundShotStep.Burst, 3, 0), (rig.Log[29].Gs, rig.Log[29].Count, rig.Log[29].Buffer));
        Assert.Equal(GroundShotStep.Burst, rig.Log[63].Gs);
        Assert.Equal((GroundShotStep.None, HeroMotion.Rest), (rig.Log[64].Gs, rig.Log[64].Motion));
    }

    [Fact]
    public void SeveralBufferedPressesAreSpentByOneContinuation()
    {
        // 第 10、15、20 步各按一下(缓冲 3):第 29 步续一发就清零,第二发的 tB(第 39 步)没有缓冲了,不再续
        var rig = new Rig(_w, Plan());

        rig.Run(70, new Keys { Press = i => i == 0 || i == 10 || i == 15 || i == 20 });

        Assert.Equal(new[] { 23, 33 }, ReleaseSteps(rig));
        Assert.Equal(3, rig.Log[28].Buffer);
        Assert.Equal(0, rig.Log[29].Buffer);
        Assert.Equal((GroundShotStep.None, HeroMotion.Rest), (rig.Log[64].Gs, rig.Log[64].Motion));
    }

    [Fact]
    public void APressAfterTheReadyTimeContinuesRightAway()
    {
        // 只点一下,第 40 步(第 29 步的 tB 早过了、在等尾巴)再按一下:这一步就续发,第 43 步放行
        var rig = new Rig(_w, Plan());

        rig.Run(60, new Keys { Press = i => i == 0 || i == 40 });

        Assert.Equal(new[] { 23, 43 }, ReleaseSteps(rig));
        Assert.Equal((GroundShotStep.Burst, 2), (rig.Log[39].Gs, rig.Log[39].Count));
        Assert.Equal((GroundShotStep.Burst, 3, 0), (rig.Log[40].Gs, rig.Log[40].Count, rig.Log[40].Buffer));
    }

    [Fact]
    public void APressDuringTheFinisherOrTheReloadIsNotKeptForANewRound()
    {
        // 按着键到第 99 步(进终结弹)就松开,第 105 步按一下(进缓冲);第 141 步回站立时缓冲清掉,键没按着,不起新一轮
        var rig = new Rig(_w, Plan());

        rig.Run(160, new Keys { Held = i => i < 100, Press = i => i == 0 || i == 105 });

        Assert.Equal(new[] { 23, 33, 43, 103 }, ReleaseSteps(rig));
        Assert.Equal(1, rig.Log[105].Buffer);
        Assert.Equal((GroundShotStep.None, HeroMotion.Rest, 0), (rig.Log[141].Gs, rig.Log[141].Motion, rig.Log[141].Buffer));
        Assert.All(rig.Log.Skip(141), s => Assert.Equal((GroundShotStep.None, 0), (s.Gs, s.Buffer)));
        Assert.Equal(1, rig.PlanAsked);
    }

    [Fact]
    public void JumpingInTheBurstDisablesTheHeldContinueButNotTheJumpItself()
    {
        // 按着键,第 22 步(第一发放行之前)按跳跃键:不起跳、状态不变;第 29 步 tB 时"使能"已清,没缓冲,不续;等到尾巴第 54 步回站立;
        // 键还按着,第 55 步起新一轮(挥击 1 20 步,第 74 步进连发,第 78 步放行;新一轮的"使能"是新的,第 84 步 tB 照常续发,第 88 步放行)
        var rig = new Rig(_w, Plan());

        rig.Run(90, new Keys { Held = _ => true, Jump = i => i == 22 });

        Assert.Equal(new[] { 23, 78, 88 }, ReleaseSteps(rig));
        Assert.True(rig.Log[21].Enabled);
        Assert.False(rig.Log[22].Enabled);
        Assert.All(rig.Log.Take(54), s => Assert.Equal((HeroMotion.Attack, 0.0), (s.Motion, s.Z)));      // 不起跳:一直是普攻状态、高度 0
        Assert.Equal(GroundShotStep.Burst, rig.Log[53].Gs);
        Assert.Equal((GroundShotStep.None, HeroMotion.Rest), (rig.Log[54].Gs, rig.Log[54].Motion));
        Assert.Equal((GroundShotStep.Swing1, 1, true), (rig.Log[55].Gs, rig.Log[55].Count, rig.Log[55].Enabled));
        Assert.Equal((GroundShotStep.Burst, 2), (rig.Log[74].Gs, rig.Log[74].Count));
    }

    [Fact]
    public void AJumpKeyDuringASwingIsForgottenWhenTheNextStepStarts()
    {
        // 第 5 步(挥击 1)按跳跃键:"使能"清了,第 19 步进入第一发时置回,按着键照常续发
        var rig = new Rig(_w, Plan());

        rig.Run(60, new Keys { Held = _ => true, Jump = i => i == 5 });

        Assert.False(rig.Log[5].Enabled);
        Assert.False(rig.Log[18].Enabled);
        Assert.True(rig.Log[19].Enabled);
        Assert.Equal(new[] { 23, 33, 43 }, ReleaseSteps(rig));
    }

    [Fact]
    public void ABufferedPressStillContinuesAfterTheJumpKey()
    {
        // 第 10 步按一下(缓冲)、键不按着、第 22 步按跳跃键:缓冲不受"使能"影响,第 29 步照样续发
        var rig = new Rig(_w, Plan());

        rig.Run(40, new Keys { Press = i => i == 0 || i == 10, Jump = i => i == 22 });

        Assert.Equal(new[] { 23, 33 }, ReleaseSteps(rig));
        Assert.False(rig.Log[22].Enabled);
        Assert.True(rig.Log[29].Enabled);
    }

    [Fact]
    public void TheJumpKeyAtStandStillStillJumpsEvenWithAPlanAttached()
    {
        var rig = new Rig(_w, Plan());
        rig.Held = true;

        Snap jump = rig.Step(0, 0, false, true);

        Assert.Equal((HeroMotion.Jump, false), (jump.Motion, jump.Active));
        Assert.Equal(0, rig.PlanAsked);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(-1, 0)]
    [InlineData(0, 1)]
    [InlineData(0, -1)]
    [InlineData(1, 1)]
    [InlineData(-1, -1)]
    public void DirectionKeysNeitherMoveNorTurnTheHeroInTheChain(int dirX, int dirY)
    {
        // 起手时方向键为空(朝右);之后一直按着方向键:位置、朝向在整个链里(第 0 到 141 步)都不动
        var rig = new Rig(_w, Plan());

        rig.Run(142, new Keys { Held = _ => true, DirX = i => i == 0 ? 0 : dirX, DirY = i => i == 0 ? 0 : dirY });

        Assert.All(rig.Log, s => Assert.Equal((500.0, 100.0, false), (s.X, s.Y, s.FacingLeft)));
        Assert.Equal(GroundShotStep.Reload, rig.Log[140].Gs);
        Assert.Equal(HeroMotion.Rest, rig.Log[141].Motion);
    }

    [Fact]
    public void TheStartingStepCanTurnTheHeroAndThenTheFacingIsLocked()
    {
        // 第 0 步按着 ← 起手:转向左;之后换成 → 也不转(链里方向键无效);链结束后的新一轮(第 142 步)起手时按着 →,又转向右
        var rig = new Rig(_w, Plan());

        rig.Run(143, new Keys { Held = _ => true, DirX = i => i == 0 ? -1 : 1 });

        Assert.All(rig.Log.Take(142), s => Assert.True(s.FacingLeft));
        Assert.Equal(500.0, rig.Log[141].X);
        Assert.False(rig.Log[142].FacingLeft);
        Assert.Equal((GroundShotStep.Swing1, 1), (rig.Log[142].Gs, rig.Log[142].Count));
    }

    // ------------------------------------------------------------------ 上/下姿势

    [Theory]
    [InlineData(0, 0, GroundStance.Up)]
    [InlineData(1, 0, GroundStance.Up)]       // 按着朝向方向 → 上
    [InlineData(1, 1, GroundStance.Up)]       // 朝向方向优先于 ↓
    [InlineData(-1, 0, GroundStance.Up)]      // 反方向、没按 ↓ → 上(原版"全无目标 → 上")
    [InlineData(-1, 1, GroundStance.Down)]    // 反方向加 ↓ → 下
    [InlineData(0, 1, GroundStance.Down)]     // 只按 ↓ → 下
    [InlineData(0, -1, GroundStance.Up)]
    [InlineData(-1, -1, GroundStance.Up)]
    public void TheStanceComesFromTheDirectionKeysAtTheMomentTheShootingStepStarts(int dirX, int dirY, GroundStance expected)
    {
        // 起手时方向键为空(朝右),之后一直按着:连发(第 23 步放行)与终结弹(第 103 步放行)都按进入那一步时的方向键选姿势
        var rig = new Rig(_w, Plan());

        rig.Run(110, new Keys { Held = _ => true, DirX = i => i == 0 ? 0 : dirX, DirY = i => i == 0 ? 0 : dirY });

        Assert.Equal((GroundShotStep.Burst, expected), (rig.Log[23].ReleaseStep, rig.Log[23].ReleaseStance));
        Assert.Equal((GroundShotStep.Finisher, expected), (rig.Log[103].ReleaseStep, rig.Log[103].ReleaseStance));
    }

    [Fact]
    public void TheFinisherReadsTheKeysAgainWhenItStarts()
    {
        // ↓ 从第 60 步才按下:三发连发都是上、终结弹(第 99 步进入)是下,射击动作的首帧延时分得出(连发 A 上 7001、终结弹 B 下 7004)
        var rig = new Rig(_w, Plan());

        rig.Run(110, new Keys { Held = _ => true, DirY = i => i >= 60 ? 1 : 0 });

        Assert.All(new[] { 23, 33, 43 }, k => Assert.Equal((GroundShotStep.Burst, GroundStance.Up), (rig.Log[k].ReleaseStep, rig.Log[k].ReleaseStance)));
        Assert.Equal((GroundShotStep.Finisher, GroundStance.Down), (rig.Log[103].ReleaseStep, rig.Log[103].ReleaseStance));
        Assert.Equal(GunShots.GroundHoldMs + 1, rig.Log[21].AniDelay);
        Assert.Equal(GunShots.GroundHoldMs + 4, rig.Log[101].AniDelay);
    }

    [Fact]
    public void AStanceSourceReplacesTheDefaultRuleAndGetsTheKeysAtEachShootingStep()
    {
        // 自动瞄准(M3b)的换件口:委托在进入每个射击步(三发连发 + 终结弹)时被问一次,拿到当时的方向键与"是不是终结弹"(M3b-2b 新增:只有进终结弹步时为真);返回什么姿势就用什么
        var rig = new Rig(_w, Plan());
        var asked = new List<(int Step, int DirX, int DirY)>();
        var finishers = new List<bool>();
        var clocks = new List<long>();
        int current = -1;
        rig.Hero.GroundShotStanceSource = (hero, dx, dy, finisher) =>
        {
            asked.Add((current, dx, dy));
            finishers.Add(finisher);
            clocks.Add(hero.MotionMs);          // 被问的那一刻这一步刚进入:动作时钟已清零(上一步的时钟不能漏进来)
            return new GroundStanceChoice(GroundStance.Down);
        };

        for (int i = 0; i < 110; i++)
        {
            current = i;
            rig.Held = true;
            rig.Step(i == 0 ? 0 : -1, i == 0 ? 0 : 1, i == 0, false);
        }

        Assert.Equal(new[] { (19, -1, 1), (29, -1, 1), (39, -1, 1), (99, -1, 1) }, asked);
        Assert.Equal(new[] { false, false, false, true }, finishers);                      // 三发连发不是终结弹,只有最后一问(第 99 步进终结弹步)是
        Assert.Equal(new long[] { 0, 0, 0, 0 }, clocks);
        Assert.All(new[] { 23, 33, 43, 103 }, k => Assert.Equal(GroundStance.Down, rig.Log[k].ReleaseStance));
    }

    // ------------------------------------------------------------------ 动画

    [Theory]
    [InlineData(0, 7001, 7003)]     // 上:连发 A 上射、终结弹 B 上射
    [InlineData(1, 7002, 7004)]     // 下:连发 A 下射、终结弹 B 下射
    public void EachStepPlaysItsOwnMotionForTheChosenStance(int dirY, int burstDelay, int finisherDelay)
    {
        var rig = new Rig(_w, Plan());

        rig.Run(150, new Keys { Held = _ => true, DirY = i => i == 0 ? 0 : dirY });

        // 挥击 1、挥击 2 播普攻的两段(第 0 段首帧 100、第 1 段首帧 100,用文件名分),连发、终结弹、换弹没有近战动画文件
        Assert.Equal(("attack1.ani", GunnerShapedFixture.Attack1Delays[0]), (rig.Log[5].File, rig.Log[5].AniDelay));
        Assert.Equal(("attack2.ani", GunnerShapedFixture.Attack2Delays[0]), (rig.Log[60].File, rig.Log[60].AniDelay));
        Assert.Equal(((string)null, burstDelay), (rig.Log[21].File, rig.Log[21].AniDelay));
        Assert.Equal(((string)null, finisherDelay), (rig.Log[101].File, rig.Log[101].AniDelay));
        Assert.Equal(((string)null, GunShots.ReloadFrame0Ms), (rig.Log[121].File, rig.Log[121].AniDelay));
        Assert.Equal((0, 0), (rig.Log[20].Frame, rig.Log[100].Frame));
    }

    [Fact]
    public void TheShootingMotionHoldsItsFirstFrameUntilTheReleaseThenJumpsToFrameOneAndPlaysAtWallClockSpeed()
    {
        // 连发 A 上射首帧 7001 毫秒:到 tA 才放行(第 23 步),帧 1 持续 30 毫秒、帧 2 持续 70 毫秒,之后停在末帧
        var rig = new Rig(_w, Plan());

        rig.Run(60);

        Assert.All(new[] { 19, 20, 21, 22 }, k => Assert.Equal(0, rig.Log[k].Frame));
        Assert.Equal(1, rig.Log[23].Frame);
        Assert.Equal(1, rig.Log[25].Frame);
        Assert.Equal(2, rig.Log[26].Frame);
        Assert.Equal(2, rig.Log[32].Frame);
        Assert.Equal(3, rig.Log[33].Frame);
        Assert.Equal(3, rig.Log[53].Frame);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(1000)]
    [InlineData(2000)]
    [InlineData(4000)]
    public void TheShotFramesDoNotDependOnTheSwingOrReloadSpeed(int permille)
    {
        // 挥击 1 的时长 = 200 ÷ 速度毫秒,连发在 (时长 ÷ 10 − 1) 步进入、再 4 步放行;放行之后的帧按墙钟走:放行当步帧 1、第 3 步起帧 2、第 10 步起帧 3
        var rig = new Rig(_w, Plan(swing: permille, reload: permille));
        int enter = 200 * 1000 / permille / 10 - 1;
        int release = enter + 4;

        rig.Run(release + 20);

        Assert.Equal((GroundShotStep.Burst, 2), (rig.Log[enter].Gs, rig.Log[enter].Count));
        Assert.Equal(release, ReleaseSteps(rig).First());
        Assert.Equal(0, rig.Log[release - 1].Frame);
        Assert.Equal(1, rig.Log[release].Frame);
        Assert.Equal(1, rig.Log[release + 2].Frame);
        Assert.Equal(2, rig.Log[release + 3].Frame);
        Assert.Equal(2, rig.Log[release + 9].Frame);
        Assert.Equal(3, rig.Log[release + 10].Frame);
    }

    [Fact]
    public void OnlyTheSwingStepsAreMeleeAndEveryStepOfTheChainIsTheAttackState()
    {
        var rig = new Rig(_w, Plan());

        rig.Run(142, Hold());

        Assert.All(rig.Log.Take(141), s => Assert.Equal((HeroMotion.Attack, true), (s.Motion, s.Active)));
        // 近战动画文件(判定与武器图层用):挥击 1、挥击 2 有,三发连发、终结弹、换弹为 null;"没有近战攻击框"标志与之相反
        Assert.All(rig.Log.Take(19), s => Assert.Equal(("attack1.ani", false), (s.File, s.Strikeless)));
        Assert.All(rig.Log.Skip(19).Take(30), s => Assert.Equal(((string)null, true), (s.File, s.Strikeless)));
        Assert.All(rig.Log.Skip(49).Take(50), s => Assert.Equal(("attack2.ani", false), (s.File, s.Strikeless)));
        Assert.All(rig.Log.Skip(99).Take(42), s => Assert.Equal(((string)null, true), (s.File, s.Strikeless)));
        // 段号:挥击 1 与连发是 0,挥击 2、终结弹、换弹是 1
        Assert.All(rig.Log.Take(49), s => Assert.Equal(0, s.Stage));
        Assert.All(rig.Log.Skip(49).Take(92), s => Assert.Equal(1, s.Stage));
        // 回站立之后链不再算在走,也没有"没有近战攻击框"
        Assert.Equal((false, false, 0), (rig.Log[141].Active, rig.Log[141].Strikeless, rig.Log[141].Stage));
    }

    [Fact]
    public void TheSwingAnimationRunsAtTheSwingSpeedNotTheReloadSpeed()
    {
        // 挥击速度 2.0、换弹速度 1.0:挥击 1 的动画走墙钟的 2 倍:第 3 步墙钟 40 毫秒 → 动画 80,帧 0;第 5 步墙钟 60 → 动画 120,帧 1(按换弹速度算只有 60,还在帧 0);
        // 挥击 1 到最后一帧 200 ÷ 2 = 100 毫秒,第 9 步进入连发
        var rig = new Rig(_w, Plan(swing: 2000, reload: 1000));

        rig.Run(10, Hold());

        Assert.Equal((GroundShotStep.Swing1, 0), (rig.Log[3].Gs, rig.Log[3].Frame));
        Assert.Equal((GroundShotStep.Swing1, 1), (rig.Log[5].Gs, rig.Log[5].Frame));
        Assert.Equal(GroundShotStep.Burst, rig.Log[9].Gs);
    }

    [Fact]
    public void TheTimeLeftOverWhenTheFinisherEndsCarriesIntoTheReload()
    {
        // 换弹速度 3.0:终结弹尾巴 = 100 + 100000 ÷ 3000(整除得 33)= 133 毫秒:第 99 步进终结弹,第 112 步走到 130,第 113 步只要 3 毫秒、余 7 毫秒带进换弹;
        // 换弹动画 220 ÷ 3 = 73.3 毫秒,带着 7 毫秒的余量,第 120 步回站立(余量丢掉的话要到第 121 步)
        var rig = new Rig(_w, Plan(reload: 3000));

        rig.Run(125, Hold());

        Assert.Equal(GroundShotStep.Finisher, rig.Log[112].Gs);
        Assert.Equal(GroundShotStep.Reload, rig.Log[113].Gs);
        Assert.Equal(GroundShotStep.Reload, rig.Log[119].Gs);
        Assert.Equal((HeroMotion.Rest, false), (rig.Log[120].Motion, rig.Log[120].Active));
    }

    [Fact]
    public void TheMotionClockFollowsTheStepClockInEveryStep()
    {
        // 动作时钟(MotionMs:近战判定与攻击动画毫秒都由它来)就是链里当前步的时钟:进入一步归零,之后每步加 10
        var rig = new Rig(_w, Plan());

        rig.Run(6, Hold());
        Assert.Equal((GroundShotStep.Swing1, 60L), (rig.Hero.GroundShotStep, rig.Hero.MotionMs));       // 第 5 步:挥击 1 走了 60 毫秒
        rig.Run(16, Hold());
        Assert.Equal((GroundShotStep.Burst, 20L), (rig.Hero.GroundShotStep, rig.Hero.MotionMs));        // 第 21 步:第一发进入(第 19 步)后 20 毫秒
        rig.Run(39, Hold());
        Assert.Equal((GroundShotStep.Swing2, 110L), (rig.Hero.GroundShotStep, rig.Hero.MotionMs));      // 第 60 步:挥击 2 进入(第 49 步)后 110 毫秒
    }

    [Fact]
    public void TheMotionClockIsZeroedTheMomentTheChainEndsAndGoesBackToRest()
    {
        // 只点一下:第 53 步连发已等了 340 毫秒;第 54 步到 350 毫秒的尾巴,回站立,动作时钟归零(站立的待机动画从头播)
        var rig = new Rig(_w, Plan());

        rig.Run(54);
        Assert.Equal((HeroMotion.Attack, 340L), (rig.Hero.Motion, rig.Hero.MotionMs));
        rig.Run(1);

        Assert.Equal((HeroMotion.Rest, 0L), (rig.Hero.Motion, rig.Hero.MotionMs));
    }

    [Fact]
    public void TheCurrentAnimationPathIsTheChainsOwnMotionInEveryStep()
    {
        string Rel(string file) => PvfPath.ResolveRelativeTo(_w.Fx.ChrPath, file);
        var rig = new Rig(_w, Plan());

        rig.Run(5, Hold());
        Assert.Equal(Rel("animation/attack1.ani"), rig.Hero.CurrentAnimationPath);          // 第 4 步:挥击 1
        rig.Run(20, Hold());
        Assert.Equal(Rel(GunShots.ShootAUpAni), rig.Hero.CurrentAnimationPath);             // 第 24 步:连发 A 上射(不是近战的 attack1)
        rig.Run(30, Hold());
        Assert.Equal(Rel("animation/attack2.ani"), rig.Hero.CurrentAnimationPath);          // 第 54 步:挥击 2
        rig.Run(50, Hold());
        Assert.Equal(Rel(GunShots.ShootBUpAni), rig.Hero.CurrentAnimationPath);             // 第 104 步:终结弹 B 上射
        rig.Run(20, Hold());
        Assert.Equal(Rel(GunShots.ReloadAni), rig.Hero.CurrentAnimationPath);               // 第 124 步:换弹(不是近战的 attack2)
    }

    // ------------------------------------------------------------------ 没有方案或动作缺了:近战普攻一个字节不变

    [Fact]
    public void WithoutAPlanSourceOnlyAnEdgeStartsTheMeleeSwingAndTheChainNeverStarts()
    {
        var rig = new Rig(_w, Plan(), attachPlan: false);
        rig.Held = true;

        Snap standing = rig.Step(0, 0, false, false);
        Snap press = rig.Step(0, 0, true, false);

        Assert.Equal((HeroMotion.Rest, false), (standing.Motion, standing.Active));
        Assert.Equal((HeroMotion.Attack, false, "attack1.ani"), (press.Motion, press.Active, press.File));
        Assert.Equal(GroundShotStep.None, press.Gs);
    }

    [Fact]
    public void ANullPlanOrNoPlanSourceLeavesTheMeleeSwingsExactlyAsTheyWere()
    {
        // 同一串输入喂给两个主角:没挂方案委托、委托返回 null——近战的每一步都一模一样,链从不起
        var a = new Rig(_w, Plan(), attachPlan: false);
        var b = new Rig(_w, null);
        // 第 0 步起手、第 3 步连按(连出第二段),打完后站着、第 110 到 134 步走几步,第 140、142 步再出两段
        static bool Press(int i) => i == 0 || i == 3 || i == 140 || i == 142;
        static int Dir(int i) => i >= 110 && i < 130 ? -1 : (i >= 130 && i < 135 ? 1 : 0);

        for (int i = 0; i < 200; i++)
        {
            a.Step(Dir(i), 0, Press(i), false);
            b.Step(Dir(i), 0, Press(i), false);
        }

        for (int i = 0; i < 200; i++)
        {
            Snap x = a.Log[i], y = b.Log[i];
            Assert.Equal((x.Motion, x.Stage, x.Frame, x.File, x.Swing, x.X, x.Y, x.FacingLeft), (y.Motion, y.Stage, y.Frame, y.File, y.Swing, y.X, y.Y, y.FacingLeft));
            Assert.False(y.Active);
            Assert.Equal(0L, y.Releases);
        }
        Assert.True(b.PlanAsked > 0);                                                   // 委托被问过(按下的边沿),只是没有方案
        Assert.Contains(a.Log, s => s.Motion == HeroMotion.Attack && s.Stage == 1);     // 输入里确实连出了第二段近战
        Assert.Contains(a.Log, s => s.Motion == HeroMotion.Move);                       // 也走了几步
    }

    [Fact]
    public void ANullPlanDoesNotStartFromAHeldKeyWithoutAnEdgeEither()
    {
        // 委托在、方案为 null:按着键、没有边沿,站着不动(没有方案就还是"只认按下的边沿")
        var rig = new Rig(_w, null);
        rig.Held = true;

        Snap s = rig.Step(0, 0, false, false);

        Assert.Equal((HeroMotion.Rest, false), (s.Motion, s.Active));
        Assert.Equal(1, rig.PlanAsked);
    }

    [Fact]
    public void AHeldKeyStartsTheChainWithoutAFreshPress()
    {
        var rig = new Rig(_w, Plan());
        rig.Held = true;

        Snap s = rig.Step(0, 0, false, false);

        Assert.Equal((GroundShotStep.Swing1, 1, true, 0), (s.Gs, s.Count, s.Active, s.Buffer));
        Assert.Equal(1, rig.PlanAsked);
    }

    // ------------------------------------------------------------------ 只挂方案委托、没挂"按住"委托(M3b-1 D):电平读不到,只认每步的按下边沿

    [Fact]
    public void WithOnlyThePlanSourceASingleTapFiresOneShotAndAKeyThatLooksHeldNeitherContinuesNorStartsANewRound()
    {
        // 宿主没挂"按住"委托:旁路的 Held 一直是真也读不到。第 0 步的边沿起手,第 23 步放行,第 29 步到 tB 没有缓冲也读不到按着 → 不续,
        // 等到连发尾巴(350 毫秒)第 54 步回站立;之后键"还按着"也不起新一轮(与挂了委托、键松着的"只点一下"同一张时间表)
        var rig = new Rig(_w, Plan(), attachHeld: false);

        rig.Run(200, Hold());

        Assert.Equal(new[] { 23 }, ReleaseSteps(rig));
        Assert.Equal((GroundShotStep.Burst, 2), (rig.Log[29].Gs, rig.Log[29].Count));
        Assert.Equal((GroundShotStep.Burst, 2, 1L), (rig.Log[53].Gs, rig.Log[53].Count, rig.Log[53].Releases));
        Assert.Equal((GroundShotStep.None, false, HeroMotion.Rest), (rig.Log[54].Gs, rig.Log[54].Active, rig.Log[54].Motion));
        Assert.All(rig.Log.Skip(54), s => Assert.Equal((GroundShotStep.None, false, HeroMotion.Rest, 1L), (s.Gs, s.Active, s.Motion, s.Releases)));
        Assert.All(rig.Log, s => Assert.Equal(0, s.Buffer));
        Assert.Equal(1, rig.PlanAsked);
    }

    [Fact]
    public void WithOnlyThePlanSourceAKeyThatLooksHeldWithoutAFreshPressStartsNothingAndNeverAsksForAPlan()
    {
        var rig = new Rig(_w, Plan(), attachHeld: false);
        rig.Held = true;

        for (int i = 0; i < 40; i++)
        {
            rig.Step(0, 0, false, false);
        }

        Assert.All(rig.Log, s => Assert.Equal((GroundShotStep.None, false, HeroMotion.Rest, 0L), (s.Gs, s.Active, s.Motion, s.Releases)));
        Assert.Equal(0, rig.PlanAsked);
    }

    [Fact]
    public void WithOnlyThePlanSourceFreshPressesStillContinueTheBurstThroughTheBufferAndNothingElseDoes()
    {
        // 第 0 步起手;第 25 步(第一发放行之后、tB 之前)按一下 → 缓冲里有按下,第 29 步 tB 续发:第二发第 29 步进入、第 33 步放行;
        // 第 35 步再按一下 → 第 39 步续发:第三发第 39 步进入、第 43 步放行;第 49 步 tB 缓冲是空的,读不到按着:不续,
        // 第三发的尾巴 350 毫秒后(第 74 步)回站立,键"还按着"也不起新一轮
        var rig = new Rig(_w, Plan(), attachHeld: false);

        rig.Run(160, new Keys { Press = i => i == 0 || i == 25 || i == 35, Held = _ => true });

        Assert.Equal(new[] { 23, 33, 43 }, ReleaseSteps(rig));
        Assert.Equal(1, rig.Log[25].Buffer);                                                 // 第 25 步的按下进了缓冲
        Assert.Equal((GroundShotStep.Burst, 2), (rig.Log[28].Gs, rig.Log[28].Count));        // tB(第 29 步)之前还在第一发
        Assert.Equal((GroundShotStep.Burst, 3, 0), (rig.Log[29].Gs, rig.Log[29].Count, rig.Log[29].Buffer));
        Assert.Equal((GroundShotStep.Burst, 4, 0), (rig.Log[39].Gs, rig.Log[39].Count, rig.Log[39].Buffer));
        Assert.Equal((GroundShotStep.Burst, 4), (rig.Log[73].Gs, rig.Log[73].Count));
        Assert.Equal((GroundShotStep.None, false, HeroMotion.Rest), (rig.Log[74].Gs, rig.Log[74].Active, rig.Log[74].Motion));
        Assert.All(rig.Log.Skip(74), s => Assert.Equal((GroundShotStep.None, false, HeroMotion.Rest, 3L), (s.Gs, s.Active, s.Motion, s.Releases)));
        Assert.Equal(1, rig.PlanAsked);
    }

    [Theory]
    [InlineData(0, "burst-up")]
    [InlineData(1, "burst-down")]
    [InlineData(2, "finisher-up")]
    [InlineData(3, "finisher-down")]
    [InlineData(4, "reload")]
    public void AnUnreadableGroundMotionKeepsTheMeleeSwingAndTheDelegateIsNotEvenAsked(int etcIndex, string name)
    {
        using var world = new GunnerLookWorld(GunShotSpec.WithoutGroundMotion(etcIndex), 2);
        var rig = new Rig(world, Plan());
        rig.Held = true;

        Snap press = rig.Step(0, 0, true, false);

        Assert.Equal(new[] { name }, rig.Hero.MissingGroundShotMotions());
        Assert.Equal((HeroMotion.Attack, false, "attack1.ani"), (press.Motion, press.Active, press.File));
        Assert.Equal(0, rig.PlanAsked);
    }

    [Fact]
    public void TheMissingMotionListNamesEveryGroundMotionTheDataLacks()
    {
        Assert.Empty(new Rig(_w, Plan()).Hero.MissingGroundShotMotions());

        using var standard = new GunnerLookWorld(GunShotSpec.Standard, 2);
        Assert.Equal(new[] { "burst-up", "burst-down", "finisher-up", "finisher-down", "reload" }, new Rig(standard, Plan()).Hero.MissingGroundShotMotions());
    }

    [Fact]
    public void TheMissingMotionListCountsTheNormalAttackSegmentsToo()
    {
        // 普攻读完是 0 段:挥击 1、2 都缺;只有 1 段:只缺挥击 2;两段:不缺(这个世界的五个 etc 动作都读得到)
        Assert.Equal(new[] { "swing1", "swing2" }, new Rig(_w, Plan(), attackChr: _w.Fx.NoAttackChrPath).Hero.MissingGroundShotMotions());
        Assert.Equal(new[] { "swing2" }, new Rig(_w, Plan(), attackChr: _w.Fx.OneAttackChrPath).Hero.MissingGroundShotMotions());
        Assert.Empty(new Rig(_w, Plan()).Hero.MissingGroundShotMotions());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void WithFewerThanTwoNormalAttackSegmentsTheChainNeverStartsAndTheDelegateIsNotAsked(int segments)
    {
        var rig = new Rig(_w, Plan(), attackChr: segments == 0 ? _w.Fx.NoAttackChrPath : _w.Fx.OneAttackChrPath);
        rig.Held = true;

        Snap press = rig.Step(0, 0, true, false);

        Assert.Equal((false, GroundShotStep.None, 0), (press.Active, press.Gs, rig.PlanAsked));
        // 一段的近战普攻照旧(攻击 1);没有普攻的什么也不会发生
        Assert.Equal(segments == 0 ? HeroMotion.Rest : HeroMotion.Attack, press.Motion);
    }

    [Fact]
    public void TheDashAttackStillComesFirstWhenRunning()
    {
        // 奔跑中按攻击键仍是奔跑攻击(链只管站立与行走起手)
        var rig = new Rig(_w, Plan());
        rig.Hero.Update(50, 1, 0);
        rig.Hero.Update(50, 0, 0);
        rig.Hero.Update(50, 1, 0);
        Assert.Equal(HeroMotion.Dash, rig.Hero.Motion);

        rig.Hero.Update(10, 1, 0, true);

        Assert.Equal(HeroMotion.DashAttack, rig.Hero.Motion);
        Assert.False(rig.Hero.GroundShotActive);
        Assert.Equal(0, rig.PlanAsked);
    }

    // ------------------------------------------------------------------ 外面改了动作:链作废

    [Fact]
    public void AHurtHeroDropsTheChainAndTheKeyStillHeldStartsAFreshRoundAfterwards()
    {
        var rig = new Rig(_w, Plan());
        rig.Run(30, Hold());
        Assert.True(rig.Hero.GroundShotActive);

        Assert.True(rig.Hero.BeginHurt(100, 0, 100, false));
        rig.Run(50, Hold());

        Snap hurt = rig.Log[30];
        Assert.Equal((HeroMotion.Hurt, false, GroundShotStep.None), (hurt.Motion, hurt.Active, hurt.Gs));
        Assert.Equal(1L, hurt.Releases);
        // 硬直期间不放行;受击结束回站立之后,键还按着就从挥击 1 起新一轮(计数器、缓冲重新数)
        Snap restart = rig.Log.Skip(31).First(s => s.Active);
        Assert.Equal((GroundShotStep.Swing1, 1, 0), (restart.Gs, restart.Count, restart.Buffer));
        Assert.Equal(1L, rig.Log.Skip(30).TakeWhile(s => s.Step < restart.Step).Max(s => s.Releases));
    }

    [Fact]
    public void ADroppedChainDoesNotHijackALaterMeleeSwing()
    {
        // 链被受击打断(旧链的标志还留着),受击结束后方案委托没有方案了:近战普攻起手不能被旧链接管
        var rig = new Rig(_w, Plan());
        rig.Run(30, Hold());
        Assert.True(rig.Hero.BeginHurt(100, 0, 100, false));
        rig.Plan = null;
        rig.Run(40, new Keys { Press = _ => false });
        Assert.Equal(HeroMotion.Rest, rig.Hero.Motion);

        Snap press = rig.Step(0, 0, true, false);

        Assert.Equal((HeroMotion.Attack, false, GroundShotStep.None, "attack1.ani"), (press.Motion, press.Active, press.Gs, press.File));
    }

    [Fact]
    public void PlacingTheHeroDropsTheChain()
    {
        var rig = new Rig(_w, Plan());
        rig.Run(30, Hold());
        Assert.True(rig.Hero.GroundShotActive);

        rig.Hero.Place(300, 60, false, HeroMotion.Attack, 0);

        Assert.False(rig.Hero.GroundShotActive);
        Assert.Equal(GroundShotStep.None, rig.Hero.GroundShotStep);
        Assert.Equal(HeroMotion.Attack, rig.Hero.Motion);
        Assert.Equal("attack1.ani", rig.Hero.AttackMotionFile);
    }

    [Fact]
    public void PlacingTheHeroInAMeleeSwingDropsTheChain()
    {
        var rig = new Rig(_w, Plan());
        rig.Run(30, Hold());
        Assert.True(rig.Hero.GroundShotActive);

        rig.Hero.PlaceAttack(300, 60, true, 1, 0);

        Assert.False(rig.Hero.GroundShotActive);
        Assert.Equal((HeroMotion.Attack, 1, "attack2.ani"), (rig.Hero.Motion, rig.Hero.AttackStage, rig.Hero.AttackMotionFile));
    }

    [Fact]
    public void ABufferedPressLeftBehindByADroppedChainDoesNotLeakIntoTheNextRound()
    {
        // 连发进入后第 22、24 步各按一下(离 tB 还早,缓冲攒到 2);第 26 步被打,链作废但缓冲里的 2 没人清;受击结束回站立,再按一下起新一轮:缓冲从 0 数起
        var rig = new Rig(_w, Plan());
        rig.Run(26, new Keys { Press = i => i == 0 || i == 22 || i == 24 });
        Assert.Equal((GroundShotStep.Burst, 2), (rig.Log[25].Gs, rig.Log[25].Buffer));
        Assert.True(rig.Hero.BeginHurt(100, 0, 100, false));
        rig.Run(40, new Keys { Press = _ => false });
        Assert.Equal(HeroMotion.Rest, rig.Hero.Motion);

        Snap restart = rig.Step(0, 0, true, false);

        Assert.Equal((GroundShotStep.Swing1, 1, 0), (restart.Gs, restart.Count, restart.Buffer));
    }

    [Fact]
    public void PlacingTheHeroEmptiesTheBufferOfTheDroppedChain()
    {
        var rig = new Rig(_w, Plan());
        rig.Run(26, new Keys { Press = i => i == 0 || i == 22 || i == 24 });
        Assert.Equal(2, rig.Hero.GroundShotBuffered);

        rig.Hero.Place(300, 60, false, HeroMotion.Attack, 0);

        Assert.False(rig.Hero.GroundShotActive);
        Assert.Equal(0, rig.Hero.GroundShotBuffered);
    }

    [Fact]
    public void ReloadingTheAttackMotionsGivesTheNextRoundTheNewSwingAnimations()
    {
        // 挥击动作按动画对象缓存:两段普攻重新读成对调的(先 attack2 后 attack1)以后,下一轮链播的是新的第 0 段(attack2),不是上一轮缓存下来的 attack1
        string Rel(string file) => PvfPath.ResolveRelativeTo(_w.Fx.ChrPath, "animation/" + file);
        var rig = new Rig(_w, Plan());
        rig.Run(5, Hold());
        Assert.Equal(Rel("attack1.ani"), rig.Hero.CurrentAnimationPath);
        rig.Hero.Place(300, 100, false, HeroMotion.Rest, 0);
        Assert.False(rig.Hero.GroundShotActive);
        rig.Hero.LoadAttackMotions(_w.Assets, _w.Fx.SwappedAttackChrPath);

        rig.Run(5, Hold());                                         // 键还按着:站立里起新一轮

        Assert.Equal(GroundShotStep.Swing1, rig.Hero.GroundShotStep);
        Assert.Equal(Rel("attack2.ani"), rig.Hero.CurrentAnimationPath);
    }
}
