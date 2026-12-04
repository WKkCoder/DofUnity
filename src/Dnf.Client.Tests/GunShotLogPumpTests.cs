using Dnf.Play;
using Dnf.Play.Tests;

namespace Dnf.Client.Tests;

/// <summary>
/// 宿主取走开枪日志(神枪手线 G-2b 的 F 项:<see cref="GunShotLogPump"/>,<c>TownDemo.GunShot.cs</c> 每一步调它)。
/// 用真的枪手形房间会话(<see cref="GunnerLookWorld"/>,合成数据,与 Play 层的开枪测试同一个世界):跳起来按住攻击键开枪,
/// 核对日志行逐行交给 sink、一行只交一次、顺序是子弹消失的先后、取走就清空、没有会话或没有日志什么也不做、sink 抛异常不碍事、换房间或离开战斗时旧会话补取。
/// 期望的日志行是手写的字面量(只有整数与枚举词)。
/// </summary>
public sealed class GunShotLogPumpTests
{
    /// <summary>够三发都开出来并消失的步数(第 0 把枪:第 12 步起按住攻击键,最后一发约第 45 步放行、50 步后消失)。</summary>
    private const int SettleSteps = 160;

    /// <summary>每 10 毫秒一步:第 0 步按跳跃键,第 12 步起(离地之后)一直按住攻击键。</summary>
    private static void Step(RoomCombatSession s, int i)
    {
        s.Update(10, 0, 0, i >= 12, i == 0);
    }

    /// <summary>第 0 把枪(一次起跳最多 3 发、没有怪物时寿命到了都是没打中)的日志行。</summary>
    private static string Miss(int job) => "DNF_ONLINE stage=dungeon event=gunshot job=" + job + " gun=0 hit=0 air=1";

    private static List<string> Drain(RoomCombatSession s)
    {
        var lines = new List<string>();
        s.DrainGunShotLog(lines);
        return lines;
    }

