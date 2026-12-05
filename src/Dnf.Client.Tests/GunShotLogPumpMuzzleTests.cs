using System.Text.RegularExpressions;
using Dnf.Play;
using Dnf.Play.Tests;

namespace Dnf.Client.Tests;

/// <summary>
/// V2a 枪口火光计数行(<see cref="GunShotLogPump"/> 的 <c>muzzleCounts</c> 开关,缺省关):
/// <c>DNF_ONLINE stage=dungeon event=muzzle flashes=&lt;n&gt; extras=&lt;n&gt; missing=&lt;n&gt;</c>,三个累计整数,三个数里任何一个变了才打一行;
/// 数是泵整个生命期里的累计(换房间或离开战斗时旧会话最后的数并进总和,所以只增不减)。
/// 用 <see cref="GunnerLookWorld"/>(合成数据)里的真枪手会话:火枪(第 2 把枪)每开一枪放一个火光、两个烟尘(附加特效);
/// <c>WithMuzzleEffects</c> 世界两种动画都在(每枪 flashes+1、extras+2)、<c>WithMuzzleFlashOnly</c> 只有火光(每枪 flashes+1、missing+2)、<c>WithMuzzleSmokeOnly</c> 只有烟尘(每枪 missing+1、extras+2);
/// 一个会话里三个数总有一个是 0,所以"三个字段互不相同"靠跨会话累计(火光世界 + 烟尘世界 = 6、12、18)才能钉住字段没有对调。
/// 期望的日志行都是手写的字面量,与产品里的拼接各写一遍。
/// </summary>
public sealed class GunShotLogPumpMuzzleTests
{
    /// <summary>每 10 毫秒一步,第 0 步起跳、第 12 步起按住攻击键;160 步里火枪(职业 2)开 6 枪(三发一组、两组)。</summary>
    private const int Steps = 160;

    private const string MuzzlePrefix = "DNF_ONLINE stage=dungeon event=muzzle ";
    private const string GunshotPrefix = "DNF_ONLINE stage=dungeon event=gunshot ";

    private static void Step(RoomCombatSession s, int i)
    {
        s.Update(10, 0, 0, i >= 12, i == 0);
    }

