using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Game.Act;
using Dnf.Render;
using static Dnf.Cli.Analysis.GunnerAttackCheck;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5a-F1:<c>gunner-check attack</c> 采样器自己的"摆法"。<see cref="GunnerAttackCheckTests"/> 钉判据、<see cref="GunnerAttackCheckWorldTests"/> 与
/// <see cref="GunnerAttackCheckWiringTests"/> 钉"采样出错时哪一组变红",这里钉的是采样器怎么把会话摆到探测要的状态上,直接断言观察值:
/// (1)魔法值边界的两个探测先把魔法值补满、再压到"恰等于耗蓝"与"比耗蓝少一点(少 1)",主角出生时魔法值不满也一样落在边界上(判据只看"放不放得出",摆偏了判据仍绿,所以要看观察值);
/// (2)放出探测同样先补满魔法值;(3)站稳与冷却内再按之前的空走是真的在会话里走了步(拿预先塞进技能槽的冷却当秒表:会话每走一步冷却少一步);
/// (5)取消探测同样先补满魔法值,"魔法不足"的模式压到耗蓝的一半(向下取整);(6)没有对象的技能,对象观察与保持公式的数都停在缺省值上;
/// (7)冷却内再按的那一步第一次的技能动作还在放;(8)每个采样器向造会话函数提的要求(有没有生命魔法值、怪物摆在哪);(9)探测不给方向键,主角原地"站着";
/// (10)探测的每一步先把怪物钉回出生位置(合成世界里的怪物既不走动也不被击退,经采样器看不出钉不钉,所以直接动手推开怪物再走一步);
/// (11)魔法值上限恰比耗蓝多 1 时,"恰等于耗蓝"的探测仍要压下那 1 点;(12)命中候选距离里的 0,被打到了也算"够得着",身后探测摆在 0 上。
/// 全部是合成世界(<see cref="AttackRig"/>),没有真实数字。
/// </summary>
public sealed class GunnerAttackCheckProbeTests : IDisposable
{
    private const int Job = JobCombatProfile.GunnerJob;

    private readonly List<AttackRig> _rigs = new();

    /// <summary>采样器每次向造会话函数提的要求。</summary>
    private readonly List<AttackSessionRequest> _requests = new();

    public void Dispose()
    {
        foreach (AttackRig rig in _rigs)
        {
            rig.Dispose();
        }
    }

    /// <summary>造会话时按"第几次调用(从 0 数)"在会话造好之后改一改;<paramref name="monsterShift"/> 把每个怪物相对请求的距离再往前挪这么多像素。</summary>
    private AttackWorld World(Action<int, AttackRig> afterMake = null, int monsterShift = 0)
    {
        int calls = 0;
        return new AttackWorld
        {
            Job = Job,
            Name = "合成",
            Ids = new Dictionary<string, int> { ["S58"] = AttackSkillData.S58Id, ["S33"] = AttackSkillData.S33Id, ["S30"] = AttackSkillData.S30Id },
            FarDx = 260,
            Make = request =>
            {
                _requests.Add(request);
                int[] xs = request.MonsterDx.Select(dx => (int)AttackRig.StartX + dx + monsterShift).ToArray();
                AttackRig rig = AttackRig.Create(Job, 0, xs, vitals: request.Vitals, learnBuff: true, learnS30: true);
                _rigs.Add(rig);
                afterMake?.Invoke(calls++, rig);
                return rig.S;
            },
        };
    }

    /// <summary>主角出生时魔法值已经被花光(一个"不是满的"的起点)。</summary>
    private static void DrainAllMana(AttackRig rig)
    {
        HeroVitals v = rig.S.Vitals;
        Assert.True(v.TrySpendMp(v.Mp));
        Assert.Equal(0, v.Mp);
    }

    // ------------------------------------------------------------------ (1) 魔法值边界的两个探测

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheManaEdgeProbesLandExactlyOnTheCostAndExactlyOneBelowItWhateverTheHeroStartsWith(bool heroStartsDrained)
    {
        AttackWorld world = World((_, rig) =>
        {
            if (heroStartsDrained)
            {
                DrainAllMana(rig);
            }
        });

        (CastObs exact, RefusalObs low) = SampleMpEdges(world, "S58");

        int cost = _rigs[0].Slot58.ConsumeMp;
        Assert.True(cost >= 2, "合成技能的耗蓝要大于 1,边界的两侧才分得开:" + cost);
        Assert.Equal(2, _rigs.Count);
        Assert.Equal(cost, exact.Cost);
        Assert.Equal(SkillCastResult.Cast, exact.Result);
        Assert.Equal(cost, exact.MpBefore);                        // 恰等于耗蓝
        Assert.Equal(SkillCastResult.NoMp, low.Result);
        Assert.Equal(cost - 1, low.MpBefore);                      // 少一点:少 1,不是少得更多,更不是 0
        Assert.Equal(cost - 1, low.MpAfter);                       // 被拒绝,魔法值没有动
    }