    private static RoomCombatSession Gunner(GunnerLookWorld w, int gun, params int[] monsterXs)
    {
        return w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[gun]), false, monsterXs);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void Every_bullets_line_reaches_the_sink_once_and_the_session_is_empty_afterwards(int job)
    {
        // 第 0 把枪:按住攻击键开满 3 发,没有怪物,寿命到了都是没打中(hit=0);每步取一次
        using var w = new GunnerLookWorld(GunShotSpec.Standard, job);
        RoomCombatSession s = Gunner(w, 0);
        var received = new List<string>();
        var pump = new GunShotLogPump(() => s, received.Add);

        for (int i = 0; i < SettleSteps; i++)
        {
            Step(s, i);
            int before = received.Count;
            int n = pump.Pump();
            Assert.InRange(n, 0, 1);                                    // 三发相隔 100 毫秒以上放行、寿命相同:每步最多消失一颗
            Assert.Equal(before + n, received.Count);                   // 交几行 sink 就收几行
        }

        Assert.Equal(3, s.HeroShotsFired);
        Assert.Equal(0, s.HeroShotHits);
        Assert.Equal(new[] { Miss(job), Miss(job), Miss(job) }, received);
        Assert.Empty(Drain(s));                                         // 取走就清空:会话里一行不剩
        Assert.Equal(0, pump.Pump());                                   // 再取什么也没有
        Assert.Equal(3, received.Count);
    }

    [Fact]
    public void A_hit_is_delivered_as_a_hit_line_on_the_step_the_bullet_lands()
    {
        // 第 1 把枪(一次起跳最多 2 发)、怪物站在 360:第一发打中怪物(命中那一步日志里是 hit=1,命中之前没有日志),第二发飞到寿命尽头没打中(怪物已死、没有受击框)
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, 1, 360);
        var received = new List<string>();
        var pump = new GunShotLogPump(() => s, received.Add);

        int hitStep = -1;
        for (int i = 0; i < SettleSteps; i++)
        {
            Step(s, i);
            int before = received.Count;
            pump.Pump();
            if (hitStep < 0 && s.HeroShotHits == 1)
            {
                hitStep = i;
                Assert.Equal(0, before);                                // 命中之前一行都没有
                Assert.Single(received);                                // 命中的这一步就交出了那一行
            }
        }

        Assert.True(hitStep > 12);
        Assert.Equal(
            new[]
            {
                "DNF_ONLINE stage=dungeon event=gunshot job=2 gun=1 hit=1 air=1",
                "DNF_ONLINE stage=dungeon event=gunshot job=2 gun=1 hit=0 air=1",
            },
            received);
        Assert.Equal(2, s.HeroShotsFired);
    }

    [Fact]
    public void Lines_that_wait_together_are_delivered_in_the_order_the_bullets_vanished()
    {
        // 第 1 把枪、怪物站在 360:第一发打中怪物(先消失,hit=1),第二发飞到寿命尽头没打中(后消失,hit=0)。整段都不取,最后一次取:两行按产生的先后交出
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, 1, 360);
        for (int i = 0; i < SettleSteps; i++)
        {
            Step(s, i);
        }
        var received = new List<string>();
        var pump = new GunShotLogPump(() => s, received.Add);

        int delivered = pump.Pump();

        Assert.Equal(2, delivered);
        Assert.Equal(
            new[]
            {
                "DNF_ONLINE stage=dungeon event=gunshot job=2 gun=1 hit=1 air=1",
                "DNF_ONLINE stage=dungeon event=gunshot job=2 gun=1 hit=0 air=1",
            },
            received);
    }

    [Fact]
    public void Nothing_is_delivered_without_a_session_or_without_a_log()
    {
        var received = new List<string>();
        var none = new GunShotLogPump(() => null, received.Add);
        Assert.Equal(0, none.Pump());
        Assert.Equal(0, none.Pump());

        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession quiet = Gunner(w, 0);
        var pump = new GunShotLogPump(() => quiet, received.Add);
        for (int i = 0; i < 30; i++)
        {
            quiet.Update(10, 0, 0, false, i == 0);                      // 跳起来但没按攻击键:没有开枪,没有日志
            Assert.Equal(0, pump.Pump());
        }

        Assert.Empty(received);
    }

    [Fact]
    public void A_sink_that_throws_loses_only_that_line()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession s = Gunner(w, 0);
        for (int i = 0; i < SettleSteps; i++)
        {
            Step(s, i);                                                 // 三发都已消失、三行日志等着取
        }
        var calls = new List<string>();
        var pump = new GunShotLogPump(() => s, line =>
        {
            calls.Add(line);
            if (calls.Count == 2)
            {
                throw new InvalidOperationException("sink failed");
            }
        });

        int delivered = pump.Pump();                                    // 第 2 行交出去时 sink 抛了:不抛出来、第 3 行照交

        Assert.Equal(2, delivered);
        Assert.Equal(new[] { Miss(2), Miss(2), Miss(2) }, calls);
        Assert.Empty(Drain(s));                                         // 抛了的那一行也不再重交
        Assert.Equal(0, pump.Pump());
    }

    [Fact]
    public void When_the_room_changes_the_old_session_is_drained_one_last_time_and_the_new_one_followed()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 2);
        RoomCombatSession oldRoom = Gunner(w, 0);
        RoomCombatSession newRoom = Gunner(w, 0);
        RoomCombatSession current = oldRoom;
        var received = new List<string>();
        var pump = new GunShotLogPump(() => current, received.Add);
        for (int i = 0; i < 5; i++)
        {
            Step(oldRoom, i);
            Assert.Equal(0, pump.Pump());                               // 泵认得旧房间了(这时还没开枪)
        }
        for (int i = 5; i < SettleSteps; i++)
        {
            Step(oldRoom, i);                                           // 旧房间里的三发开出来又消失:三行日志没人取(宿主同一帧里先推进房间、后切阶段)
        }

        current = newRoom;                                              // 换了房间,宿主这才取
        Assert.Equal(3, pump.Pump());                                   // 旧会话补取一次:三行一行不丢
        Assert.Equal(new[] { Miss(2), Miss(2), Miss(2) }, received);
        Assert.Empty(Drain(oldRoom));

        for (int i = 0; i < SettleSteps; i++)
        {
            Step(newRoom, i);
            pump.Pump();
        }

        Assert.Equal(6, received.Count);                                // 新房间自己的三行接着交
        Assert.Equal(3, newRoom.HeroShotsFired);
        Assert.Empty(Drain(newRoom));
    }

    [Fact]
    public void Leaving_the_fight_delivers_what_the_last_session_had_left_once()
    {
        using var w = new GunnerLookWorld(GunShotSpec.Standard, 5);
        RoomCombatSession room = Gunner(w, 0);
        RoomCombatSession current = room;
        var received = new List<string>();
        var pump = new GunShotLogPump(() => current, received.Add);
        for (int i = 0; i < 5; i++)
        {
            Step(room, i);
            pump.Pump();
        }
        for (int i = 5; i < SettleSteps; i++)
        {
            Step(room, i);                                              // 三行日志没人取
        }

        current = null;                                                 // 流程切走了(回城镇),宿主这一步取到的是没有会话

        Assert.Equal(3, pump.Pump());                                   // 最后一个会话补取一次
        Assert.Equal(new[] { Miss(5), Miss(5), Miss(5) }, received);
        Assert.Equal(0, pump.Pump());                                   // 之后什么也没有(泵已经放开了那个会话)
        Assert.Equal(3, received.Count);
    }

    [Fact]
    public void Missing_arguments_are_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => new GunShotLogPump(null, _ => { }));
        Assert.Throws<ArgumentNullException>(() => new GunShotLogPump(() => null, null));
    }
}
