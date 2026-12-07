using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5b-1 的 S31 保持阶段机(<c>RoomCombat.AuxHold.cs</c>)与交接缝(<see cref="IAuxCastHandover"/>)的会话级行为测试。
/// 是"把积木串起来的编排函数",所以用记录调用的替身交接缝(<see cref="Taker"/>)钉顺序、次数与分支(AGENTS 第 11 条(2)):
/// 触发(第一个被本体攻击框打中且仍存活的怪物)→ 保持中(技能的结束被推迟、攻击键与技能键 Busy、不再有新的命中结算)→ 满最短保持毫秒的第一步调交接缝恰好一次 →
/// 返回 false 放下主角(回站立)/ 返回 true 接手方接手 → 被打断时清账、不调。
/// <para>
/// 合成世界(<see cref="AttackRig"/>:每步 10 毫秒,主角 (300, 100) 朝右、怪物站在同一深度,S30 学到第 2 级、S31 第 2 级)的手算底稿:
/// S30 动画三帧 80、60、100 毫秒(整段 240),第 1、2 帧带攻击框;S30 第 2 级"发动速度增加率"列 20 → 动画变速 1.20,主角自己的攻击速度倍率 1.0(默认底数 1000)。
/// 第 k 步(从放技能那一步 0 数起)走完时状态计时器 10 × (k + 1) 毫秒,动画时间 × 1.2:第 1 帧从动画时间 80 毫秒起,即状态计时器 ≥ 66.7 毫秒 → <b>第 6 步</b>(70 毫秒)第一次命中。
/// 没命中时整段动画 ⌈240 / 1.2⌉ = 200 毫秒,状态计时器到 200 的那一步(<b>第 19 步</b>)主角离开技能。
/// 命中时保持阶段从第 6 步的会话时钟起算,+ 200 毫秒 = 20 个 10 毫秒步 → <b>第 26 步</b>调交接缝(此时 ElapsedMs 恰为 200)。
/// 慢动画世界(角色脚本攻速底数 400 → 主角动画倍率 0.4,乘上 S30 的 1.20 = 0.48):整段 240 / 0.48 = 500 毫秒;第 1 帧从状态计时器 80 / 0.48 = 166.7 毫秒起 → 第 16 步命中,
/// 第 36 步交接——比动画播完(第 49 步)早得多,用来钉"保持结束就是结束,不等动画播完"。
/// </para>
/// 这里说"S31 的保持"都是登记表里的真配方(最短保持 200 毫秒是引擎常量);怪物与伤害数字都是合成的。
/// </summary>
public class GunnerAttackHoldPhaseTests
{
    private const int HitStep = 6;
    private const int NoHitEndStep = 19;
    private const int SeamStep = HitStep + 20;

