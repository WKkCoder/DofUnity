using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 射击链"无条件取消"的主角一侧(神枪手线 M5a,<c>TownHero.CanBeginSkillFor</c> / <c>ShotCancelGate</c> / <c>BeginSkillMotion</c>):
/// 直接驱动一个站着的主角(<see cref="GunnerShapedFixture.CreateHero"/>)与手工给的方案(<see cref="GroundShotPlan"/>)、手工写的闸门,不经过会话与技能簿。
/// 技能号 77、78 是随手写的(闸门只认编号);动作下标用 S33 的身体动画(世界里 [etc motion] 的第 14 项,4 帧各 50 毫秒,整段 200 毫秒)。
/// 每步 10 毫秒;链的节拍手算底稿同 <c>GroundShotSequenceTests</c>(方案 5 / 40 / 60 / 1000 / 1000:挥击 1 是第 0 到 19 步)。
/// </summary>
public class GunnerShotCancelHeroTests : IDisposable
{
    private const int Skill = 77;

    private const int OtherSkill = 78;

    private static readonly int Etc = GunnerAttackRules.S33MotionIndex;

    private readonly GunnerLookWorld _w = new GunnerLookWorld(GunShotSpec.WithAttackSkills, JobCombatProfile.GunnerJob);

    public void Dispose()
    {
        _w.Dispose();
    }

    /// <summary>一个挂着开枪链委托的主角:攻击键电平 <see cref="Held"/>、方案固定、闸门(<see cref="GateAnswer"/>)被问到的技能号都记在 <see cref="GateAsked"/> 里。</summary>
    private sealed class ChainHero
    {
        public readonly TownHero Hero;
        public readonly List<int> GateAsked = new List<int>();
        public bool Held = true;
        public Func<int, bool> GateAnswer = _ => true;

        public ChainHero(GunnerLookWorld w, bool attachGate = true)
        {
            Hero = w.Fx.CreateHero(500, 100, false, HoldFramePolicy.Placeholder);
            Hero.GroundShotPlanSource = _ => new GroundShotPlan(5, 40, 60, 1000, 1000);
            Hero.GroundShotAttackHeld = () => Held;
            if (attachGate)
            {
                Hero.ShotCancelGate = id =>
                {
                    GateAsked.Add(id);
                    return GateAnswer(id);
                };
            }
        }

        public void Step(int steps = 1, bool attack = false, bool jump = false)
        {
            for (int i = 0; i < steps; i++)
            {
                Hero.Update(10, 0, 0, attack, jump);
            }
        }

        /// <summary>按下攻击键起一轮链,再走 <paramref name="extra"/> 步(仍在挥击 1 里)。</summary>
        public void StartChain(int extra = 0)
        {
            Step(1, attack: true);
            Assert.True(Hero.GroundShotActive);
            Assert.Equal(GroundShotStep.Swing1, Hero.GroundShotStep);
            Step(extra);
            Assert.Equal(GroundShotStep.Swing1, Hero.GroundShotStep);
        }
    }

    // ------------------------------------------------------------------ CanBeginSkillFor

    [Fact]
    public void OutsideTheChainAnySkillCanBeginAndTheGateIsNeverAsked()
    {
        var h = new ChainHero(_w) { Held = false };
        Assert.True(h.Hero.CanBeginSkill);
        Assert.True(h.Hero.CanBeginSkillFor(Skill));
        h.GateAnswer = _ => false;                       // 闸门说不也没用:不在链里根本不问
        Assert.True(h.Hero.CanBeginSkillFor(Skill));
        Assert.Empty(h.GateAsked);
    }

    [Fact]
    public void InTheChainTheGateDecidesPerSkillAndIsAskedWithTheSkillNumber()
    {
        var h = new ChainHero(_w);
        h.StartChain(5);
        Assert.False(h.Hero.CanBeginSkill);                // 界面的技能槽仍按它变灰
        h.GateAnswer = id => id == Skill;
        Assert.True(h.Hero.CanBeginSkillFor(Skill));
        Assert.False(h.Hero.CanBeginSkillFor(OtherSkill));
        Assert.Equal(new[] { Skill, OtherSkill }, h.GateAsked);
    }

