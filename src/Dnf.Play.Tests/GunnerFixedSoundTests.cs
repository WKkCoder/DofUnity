using System.Reflection;
using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 枪械固定标签声(M3b-1 C;原版规则见私有调研 N-2 Q9-d):
/// 挥枪 <c>GUN_DRAW1</c>——地面链步 0 一进入就放,步 2 在主角动画帧号 ≥ 2 时放,每个步只放一次;抓枪 <c>GUN_GRAB</c>——进入终结弹步,或链的全新进入(计数器为 0);
/// 起手 <c>GUN_DRAW3</c>——进入空中序列的相位 0;收枪 <c>GUN_IN</c>——空中序列走完回到跳跃(落地打断序列也算回到跳跃,【推】);标签 = 前缀(种类 0 到 3 是 <c>GUN_</c>、种类 4 是 <c>BOWGUN_</c>)+ 名字,
/// 种类不认识就静音。站立态的帧事件枪声这一版不做。
/// <para>
/// 分两层:主角(<see cref="TownHero"/>)只记枚举事件(<see cref="GunnerFixedSound"/>,不认识标签)、玩法层(<see cref="RoomCombatSession"/>)按这一轮的枪行拼成标签放进声音队列。
/// 主角层的节奏数据全是手算的字面数:每步 10 毫秒;地面链的方案(连发长度 5、tA = 40、间隔 = 60、挥击与换弹速度 1.0)下,挥击 1 是夹具最后一帧的起点 100 + 100 = 200 毫秒、挥击 2 是 100 + 200 + 50 × 4 = 500 毫秒
/// (它的第 2 帧从 100 + 200 = 300 毫秒起),第 49 步结束进入挥击 2、第 99 步结束进入终结弹(计数器 6)、第 141 步回站立、第 142 步起新一轮(时间轴同 <c>GroundShotSequenceTests</c>);
/// 空中序列的方案(3 发、tA = 40、间隔 = 60、起手与收枪速度 1.0)下,第 12 步按攻击键起手、第 71 步收枪播完回到跳跃(时间轴同 <c>AirShotSequenceTests</c>)。
/// </para>
/// </summary>
public class GunnerFixedSoundTests : IDisposable
{
    private const int AttackStep = 12;