    private static readonly int[] GunnerJobs = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };

    /// <summary>记录调用的替身交接缝:每次调用记下上下文与调用时的步号,按 <see cref="Answer"/> 回答。</summary>
    private sealed class Taker : IAuxCastHandover
    {
        private readonly Func<int> _step;

        public Taker(Func<int> step, bool answer)
        {
            _step = step;
            Answer = answer;
        }

        public bool Answer { get; set; }

        public List<AuxCastHandoverContext> Contexts { get; } = new List<AuxCastHandoverContext>();

        public List<int> Steps { get; } = new List<int>();

        public int Calls => Contexts.Count;

        public bool TryHandOver(in AuxCastHandoverContext ctx)
        {
            Contexts.Add(ctx);
            Steps.Add(_step());
            return Answer;
        }
    }

    /// <summary>一个装好替身的会话:S30、S31 都学了,<see cref="Press"/> 按 S31 的键(G),<see cref="RunToHold"/> 走到保持阶段开始的那一步。</summary>
    private sealed class Harness : IDisposable
    {
        public Harness(int job, bool answer = false, int[] monsterXs = null, GunShotSpec spec = null, int level30 = 2, int gun = 0)
        {
            Rig = AttackRig.Create(job, gun, monsterXs ?? new[] { 350 }, spec: spec, learnS30: true, learnS31: true, level30: level30);
            Taker = new Taker(() => Rig.Steps, answer);
            Rig.S.AuxHandover = Taker;
            Job = job;
            Rig.Idle(2);        // 先空走两步:会话在站着的时候把攻击速度倍率摆好(出招中不换),之后的第一个技能才用得上它
        }

        public int Job { get; }

        public AttackRig Rig { get; }

        public Taker Taker { get; }

        public RoomCombatSession S => Rig.S;

        public TownHero Hero => Rig.Hero;

        public void Dispose()
        {
            Rig.Dispose();
        }

        /// <summary>按下技能键、走完这一步;之后每次 <see cref="Step"/> 空走一步。</summary>
        public void Press(SkillKeys key)
        {
            Rig.Tick(key);
        }

        public void Step()
        {
            Rig.Tick();
        }

        /// <summary>从 0 数起第 <paramref name="step"/> 步还没走完:这一步之前已经走过的步数。</summary>
        public int Steps => Rig.Steps;

        /// <summary>按 S31 的键并一直走到保持阶段开始(状态不再是 None)那一步,返回那一步的步号(从按键那一步 0 数起)。</summary>
        public int RunToHold(SkillKeys key = SkillKeys.G)
        {
            int start = Rig.Steps;
            Rig.Tick(key);
            int i = 0;
            while (S.AuxHoldState == AuxHoldPhase.None)
            {
                Assert.True(i < 80, "走了 80 步保持阶段还没开始");
                Rig.Tick();
                i++;
            }
            return Rig.Steps - 1 - start;
        }

        /// <summary>直接推进 <paramref name="ms"/> 毫秒(会话自己切成不超过 10 毫秒的小步),没有任何输入。</summary>
        public void Advance(double ms)
        {
            S.Update(ms, 0, 0, false, false, SkillKeys.None);
        }
    }

    // ------------------------------------------------------------------ 触发

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void AHitOnALivingMonsterStartsTheHoldInTheSameStepAsTheFirstHit(int job)
    {
        using var h = new Harness(job);
        int step = h.RunToHold();

        Assert.Equal(HitStep, step);                                          // 手算:第 6 步第一次命中,保持阶段同一步开始
        Assert.Equal(1, h.S.Hits);
        Assert.Equal(AuxHoldPhase.Holding, h.S.AuxHoldState);
        Assert.Equal(h.S.Monsters[0].Index, h.S.AuxHoldMonsterId);
        Assert.Equal((HeroMotion.Skill, true, h.Rig.Slot31.SkillId), (h.Hero.Motion, h.Hero.SkillHeld, h.Hero.SkillId));
        Assert.Equal(0, h.Taker.Calls);                                       // 刚进保持阶段:还没满时间,不调
    }

    [Fact]
    public void AHeroPlacedStraightIntoS31WithoutACastStillStartsTheHoldOnItsFirstHit()
    {
        // 白盒:主角被直接摆进 S31 的动画(PlaceSkillMotion 不换挥击号,挥击号还是初值 0)。"这一击已触发过"的闩初值不能把第 0 号挥击当成已触发
        using var h = new Harness(JobCombatProfile.GunnerJob, answer: false);
        Assert.Equal(0L, h.Hero.SwingNumber);
        h.Hero.PlaceSkillMotion(h.Hero.X, h.Hero.Y, h.Hero.FacingLeft, h.Rig.Slot31.SkillId, GunnerAttackRules.S30MotionIndex, 0);
        Assert.Equal((HeroMotion.Skill, 0L), (h.Hero.Motion, h.Hero.SwingNumber));        // 前提:摆进去了、挥击号没动

        int steps = 0;
        while (h.S.AuxHoldState == AuxHoldPhase.None)
        {
            Assert.True(steps < 80, "走了 80 步保持阶段还没开始");
            h.Step();
            steps++;
        }
        Assert.Equal((AuxHoldPhase.Holding, true), (h.S.AuxHoldState, h.Hero.SkillHeld));
        Assert.Equal(h.S.Monsters[0].Index, h.S.AuxHoldMonsterId);
        Assert.Equal(1, h.S.Hits);

        h.Advance(200);                                                       // 保持满最短时间:调一次交接缝(回答 false:放下主角)
        Assert.Equal((1, HeroMotion.Rest), (h.Taker.Calls, h.Hero.Motion));
    }

    [Fact]
    public void TheTrackedMonsterIsTheOneThatWasActuallyHitNotJustTheFirstOfTheRoom()
    {
        using var h = new Harness(JobCombatProfile.GunnerJob, monsterXs: new[] { 900, 350 });     // 第 0 号怪物在攻击框之外,第 1 号在
        h.RunToHold();

        Assert.Equal(1, h.S.Monsters[1].Index);
        Assert.Equal(1, h.S.AuxHoldMonsterId);
        Assert.Equal(AttackSkillData.MonsterHp, h.S.Monsters[0].Hp);          // 没挨打
        Assert.True(h.S.Monsters[1].Hp < AttackSkillData.MonsterHp);
    }

    [Fact]
    public void TwoMonstersHitInTheSameFrameMakeOneHoldTrackingTheFirstOne()
    {
        using var h = new Harness(JobCombatProfile.GunnerJob, monsterXs: new[] { 350, 360 });
        h.RunToHold();

        Assert.Equal(2, h.S.Hits);                                            // 两个都在框里,同一帧都挨了一下
        Assert.Equal(0, h.S.AuxHoldMonsterId);                                // 被跟踪的是按顺序先打中且活着的那个
        h.Advance(200);
        Assert.Equal(1, h.Taker.Calls);                                       // 只一次保持、只调一次(同一次施放只触发一次)
        Assert.Equal(0, h.Taker.Contexts[0].TrackedMonsterId);
    }

    [Fact]
    public void ADeadFirstHitIsSkippedAndTheNextLivingMonsterInTheSameFrameIsTracked()
    {
        using var h = new Harness(JobCombatProfile.GunnerJob, monsterXs: new[] { 350, 360 });
        h.S.Monsters[0].ApplyHit(AttackSkillData.MonsterHp - 1, false, 0, false);     // 0 号只剩 1 点血:这一击必死
        Assert.Equal(1, h.S.Monsters[0].Hp);

        h.RunToHold();

        Assert.Equal(0, h.S.Monsters[0].Hp);
        Assert.Equal(1, h.S.AuxHoldMonsterId);                                // 命中结算后已死的不算,轮到活着的 1 号
        h.Advance(200);
        Assert.Equal((1, 1, true), (h.Taker.Calls, h.Taker.Contexts[0].TrackedMonsterId, h.Taker.Contexts[0].TrackedPresent));
    }

    [Fact]
    public void AHitThatKillsTheOnlyMonsterNeverStartsTheHold()
    {
        using var h = new Harness(JobCombatProfile.GunnerJob);
        h.S.Monsters[0].ApplyHit(AttackSkillData.MonsterHp - 1, false, 0, false);
        h.Press(SkillKeys.G);
        int end = -1;
        for (int i = 1; i < 60; i++)
        {
            h.Step();
            Assert.Equal(AuxHoldPhase.None, h.S.AuxHoldState);                // 打死了:从头到尾没有保持阶段
            if (end < 0 && h.Hero.Motion != HeroMotion.Skill)
            {
                end = i;
            }
        }

        Assert.Equal(0, h.S.Monsters[0].Hp);
        Assert.Equal(NoHitEndStep, end);                                      // 动画播完就结束,与 S30 一样
        Assert.Equal(0, h.Taker.Calls);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void WithoutAHitThereIsNoHoldAndTheAnimationEndsTheSkill(int job)
    {
        using var h = new Harness(job, answer: true, monsterXs: new[] { 900 });       // 够不着
        h.Press(SkillKeys.G);
        int end = -1;
        for (int i = 1; i < 80; i++)
        {
            h.Step();
            Assert.Equal((AuxHoldPhase.None, -1), (h.S.AuxHoldState, h.S.AuxHoldMonsterId));
            if (end < 0 && h.Hero.Motion != HeroMotion.Skill)
            {
                end = i;
            }
        }

        Assert.Equal(NoHitEndStep, end);                                      // 手算:⌈240 / 1.2⌉ = 200 毫秒 → 第 19 步
        Assert.Equal((0, 0), (h.S.Hits, h.Taker.Calls));
        Assert.Equal(HeroMotion.Rest, h.Hero.Motion);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void S30NeverEntersTheHoldEvenWhenItHitsALivingMonster(int job)
    {
        using var h = new Harness(job, answer: true);
        h.Press(SkillKeys.F);
        int end = -1;
        for (int i = 1; i < 80; i++)
        {
            h.Step();
            Assert.Equal(AuxHoldPhase.None, h.S.AuxHoldState);                // S30 没有保持规格
            Assert.False(h.Hero.SkillHeld);
            if (end < 0 && h.Hero.Motion != HeroMotion.Skill)
            {
                end = i;
            }
        }

        Assert.Equal(1, h.S.Hits);                                            // 对照:它确实打中了
        Assert.Equal(NoHitEndStep, end);                                      // 命中不影响结束:动画播完就结束
        Assert.Equal(0, h.Taker.Calls);
    }

    // ------------------------------------------------------------------ 保持中

    [Fact]
    public void TheHoldKeepsTheHeroInTheSkillAtTheLastFrameAfterTheAnimationWouldHaveEnded()
    {
        using var h = new Harness(JobCombatProfile.GunnerJob);
        h.Press(SkillKeys.G);
        int lastFrame = AttackSkillData.S30FrameMs.Length - 1;
        for (int i = 1; i < SeamStep; i++)
        {
            h.Step();
            if (i >= NoHitEndStep - 2)
            {
                // 第 17 步起动画已经(将要)播完;没保持的话第 19 步就结束,这里一路到第 25 步都还在技能里、停在末帧
                Assert.Equal((HeroMotion.Skill, true, lastFrame), (h.Hero.Motion, h.Hero.SkillHeld, h.Hero.CurrentFrame));
            }
        }

        h.Step();                                                             // 第 26 步:保持满,交接缝说 false → 结束
        Assert.Equal((HeroMotion.Rest, 1), (h.Hero.Motion, h.Taker.Calls));
    }

    [Fact]
    public void TheSeamIsCalledAtTheHandCalculatedStepAndTheHeroLeavesInThatVeryStep()
    {
        using var h = new Harness(JobCombatProfile.GunnerJob);
        h.Press(SkillKeys.G);
        int start = h.Steps - 1;                                              // 按键那一步的步号
        int leave = -1;
        for (int i = 1; i < 60; i++)
        {
            h.Step();
            if (leave < 0 && h.Hero.Motion != HeroMotion.Skill)
            {
                leave = i;
            }
        }

        Assert.Equal(SeamStep, leave);                                        // 第 6 步命中 + 20 步 × 10 毫秒 = 第 26 步
        Assert.Equal(new[] { SeamStep }, h.Taker.Steps.Select(s => s - start).ToArray());
        Assert.Equal(200, h.Taker.Contexts[0].ElapsedMs);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void TheHoldTimerRunsOnTheSessionClockSoTheHeroHitFreezeCountsTowardTheMinimumHold(int job)
    {
        // 1 号枪的武器命中表一项带 44 毫秒命中停顿(主角被定住):保持计时按会话墙钟、不随主角冻结——
        // 交接仍在命中之后第 20 步(+200 毫秒),上下文里的已保持毫秒恰为 200(按主角自己的动作计时的话会晚 44 毫秒)。
        // 这是本批的口径:原版"状态计时"在命中停顿里是否照走没有读到,见报告"局限"。
        using var h = new Harness(job, gun: 1);
        h.Press(SkillKeys.G);
        int start = h.Steps - 1;                                              // 按键那一步的步号
        int hit = -1;
        int leave = -1;
        bool frozenAtHit = false;
        for (int i = 1; i < 80; i++)
        {
            h.Step();
            if (hit < 0 && h.S.AuxHoldState != AuxHoldPhase.None)
            {
                hit = i;
                frozenAtHit = h.S.HeroPauseMs > 0;
            }
            if (leave < 0 && h.Hero.Motion != HeroMotion.Skill)
            {
                leave = i;
            }
        }

        Assert.Equal(HitStep, hit);                                           // 命中的步号不受命中停顿影响(停顿从命中那一刻起)
        Assert.True(frozenAtHit, "前提:这一把枪的命中让主角被定住");
        Assert.Equal(hit + 20, leave);                                        // 墙钟 200 毫秒 = 20 步,命中停顿的 44 毫秒包含在内
        Assert.Equal(new[] { hit + 20 }, h.Taker.Steps.Select(s => s - start).ToArray());
        Assert.Equal(200, h.Taker.Contexts[0].ElapsedMs);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void TheSeamIsNotCalledAt199MsAndIsCalledOnceAt200Ms(int job)
    {
        using var h = new Harness(job);
        h.RunToHold();

        h.Advance(199);
        Assert.Equal((0, AuxHoldPhase.Holding), (h.Taker.Calls, h.S.AuxHoldState));       // 199 毫秒:还差 1 毫秒
        Assert.Equal(HeroMotion.Skill, h.Hero.Motion);

        h.Advance(1);
        Assert.Equal(1, h.Taker.Calls);                                       // 200 毫秒:恰好到点
        Assert.Equal(200, h.Taker.Contexts[0].ElapsedMs);
    }

    [Fact]
    public void ASingleStepPastTheMinimumCallsOnceAndReportsTheRealElapsedTime()
    {
        using var h = new Harness(JobCombatProfile.GunnerJob);
        h.RunToHold();

        h.Advance(199);
        h.Advance(2);                                                         // 199 → 201:这一小步(2 毫秒)跨过了 200
        Assert.Equal(1, h.Taker.Calls);
        Assert.Equal(201, h.Taker.Contexts[0].ElapsedMs);
    }

    [Fact]
    public void AStepThatLandsExactlyOnTheMinimumCallsOnceWithElapsedEqualToIt()
    {
        using var h = new Harness(JobCombatProfile.GunnerJob);
        h.RunToHold();

        h.Advance(200);                                                       // 切成 20 个 10 毫秒小步,最后一步到 200
        Assert.Equal(1, h.Taker.Calls);
        Assert.Equal(200, h.Taker.Contexts[0].ElapsedMs);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheSeamIsCalledExactlyOnceHoweverLongTheSessionKeepsRunning(bool answer)
    {
        using var h = new Harness(JobCombatProfile.GunnerJob, answer);
        h.RunToHold();
        h.Advance(200);
        Assert.Equal(1, h.Taker.Calls);

        h.Advance(5000);                                                      // 之后无论接手与否,都不再调
        Assert.Equal(1, h.Taker.Calls);
    }

    [Fact]
    public void KeysPressedDuringTheHoldAreBusyAndSpendNothing()
    {
        using var h = new Harness(JobCombatProfile.GunnerJob);
        h.RunToHold();
        int mp = h.Rig.Mp;
        int casts = h.S.SkillCasts;
        int s31 = h.Rig.Slot31.SkillId;

        foreach (SkillKeys key in new[] { SkillKeys.A, SkillKeys.S, SkillKeys.F, SkillKeys.G })
        {
            h.Rig.Tick(key);                                                  // 学过的四个技能键:S58(A)、S33(S)、S30(F)、S31(G)
            Assert.Equal((HeroMotion.Skill, s31, casts, mp), (h.Hero.Motion, h.Hero.SkillId, h.S.SkillCasts, h.Rig.Mp));
        }
        Assert.True(h.Rig.Slot58.Ready && h.Rig.Slot33.Ready && h.Rig.Slot30.Ready);        // 没有哪个技能被偷偷放出而进了冷却
        Assert.Equal(1, h.S.Hits);

        h.Advance(1000);                                                      // 按键没有延长保持:照样 200 毫秒到点结束
        Assert.Equal((1, HeroMotion.Rest), (h.Taker.Calls, h.Hero.Motion));
    }

    [Fact]
    public void NoNewHitIsResolvedDuringTheHoldWhereAnUnheldSkillWouldHitAgainAfterARearm()
    {
        // 重武装(TownHero.RearmHits)清掉这一击的命中名单、把当前帧重新判一遍:没有保持的 S30 会再打中同一个怪物,保持中的 S31 不会(保持阶段不再有新的命中结算)
        using var s30 = new Harness(JobCombatProfile.GunnerJob, monsterXs: new[] { 350 });
        s30.Press(SkillKeys.F);
        for (int i = 0; i < 40 && s30.S.Hits == 0; i++)
        {
            s30.Step();
        }
        Assert.Equal(1, s30.S.Hits);
        s30.Hero.RearmHits();
        s30.Step();
        Assert.Equal(2, s30.S.Hits);                                          // 对照:没有保持,重武装之后又挨了一下

        using var s31 = new Harness(JobCombatProfile.GunnerJob, monsterXs: new[] { 350 });
        s31.RunToHold();
        Assert.Equal(1, s31.S.Hits);
        s31.Hero.RearmHits();
        s31.Step();
        s31.Step();
        Assert.Equal(1, s31.S.Hits);                                          // 保持中:名单清了也不再判命中
    }

    // ------------------------------------------------------------------ 回答

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void AFalseAnswerEndsTheSkillSendsTheHeroBackToStandAndClearsTheLedger(int job)
    {
        using var h = new Harness(job, answer: false);
        h.RunToHold();
        h.Advance(200);

        Assert.Equal(1, h.Taker.Calls);
        Assert.Equal((HeroMotion.Rest, 0, false), (h.Hero.Motion, h.Hero.SkillId, h.Hero.SkillHeld));
        Assert.Equal((AuxHoldPhase.None, -1), (h.S.AuxHoldState, h.S.AuxHoldMonsterId));
        Assert.False(h.Rig.Slot31.Ready);                                     // 冷却照常走(放出时已经开始)
        Assert.Equal(AttackSkillData.HeroMp - AttackSkillData.S31Mp, h.Rig.Mp);       // 耗蓝只在放出时扣一次,保持阶段不重复扣
        Assert.Equal(1, h.S.SkillCasts);

        h.Advance(1000);                                                      // 之后主角站着,账是空的:再走也不改主角、不再调
        Assert.Equal((HeroMotion.Rest, 1, AuxHoldPhase.None), (h.Hero.Motion, h.Taker.Calls, h.S.AuxHoldState));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void ATrueAnswerLeavesTheHeroInTheSkillAndTheSeamIsNotCalledAgain(int job)
    {
        using var h = new Harness(job, answer: true);
        h.RunToHold();
        h.Advance(200);

        Assert.Equal(1, h.Taker.Calls);
        Assert.Equal(AuxHoldPhase.TakenOver, h.S.AuxHoldState);
        Assert.Equal((HeroMotion.Skill, h.Rig.Slot31.SkillId, true), (h.Hero.Motion, h.Hero.SkillId, h.Hero.SkillHeld));       // 主角仍在技能里,接手方负责收尾

        h.Advance(3000);
        Assert.Equal((1, AuxHoldPhase.TakenOver, HeroMotion.Skill), (h.Taker.Calls, h.S.AuxHoldState, h.Hero.Motion));

        Assert.True(h.Hero.ReleaseSkill());                                   // 接手方收尾:放下主角
        h.Step();
        Assert.Equal((1, AuxHoldPhase.None, HeroMotion.Rest, -1), (h.Taker.Calls, h.S.AuxHoldState, h.Hero.Motion, h.S.AuxHoldMonsterId));
    }

    [Fact]
    public void ANullHandoverBehavesLikeTheDefaultAndEndsTheSkill()
    {
        using var h = new Harness(JobCombatProfile.GunnerJob);
        h.S.AuxHandover = null;
        h.RunToHold();
        h.Advance(200);

        Assert.Equal((HeroMotion.Rest, AuxHoldPhase.None), (h.Hero.Motion, h.S.AuxHoldState));
    }

    [Fact]
    public void TheDefaultSessionHandoverIsEndDirectlyAndTheOriginalBehaviourIsHoldThenEnd()
    {
        using var rig = AttackRig.Create(2, 0, new[] { 350 }, learnS30: true, learnS31: true);
        Assert.Same(AuxCastHandovers.EndDirectly, rig.S.AuxHandover);

        rig.Idle(2);
        rig.Tick(SkillKeys.G);
        int leave = -1;
        for (int i = 1; i < 60; i++)
        {
            rig.Tick();
            if (leave < 0 && rig.Hero.Motion != HeroMotion.Skill)
            {
                leave = i;
            }
        }

        Assert.Equal(SeamStep, leave);                                        // 没有任何人接手:打中后停在末帧 200 毫秒再站定(第 26 步),没打中才是第 19 步
        Assert.Equal(AuxHoldPhase.None, rig.S.AuxHoldState);
    }

    [Fact]
    public void TheHoldEndsTheSkillEvenIfTheAnimationHasNotFinished()
    {
        // 慢动画世界(见类说明):动画 500 毫秒,第 16 步命中,第 36 步交接,播完要到第 49 步
        using var h = new Harness(JobCombatProfile.GunnerJob, spec: GunShotSpec.WithAttackSkillsAndAttackSpeed(400));
        int hit = h.RunToHold();
        Assert.Equal(0.4, h.Hero.AttackAnimationRate, 6);
        Assert.Equal(16, hit);

        h.Advance(190);
        Assert.Equal((0, HeroMotion.Skill), (h.Taker.Calls, h.Hero.Motion));
        Assert.InRange(h.Hero.MotionMs, 1, 499);                              // 前提:动画(500 毫秒)还没播完

        h.Advance(10);
        Assert.Equal((1, HeroMotion.Rest, 0), (h.Taker.Calls, h.Hero.Motion, h.Hero.SkillId));       // 保持到点就结束,不等动画
    }

    // ------------------------------------------------------------------ 上下文

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void TheContextNamesTheModeThePresenceTheMonsterAndTheElapsedTime(int job)
    {
        using var h = new Harness(job, monsterXs: new[] { 900, 350 });
        h.RunToHold();
        h.Advance(200);

        AuxCastHandoverContext ctx = Assert.Single(h.Taker.Contexts);
        Assert.Equal(new JobSkillKey(job, h.Rig.Slot31.SkillId), ctx.Mode);   // 进入模式 = 这个职业的 S31
        Assert.True(ctx.TrackedPresent);
        Assert.Equal(1, ctx.TrackedMonsterId);
        Assert.Equal(200, ctx.ElapsedMs);
    }

    [Fact]
    public void ADeadTargetIsReportedAbsentWhileItsIdIsStillReported()
    {
        using var h = new Harness(JobCombatProfile.GunnerJob);
        h.RunToHold();
        h.Advance(100);
        h.S.Monsters[0].ApplyHit(AttackSkillData.MonsterHp, false, 0, false);        // 保持中怪物被打死(别的伤害来源)
        Assert.False(h.S.Monsters[0].IsAlive);
        h.Advance(100);

        AuxCastHandoverContext ctx = Assert.Single(h.Taker.Contexts);
        Assert.False(ctx.TrackedPresent);                                     // 血量归零:不再"在场且有效"
        Assert.Equal(0, ctx.TrackedMonsterId);
        Assert.Equal(HeroMotion.Rest, h.Hero.Motion);                         // 默认回答 false:照样结束
    }

    [Fact]
    public void ADamagedButLivingTargetIsStillPresent()
    {
        using var h = new Harness(JobCombatProfile.GunnerJob);
        h.RunToHold();
        h.Advance(100);
        h.S.Monsters[0].ApplyHit(h.S.Monsters[0].Hp - 1, false, 0, false);        // 只剩 1 点血
        Assert.Equal(1, h.S.Monsters[0].Hp);
        h.Advance(100);

        Assert.True(Assert.Single(h.Taker.Contexts).TrackedPresent);          // "有效"看血量是否大于 0,不看满不满
    }

    // ------------------------------------------------------------------ 打断

    private static void Interrupt(Harness h, string how)
    {
        switch (how)
        {
            case "hurt":
                Assert.True(h.Hero.BeginHurt(300, 0, 0, true));
                break;
            case "down":
                Assert.True(h.Hero.BeginDown());
                break;
            case "forced":
                h.Hero.Place(h.Hero.X, h.Hero.Y, h.Hero.FacingLeft, HeroMotion.Rest, 0);
                break;
            case "airborne":
                h.Hero.Place(h.Hero.X, h.Hero.Y, h.Hero.FacingLeft, HeroMotion.Rest, 0);
                h.Rig.Tick(jump: true);                                       // 被强制站定之后又跳起来:腾空
                Assert.True(h.Hero.IsAirborne);
                break;
            case "otherSkill":
                h.Hero.PlaceSkillMotion(h.Hero.X, h.Hero.Y, h.Hero.FacingLeft, h.Rig.Slot30.SkillId, GunnerAttackRules.S30MotionIndex, 0);
                Assert.Equal((HeroMotion.Skill, false), (h.Hero.Motion, h.Hero.SkillHeld));       // 换成了别的技能:不再按着
                break;
            default:
                throw new ArgumentException(how);
        }
    }

    [Theory]
    [InlineData("hurt")]
    [InlineData("down")]
    [InlineData("forced")]
    [InlineData("airborne")]
    [InlineData("otherSkill")]
    public void AnInterruptionDuringTheHoldClearsTheLedgerAndTheSeamIsNeverCalled(string how)
    {
        using var h = new Harness(JobCombatProfile.GunnerJob, answer: true);
        h.RunToHold();
        h.Advance(100);
        Assert.Equal(AuxHoldPhase.Holding, h.S.AuxHoldState);

        Interrupt(h, how);
        h.Advance(1000);                                                      // 远超过 200 毫秒:没被打断的话早该调了

        Assert.Equal(0, h.Taker.Calls);
        Assert.Equal((AuxHoldPhase.None, -1, false), (h.S.AuxHoldState, h.S.AuxHoldMonsterId, h.Hero.SkillHeld));
    }

    [Fact]
    public void TheSameTimingWithoutAnInterruptionCallsTheSeam()
    {
        // 对照(上一条的另一侧):同样的时刻、同样的等待,只是没有打断 → 调了一次
        using var h = new Harness(JobCombatProfile.GunnerJob, answer: false);
        h.RunToHold();
        h.Advance(100);
        h.Advance(1000);
        Assert.Equal(1, h.Taker.Calls);
    }

    [Fact]
    public void AnInterruptionJustBeforeTheMinimumStillSuppressesTheCallWhileJustAfterIsTooLate()
    {
        using var early = new Harness(JobCombatProfile.GunnerJob);
        early.RunToHold();
        early.Advance(190);
        Assert.True(early.Hero.BeginHurt(300, 0, 0, true));
        early.Advance(30);
        Assert.Equal(0, early.Taker.Calls);                                   // 190 毫秒时被打:还差 10 毫秒,不调

        using var late = new Harness(JobCombatProfile.GunnerJob);
        late.RunToHold();
        late.Advance(200);
        Assert.Equal(1, late.Taker.Calls);                                    // 200 毫秒时已经调过了
        Assert.True(late.Hero.BeginHurt(300, 0, 0, true));
        late.Advance(30);
        Assert.Equal(1, late.Taker.Calls);                                    // 之后被打也不会再调
    }

    [Fact]
    public void AnInterruptionAfterTheHandoverClearsTheLedgerWithoutAnotherCall()
    {
        using var h = new Harness(JobCombatProfile.GunnerJob, answer: true);
        h.RunToHold();
        h.Advance(200);
        Assert.Equal(AuxHoldPhase.TakenOver, h.S.AuxHoldState);

        Assert.True(h.Hero.BeginHurt(300, 0, 0, true));
        h.Advance(100);

        Assert.Equal((1, AuxHoldPhase.None, -1), (h.Taker.Calls, h.S.AuxHoldState, h.S.AuxHoldMonsterId));
    }

    // ------------------------------------------------------------------ 每次施放各有各的保持

    [Fact]
    public void EachCastHasItsOwnHoldAndItsOwnSeamCall()
    {
        using var h = new Harness(JobCombatProfile.GunnerJob);
        h.RunToHold();
        h.Advance(200);
        Assert.Equal((1, HeroMotion.Rest), (h.Taker.Calls, h.Hero.Motion));

        h.Advance(AttackSkillData.S31CoolMs);                                 // 等冷却好
        Assert.True(h.Rig.Slot31.Ready);
        h.RunToHold();                                                        // 第二次施放:新的一击,保持阶段能再触发
        h.Advance(200);

        Assert.Equal(2, h.Taker.Calls);
        Assert.All(h.Taker.Contexts, c => Assert.Equal((200L, true), (c.ElapsedMs, c.TrackedPresent)));
        Assert.Equal(2, h.S.SkillCasts);
    }
}