    [Fact]
    public void WithoutAGateTheChainLetsNothingThrough()
    {
        var h = new ChainHero(_w, attachGate: false);
        Assert.Null(h.Hero.ShotCancelGate);
        h.StartChain(5);
        Assert.False(h.Hero.CanBeginSkillFor(Skill));
        Assert.False(h.Hero.BeginSkillMotion(Skill, Etc, 0.0, 0.0));
        Assert.True(h.Hero.GroundShotActive);
        Assert.Equal(HeroMotion.Attack, h.Hero.Motion);
    }

    [Fact]
    public void TheGateAloneDoesNotMakeAWalkingSwingOrAMeleeAttackASkillWindow()
    {
        // 闸门一直说"放行",但主角挥的不是链(没有方案:近战普攻)时仍然腾不出手
        var h = new ChainHero(_w) { Held = false };
        h.Hero.GroundShotPlanSource = _ => null;
        h.Step(1, attack: true);
        Assert.Equal(HeroMotion.Attack, h.Hero.Motion);
        Assert.False(h.Hero.GroundShotActive);
        Assert.False(h.Hero.CanBeginSkillFor(Skill));
        Assert.False(h.Hero.BeginSkillMotion(Skill, Etc, 0.0, 0.0));
        Assert.Empty(h.GateAsked);                          // 链不活就不问闸门
    }

    // ------------------------------------------------------------------ BeginSkillMotion 与链

    [Fact]
    public void AGateApprovedSkillBeginsVoidsTheChainAndLeavesTheFiredBulletsAlone()
    {
        var h = new ChainHero(_w);
        h.StartChain();
        h.Step(5);
        h.Step(1, attack: true);                            // 缓冲里攒一下按键
        Assert.Equal(1, h.Hero.GroundShotBuffered);
        long releases = h.Hero.GroundShotReleases;
        int counter = h.Hero.GroundShotCount;

        Assert.True(h.Hero.BeginSkillMotion(Skill, Etc, 0.0, 0.0));

        Assert.Equal(HeroMotion.Skill, h.Hero.Motion);
        Assert.Equal(Skill, h.Hero.SkillId);
        Assert.False(h.Hero.GroundShotActive);
        Assert.Equal(GroundShotStep.None, h.Hero.GroundShotStep);
        Assert.Equal(0, h.Hero.GroundShotBuffered);          // 链作废时缓冲清掉
        Assert.Equal(releases, h.Hero.GroundShotReleases);   // 已放行的次数(外面据此生成子弹)不动
        Assert.Equal(counter, h.Hero.GroundShotCount);       // 计数器只在下一轮链全新进入时清零
        Assert.Equal(new[] { Skill }, h.GateAsked);
    }

    [Fact]
    public void ASkillTheGateRefusesLeavesTheChainExactlyAsItWas()
    {
        var h = new ChainHero(_w) { GateAnswer = id => id == Skill };
        h.StartChain();
        h.Step(5);
        h.Step(1, attack: true);
        int buffered = h.Hero.GroundShotBuffered;
        int counter = h.Hero.GroundShotCount;

        Assert.False(h.Hero.BeginSkillMotion(OtherSkill, Etc, 0.0, 0.0));

        Assert.True(h.Hero.GroundShotActive);
        Assert.Equal(GroundShotStep.Swing1, h.Hero.GroundShotStep);
        Assert.Equal(HeroMotion.Attack, h.Hero.Motion);
        Assert.Equal(0, h.Hero.SkillId);
        Assert.Equal(buffered, h.Hero.GroundShotBuffered);
        Assert.Equal(counter, h.Hero.GroundShotCount);
        Assert.Equal(new[] { OtherSkill }, h.GateAsked);
    }

