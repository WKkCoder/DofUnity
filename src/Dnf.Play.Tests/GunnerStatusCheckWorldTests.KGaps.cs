using Dnf.Cli.Analysis;
using Dnf.Game;
using static Dnf.Cli.Analysis.GunnerStatusCheck;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 MS-1-F2 K 条(MS-1 验收的采样器缝隙 C016):受控期间的受击取样 <see cref="GunnerStatusCheck.SampleHittable"/> 在合成世界里整条跑通,
/// 钉住取样击的伤害量:受击记录里的伤害是 1,血量恰减 1(非致命击取最小的一点,血量差一点不多)。
/// 取样器把伤害量同时写进记录(判据看"血量减去伤害 = 受击后血量"),改伤害量记录跟着变、判据照样绿,所以必须另外钉死这个字面量。
/// </summary>
public sealed partial class GunnerStatusCheckWorldTests
{
    [Theory]
    [InlineData(ActiveStatusKind.Stun)]
    [InlineData(ActiveStatusKind.Freeze)]
    public void TheHitSampleStrikesForExactlyOnePointAndTheRecordSaysSo(ActiveStatusKind kind)
    {
        StatusWorld world = World(JobCombatProfile.GunnerJob);
        HitObs o = SampleHittable(world, kind);
        Assert.Equal(1, o.Damage);                         // 取样击的伤害量是 1(记录里的数)
        Assert.Equal(o.HpBefore - 1, o.HpAfter);           // 实际掉的血也恰是 1:记录与实际一致,判据的期望(血量减伤害)与这个字面量同一个数
        Assert.True(o.LockedAfter);                        // 受控期间挨一击不解除受控(取样前提:状态确实挂上了)
    }
}
