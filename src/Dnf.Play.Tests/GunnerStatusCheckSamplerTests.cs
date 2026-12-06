using Dnf.Game;
using static Dnf.Cli.Analysis.GunnerStatusCheck;
using static Dnf.Play.Tests.MonsterStatusKit;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check status</c> 的采样器本身(不经判据):采样器取哪些样本是判据"没有因为样本少而放过某个方向"的前提,
/// 把采样改弱而判据仍然绿的几处在这里钉死:
/// (1) 几率:固定种子的一批掷骰,再加阈值下方与阈值上的两个边界样本(几率落在 0 与 100 个百分点之间才有),最后是 0 与 0.999999 两个极端;
/// (2) 等级差:五个基础样本(高于、等于两次、零级两次),怪物等级 2 以上再多一个"更低"等级的样本(降低方向);
/// (3) 采样完把怪物清干净,不留下受控状态。
/// </summary>
public sealed class GunnerStatusCheckSamplerTests
{
    [Fact]
    public void TheChanceSamplesAreTheSeededRollsThenTheTwoEdgesOfTheThresholdThenTheTwoExtremes()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = arena.Session.Monsters[0];
        List<ApplyTrial> trials = SampleChance(m, ActiveStatusKind.Stun, 50f, 7);
        Assert.Equal(ChanceSamples + 4, trials.Count);
        var rng = new Random(7);
        for (int i = 0; i < ChanceSamples; i++)
        {
            Assert.Equal(rng.NextDouble(), trials[i].Roll);
        }
        ApplyTrial[] tail = trials.Skip(ChanceSamples).ToArray();
        Assert.Equal(new[] { 0.5 - 1e-9, 0.5, 0.0, 0.999999 }, tail.Select(t => t.Roll).ToArray());
        Assert.Equal(
            new[] { ActiveStatusApply.Applied, ActiveStatusApply.Missed, ActiveStatusApply.Applied, ActiveStatusApply.Missed },
            tail.Select(t => t.Result).ToArray());                           // 阈值下方一丁点挂上,恰在阈值上不挂(严格小于)
        Assert.False(m.ControlLocked);                                       // 取样结束把怪物清干净
        Assert.Empty(m.Status.Active);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(100f)]
    [InlineData(1000f)]
    public void ThereAreNoThresholdEdgeSamplesWhenTheChanceIsZeroOrAtLeastAHundredPercent(float percent)
    {
        using var arena = Arena(new[] { 700 });
        List<ApplyTrial> trials = SampleChance(arena.Session.Monsters[0], ActiveStatusKind.Stun, percent, 7);
        Assert.Equal(ChanceSamples + 2, trials.Count);
        Assert.Equal(new[] { 0.0, 0.999999 }, trials.Skip(ChanceSamples).Select(t => t.Roll).ToArray());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(30)]
    public void TheChanceSamplesNeverShiftTheThresholdWhateverTheMonstersLevelIs(int monsterLevel)
    {
        // 采样用的状态表带"几率的等级差比率";槽的状态等级取怪物自己的等级(0 级怪取 1)才让差为 0、几率原样:
        // 若槽的等级是个常数(例如 1),30 级的怪物会把 50% 改成 35.5%,阈值下方一丁点的样本就挂不上
        using var arena = Arena(new[] { 700 }, monsterLevel: monsterLevel);
        MonsterActor m = arena.Session.Monsters[0];
        Assert.Equal(monsterLevel, m.Level);
        ApplyTrial[] tail = SampleChance(m, ActiveStatusKind.Stun, 50f, 7).Skip(ChanceSamples).ToArray();
        Assert.Equal(
            new[] { ActiveStatusApply.Applied, ActiveStatusApply.Missed, ActiveStatusApply.Applied, ActiveStatusApply.Missed },
            tail.Select(t => t.Result).ToArray());
    }

    [Fact]
    public void TheZeroLevelSamplesRollInsideTheBaseChanceAndAtTheSmallestRollAndNeverLandForAMonster()
    {
        // 状态等级 0 的槽对怪物不生效(MS-1-F2 R3):0.4975 在基准几率 50% 之内、0 是最小的数——旧规则下两个都会挂上,新规则一个也不挂
        using var arena = Arena(new[] { 700 }, monsterLevel: 5);
        List<LevelTrial> trials = SampleLevels(arena.Session.Monsters[0], ActiveStatusKind.Stun);
        LevelTrial[] zero = trials.Where(t => t.StatusLevel == 0).ToArray();
        Assert.Equal(new[] { 0.4975, 0.0 }, zero.Select(t => t.Roll).ToArray());
        Assert.All(zero, t => Assert.False(t.Applied));
        Assert.Equal(new[] { 0.525, 0.4975, 0.5025, 0.4975, 0.0, 0.4975 }, trials.Select(t => t.Roll).ToArray());   // 其余样本的掷骰值也钉住
    }

    [Fact]
    public void ALevelOneMonsterGetsTheFiveBaseLevelSamplesAndAHigherLevelMonsterGetsOneLowerLevelSampleMore()
    {
        using var low = Arena(new[] { 700 }, monsterLevel: 1);
        List<LevelTrial> one = SampleLevels(low.Session.Monsters[0], ActiveStatusKind.Stun);
        Assert.Equal(new[] { 1 + LevelGapUp, 1, 1, 0, 0 }, one.Select(t => t.StatusLevel).ToArray());
        Assert.DoesNotContain(one, t => t.StatusLevel > 0 && t.StatusLevel < t.VictimLevel);   // 一级怪没有更低的等级可取

        using var high = Arena(new[] { 700 }, monsterLevel: 5);
        List<LevelTrial> five = SampleLevels(high.Session.Monsters[0], ActiveStatusKind.Stun);
        Assert.Equal(new[] { 5 + LevelGapUp, 5, 5, 0, 0, 1 }, five.Select(t => t.StatusLevel).ToArray());   // 最后一个:降到 1 级(降幅不超过怪物等级减 1)
        Assert.All(five, t => Assert.Equal(5, t.VictimLevel));
        Assert.Equal(1, five.Count(t => t.StatusLevel > 0 && t.StatusLevel < t.VictimLevel));
        Assert.All(CheckLevelDirection(five, LevelBasePercent, "x"), c => Assert.True(c.Ok, c.What));   // 六个样本四个方向齐全,判据给绿
    }
}