    [Fact]
    public void AnUnreadableSkillAnimationFailsBeforeTheChainIsTouched()
    {
        // 闸门放行,但动作读不到(下标越界):开始失败,而且链还在——清链要排在读动作之后
        var h = new ChainHero(_w);
        h.StartChain();
        h.Step(5);
        int buffered = h.Hero.GroundShotBuffered;
        Assert.False(h.Hero.BeginSkillMotion(Skill, 999, 0.0, 0.0));
        Assert.True(h.Hero.GroundShotActive);
        Assert.Equal(GroundShotStep.Swing1, h.Hero.GroundShotStep);
        Assert.Equal(HeroMotion.Attack, h.Hero.Motion);
        Assert.Equal(buffered, h.Hero.GroundShotBuffered);
        Assert.Equal(0, h.Hero.SkillId);
    }

    [Fact]
    public void AfterTheCancelledSkillTheHeroIsBackToRestAndANewRoundNeedsTheKey()
    {
        var h = new ChainHero(_w) { Held = false };
        h.StartChain();
        h.Step(3);
        Assert.True(h.Hero.BeginSkillMotion(Skill, Etc, 0.0, 0.0));
        int steps = 0;
        while (h.Hero.Motion == HeroMotion.Skill)
        {
            Assert.True(++steps < 100);
            h.Step();
        }
        Assert.Equal(20, steps);                              // 动画 200 毫秒:第 20 步回站立(10 毫秒一步)
        Assert.Equal(HeroMotion.Rest, h.Hero.Motion);
        h.Step(10);
        Assert.Equal(HeroMotion.Rest, h.Hero.Motion);
        Assert.Equal(GroundShotStep.None, h.Hero.GroundShotStep);
    }

    [Fact]
    public void TheOrdinaryPathLeavesTheChainFieldsAloneButTheCancelPathClearsTheBuffer()
    {
        // 普通路径(站着放技能):不碰链的字段。造一个"链被受击打断后残留缓冲"的主角:链里攒两下按键 → 受击(链自动失效,字段不清)→ 硬直过完回站立,
        // 站着放技能(CanBeginSkill 为真,不走清链)→ 缓冲原样还在;对照:在链里被闸门放行的那一条路会把缓冲清成 0。
        var h = new ChainHero(_w);
        h.StartChain();
        h.Step(5);
        h.Step(2, attack: true);
        Assert.Equal(2, h.Hero.GroundShotBuffered);
        Assert.True(h.Hero.BeginHurt(100, 0, 100, false));
        Assert.True(h.Hero.IsHurt);
        h.Held = false;
        int guard = 0;
        while (h.Hero.IsHurt)
        {
            Assert.True(++guard < 100);
            h.Step();
        }
        Assert.Equal(HeroMotion.Rest, h.Hero.Motion);
        Assert.Equal(2, h.Hero.GroundShotBuffered);

        Assert.True(h.Hero.BeginSkillMotion(Skill, Etc, 0.0, 0.0));
        Assert.Equal(2, h.Hero.GroundShotBuffered);          // 没清:普通入口一个字节不动链
        Assert.Empty(h.GateAsked);                            // 也没有问闸门

        var c = new ChainHero(_w);
        c.StartChain();
        c.Step(5);
        c.Step(2, attack: true);
        Assert.Equal(2, c.Hero.GroundShotBuffered);
        Assert.True(c.Hero.BeginSkillMotion(Skill, Etc, 0.0, 0.0));
        Assert.Equal(0, c.Hero.GroundShotBuffered);
    }

    // ------------------------------------------------------------------ 受击、倒地、腾空:不放宽

