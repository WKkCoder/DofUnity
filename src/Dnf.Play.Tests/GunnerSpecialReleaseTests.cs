using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5c-1:放行快照 <see cref="GroundShotRelease"/> 里的特殊技能号——不给就是 0(普通链,会话据此不换伤害),给了原样带着,不碰姿势、计数器、枪的种类与两个修正。
/// 产品代码里构造快照的只有房间会话一处(每个参数都明传),缺省值只有直接构造时才用得到,这里钉住它。
/// </summary>
public class GunnerSpecialReleaseTests
{
    [Theory]
    [InlineData(GroundShotStep.Burst, GroundStance.Up, 2, 0)]
    [InlineData(GroundShotStep.Finisher, GroundStance.Down, 6, 3)]
    public void AReleaseBuiltWithoutASpecialSkillIdCarriesNone(GroundShotStep step, GroundStance stance, int number, int gun)
    {
        var plain = new GroundShotRelease(step, stance, number, gun);
        Assert.Equal(0, plain.SpecialSkillId);
        Assert.Equal((0, 0), (plain.YawCorrection, plain.PitchCorrection));
        var corrected = new GroundShotRelease(step, stance, number, gun, -7, 9);
        Assert.Equal(0, corrected.SpecialSkillId);
        Assert.Equal((-7, 9), (corrected.YawCorrection, corrected.PitchCorrection));
    }

    [Fact]
    public void ASpecialSkillIdIsCarriedAsIsAndTouchesNothingElse()
    {
        var release = new GroundShotRelease(GroundShotStep.Finisher, GroundStance.Up, 4, 2, 5, 6, 9123);
        Assert.Equal(9123, release.SpecialSkillId);
        Assert.Equal((GroundShotStep.Finisher, GroundStance.Up, 4, 2, 5, 6), (release.Step, release.Stance, release.Number, release.Gun, release.YawCorrection, release.PitchCorrection));
        Assert.True(release.IsFinisher);
    }
}
