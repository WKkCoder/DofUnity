using Dnf.Data;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// G-1 第 2 步:<see cref="DemoRoom"/> 的"角色脚本 + 定住帧策略"重载(合成的枪手形数据,不含任何原版素材)。
/// 旧重载(固定鬼剑士角色脚本)一个字也没动,它的行为由既有测试与基线输出逐字节对拍守住;这里只测新重载:
/// 主角确实用调用方给的角色脚本造出来、策略原样挂到主角身上、空路径被拒绝。
/// </summary>
public sealed class DemoRoomJobTests
{
    private static RoomMap EmptyMap()
    {
        var tiles = new List<TileFile>();
        for (int i = 0; i < 5; i++)
        {
            tiles.Add(new TileFile("t" + i, new List<KeyValuePair<string, int>>(), 80, new byte[14 * 6]));
        }
        return new RoomMap("map/test/job-room.map", "[normal]", tiles, 50, 80, 120, new List<RoomBackground>(), new List<MapAnimation>(),
            new List<int[]> { null, null, null, null }, null);
    }

    [Fact]
    public void CreateRoom_builds_the_hero_from_the_given_chr_script_and_hands_over_the_policy()
    {
        using var fx = new GunnerShapedFixture();
        var policy = new HoldFramePolicy(5000, 150);
        AvatarOutfit outfit = fx.CreateOutfit();

        RoomSession room = DemoRoom.CreateRoom(fx.Assets, EmptyMap(), new List<RoomGate>(), outfit, 300, 100, false, fx.ChrPath, policy);

        Assert.Same(policy, room.Hero.HoldFramePolicy);
        Assert.Same(outfit, room.Hero.Outfit);
        Assert.True(room.Hero.BattleStance);
        Assert.Equal(300, room.Hero.X);
        Assert.Equal(100, room.Hero.Y);
        Assert.False(room.Hero.FacingLeft);
        Assert.Equal(2, room.Hero.AttackCount);   // 合成角色脚本的 [attack motion] 有两项:造出来的主角用的是它,不是别的脚本
    }

    [Fact]
    public void CreateRoom_without_policy_leaves_the_hero_on_the_old_timelines()
    {
        using var fx = new GunnerShapedFixture();

        RoomSession room = DemoRoom.CreateRoom(fx.Assets, EmptyMap(), new List<RoomGate>(), fx.CreateOutfit(), 300, 100, true, fx.ChrPath, null);

        Assert.Null(room.Hero.HoldFramePolicy);
        Assert.True(room.Hero.FacingLeft);
        Assert.Equal(new double[] { 10200, 10500 }, new[] { room.Hero.AttackDurationMs(0), room.Hero.AttackDurationMs(1) });
    }

    [Fact]
    public void CreateRoom_policy_shortens_the_swings_of_the_new_room_hero()
    {
        using var fx = new GunnerShapedFixture();

        RoomSession released = DemoRoom.CreateRoom(fx.Assets, EmptyMap(), new List<RoomGate>(), fx.CreateOutfit(), 300, 100, false, fx.ChrPath, new HoldFramePolicy(5000, 150));

        // 两段普攻的帧延时是 100、100、10000 与 100、200、50、50、50、50、10000(最后一帧是定住帧):策略放行 150 毫秒,所以是 350 与 650
        Assert.Equal(new double[] { 350, 650 }, new[] { released.Hero.AttackDurationMs(0), released.Hero.AttackDurationMs(1) });
    }

    [Fact]
    public void CreateRoom_rejects_an_empty_chr_path()
    {
        using var fx = new GunnerShapedFixture();

        Assert.Throws<ArgumentException>(() =>
            DemoRoom.CreateRoom(fx.Assets, EmptyMap(), new List<RoomGate>(), fx.CreateOutfit(), 300, 100, false, "", null));
        Assert.Throws<ArgumentException>(() =>
            DemoRoom.CreateRoom(fx.Assets, EmptyMap(), new List<RoomGate>(), fx.CreateOutfit(), 300, 100, false, null, null));
    }
}