    [Fact]
    public void AHurtHeroIsNotRelaxedAndTheGateIsNotAsked()
    {
        var h = new ChainHero(_w);
        h.StartChain();
        h.Step(5);
        Assert.True(h.Hero.BeginHurt(100, 0, 100, false));
        Assert.True(h.Hero.IsHurt);
        Assert.False(h.Hero.GroundShotActive);
        Assert.False(h.Hero.CanBeginSkillFor(Skill));
        Assert.False(h.Hero.BeginSkillMotion(Skill, Etc, 0.0, 0.0));
        Assert.Equal(HeroMotion.Hurt, h.Hero.Motion);
        Assert.Empty(h.GateAsked);
    }

    [Fact]
    public void AKnockedDownHeroIsNotRelaxedAndTheGateIsNotAsked()
    {
        var h = new ChainHero(_w);
        h.StartChain();
        h.Step(5);
        Assert.True(h.Hero.BeginDown());
        Assert.True(h.Hero.IsDown);
        Assert.False(h.Hero.GroundShotActive);
        Assert.False(h.Hero.CanBeginSkillFor(Skill));
        Assert.False(h.Hero.BeginSkillMotion(Skill, Etc, 0.0, 0.0));
        Assert.Equal(HeroMotion.Down, h.Hero.Motion);
        Assert.Empty(h.GateAsked);
    }

    [Fact]
    public void AnAirborneHeroIsNotRelaxedAndTheGateIsNotAsked()
    {
        var h = new ChainHero(_w) { Held = false };
        h.Step(1, jump: true);
        Assert.True(h.Hero.IsAirborne);
        Assert.False(h.Hero.CanBeginSkillFor(Skill));
        Assert.False(h.Hero.BeginSkillMotion(Skill, Etc, 0.0, 0.0));
        Assert.True(h.Hero.IsAirborne);
        Assert.Empty(h.GateAsked);
    }

    [Fact]
    public void AHeroAlreadyInASkillIsNotRelaxedAndTheGateIsNotAsked()
    {
        var h = new ChainHero(_w) { Held = false };
        Assert.True(h.Hero.BeginSkillMotion(Skill, Etc, 0.0, 0.0));
        h.Step(3);
        Assert.False(h.Hero.GroundShotActive);
        Assert.False(h.Hero.CanBeginSkillFor(OtherSkill));
        Assert.False(h.Hero.BeginSkillMotion(OtherSkill, Etc, 0.0, 0.0));
        Assert.Equal(Skill, h.Hero.SkillId);
        Assert.Empty(h.GateAsked);
    }

    // ------------------------------------------------------------------ 别的放技能入口:不放宽

    public static IEnumerable<object[]> OtherEntries()
    {
        yield return new object[] { "buff" };
        yield return new object[] { "guard" };
        yield return new object[] { "windup" };
        yield return new object[] { "strike" };
        yield return new object[] { "backstep" };
    }

    private static bool TryEntry(string which, TownHero hero)
    {
        switch (which)
        {
            case "buff":
                return hero.BeginBuffMotion(Skill);
            case "guard":
                return hero.BeginGuard(Skill, Etc, 100);
            case "windup":
                return hero.BeginSkillWindup(Skill, 0, 1, Etc, 0.0, 0.0);
            case "strike":
                return hero.BeginSkillStrike(Skill, 0);
            case "backstep":
                return hero.BeginBackStep(Skill, 200.0);
            default:
                throw new ArgumentException(which);
        }
    }

    [Theory]
    [MemberData(nameof(OtherEntries))]
    public void TheOtherSkillEntryPointsStillRefuseInsideTheChainEvenWithTheGateAlwaysYes(string entry)
    {
        // 对照:同一个入口在站着时能进(说明这个世界里调用本身是合法的);在链里即使闸门一律放行也进不去,链原样还在
        var rest = new ChainHero(_w) { Held = false };
        Assert.True(TryEntry(entry, rest.Hero), entry + " 在站着时应当能进");

        var h = new ChainHero(_w);
        h.StartChain();
        h.Step(5);
        Assert.False(TryEntry(entry, h.Hero));
        Assert.True(h.Hero.GroundShotActive);
        Assert.Equal(GroundShotStep.Swing1, h.Hero.GroundShotStep);
        Assert.Equal(HeroMotion.Attack, h.Hero.Motion);
        Assert.Empty(h.GateAsked);
    }

