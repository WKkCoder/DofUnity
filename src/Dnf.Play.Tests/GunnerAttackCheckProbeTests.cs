using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render;
using static Dnf.Cli.Analysis.GunnerAttackCheck;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5a-F1:<c>gunner-check attack</c> 采样器自己的"摆法"。<see cref="GunnerAttackCheckTests"/> 钉判据、<see cref="GunnerAttackCheckWorldTests"/> 与
/// <see cref="GunnerAttackCheckWiringTests"/> 钉"采样出错时哪一组变红",这里钉的是采样器怎么把会话摆到探测要的状态上,直接断言观察值:
/// (1)魔法值边界的两个探测先把魔法值补满、再压到"恰等于耗蓝"与"比耗蓝少一点(少 1)",主角出生时魔法值不满也一样落在边界上(判据只看"放不放得出",摆偏了判据仍绿,所以要看观察值);
/// (2)放出探测同样先补满魔法值;(3)站稳与冷却内再按之前的空走是真的在会话里走了步(拿预先塞进技能槽的冷却当秒表:会话每走一步冷却少一步);
/// (4)怪物每步被钉回出生位置(给怪物一个速度,不钉就会漂出技能够得着的范围)。
/// 全部是合成世界(<see cref="AttackRig"/>),没有真实数字。
/// </summary>
public sealed class GunnerAttackCheckProbeTests : IDisposable
{
    private const int Job = JobCombatProfile.GunnerJob;

    private readonly List<AttackRig> _rigs = new();

    public void Dispose()
    {
        foreach (AttackRig rig in _rigs)
        {
            rig.Dispose();
        }
    }

    /// <summary>造会话时按"第几次调用(从 0 数)"在会话造好之后改一改。</summary>
    private AttackWorld World(Action<int, AttackRig> afterMake = null)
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
                int[] xs = request.MonsterDx.Select(dx => (int)AttackRig.StartX + dx).ToArray();
                AttackRig rig = AttackRig.Create(Job, 0, xs, vitals: request.Vitals);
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
}
