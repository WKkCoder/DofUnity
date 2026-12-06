using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5c-1 第三优先的 S47(挥击变速,研究线 N-8b)在会话里放出来时的方向键:从站立起手时,按着的横向方向键决定主角转向(负为左、正为右、0 不转),
/// 只看符号、不看数值大小;放出来是一轮普通链,链里朝向锁定(方向键不再转身)。技能键走快捷槽的路径(<c>TryCast</c> 先于主角自己的 <c>Update</c>,
/// 所以起手时主角已经在链里,方向键由技能自己转的身,不是走路转的)。世界是 <see cref="GunShotSpec.WithSpecialShots"/> 的合成数据,联网枪手(职业 2 与 5)穿第 0 把合成枪,只学 S47(格 0 = 键 A)。
/// </summary>
public class GunnerSpecialBoostDirectionTests
{
    private static AttackRig NewRig(int job, int level = 2)
    {
        AttackRig rig = AttackRig.Create(job, 0, null, spec: GunShotSpec.WithSpecialShots, sync: SpecialShotData.Sync((SpecialShotData.S47Id, level)));
        rig.Idle(2);
        return rig;
    }

    [Theory]
    [InlineData(2, false, -1, true)]       // 朝右 + 按左 → 起手转向左
    [InlineData(2, false, -7, true)]       // 数值大小无关,只看符号(负)
    [InlineData(2, false, 0, false)]       // 朝右 + 没按方向键 → 仍朝右
    [InlineData(2, false, 1, false)]       // 朝右 + 按右 → 仍朝右
    [InlineData(2, false, 5, false)]
    [InlineData(2, true, 1, false)]        // 朝左 + 按右 → 起手转向右
    [InlineData(2, true, 9, false)]
    [InlineData(2, true, 0, true)]         // 朝左 + 没按方向键 → 仍朝左
    [InlineData(2, true, -1, true)]        // 朝左 + 按左 → 仍朝左
    [InlineData(2, true, -3, true)]
    [InlineData(5, false, -1, true)]
    [InlineData(5, false, 0, false)]
    [InlineData(5, true, 1, false)]
    [InlineData(5, true, 0, true)]
    public void S47StartingFromAFreeStateTurnsTowardsTheHeldDirectionAndOtherwiseKeepsTheFacing(int job, bool startLeft, int dirX, bool expectLeft)
    {
        using AttackRig rig = NewRig(job);
        rig.Hero.TurnTo(startLeft);
        Assert.Equal(startLeft, rig.Hero.FacingLeft);
        rig.Tick(SkillKeys.A, dirX: dirX);
        Assert.True(rig.Hero.GroundShotActive);                      // 技能放出来了:一轮普通链,不是特殊链
        Assert.False(rig.Hero.GroundShotSpecialActive);
        Assert.Equal(GroundShotStep.Swing1, rig.Hero.GroundShotStep);
        Assert.Equal(expectLeft, rig.Hero.FacingLeft);
        // 链里朝向锁定:接着一直按反方向也不转身
        for (int i = 0; i < 30; i++)
        {
            rig.Tick(dirX: expectLeft ? 1 : -1);
            Assert.Equal(expectLeft, rig.Hero.FacingLeft);
        }
    }

    [Fact]
    public void TheVerticalDirectionKeyAloneNeverTurnsTheHeroWhenS47Starts()
    {
        // 只按上或下(没有横向分量):不转身。方向键两个分量被对调的话,按上(-1)会被当成横向向左而转身
        using AttackRig rig = NewRig(2);
        rig.Tick(SkillKeys.A, dirY: -1);
        Assert.True(rig.Hero.GroundShotActive);
        Assert.False(rig.Hero.FacingLeft);
        using AttackRig down = NewRig(2);
        down.Hero.TurnTo(true);
        down.Tick(SkillKeys.A, dirY: 1);
        Assert.True(down.Hero.GroundShotActive);
        Assert.True(down.Hero.FacingLeft);
    }
}