    // ------------------------------------------------------------------ BeginSkillMotion 新增的两个缺省参数

    /// <summary>从站立起放一个 S33 动作的技能,返回主角离开技能状态用了几步(10 毫秒一步;最多 200 步)。</summary>
    private int SkillSteps(Func<TownHero, bool> begin)
    {
        var h = new ChainHero(_w) { Held = false };
        Assert.True(begin(h.Hero));
        int steps = 0;
        while (h.Hero.Motion == HeroMotion.Skill)
        {
            Assert.True(++steps <= 200);
            h.Step();
        }
        return steps;
    }

    [Fact]
    public void TheDefaultRateScaleIsExactlyOneAndEqualsAnExplicitOne()
    {
        int plain = SkillSteps(hero => hero.BeginSkillMotion(Skill, Etc, 0.0, 0.0));
        int explicitOne = SkillSteps(hero => hero.BeginSkillMotion(Skill, Etc, 0.0, 0.0, rateScale: 1.0));
        Assert.Equal(20, plain);                               // 动画 200 毫秒
        Assert.Equal(plain, explicitOne);
    }

    [Theory]
    [InlineData(2.0, 10)]        // 倍率 2:⌈200 ÷ 2⌉ = 100 毫秒
    [InlineData(0.5, 40)]        // 倍率 0.5:400 毫秒
    [InlineData(1.25, 16)]       // ⌈200 ÷ 1.25⌉ = 160 毫秒
    [InlineData(4.0, 5)]
    [InlineData(0.0, 20)]        // 不为正的变速系数当 1
    [InlineData(-3.0, 20)]
    [InlineData(double.NaN, 20)]
    public void TheRateScaleScalesTheSkillAnimationAndNonPositiveMeansOne(double rateScale, int expectedSteps)
    {
        Assert.Equal(expectedSteps, SkillSteps(hero => hero.BeginSkillMotion(Skill, Etc, 0.0, 0.0, rateScale: rateScale)));
    }

    [Theory]
    [InlineData(50.0, 5)]        // 墙钟 50 毫秒结束:早于动画总时长就截断
    [InlineData(100.0, 10)]
    [InlineData(10.0, 1)]
    [InlineData(0.0, 1)]         // 0 也是"设了":第一步就结束(下限是 >= 0,不是 > 0)
    [InlineData(195.0, 20)]      // 195 → 第 20 步(10 毫秒一步,计时器 200 ≥ 195)
    [InlineData(200.0, 20)]
    [InlineData(5000.0, 20)]     // 晚于动画总时长:这一层没有"保持"挂钩,动画播完就结束(保持由玩法层的 SkillFollowUp 管)
    [InlineData(-1.0, 20)]       // 负数 = 不设
    [InlineData(-0.5, 20)]
    public void TheEndMsTruncatesTheStateAtThatWallClockMilliseconds(double endMs, int expectedSteps)
    {
        Assert.Equal(expectedSteps, SkillSteps(hero => hero.BeginSkillMotion(Skill, Etc, 0.0, 0.0, endMs: endMs)));
        Assert.Equal(expectedSteps, SkillSteps(hero => hero.BeginSkillMotion(Skill, Etc, 0.0, 0.0, -1, -1, 0, null, null, 1.0, endMs)));   // 同一个调用,位置参数的写法
    }

    [Fact]
    public void TheEndMsIsReadableWhileTheSkillRunsAndIsMinusOneOtherwise()
    {
        var h = new ChainHero(_w) { Held = false };
        Assert.Equal(-1.0, h.Hero.SkillStateEndMs);            // 没在放技能
        Assert.True(h.Hero.BeginSkillMotion(Skill, Etc, 0.0, 0.0, endMs: 120.0));
        Assert.Equal(120.0, h.Hero.SkillStateEndMs);
        h.Step(50);
        Assert.Equal(HeroMotion.Rest, h.Hero.Motion);
        Assert.Equal(-1.0, h.Hero.SkillStateEndMs);            // 技能结束后不再给值
    }