    [Fact]
    public void TheManaEdgeProbeLandsOnTheCostEvenWhenTheWholePoolIsOnlyOneAboveIt()
    {
        // 魔法值上限恰比耗蓝多 1:补满之后只需要压 1 点就恰等于耗蓝,压的量是 1 也要压(压不够,"恰等于耗蓝"的那一侧就变成"多 1 点")
        int cost = 0;
        AttackWorld world = World((_, rig) =>
        {
            HeroVitals v = rig.S.Vitals;
            cost = rig.Slot58.ConsumeMp;
            v.ApplyStats(new HeroVitals(v.Level, v.HpMax, cost + 1, 0, 0, 0));
            v.Restore();
        });

        (CastObs exact, RefusalObs low) = SampleMpEdges(world, "S58");

        Assert.True(cost >= 2, "前提:耗蓝大于 1,少 1 点的一侧才分得开:" + cost);
        Assert.Equal(cost + 1, _rigs[0].S.Vitals.MpMax);
        Assert.Equal(cost, exact.MpBefore);
        Assert.Equal(SkillCastResult.Cast, exact.Result);
        Assert.Equal(cost - 1, low.MpBefore);
        Assert.Equal(SkillCastResult.NoMp, low.Result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCastProbeStartsFromAFullManaPoolWhateverTheHeroBeginsWith(bool heroStartsDrained)
    {
        AttackWorld world = World((_, rig) =>
        {
            if (heroStartsDrained)
            {
                DrainAllMana(rig);
            }
        });

        (CastObs cast, RefusalObs _) = SampleCast(world, "S58");

        Assert.Equal(SkillCastResult.Cast, cast.Result);
        Assert.Equal(_rigs[0].S.Vitals.MpMax, cast.MpBefore);
        Assert.Equal(cast.MpBefore - _rigs[0].Slot58.ConsumeMp, cast.MpAfterCast);
    }

    // ------------------------------------------------------------------ (3) 空走是真的走了步:拿冷却当秒表

    private const double PlantedCooldownMs = 5000;

    [Fact]
    public void TheStepsBeforeAndBetweenThePressesOfTheCastProbeAreRealSessionSteps()
    {
        // 技能槽里预先塞进一个长冷却:放不出,但冷却每走一步少一步,拿它数步。
        // 步数:站稳 3 步、按键 1 步、冷却内再按之前空走 3 步;再按那一步开始前剩 5000 - 7×10,再按之后少 10
        AttackWorld world = World((_, rig) => rig.Slot58.CooldownLeftMs = PlantedCooldownMs);

        (CastObs cast, RefusalObs again) = SampleCast(world, "S58");

        Assert.Equal(SkillCastResult.Cooldown, cast.Result);
        Assert.Equal(PlantedCooldownMs - 4 * 10, cast.CooldownAfterCast, 6);
        Assert.Equal(PlantedCooldownMs - 7 * 10, again.CooldownBefore, 6);
        Assert.Equal(PlantedCooldownMs - 8 * 10, again.CooldownAfter, 6);
    }

    [Fact]
    public void TheStepsBeforeTheManaEdgePressesAreRealSessionSteps()
    {
        // 魔法值边界的两个探测各自站稳 3 步再按键(按键那一步冷却也少一步)
        AttackWorld world = World((_, rig) => rig.Slot58.CooldownLeftMs = PlantedCooldownMs);

        (CastObs exact, RefusalObs low) = SampleMpEdges(world, "S58");

        Assert.Equal(PlantedCooldownMs - 4 * 10, exact.CooldownAfterCast, 6);
        Assert.Equal(PlantedCooldownMs - 3 * 10, low.CooldownBefore, 6);
        Assert.Equal(PlantedCooldownMs - 4 * 10, low.CooldownAfter, 6);
    }

    // ------------------------------------------------------------------ (5) 取消探测的魔法值

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCancelProbeStartsFromAFullManaPoolWhateverTheHeroBeginsWith(bool heroStartsDrained)
    {
        AttackWorld world = World((_, rig) =>
        {
            if (heroStartsDrained)
            {
                DrainAllMana(rig);
            }
        });

        (CancelObs obs, int cost) = SampleCancel(world, "S58", GroundShotStep.Swing1, CancelMode.Member);

        Assert.Equal(_rigs[0].Slot58.ConsumeMp, cost);
        Assert.Equal(SkillCastResult.Cast, obs.Press.Result);
        Assert.Equal(_rigs[0].S.Vitals.MpMax, obs.Press.MpBefore);
    }

    [Fact]
    public void TheLowManaCancelProbeDrainsTheManaToExactlyHalfTheCostRoundedDown()
    {
        AttackWorld world = World();

        (CancelObs obs, int cost) = SampleCancel(world, "S58", GroundShotStep.Swing1, CancelMode.NoMp);

        Assert.True(cost >= 3, "耗蓝至少是 3,除以 2 与除以 3 才分得开:" + cost);
        Assert.Equal(SkillCastResult.NoMp, obs.Press.Result);
        Assert.Equal(cost / 2, obs.Press.MpBefore);
    }

    // ------------------------------------------------------------------ (6) 观察值的缺省:没有对象的技能

    [Theory]
    [InlineData("S33")]
    [InlineData("S30")]
    public void ASkillWithoutAnObjectLeavesTheObjectObservationAndTheHoldFiguresAtTheirNeutralDefaults(string label)
    {
        CastRun run = SampleRun(World(), label, false);

        Assert.Equal(new ObjectObs(0, false, 0, 0, 0, 0, 0, false), run.Obj);       // 没放出对象:个数 0、读不到、创建时刻与两处位置都是 0、朝向不是朝左
        Assert.Equal(-1.0, run.FrameStartMs);                                      // 没有保持规则:对象帧开头与保持期望都是 -1
        Assert.Equal(-1L, run.HoldExpectedMs);
        Assert.True(run.EndMs > 0);
    }

    // ------------------------------------------------------------------ (7) 冷却内再按的那一步,第一次的技能动作还在放

    [Fact]
    public void TheSecondPressOfTheCastProbeIsMadeWhileTheFirstSkillMotionIsStillGoing()
    {
        (CastObs cast, RefusalObs again) = SampleCast(World(), "S58");

        Assert.Equal(SkillCastResult.Cast, cast.Result);
        Assert.True(cast.InSkill);
        Assert.Equal(SkillCastResult.Cooldown, again.Result);
        Assert.True(again.InSkill, "再按之后主角仍在第一次的技能动作里");
        Assert.Equal(StepMs, again.ElapsedMs);
    }

    // ------------------------------------------------------------------ (8) 向造会话函数提的要求

    [Fact]
    public void TheCastTheManaEdgeAndTheCancelProbesAskForAHeroWithVitalsAndOneMonsterFarAway()
    {
        AttackWorld world = World();

        SampleCast(world, "S58");
        SampleMpEdges(world, "S58");
        SampleCancel(world, "S58", GroundShotStep.Swing1, CancelMode.Member);

        Assert.Equal(4, _requests.Count);                           // 放出 1、魔法值边界 2、取消 1
        Assert.All(_requests, r =>
        {
            Assert.True(r.Vitals);
            Assert.Equal(new[] { world.FarDx }, r.MonsterDx.ToArray());
        });
    }

    [Fact]
    public void TheObjectProbeAsksForAnEmptyRoomAndAHeroWithoutVitals()
    {
        SampleRun(World(), "S58", false);

        AttackSessionRequest request = Assert.Single(_requests);
        Assert.False(request.Vitals);
        Assert.Empty(request.MonsterDx);
    }

    [Fact]
    public void TheHitProbeAsksForOneMonsterAtTheGivenDistanceAndAHeroWithoutVitals()
    {
        SampleHitCount(World(), "S33", 80, false);

        AttackSessionRequest request = Assert.Single(_requests);
        Assert.False(request.Vitals);
        Assert.Equal(new[] { 80 }, request.MonsterDx.ToArray());
    }

    [Fact]
    public void AFrontGapOfZeroThatWasHitIsStillAReachForTheBehindProbe()
    {
        // 候选距离里有 0(怪物与主角站在同一点):0 也是"够得着",身后探测摆在 0 上,而不是退回第一个候选距离
        // 合成世界里的技能打不到正对着主角(距离 0)的怪,所以造会话时把每个怪都往前多摆 30 像素:请求里的"距离 0"实际站在够得着的地方
        AttackWorld world = World(monsterShift: 30);
        world.HitGaps = new[] { 300, 0 };

        HitObs obs = SampleHits(world, "S33");

        Assert.Equal(0, obs.Front[0]);                                       // 前提:远的一个够不着
        Assert.True(obs.Front[1] >= 1, "前提:请求距离 0 的怪被打到:" + obs.Front[1]);
        Assert.Equal(4, _requests.Count);                                    // 两个前方、一个身后、一个范围之外
        Assert.Equal(new[] { 0 }, _requests[2].MonsterDx.ToArray());
    }

    // ------------------------------------------------------------------ (9) 探测不给方向键

    [Fact]
    public void TheProbesGiveTheHeroNoDirectionInputSoItStaysAtRestWhereItStoodFacingTheSameWay()
    {
        AttackWorld world = World();

        SampleMpEdges(world, "S58");                                // 第二个会话:被拒绝、没有放技能,主角只站着

        TownHero hero = _rigs[1].Hero;
        Assert.Equal(HeroMotion.Rest, hero.Motion);                 // 有方向输入时是"走"
        Assert.Equal(AttackRig.StartX, hero.X);
        Assert.Equal(AttackRig.StartY, hero.Y);
        Assert.False(hero.FacingLeft);
    }

    // ------------------------------------------------------------------ (10) 探测的每一步先把怪物钉回出生位置

    [Fact]
    public void EveryStepOfAProbeFirstPutsEachMonsterBackWhereItStoodWhenTheProbeWasOpened()
    {
        // 合成世界里的怪物既不走动也不被击退,所以直接把它们推开一段(位置与离地高度都动),再走一步,看有没有被拉回原位
        RoomCombatSession session = World().Make(new AttackSessionRequest(false, new[] { 160, 260 }));
        var probe = new Probe(session);
        Assert.Equal(2, session.Monsters.Count);
        IActEntity near = session.Monsters[0].ActSelf;
        IActEntity far = session.Monsters[1].ActSelf;
        (float X, float Y) nearHome = (near.X, near.Y);
        (float X, float Y) farHome = (far.X, far.Y);
        Assert.True(nearHome.X != farHome.X && nearHome.X != nearHome.Y && farHome.X != farHome.Y, "前提:两只怪的横纵坐标互不相同,钉错坐标看得出");

        near.ForcePosition(nearHome.X + 70, nearHome.Y + 15, 9f);
        far.ForcePosition(farHome.X - 55, farHome.Y - 12, 4f);
        Assert.True(near.X == nearHome.X + 70 && far.X == farHome.X - 55, "前提:推开生效");

        probe.Tick();

        Assert.Equal(nearHome, (near.X, near.Y));
        Assert.Equal(farHome, (far.X, far.Y));
        Assert.Equal(0f, near.Z);
        Assert.Equal(0f, far.Z);
    }

    // ------------------------------------------------------------------ (13) 命中停顿:保持中按键要等主角不再被定住

    /// <summary>直接给会话的主角一段命中停顿(私有字段;真实的停顿来自一次命中,这里只要它有这么长)。</summary>
    private static void FreezeHero(RoomCombatSession session, double ms)
    {
        System.Reflection.FieldInfo field = typeof(RoomCombatSession).GetField("_heroPauseMs", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(field);
        field.SetValue(session, ms);
        Assert.Equal(ms, session.HeroPauseMs);
    }

    [Theory]
    [InlineData(0.0, 0)]
    [InlineData(10.0, 1)]
    [InlineData(44.0, 5)]
    [InlineData(100.0, 10)]
    public void WaitingOutTheHeroPauseWalksExactlyAsManyStepsAsTheFreezeNeedsAndLeavesNothingFrozen(double freezeMs, int expectedSteps)
    {
        RoomCombatSession session = World().Make(new AttackSessionRequest(false, new[] { 160 }));
        var probe = new Probe(session);
        FreezeHero(session, freezeMs);

        int steps = WaitOutHeroPause(probe, "x");

        Assert.Equal(expectedSteps, steps);
        Assert.Equal(0.0, session.HeroPauseMs);
    }

    [Fact]
    public void WaitingOutTheHeroPauseGivesUpAfterTheStepCapAndReportsTheSampleAsNotSetUp()
    {
        RoomCombatSession session = World().Make(new AttackSessionRequest(false, new[] { 160 }));
        var probe = new Probe(session);
        double forever = 1_000_000_000.0;
        FreezeHero(session, forever);

        Exception e = Assert.ThrowsAny<Exception>(() => WaitOutHeroPause(probe, "S31"));

        Assert.Contains("S31 的命中停顿一直没有结束", e.Message, StringComparison.Ordinal);
        Assert.Equal(forever - HoldCap * StepMs, session.HeroPauseMs);        // 恰好走了 HoldCap 步才放弃,不多不少
    }
}