    private static RoomCombatSession Musket(GunnerLookWorld w)
    {
        return w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[2]), false);
    }

    private static string Muzzle(long flashes, long extras, long missing)
    {
        return "DNF_ONLINE stage=dungeon event=muzzle flashes=" + flashes + " extras=" + extras + " missing=" + missing;
    }

    private static List<string> MuzzleLines(IEnumerable<string> received)
    {
        return received.Where(l => l.StartsWith(MuzzlePrefix, StringComparison.Ordinal)).ToList();
    }

    private static List<string> GunshotLines(IEnumerable<string> received)
    {
        return received.Where(l => l.StartsWith(GunshotPrefix, StringComparison.Ordinal)).ToList();
    }

    // ---------- 缺省关 ----------

    [Fact]
    public void By_default_no_muzzle_line_is_ever_printed_and_the_gunshot_lines_are_the_old_ones()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2);
        RoomCombatSession s = Musket(w);
        var received = new List<string>();
        var pump = new GunShotLogPump(() => s, received.Add);

        for (int i = 0; i < Steps; i++)
        {
            Step(s, i);
            pump.Pump();
        }

        Assert.Equal(6, s.HeroShotsFired);
        Assert.True(s.MuzzleFlashesPlaced > 0 && s.MuzzleExtrasPlaced > 0, "前提:会话里火光计数在动");
        Assert.Empty(MuzzleLines(received));
        Assert.NotEmpty(received);
        Assert.All(received, l => Assert.Equal("DNF_ONLINE stage=dungeon event=gunshot job=2 gun=2 hit=0 air=1", l));
    }

    [Fact]
    public void The_gunshot_lines_are_the_same_with_and_without_the_flag()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2);
        RoomCombatSession plain = Musket(w);
        RoomCombatSession watched = Musket(w);
        var plainLines = new List<string>();
        var watchedLines = new List<string>();
        var plainPump = new GunShotLogPump(() => plain, plainLines.Add);
        var watchedPump = new GunShotLogPump(() => watched, watchedLines.Add, muzzleCounts: true);

        for (int i = 0; i < Steps; i++)
        {
            Step(plain, i);
            Step(watched, i);
            plainPump.Pump();
            watchedPump.Pump();
        }

        Assert.NotEmpty(plainLines);
        Assert.Equal(plainLines, GunshotLines(watchedLines));
        Assert.Equal(plainLines.Count + MuzzleLines(watchedLines).Count, watchedLines.Count);
    }

    // ---------- 打一行 ----------

    [Fact]
    public void Every_change_prints_one_line_with_the_three_cumulative_values_and_a_quiet_step_prints_nothing()
    {
        // 火光世界里的火枪:每开一枪 flashes+1、missing+2(烟尘动画读不到),extras 一直是 0
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleFlashOnly, 2);
        RoomCombatSession s = Musket(w);
        var received = new List<string>();
        var pump = new GunShotLogPump(() => s, received.Add, muzzleCounts: true);
        (long F, long E, long M) seen = (0, 0, 0);
        int changes = 0;

        for (int i = 0; i < Steps; i++)
        {
            Step(s, i);
            int before = MuzzleLines(received).Count;
            pump.Pump();
            int printed = MuzzleLines(received).Count - before;
            (long F, long E, long M) now = (s.MuzzleFlashesPlaced, s.MuzzleExtrasPlaced, s.MuzzleEffectsMissing);
            if (now != seen)
            {
                Assert.Equal(1, printed);
                Assert.Equal(Muzzle(now.F, now.E, now.M), MuzzleLines(received)[^1]);
                changes++;
                seen = now;
            }
            else
            {
                Assert.Equal(0, printed);                   // 没变化的步一行也不打(不重复)
            }
        }

        Assert.Equal(6, changes);
        Assert.Equal(
            new[]
            {
                Muzzle(1, 0, 2), Muzzle(2, 0, 4), Muzzle(3, 0, 6), Muzzle(4, 0, 8), Muzzle(5, 0, 10), Muzzle(6, 0, 12),
            },
            MuzzleLines(received));
    }

    [Fact]
    public void The_extras_are_counted_in_their_own_field()
    {
        // 两种动画都在的世界:每开一枪 flashes+1、extras+2、missing 不动
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2);
        RoomCombatSession s = Musket(w);
        var received = new List<string>();
        var pump = new GunShotLogPump(() => s, received.Add, muzzleCounts: true);

        for (int i = 0; i < Steps; i++)
        {
            Step(s, i);
            pump.Pump();
        }

        Assert.Equal(
            new[]
            {
                Muzzle(1, 2, 0), Muzzle(2, 4, 0), Muzzle(3, 6, 0), Muzzle(4, 8, 0), Muzzle(5, 10, 0), Muzzle(6, 12, 0),
            },
            MuzzleLines(received));
    }

    [Fact]
    public void A_missing_animation_shows_up_in_the_missing_field_alone()
    {
        // 烟尘世界:每开一枪 missing+1(火光读不到)、extras+2
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleSmokeOnly, 2);
        RoomCombatSession s = Musket(w);
        var received = new List<string>();
        var pump = new GunShotLogPump(() => s, received.Add, muzzleCounts: true);

        for (int i = 0; i < Steps; i++)
        {
            Step(s, i);
            pump.Pump();
        }

        Assert.Equal(
            new[]
            {
                Muzzle(0, 2, 1), Muzzle(0, 4, 2), Muzzle(0, 6, 3), Muzzle(0, 8, 4), Muzzle(0, 10, 5), Muzzle(0, 12, 6),
            },
            MuzzleLines(received));
    }

    [Fact]
    public void A_pistol_moves_only_the_flash_field()
    {
        // 左轮没有烟尘:两种动画都在的世界里每开一枪只有 flashes+1
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2);
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[0]), false);
        var received = new List<string>();
        var pump = new GunShotLogPump(() => s, received.Add, muzzleCounts: true);

        for (int i = 0; i < Steps; i++)
        {
            Step(s, i);
            pump.Pump();
        }

        Assert.Equal(
            new[]
            {
                Muzzle(1, 0, 0), Muzzle(2, 0, 0), Muzzle(3, 0, 0), Muzzle(4, 0, 0), Muzzle(5, 0, 0), Muzzle(6, 0, 0),
            },
            MuzzleLines(received));
    }

    [Fact]
    public void A_flash_that_cannot_be_placed_moves_only_the_missing_field()
    {
        // 世界里没有火光与烟尘动画(WithShootingFeel):左轮每开一枪只有 missing+1(没有烟尘可少),另外两个数一直是 0
        using var w = new GunnerLookWorld(GunShotSpec.WithShootingFeel, 2);
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[0]), false);
        var received = new List<string>();
        var pump = new GunShotLogPump(() => s, received.Add, muzzleCounts: true);

        for (int i = 0; i < Steps; i++)
        {
            Step(s, i);
            pump.Pump();
        }

        Assert.Equal(
            new[]
            {
                Muzzle(0, 0, 1), Muzzle(0, 0, 2), Muzzle(0, 0, 3), Muzzle(0, 0, 4), Muzzle(0, 0, 5), Muzzle(0, 0, 6),
            },
            MuzzleLines(received));
    }

    [Fact]
    public void Several_changes_between_two_pumps_give_one_line_with_the_latest_values_after_the_gunshot_lines()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleFlashOnly, 2);
        RoomCombatSession s = Musket(w);
        var received = new List<string>();
        var pump = new GunShotLogPump(() => s, received.Add, muzzleCounts: true);
        for (int i = 0; i < Steps; i++)
        {
            Step(s, i);                                     // 整段都不取
        }

        int delivered = pump.Pump();

        Assert.Equal(received.Count, delivered);            // 返回值把两种行都算上
        Assert.Equal(new[] { Muzzle(6, 0, 12) }, MuzzleLines(received));
        Assert.NotEmpty(GunshotLines(received));
        Assert.StartsWith(MuzzlePrefix, received[^1], StringComparison.Ordinal);        // 同一步里先交开枪日志、后交这一行
        Assert.Equal(received.Count - 1, GunshotLines(received).Count);
        Assert.Equal(0, pump.Pump());                       // 没变化、会话里也没有新日志:什么也不打
    }

    [Fact]
    public void The_line_has_only_integers_and_the_fixed_words()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2);
        RoomCombatSession s = Musket(w);
        var received = new List<string>();
        var pump = new GunShotLogPump(() => s, received.Add, muzzleCounts: true);
        for (int i = 0; i < Steps; i++)
        {
            Step(s, i);
            pump.Pump();
        }

        List<string> lines = MuzzleLines(received);
        Assert.NotEmpty(lines);
        Assert.All(lines, l => Assert.Matches(new Regex(@"^DNF_ONLINE stage=dungeon event=muzzle flashes=\d+ extras=\d+ missing=\d+$"), l));
        Assert.All(lines, l => Assert.DoesNotContain("/", l, StringComparison.Ordinal));
        Assert.All(lines, l => Assert.DoesNotContain("\\", l, StringComparison.Ordinal));
    }

    [Fact]
    public void The_line_formatter_writes_the_fields_in_their_own_places()
    {
        Assert.Equal("DNF_ONLINE stage=dungeon event=muzzle flashes=3 extras=4 missing=5", GunShotLogPump.MuzzleLogLine(3, 4, 5));
        Assert.Equal("DNF_ONLINE stage=dungeon event=muzzle flashes=0 extras=0 missing=0", GunShotLogPump.MuzzleLogLine(0, 0, 0));
        Assert.Equal("DNF_ONLINE stage=dungeon event=muzzle flashes=12345678901 extras=7 missing=9", GunShotLogPump.MuzzleLogLine(12345678901L, 7, 9));
    }

    // ---------- 没有火光的时候不打 ----------

    [Fact]
    public void Without_a_session_nothing_is_printed()
    {
        var received = new List<string>();
        var pump = new GunShotLogPump(() => null, received.Add, muzzleCounts: true);

        Assert.Equal(0, pump.Pump());
        Assert.Equal(0, pump.Pump());
        Assert.Empty(received);
    }

    [Fact]
    public void A_gunner_that_never_fires_and_a_swordsman_print_nothing()
    {
        using var gunner = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 2);
        RoomCombatSession quiet = Musket(gunner);
        using var swordsman = new GunnerLookWorld(GunShotSpec.WithMuzzleEffects, 0);        // 职业 0(鬼剑士档案)带着同一份子弹数据与枪:不开枪、没有火光
        RoomCombatSession blade = swordsman.CreateSession(swordsman.NewHeroWearing(swordsman.Fx.ShotGuns[2]), false, 360);
        var received = new List<string>();
        var quietPump = new GunShotLogPump(() => quiet, received.Add, muzzleCounts: true);
        var bladePump = new GunShotLogPump(() => blade, received.Add, muzzleCounts: true);

        for (int i = 0; i < Steps; i++)
        {
            quiet.Update(10, 0, 0, false, i == 0);          // 跳起来但没按攻击键:没有开枪
            Step(blade, i);                                 // 鬼剑士按住攻击键:不走开枪序列
            Assert.Equal(0, quietPump.Pump());
            Assert.Equal(0, bladePump.Pump());
        }

        Assert.Equal(0, quiet.HeroShotsFired);
        Assert.Equal(0, blade.HeroShotsFired);
        Assert.Empty(received);
    }

    // ---------- 换会话 ----------

    [Fact]
    public void A_new_session_adds_to_the_old_totals_and_the_three_fields_stay_apart()
    {
        // 火光世界的火枪 (6, 0, 12) + 烟尘世界的火枪 (0, 12, 6) = (6, 12, 18):三个数互不相同,字段对调就对不上
        using var flashWorld = new GunnerLookWorld(GunShotSpec.WithMuzzleFlashOnly, 2);
        using var smokeWorld = new GunnerLookWorld(GunShotSpec.WithMuzzleSmokeOnly, 2);
        RoomCombatSession first = Musket(flashWorld);
        RoomCombatSession second = Musket(smokeWorld);
        RoomCombatSession current = first;
        var received = new List<string>();
        var pump = new GunShotLogPump(() => current, received.Add, muzzleCounts: true);

        for (int i = 0; i < Steps; i++)
        {
            Step(first, i);
            pump.Pump();
        }
        Assert.Equal(new[] { Muzzle(1, 0, 2), Muzzle(2, 0, 4), Muzzle(3, 0, 6), Muzzle(4, 0, 8), Muzzle(5, 0, 10), Muzzle(6, 0, 12) }, MuzzleLines(received));
        received.Clear();

        current = second;                                   // 换了房间:新会话还没开枪,总数不变,不打新行
        pump.Pump();
        Assert.Empty(MuzzleLines(received));

        for (int i = 0; i < Steps; i++)
        {
            Step(second, i);
            pump.Pump();
        }
        Assert.Equal(
            new[]
            {
                Muzzle(6, 2, 13), Muzzle(6, 4, 14), Muzzle(6, 6, 15), Muzzle(6, 8, 16), Muzzle(6, 10, 17), Muzzle(6, 12, 18),
            },
            MuzzleLines(received));
    }

    [Fact]
    public void A_retired_session_that_had_placed_extras_takes_them_along_in_the_total()
    {
        // 上一个测试的镜像:烟尘世界的火枪先打 (0, 12, 6)(旧会话带着 extras 与 missing 退役),换成火光世界的火枪再打 (1, 0, 2) 到 (6, 0, 12):
        // 总数 (1, 12, 8) 到 (6, 12, 18)。两个测试合起来,三个字段的"并入旧会话"各被一个非零的旧值检验过
        using var smokeWorld = new GunnerLookWorld(GunShotSpec.WithMuzzleSmokeOnly, 2);
        using var flashWorld = new GunnerLookWorld(GunShotSpec.WithMuzzleFlashOnly, 2);
        RoomCombatSession first = Musket(smokeWorld);
        RoomCombatSession second = Musket(flashWorld);
        RoomCombatSession current = first;
        var received = new List<string>();
        var pump = new GunShotLogPump(() => current, received.Add, muzzleCounts: true);

        for (int i = 0; i < Steps; i++)
        {
            Step(first, i);
            pump.Pump();
        }
        Assert.Equal(Muzzle(0, 12, 6), MuzzleLines(received)[^1]);
        received.Clear();

        current = second;
        pump.Pump();
        Assert.Empty(MuzzleLines(received));

        for (int i = 0; i < Steps; i++)
        {
            Step(second, i);
            pump.Pump();
        }
        Assert.Equal(
            new[]
            {
                Muzzle(1, 12, 8), Muzzle(2, 12, 10), Muzzle(3, 12, 12), Muzzle(4, 12, 14), Muzzle(5, 12, 16), Muzzle(6, 12, 18),
            },
            MuzzleLines(received));
    }

    [Fact]
    public void A_session_replaced_before_its_last_changes_were_seen_still_counts_in_full()
    {
        using var flashWorld = new GunnerLookWorld(GunShotSpec.WithMuzzleFlashOnly, 2);
        using var smokeWorld = new GunnerLookWorld(GunShotSpec.WithMuzzleSmokeOnly, 2);
        RoomCombatSession first = Musket(flashWorld);
        RoomCombatSession second = Musket(smokeWorld);
        RoomCombatSession current = first;
        var received = new List<string>();
        var pump = new GunShotLogPump(() => current, received.Add, muzzleCounts: true);

        for (int i = 0; i < 60; i++)
        {
            Step(first, i);                                 // 前三枪(第 29、41、53 步)每步都取过
            pump.Pump();
        }
        Assert.Equal(new[] { Muzzle(1, 0, 2), Muzzle(2, 0, 4), Muzzle(3, 0, 6) }, MuzzleLines(received));
        received.Clear();
        for (int i = 60; i < Steps; i++)
        {
            Step(first, i);                                 // 后三枪(第 135、147、159 步)没人取(宿主同一帧里先推进房间、后切阶段)
        }

        current = second;
        pump.Pump();                                        // 旧会话补取:后三枪的数一并进总和,打出一行最新的累计值

        Assert.Equal(new[] { Muzzle(6, 0, 12) }, MuzzleLines(received));
        Assert.Equal(0, pump.Pump());
    }

    [Fact]
    public void Leaving_the_fight_keeps_the_totals_and_the_next_session_goes_on_from_them()
    {
        using var world = new GunnerLookWorld(GunShotSpec.WithMuzzleFlashOnly, 2);
        RoomCombatSession first = Musket(world);
        RoomCombatSession third = Musket(world);
        RoomCombatSession current = first;
        var received = new List<string>();
        var pump = new GunShotLogPump(() => current, received.Add, muzzleCounts: true);
        for (int i = 0; i < Steps; i++)
        {
            Step(first, i);
            pump.Pump();
        }
        Assert.Equal(Muzzle(6, 0, 12), MuzzleLines(received)[^1]);
        received.Clear();

        current = null;                                     // 流程切走了(回城镇)
        Assert.Equal(0, pump.Pump());                       // 旧会话每步都取过了:没有要补的开枪日志;离开战斗本身不打火光行,总数照留
        Assert.Empty(received);

        current = third;                                    // 下一局的新会话
        for (int i = 0; i < Steps; i++)
        {
            Step(third, i);
            pump.Pump();
        }
        Assert.Equal(
            new[]
            {
                Muzzle(7, 0, 14), Muzzle(8, 0, 16), Muzzle(9, 0, 18), Muzzle(10, 0, 20), Muzzle(11, 0, 22), Muzzle(12, 0, 24),
            },
            MuzzleLines(received));
    }

    // ---------- 出错 ----------

    [Fact]
    public void A_sink_that_throws_on_the_muzzle_line_loses_only_that_line_and_it_is_not_repeated()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithMuzzleFlashOnly, 2);
        RoomCombatSession s = Musket(w);
        var calls = new List<string>();
        var pump = new GunShotLogPump(() => s, line =>
        {
            calls.Add(line);
            if (line.StartsWith(MuzzlePrefix, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("sink failed");
            }
        }, muzzleCounts: true);

        int delivered = 0;
        for (int i = 0; i < 30; i++)
        {
            Step(s, i);
            delivered += pump.Pump();                       // 第 29 步第一枪开出,火光行交出去时 sink 抛了:不抛出来
        }

        Assert.Equal(new[] { Muzzle(1, 0, 2) }, MuzzleLines(calls));
        Assert.Equal(0, delivered);                         // 抛了的那一行不算交出
        Assert.Equal(0, pump.Pump());                       // 没变化,不重打
        Assert.Single(MuzzleLines(calls));
    }

    [Fact]
    public void Missing_arguments_are_still_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => new GunShotLogPump(null, _ => { }, muzzleCounts: true));
        Assert.Throws<ArgumentNullException>(() => new GunShotLogPump(() => null, null, muzzleCounts: true));
    }
}