    [Fact]
    public void TheEndMsWinsOverTheEndFrameAndTheEndFrameStillWorksWithoutIt()
    {
        // endFrame 2:第 2 帧开头 = 100 毫秒;endMs 给了就取代它
        Assert.Equal(10, SkillSteps(hero => hero.BeginSkillMotion(Skill, Etc, 0.0, 0.0, -1, 2)));
        Assert.Equal(5, SkillSteps(hero => hero.BeginSkillMotion(Skill, Etc, 0.0, 0.0, -1, 2, 0, null, null, 1.0, 50.0)));
        Assert.Equal(15, SkillSteps(hero => hero.BeginSkillMotion(Skill, Etc, 0.0, 0.0, -1, 2, 0, null, null, 1.0, 150.0)));
    }

    [Fact]
    public void TheRateScaleAlsoMovesTheEndFrameInstant()
    {
        // 变速系数在算结束时刻之前先落定:endFrame 2 在倍率 2 下是 ⌈100 ÷ 2⌉ = 50 毫秒
        Assert.Equal(5, SkillSteps(hero => hero.BeginSkillMotion(Skill, Etc, 0.0, 0.0, -1, 2, 0, null, null, 2.0)));
    }

    // ------------------------------------------------------------------ ChainSkillMotion 新增的两个缺省参数(与 BeginSkillMotion 同一套规则)

    /// <summary>从站立起放一个 S33 动作的技能,立刻接第二段(同一个动作),返回接段之后主角离开技能状态用了几步(10 毫秒一步;最多 200 步)。</summary>
    private int ChainedSteps(Func<TownHero, bool> chain)
    {
        var h = new ChainHero(_w) { Held = false };
        Assert.True(h.Hero.BeginSkillMotion(Skill, Etc, 0.0, 0.0));
        Assert.True(chain(h.Hero));
        Assert.Equal(1, h.Hero.SkillStage);
        int steps = 0;
        while (h.Hero.Motion == HeroMotion.Skill)
        {
            Assert.True(++steps <= 200);
            h.Step();
        }
        return steps;
    }

    [Fact]
    public void TheChainedStageDefaultsToRateOneAndNoEndInstant()
    {
        Assert.Equal(20, ChainedSteps(hero => hero.ChainSkillMotion(Skill, Etc, 0.0, 0.0)));
        Assert.Equal(20, ChainedSteps(hero => hero.ChainSkillMotion(Skill, Etc, 0.0, 0.0, rateScale: 1.0, endMs: -1.0)));
    }

    [Theory]
    [InlineData(2.0, 10)]        // 倍率 2:⌈200 ÷ 2⌉ = 100 毫秒
    [InlineData(0.5, 40)]
    [InlineData(1.25, 16)]
    [InlineData(4.0, 5)]
    [InlineData(0.0, 20)]        // 不为正的变速系数当 1(与 BeginSkillMotion 一致)
    [InlineData(-3.0, 20)]
    [InlineData(double.NaN, 20)]
    public void TheChainedStageRateScaleScalesTheAnimationAndNonPositiveMeansOne(double rateScale, int expectedSteps)
    {
        Assert.Equal(expectedSteps, ChainedSteps(hero => hero.ChainSkillMotion(Skill, Etc, 0.0, 0.0, rateScale: rateScale)));
    }