    private readonly GunnerLookWorld _w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);

    public void Dispose()
    {
        _w.Dispose();
    }

    // ------------------------------------------------------------------ 标签表(玩法层唯一认识标签字符串的地方)

    [Theory]
    // 种类 0 到 3:前缀 GUN_;种类 4(弩):前缀 BOWGUN_;名字:挥枪 DRAW1、抓枪 GRAB、起手 DRAW3、收枪 IN
    [InlineData(0, GunnerFixedSound.Swing, "GUN_DRAW1")]
    [InlineData(0, GunnerFixedSound.Grab, "GUN_GRAB")]
    [InlineData(0, GunnerFixedSound.Draw, "GUN_DRAW3")]
    [InlineData(0, GunnerFixedSound.Holster, "GUN_IN")]
    [InlineData(1, GunnerFixedSound.Swing, "GUN_DRAW1")]
    [InlineData(2, GunnerFixedSound.Grab, "GUN_GRAB")]
    [InlineData(3, GunnerFixedSound.Draw, "GUN_DRAW3")]
    [InlineData(3, GunnerFixedSound.Holster, "GUN_IN")]
    [InlineData(4, GunnerFixedSound.Swing, "BOWGUN_DRAW1")]
    [InlineData(4, GunnerFixedSound.Grab, "BOWGUN_GRAB")]
    [InlineData(4, GunnerFixedSound.Draw, "BOWGUN_DRAW3")]
    [InlineData(4, GunnerFixedSound.Holster, "BOWGUN_IN")]
    public void TheTagIsThePrefixOfTheGunKindPlusTheNameOfTheSound(int subType, GunnerFixedSound sound, string tag)
    {
        Assert.Equal(tag, GunnerFixedSounds.Tag(subType, sound));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(38)]
    [InlineData(int.MaxValue)]
    [InlineData(int.MinValue)]
    public void AGunKindOutsideZeroToFourHasNoTagForAnySound(int subType)
    {
        foreach (GunnerFixedSound sound in Enum.GetValues<GunnerFixedSound>())
        {
            Assert.Null(GunnerFixedSounds.Tag(subType, sound));
        }
    }

    [Fact]
    public void ASoundOutsideTheEnumHasNoTagEvenForAKnownGun()
    {
        for (int subType = 0; subType <= GunnerFixedSounds.MaxSubType; subType++)
        {
            Assert.Null(GunnerFixedSounds.Tag(subType, (GunnerFixedSound)99));
            Assert.Null(GunnerFixedSounds.Tag(subType, (GunnerFixedSound)(-1)));
        }
    }

    [Fact]
    public void SwingAndGrabBelongToTheGroundChainAndDrawAndHolsterToTheAirSequence()
    {
        Assert.True(GunnerFixedSounds.IsGround(GunnerFixedSound.Swing));
        Assert.True(GunnerFixedSounds.IsGround(GunnerFixedSound.Grab));
        Assert.False(GunnerFixedSounds.IsGround(GunnerFixedSound.Draw));
        Assert.False(GunnerFixedSounds.IsGround(GunnerFixedSound.Holster));
    }

    // ------------------------------------------------------------------ 主角层:地面链

    private static GroundShotPlan GroundPlan(int swing = 1000)
    {
        return new GroundShotPlan(5, 40, 60, swing, 1000);
    }

    /// <summary>站着的主角 + 手工方案;攻击键第 0 步按下并一直按着。每步取走主角的固定声事件、记下步号。</summary>
    private sealed class GroundRig
    {
        public readonly TownHero Hero;
        public readonly List<(int Step, GunnerFixedSound Sound)> Events = new List<(int, GunnerFixedSound)>();
        private readonly List<GunnerFixedSound> _scratch = new List<GunnerFixedSound>();
        private int _step = -1;
        private readonly bool _held;

        public GroundRig(GunnerLookWorld w, GroundShotPlan plan, string attackChr = null, bool attachPlan = true, bool held = true)
        {
            _held = held;
            Hero = w.Fx.CreateHero(500, 100, false, HoldFramePolicy.Placeholder);
            if (attackChr != null)
            {
                Hero.LoadAttackMotions(w.Assets, attackChr);
            }
            if (attachPlan)
            {
                Hero.GroundShotPlanSource = _ => plan;
                Hero.GroundShotAttackHeld = () => _held;
            }
        }

        public void Step(double deltaMs = 10, bool attackEdge = false, bool drain = true)
        {
            _step++;
            Hero.Update(deltaMs, 0, 0, _step == 0 || attackEdge, false);
            if (drain)
            {
                _scratch.Clear();
                Hero.DrainGunSounds(_scratch);
                foreach (GunnerFixedSound s in _scratch)
                {
                    Events.Add((_step, s));
                }
            }
        }

        public void Run(int steps)
        {
            for (int i = 0; i < steps; i++)
            {
                Step();
            }
        }
    }

    [Fact]
    public void TheGroundChainPlaysSwingAndGrabOnEntrySwingAtTheSecondSwingsFrameTwoAndGrabAtTheFinisherThenTheSameInTheNextRound()
    {
        var rig = new GroundRig(_w, GroundPlan());

        rig.Run(260);

        Assert.Equal(new[]
        {
            // 第一轮:第 0 步起手——挥枪(步 0 进入)然后抓枪(计数器为 0,公共尾部排在各步自己的进入块之后);
            (0, GunnerFixedSound.Swing), (0, GunnerFixedSound.Grab),
            // 挥击 2 第 49 步结束时进入、动画第 2 帧从 300 毫秒起:第 50 到 79 步各 10 毫秒,第 79 步攒满 300——只放一次;连发三发、挥击 1 进连发都没有声音
            (79, GunnerFixedSound.Swing),
            // 第 99 步结束进入终结弹(步 3):抓枪;终结弹放行、换弹、回站立都没有声音
            (99, GunnerFixedSound.Grab),
            // 第 142 步起新一轮:计数器清零再进入,挥枪 + 抓枪;一次性旗标每进入一步清零,所以这一轮的挥击 2 又放一次(142 + 79)、终结弹又抓一次(142 + 99)
            (142, GunnerFixedSound.Swing), (142, GunnerFixedSound.Grab),
            (221, GunnerFixedSound.Swing),
            (241, GunnerFixedSound.Grab),
        }, rig.Events.ToArray());
        Assert.Equal(8L, rig.Hero.GroundShotReleases);              // 前提:两轮各四次放行(三发连发 + 终结弹),链确实走完了
    }

    [Theory]
    // 挥击速度(千分)、挥击 2 的动画走到第 2 帧(动画时间 300 毫秒)的步号、进入终结弹的步号:
    // 倍速 0.5:挥击 1 要 400 毫秒,连发的 tB 在 +100 毫秒,第 69 步结束进挥击 2;第 2 帧在墙钟 600 毫秒(第 129 步),终结弹在墙钟 1000 毫秒(第 169 步)
    // 倍速 1.0:第 49 步结束进挥击 2;第 79 步、第 99 步
    // 倍速 2.0:挥击 1 要 100 毫秒,第 39 步结束进挥击 2;第 2 帧在墙钟 150 毫秒(第 54 步)、终结弹在 250 毫秒(第 64 步)
    // 倍速 4.0:挥击 1 要 50 毫秒,第 34 步结束进挥击 2;第 2 帧在墙钟 75 毫秒(第 42 步,攒到 80)、终结弹在 125 毫秒(第 47 步,攒到 130)
    [InlineData(500, 129, 169)]
    [InlineData(1000, 79, 99)]
    [InlineData(2000, 54, 64)]
    [InlineData(4000, 42, 47)]
    public void TheSecondSwingsSoundComesWhenItsAnimationReachesFrameTwoSoTheSwingSpeedMovesIt(int swingPermille, int swingSoundStep, int grabStep)
    {
        var rig = new GroundRig(_w, GroundPlan(swingPermille));

        rig.Run(grabStep + 1);

        Assert.Equal(new[]
        {
            (0, GunnerFixedSound.Swing), (0, GunnerFixedSound.Grab),
            (swingSoundStep, GunnerFixedSound.Swing),
            (grabStep, GunnerFixedSound.Grab),
        }, rig.Events.ToArray());
    }

    [Fact]
    public void WhenTheSecondSwingEndsOnTheStepItReachesFrameTwoItsSoundStillComesBeforeTheFinishersGrab()
    {
        // 两段对调的角色脚本:挥击 1 播七帧的那段(500 毫秒)、挥击 2 播三帧的那段(帧起点 0、100、200 毫秒,最后一帧就是第 2 帧):
        // 第 49 步结束进第一发,连发三发,第 79 步结束进挥击 2,200 毫秒后第 99 步结束——到第 2 帧与动画播完是同一步:挥枪声先、终结弹的抓枪声后
        var rig = new GroundRig(_w, GroundPlan(), _w.Fx.SwappedAttackChrPath);

        rig.Run(110);

        Assert.Equal(new[]
        {
            (0, GunnerFixedSound.Swing), (0, GunnerFixedSound.Grab),
            (99, GunnerFixedSound.Swing), (99, GunnerFixedSound.Grab),
        }, rig.Events.ToArray());
        Assert.Equal(GroundShotStep.Finisher, rig.Hero.GroundShotStep);
    }

    [Fact]
    public void ASecondSwingWithOnlyTwoFramesHasNoFrameTwoSoItPlaysNoSwingSoundOfItsOwn()
    {
        // 变异补测:挥击 2 的动画只有两帧(帧起点 0、100 毫秒;没有"第 2 帧"这个时刻)。挥击 1 用 attack1(200 毫秒),第 19 步结束进第一发,连发三发(30 步),第 49 步结束进挥击 2,
        // 它播 100 毫秒、第 59 步结束进终结弹:只有抓枪声,没有第二次挥枪声(时间轴取"最后一帧起点"会把第 1 帧当成第 2 帧,在这一步多放一次)
        var rig = new GroundRig(_w, GroundPlan(), _w.Fx.TwoFrameSecondSwingChrPath);

        rig.Run(70);

        Assert.Equal(new[]
        {
            (0, GunnerFixedSound.Swing), (0, GunnerFixedSound.Grab),
            (59, GunnerFixedSound.Grab),
        }, rig.Events.ToArray());
        Assert.Equal(GroundShotStep.Finisher, rig.Hero.GroundShotStep);
    }

    [Fact]
    public void ASingleStepThatCrossesFrameTwoAndEndsTheSecondSwingPlaysTheSwingSoundOnceBeforeTheGrab()
    {
        // 前 50 步正常走(第 49 步结束进挥击 2),第 50 步一口气给 600 毫秒:动画越过第 2 帧(300)并播完(500),同一步进终结弹
        var rig = new GroundRig(_w, GroundPlan());

        rig.Run(50);
        rig.Step(600);

        Assert.Equal(new[]
        {
            (0, GunnerFixedSound.Swing), (0, GunnerFixedSound.Grab),
            (50, GunnerFixedSound.Swing), (50, GunnerFixedSound.Grab),
        }, rig.Events.ToArray());
    }

    [Fact]
    public void ABigStepThatStaysInsideTheSecondSwingBeforeFrameTwoPlaysNothingAndTheSoundComesLaterAtFrameTwo()
    {
        // 第 50 步给 250 毫秒:挥击 2 的动画走到 250 毫秒(帧 1,第 2 帧要 300),没有声音;接着每步 10 毫秒,第 55 步攒到 300
        var rig = new GroundRig(_w, GroundPlan());

        rig.Run(50);
        rig.Step(250);
        rig.Run(10);

        Assert.Equal(new[]
        {
            (0, GunnerFixedSound.Swing), (0, GunnerFixedSound.Grab),
            (55, GunnerFixedSound.Swing),
        }, rig.Events.ToArray());
    }

    [Fact]
    public void ATapThatNeverReachesTheSecondSwingOrTheFinisherOnlyPlaysTheEntrySounds()
    {
        var rig = new GroundRig(_w, GroundPlan(), held: false);

        rig.Run(150);

        Assert.Equal(new[] { (0, GunnerFixedSound.Swing), (0, GunnerFixedSound.Grab) }, rig.Events.ToArray());
    }

    [Fact]
    public void WithoutAPlanDelegateTheMeleeAttackPlaysNoGunSounds()
    {
        var rig = new GroundRig(_w, null, attachPlan: false);

        for (int i = 0; i < 150; i++)
        {
            rig.Step(10, attackEdge: i % 20 == 0);
        }

        Assert.Empty(rig.Events);
        Assert.Equal(0L, rig.Hero.GroundShotReleases);
    }

    [Fact]
    public void WhenNobodyDrainsTheQueueKeepsTheNewestEventsAndDropsTheOldest()
    {
        var drained = new GroundRig(_w, GroundPlan());
        var left = new GroundRig(_w, GroundPlan());
        const int steps = 1500;                                         // 十来轮、每轮四条事件:远多于上限
        drained.Run(steps);
        for (int i = 0; i < steps; i++)
        {
            left.Step(10, drain: false);
        }
        Assert.True(drained.Events.Count > TownHero.MaxPendingGunSounds);   // 前提:事件确实比上限多

        var pending = new List<GunnerFixedSound>();
        left.Hero.DrainGunSounds(pending);

        Assert.Equal(TownHero.MaxPendingGunSounds, pending.Count);
        Assert.Equal(drained.Events.Skip(drained.Events.Count - TownHero.MaxPendingGunSounds).Select(e => e.Sound).ToArray(), pending.ToArray());
    }

    [Fact]
    public void TheQueueHoldsAtMostThirtyTwoEventsWhenNobodyDrainsIt()
    {
        // 变异补测:上限是本项目自己定的数(不是原版数据),这里按字面钉死、不引用常量:没人取走时攒满就停在 32 条(一轮四条事件,够攒八整轮)
        var left = new GroundRig(_w, GroundPlan());
        for (int i = 0; i < 1500; i++)                                  // 十一轮不到:共 43 条事件,远多于上限
        {
            left.Step(10, drain: false);
        }

        var pending = new List<GunnerFixedSound>();
        left.Hero.DrainGunSounds(pending);

        Assert.Equal(32, pending.Count);
    }

    [Fact]
    public void DrainingMovesTheEventsOutAndLeavesTheQueueEmpty()
    {
        var rig = new GroundRig(_w, GroundPlan());
        rig.Step(10, drain: false);                                     // 第 0 步:挥枪 + 抓枪

        var first = new List<GunnerFixedSound> { GunnerFixedSound.Holster };    // 追加,不清已有的
        rig.Hero.DrainGunSounds(first);
        var second = new List<GunnerFixedSound>();
        rig.Hero.DrainGunSounds(second);

        Assert.Equal(new[] { GunnerFixedSound.Holster, GunnerFixedSound.Swing, GunnerFixedSound.Grab }, first.ToArray());
        Assert.Empty(second);
        Assert.Throws<ArgumentNullException>(() => rig.Hero.DrainGunSounds(null));
    }

    // ------------------------------------------------------------------ 主角层:空中序列

    private static AirShotPlan AirPlan(int maxShots = 3, int delay = 40, int gap = 60)
    {
        return new AirShotPlan(maxShots, delay, gap, 1.0, 1.0, 60.0);
    }

    /// <summary>自由行走的主角 + 手工方案:第 0 步按跳跃键、第 12 步按攻击键;<c>Held</c> 是攻击键电平(第 12 步起一直按着)。每步取走固定声事件、记下步号与序列是否还在走。</summary>
    private sealed class AirRig
    {
        public readonly TownHero Hero;
        public readonly List<(int Step, GunnerFixedSound Sound)> Events = new List<(int, GunnerFixedSound)>();
        public readonly List<bool> Active = new List<bool>();
        private readonly List<GunnerFixedSound> _scratch = new List<GunnerFixedSound>();
        private int _step = -1;
        private bool _held;

        public AirRig(GunnerLookWorld w, AirShotPlan plan, bool tallJump = true, bool attachPlan = true)
        {
            Hero = w.Fx.CreateHero(500, 100, false);
            if (tallJump)
            {
                Hero.JumpPower *= 3.0;
            }
            Hero.SpeedFactorX = 2.0;
            if (attachPlan)
            {
                Hero.AirShotPlanSource = _ => plan;
                Hero.AirShotAttackHeld = () => _held;
            }
        }

        public void Step()
        {
            _step++;
            _held = _step >= AttackStep;
            Hero.Update(10, 0, 0, _step == AttackStep, _step == 0);
            Active.Add(Hero.AirShotActive);
            _scratch.Clear();
            Hero.DrainGunSounds(_scratch);
            foreach (GunnerFixedSound s in _scratch)
            {
                Events.Add((_step, s));
            }
        }

        /// <summary>一直走到主角落地站稳(最多 600 步)。</summary>
        public void RunUntilStanding()
        {
            for (int i = 0; i < 600; i++)
            {
                Step();
                if (_step > AttackStep + 100 && Hero.Motion == HeroMotion.Rest)
                {
                    return;
                }
            }
            Assert.Fail("600 步之内没有落地站稳");
        }
    }

    [Theory]
    // 发数上限、收枪播完回到跳跃的步号(AirShotSequenceTests 的同一张表):第 12 步起手、起手 100 毫秒 + 每发 100 毫秒 + 收枪 200 毫秒
    [InlineData(1, 51)]
    [InlineData(2, 61)]
    [InlineData(3, 71)]
    public void TheAirSequencePlaysDrawAtTheOpeningAndHolsterWhenItEndsBackInTheJumpAndNothingAtTheLaterLanding(int maxShots, int endsAt)
    {
        var rig = new AirRig(_w, AirPlan(maxShots));

        rig.RunUntilStanding();

        Assert.Equal(new[] { (AttackStep, GunnerFixedSound.Draw), (endsAt, GunnerFixedSound.Holster) }, rig.Events.ToArray());
        Assert.False(rig.Active[endsAt]);                              // 前提:收枪声那一步序列刚好结束
        Assert.True(rig.Active[endsAt - 1]);
    }

    [Theory]
    // 准备要 5 秒、一跳只有 0.85 秒:落地时序列还停在准备(没放过一发)
    [InlineData(5000, 60)]
    // 第一发(第 25 步放行)之后间隔 5 秒:落地时序列还停在射击姿势
    [InlineData(40, 5000)]
    public void LandingThatInterruptsTheSequencePlaysTheHolsterOnceOnTheLandingStep(int delay, int gap)
    {
        var rig = new AirRig(_w, AirPlan(3, delay, gap), tallJump: false);

        rig.RunUntilStanding();

        int landed = rig.Active.FindIndex(AttackStep + 1, a => !a);       // 序列不再活的第一步 = 落地的那一步
        Assert.InRange(landed, 40, 120);
        Assert.Equal(new[] { (AttackStep, GunnerFixedSound.Draw), (landed, GunnerFixedSound.Holster) }, rig.Events.ToArray());
    }

    [Fact]
    public void AJumpAttackWithoutAPlanPlaysNoGunSoundsNotEvenAtTheLanding()
    {
        var none = new AirRig(_w, null, attachPlan: false);
        none.RunUntilStanding();
        var nullPlan = new AirRig(_w, null);                            // 委托挂着、返回 null:普通的空中攻击
        nullPlan.RunUntilStanding();

        Assert.Empty(none.Events);
        Assert.Empty(nullPlan.Events);
        Assert.Equal(1L, none.Hero.SwingNumber);                        // 前提:空中攻击确实出手了
        Assert.Equal(1L, nullPlan.Hero.SwingNumber);
    }

    // ------------------------------------------------------------------ 会话层:标签与枪的种类

    private readonly record struct Cue(int Step, string Key, SoundCueKind Kind);

    private static bool IsFixed(string key)
    {
        return key != null && (key.StartsWith("GUN_", StringComparison.Ordinal) || key.StartsWith("BOWGUN_", StringComparison.Ordinal));
    }

    private static bool IsFire(string key)
    {
        return key != null && key.StartsWith("gs_fire_", StringComparison.Ordinal);
    }

    /// <summary>每步 10 毫秒推进会话,把放出来的声音(标签、种类)连同步号记下。</summary>
    private sealed class CueRig
    {
        public readonly RoomCombatSession S;
        public readonly List<Cue> Cues = new List<Cue>();
        private int _step = -1;

        public CueRig(RoomCombatSession s)
        {
            S = s;
        }

        public void Step(bool press, bool jump, bool held)
        {
            _step++;
            S.SkillsHeld = held ? SkillKeys.Attack : SkillKeys.None;
            S.Update(10, 0, 0, press, jump);
            var cues = new List<SoundCue>();
            S.DrainSounds(cues);
            foreach (SoundCue c in cues)
            {
                Cues.Add(new Cue(_step, c.Key, c.Kind));
            }
        }

        /// <summary>站着、第 0 步按下并一直按着攻击键。</summary>
        public void HoldOnTheGround(int steps)
        {
            for (int i = 0; i < steps; i++)
            {
                Step(i == 0, false, true);
            }
        }

        /// <summary>第 0 步起跳、第 12 步按下攻击键并一直按着,共 <paramref name="steps"/> 步。</summary>
        public void HoldInTheAir(int steps)
        {
            for (int i = 0; i < steps; i++)
            {
                Step(i == AttackStep, i == 0, i >= AttackStep);
            }
        }

        public List<Cue> Fixed => Cues.Where(c => IsFixed(c.Key)).ToList();
    }

    private static RoomCombatSession Gunner(GunnerLookWorld w, GunnerShapedFixture.LookItem weapon)
    {
        return w.CreateSession(w.NewHeroWearing(weapon), false);
    }

    [Fact]
    public void TheSessionPutsTheFixedTagsInTheOrdinaryEffectQueueAmongTheFireSoundsInStepOrder()
    {
        RoomCombatSession s = Gunner(_w, _w.Fx.ShotGuns[0]);
        var rig = new CueRig(s);

        rig.HoldOnTheGround(110);

        // 第 0 号枪(男性):连发 A 在第 23、33、43 步,终结弹 B 在第 103 步;固定声与主角层同一张时间表(0、79、99)
        string a = GunShots.FireSoundA(0);
        string b = GunShots.FireSoundB(0);
        Assert.Equal(new[]
        {
            (0, "GUN_DRAW1"), (0, "GUN_GRAB"), (23, a), (33, a), (43, a), (79, "GUN_DRAW1"), (99, "GUN_GRAB"), (103, b),
        }, rig.Cues.Where(c => IsFixed(c.Key) || IsFire(c.Key)).Select(c => (c.Step, c.Key)).ToArray());
        Assert.All(rig.Fixed, c => Assert.Equal(SoundCueKind.Effect, c.Kind));
    }

    [Theory]
    // 职业(2 男、5 女)、枪的种类、标签前缀:女性与男性、种类 0 到 4 都在第 0 步放挥枪与抓枪(弩是 BOWGUN_)
    [InlineData(2, 0, "GUN_")]
    [InlineData(2, 1, "GUN_")]
    [InlineData(2, 2, "GUN_")]
    [InlineData(2, 3, "GUN_")]
    [InlineData(2, 4, "BOWGUN_")]
    [InlineData(5, 0, "GUN_")]
    [InlineData(5, 3, "GUN_")]
    [InlineData(5, 4, "BOWGUN_")]
    public void EveryKnownGunKindPlaysItsPrefixedSwingAndGrabOnTheFirstStepMaleOrFemale(int job, int gun, string prefix)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, job);
        RoomCombatSession s = Gunner(w, w.Fx.ShotGuns[gun]);
        var rig = new CueRig(s);

        rig.HoldOnTheGround(1);

        Assert.Equal(new[] { (0, prefix + "DRAW1"), (0, prefix + "GRAB") }, rig.Fixed.Select(c => (c.Step, c.Key)).ToArray());
    }

    [Fact]
    public void TheCrossbowKeepsTheBowgunPrefixOnEveryFixedSoundOfAFullGroundRound()
    {
        RoomCombatSession s = Gunner(_w, _w.Fx.ShotGuns[4]);
        var rig = new CueRig(s);

        rig.HoldOnTheGround(400);

        // 400 步里至少完整走过一轮:挥枪、抓枪、挥击 2 的挥枪、终结弹的抓枪,之后新一轮又从挥枪、抓枪开始(只看标签的先后与前缀,不依赖这把枪的节奏数)
        List<string> keys = rig.Fixed.Select(c => c.Key).ToList();
        Assert.True(keys.Count >= 4, "固定声条数 " + keys.Count);
        Assert.All(keys, k => Assert.StartsWith("BOWGUN_", k));
        Assert.Equal(new[] { "BOWGUN_DRAW1", "BOWGUN_GRAB", "BOWGUN_DRAW1", "BOWGUN_GRAB" }, keys.Take(4).ToArray());
        Assert.Equal(new[] { "BOWGUN_DRAW1", "BOWGUN_GRAB" }, keys.Skip(4).Take(2).ToArray());     // 新一轮
    }

    [Theory]
    [InlineData(0, "GUN_")]
    [InlineData(3, "GUN_")]
    [InlineData(4, "BOWGUN_")]
    public void TheAirSequencePlaysTheDrawOnTheStepTheAttackKeyStartsItAndTheHolsterOnceAfterTheLastShot(int gun, string prefix)
    {
        RoomCombatSession s = Gunner(_w, _w.Fx.ShotGuns[gun]);
        var rig = new CueRig(s);

        rig.HoldInTheAir(400);

        // 起手声就在按攻击键的那一步(第 12 步);收枪声整跳只有一次(走完收枪回到跳跃、或落地打断,二者之一),在最后一枪之后
        Assert.Equal(new[] { (AttackStep, prefix + "DRAW3") }, rig.Fixed.Where(c => c.Key.EndsWith("DRAW3")).Select(c => (c.Step, c.Key)).ToArray());
        Cue only = Assert.Single(rig.Fixed.Where(c => c.Key.EndsWith("_IN")).ToList());
        Assert.Equal(prefix + "IN", only.Key);
        List<Cue> fire = rig.Cues.Where(c => IsFire(c.Key)).ToList();
        Assert.NotEmpty(fire);
        Assert.All(fire.Where(c => c.Step <= only.Step), c => Assert.InRange(c.Step, AttackStep + 1, only.Step));      // 跳射的枪声都落在起手之后、收枪之前(落地后键还按着,会起地面链,那是后话)
        Assert.DoesNotContain(rig.Fixed.Where(c => c.Step <= only.Step), c => c.Key.EndsWith("DRAW1") || c.Key.EndsWith("GRAB"));   // 空中序列期间没有地面链的声音
    }

    [Fact]
    public void AGunKindWithoutATagStaysSilentWhileTheChainStillRunsAndFires()
    {
        // 特殊枪(武器 [sub type] 在 0 到 4 之外):资料表里有行、能开枪,但固定声没有标签——静音、不抛异常
        foreach (int subType in GunShots.ScatterSpecialSubTypes)
        {
            RoomCombatSession ground = Gunner(_w, _w.Fx.ScatterGuns[subType]);
            var g = new CueRig(ground);
            g.HoldOnTheGround(150);
            Assert.True(ground.HeroShotsFired >= 4);                       // 前提:链确实走了、开了枪
            Assert.Empty(g.Fixed);
            Assert.Equal(0L, ground.Hero.AirShotReleases);

            RoomCombatSession air = Gunner(_w, _w.Fx.ScatterGuns[subType]);
            var a = new CueRig(air);
            a.HoldInTheAir(300);
            Assert.True(air.HeroShotsFired >= 1);
            Assert.Empty(a.Fixed);
        }
    }

    [Fact]
    public void AnEventWhoseRoundHasNoGunRowAnymoreIsSilentAndDoesNotThrow()
    {
        // 变异补测:会话文件头写明"这一轮没有枪行 = 静音,不抛异常"。正常流程到不了这个分支(行在问方案时设好,事件只在方案非空的链里产生),
        // 所以这里用反射把地面行清掉,模拟"这一轮没有枪行":第 79 步的挥枪与第 99 步的抓枪都找不到行,静音、不抛异常
        RoomCombatSession s = Gunner(_w, _w.Fx.ShotGuns[0]);
        var rig = new CueRig(s);
        rig.Step(true, false, true);                                    // 第 0 步:行还在,挥枪与抓枪照常放
        Assert.Equal(new[] { "GUN_DRAW1", "GUN_GRAB" }, rig.Fixed.Select(c => c.Key).ToArray());

        FieldInfo groundRow = typeof(RoomCombatSession).GetField("_groundRow", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(groundRow);
        Assert.NotNull(groundRow.GetValue(s));                          // 前提:清之前确实有行
        groundRow.SetValue(s, null);

        for (int i = 1; i < 110; i++)
        {
            rig.Step(false, false, true);
        }

        Assert.Equal(2, rig.Fixed.Count);                               // 还是第 0 步那两条
        Assert.Equal(GroundShotStep.Finisher, s.Hero.GroundShotStep);   // 前提:链照常走过了第 99 步(进了终结弹)
    }

    [Fact]
    public void ASwordsmanSessionCarryingTheSameGunAndASessionWithoutAProfilePlayNoFixedSoundsAndTheHeroQueuesNone()
    {
        using var sw = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 0);          // 职业 0(鬼剑士档案)带着同一份子弹数据与枪
        RoomCombatSession swordsman = sw.CreateSession(sw.NewHeroWearing(sw.Fx.ShotGuns[0]), false, 360);
        var a = new CueRig(swordsman);
        a.HoldOnTheGround(150);
        var b = new CueRig(sw.CreateSession(sw.NewHeroWearing(sw.Fx.ShotGuns[0]), false, 360));
        b.HoldInTheAir(300);

        using var off = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2, alsoSwordman: true);
        HeroProgress hero = off.NewHero(productionFilter: false);
        hero.ApplyOnlineItems(GunnerLookWorld.Sync(off.Fx.ShotGuns[0]));
        var c = new CueRig(off.CreateDefaultSession(hero, false, 360));      // 没有档案的默认路径(开关关着时宿主走的那条)
        c.HoldOnTheGround(150);
        var d = new CueRig(off.CreateDefaultSession(off.NewHero(productionFilter: false), false, 360));
        d.HoldInTheAir(300);

        foreach (CueRig rig in new[] { a, b, c, d })
        {
            Assert.Empty(rig.Fixed);
            Assert.Equal(0, rig.S.HeroShotsFired);
            Assert.Equal(0L, rig.S.Hero.GroundShotReleases);
            var left = new List<GunnerFixedSound>();
            rig.S.Hero.DrainGunSounds(left);
            Assert.Empty(left);
        }
    }
}