    [Theory]
    [InlineData(50.0, 5)]
    [InlineData(100.0, 10)]
    [InlineData(10.0, 1)]
    [InlineData(0.0, 1)]         // 0 也是"设了"
    [InlineData(195.0, 20)]
    [InlineData(5000.0, 20)]     // 晚于动画总时长:这一层没有"保持"挂钩,动画播完就结束
    [InlineData(-1.0, 20)]       // 负数 = 不设
    public void TheChainedStageEndMsTruncatesTheStateAtThatWallClockMilliseconds(double endMs, int expectedSteps)
    {
        Assert.Equal(expectedSteps, ChainedSteps(hero => hero.ChainSkillMotion(Skill, Etc, 0.0, 0.0, endMs: endMs)));
        Assert.Equal(expectedSteps, ChainedSteps(hero => hero.ChainSkillMotion(Skill, Etc, 0.0, 0.0, -1, -1, null, 1.0, 0, null, null, endMs)));   // 同一个调用,位置参数的写法
    }

    [Fact]
    public void TheChainedStageEndMsWinsOverTheEndFrameAndTheEndFrameStillWorksWithoutIt()
    {
        // endFrame 2:第 2 帧开头 = 100 毫秒;endMs 给了就取代它
        Assert.Equal(10, ChainedSteps(hero => hero.ChainSkillMotion(Skill, Etc, 0.0, 0.0, -1, 2)));
        Assert.Equal(5, ChainedSteps(hero => hero.ChainSkillMotion(Skill, Etc, 0.0, 0.0, -1, 2, null, 1.0, 0, null, null, 50.0)));
        Assert.Equal(15, ChainedSteps(hero => hero.ChainSkillMotion(Skill, Etc, 0.0, 0.0, -1, 2, null, 1.0, 0, null, null, 150.0)));
    }

    [Fact]
    public void TheChainedStageRateScaleAlsoMovesTheEndFrameInstant()
    {
        // 变速系数在算结束时刻之前先落定:endFrame 2 在倍率 2 下是 ⌈100 ÷ 2⌉ = 50 毫秒
        Assert.Equal(5, ChainedSteps(hero => hero.ChainSkillMotion(Skill, Etc, 0.0, 0.0, -1, 2, null, 2.0)));
    }

    [Fact]
    public void TheEndMsIsReplacedByEachChainedStageAndDoesNotLeakFromTheStageBefore()
    {
        var h = new ChainHero(_w) { Held = false };
        Assert.True(h.Hero.BeginSkillMotion(Skill, Etc, 0.0, 0.0, endMs: 120.0));
        Assert.Equal(120.0, h.Hero.SkillStateEndMs);
        Assert.True(h.Hero.ChainSkillMotion(Skill, Etc, 0.0, 0.0, endMs: 60.0));
        Assert.Equal(60.0, h.Hero.SkillStateEndMs);            // 新一段自己的结束时刻
        Assert.True(h.Hero.ChainSkillMotion(Skill, Etc, 0.0, 0.0));
        Assert.Equal(-1.0, h.Hero.SkillStateEndMs);            // 第三段没给:不沿用前一段的
    }

    // ------------------------------------------------------------------ EtcFrameStartMs

    [Fact]
    public void TheEtcFrameStartIsTheSumOfTheEarlierFramesClampsOutOfRangeFramesAndIsZeroForAnUnreadableAnimation()
    {
        var h = new ChainHero(_w) { Held = false };
        Assert.Equal(0, h.Hero.EtcFrameStartMs(Etc, 0));
        Assert.Equal(50, h.Hero.EtcFrameStartMs(Etc, 1));
        Assert.Equal(100, h.Hero.EtcFrameStartMs(Etc, 2));
        Assert.Equal(150, h.Hero.EtcFrameStartMs(Etc, 3));
        Assert.Equal(150, h.Hero.EtcFrameStartMs(Etc, 9));     // 越界夹在最后一帧
        Assert.Equal(0, h.Hero.EtcFrameStartMs(Etc, -3));      // 负数夹在第 0 帧
        Assert.Equal(0, h.Hero.EtcFrameStartMs(987654, 2));    // 读不到动画:0(不是 -1,也不抛)
        Assert.Equal(0, h.Hero.EtcFrameStartMs(-1, 0));
    }
}
