using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// 联网房间自动机的"按键时间表"(V2a,<see cref="HostedRoomBot.KeyScript"/>,默认关):时间表覆盖的那一段心跳(接管窗口)里,主角的方向、攻击、跳跃、技能键取自时间表,
/// 机器人自己的决策丢弃(但每个心跳照样做,计时与 <see cref="HostedRoomBot.Steps"/> 照走),窗口前后是机器人的。数据全是合成的(迷你房间、迷你怪物、虚构技能号),不含任何原版数据、服务端编号与路径。
/// 约定:一帧正好一个心跳(帧长 = <see cref="CombatScript.StepMs"/>,不欠不补)时,"第 k 个心跳"(从 0 数)走完之后 <see cref="HostedRoomBot.Steps"/> 是 k + 1。
/// 窗口 = 读到第一项的那个心跳起、到读到最后一项的那个心跳止(含);"读到"的判断与 <see cref="CombatScript.Poll(double, out int, out int, out bool, out SkillKeys)"/> 是同一个比较(心跳序号 × 步长不早于项的时刻)。
/// 默认关用"原循环的参考复刻"逐帧对拍(自己的 <see cref="DungeonBot"/> + 5 参数的 Update),不依赖冻结的黄金数字。
/// </summary>
public sealed class HostedRoomBotKeyScriptTests : IDisposable
{
    private const double Beat = CombatScript.StepMs;

    private static readonly (int X, int Y)[] ThreeMonsters = { (340, 100), (420, 120), (500, 100) };
    private static readonly (int X, int Y)[] NoMonsters = Array.Empty<(int X, int Y)>();

    private readonly GunnerWireKit.Worlds _worlds = new GunnerWireKit.Worlds();

    public void Dispose()
    {
        _worlds.Dispose();
    }

    // ---------------------------------------------------------------------------------------------
    // 台子
    // ---------------------------------------------------------------------------------------------

    /// <summary>一间托管房间:合成房间 + 可选的带跳跃的主角脚本、技能快捷槽、怪物(默认不动、血厚,主角不走过去就打不到)。结算信号由 <see cref="Settled"/> 手动给。</summary>
    private sealed class Rig : IDisposable
    {
        private readonly RoomCombatTests.Arena _arena;
        public readonly HostedRoomRun Run;
        public bool Settled;

        public Rig((int X, int Y)[] monsters, bool jump = false, bool skills = false, double monsterSpeed = 0.0, int hp = 400, HeroVitals vitals = null)
        {
            _arena = new RoomCombatTests.Arena(monsters, hp: hp, monsterSpeed: monsterSpeed, vitals: vitals,
                chr: jump || skills ? AvatarFixture.ActionChrPath : null, withSkills: skills);
            Run = new HostedRoomRun(_arena.Session, id => true, () => Settled, 0.0);
        }

        public RoomCombatSession Room => _arena.Session;

        public TownHero Hero => _arena.Session.Hero;

        public void Dispose()
        {
            _arena.Dispose();
        }
    }

    /// <summary>正好一个心跳的一帧(帧长 = 步长,不欠不补)。</summary>
    private static void OneBeat(HostedRoomBot bot, HostedRoomRun run)
    {
        Assert.Equal(1, bot.Advance(run, Beat));
    }

    private static HostedRoomBot BotWith(string schedule, double totalLimitMs = HostedRoomBot.DefaultTotalLimitMs, double noProgressLimitMs = HostedRoomBot.DefaultNoProgressLimitMs)
    {
        return new HostedRoomBot(totalLimitMs, noProgressLimitMs) { KeyScript = schedule == null ? null : CombatScript.Parse(schedule) };
    }

    /// <summary>第一个满足"心跳序号 × 步长不早于该时刻"的心跳序号:用一份新解析的时间表按心跳钟逐拍 Poll,看哪一拍读到了 <paramref name="text"/> 里的 jump(独立于被测代码的算法)。</summary>
    private static int BeatThatFiresTheJumpOf(string text)
    {
        CombatScript script = CombatScript.Parse(text);
        for (int k = 0; k < 10_000_000; k++)
        {
            script.Poll(k * Beat, out _, out _, out bool jump);
            if (jump)
            {
                return k;
            }
        }
        throw new InvalidOperationException("时间表里没有 jump");
    }

    /// <summary>
    /// 改动之前 <see cref="HostedRoomBot.Advance"/> 的心跳循环原样复刻(自己的 <see cref="DungeonBot"/>、5 参数的 <c>Update</c>),只留这些用例走得到的分支(单房间没有出口、没有最短清图时间)。
    /// 缺省关闭时被测机器人必须与它逐帧一致。
    /// </summary>
    private sealed class OldLoop
    {
        private readonly DungeonBot _bot = new DungeonBot(false);
        private double _debtMs;

        public int Steps => _bot.Steps;

        public void Advance(HostedRoomRun run, double deltaMs)
        {
            double delta = deltaMs > 0.0 ? deltaMs : 0.0;
            _debtMs = Math.Min(_debtMs + delta, DungeonBot.MaxDebtMs);
            int beats = 0;
            while (beats < DungeonBot.MaxBeatsPerFrame && _debtMs >= CombatScript.StepMs)
            {
                bool attack = _bot.NextInRoom(run.Room, out int dirX, out int dirY);
                run.Update(CombatScript.StepMs, dirX, dirY, attack, false);
                _debtMs -= CombatScript.StepMs;
                beats++;
            }
        }
    }

    /// <summary>一帧结束时的指纹:心跳数、主角位置与动作、命中与击杀、按住的技能键、已上报数。</summary>
    private static string Snapshot(Rig r, int steps)
    {
        TownHero h = r.Hero;
        return string.Join("|", steps, h.X.ToString("R"), h.Y.ToString("R"), h.Z.ToString("R"), h.Motion, h.IsAirborne, h.FacingLeft,
            r.Room.Hits, r.Room.Kills, r.Room.AliveCount, r.Run.SkillsHeld, r.Room.TotalDamage, r.Run.Reported);
    }

    private static readonly double[] MixedFrames = { 16, 33, 100, 7, 250, 16.6, 1, 0, 50, 12, 600, 5 };

    private static double[] FrameSequence(int count)
    {
        var frames = new double[count];
        for (int i = 0; i < count; i++)
        {
            frames[i] = MixedFrames[i % MixedFrames.Length];
        }
        return frames;
    }

    // ---------------------------------------------------------------------------------------------
    // 一、缺省关闭:逐帧与原循环一致
    // ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("never-set")]
    [InlineData("null")]
    [InlineData("empty-script")]
    [InlineData("nan-time-script")]
    [InlineData("nan-first-with-a-finite-last")]
    [InlineData("infinite-time-script")]
    [InlineData("window-far-in-the-future")]
    public void Without_a_usable_key_script_every_frame_is_identical_to_the_old_five_argument_loop(string variant)
    {
        double[] frames = FrameSequence(450);                       // 累计约 41 秒的帧时间(一帧最多补 12 个心跳,欠账封顶):停在 60 秒的 NoSettlement 之前

        var expected = new List<string>();
        int oracleKills;
        int oracleHits;
        using (var r = new Rig(ThreeMonsters, monsterSpeed: 222.5, hp: 40))
        {
            var old = new OldLoop();
            foreach (double f in frames)
            {
                old.Advance(r.Run, f);
                expected.Add(Snapshot(r, old.Steps));
            }
            oracleKills = r.Room.Kills;
            oracleHits = r.Room.Hits;
        }
        Assert.True(oracleKills >= 1 && oracleHits >= 2, "前提:这一场里有走位、出手与击杀,对拍才有分量(击杀 " + oracleKills + "、命中 " + oracleHits + ")");

        var actual = new List<string>();
        using (var r = new Rig(ThreeMonsters, monsterSpeed: 222.5, hp: 40))
        {
            var bot = new HostedRoomBot();
            switch (variant)
            {
                case "never-set": break;
                case "null": bot.KeyScript = null; break;
                case "empty-script": bot.KeyScript = CombatScript.Parse(""); break;
                case "nan-time-script": bot.KeyScript = CombatScript.Parse("NaN:jump,NaN:attack+holdx"); break;
                // NaN 排在最前、末项是有限的 2 秒:窗口若按"[第 0 拍, 第 120 拍]"开出来,前两秒机器人的走位与出手都会被时间表盖掉——必须没有窗口
                case "nan-first-with-a-finite-last": bot.KeyScript = CombatScript.Parse("NaN:attack,2:none"); break;
                case "infinite-time-script": bot.KeyScript = CombatScript.Parse("Infinity:attack+holdx"); break;
                case "window-far-in-the-future": bot.KeyScript = CombatScript.Parse("3000:attack+holdx,3600:none"); break;
                default: throw new ArgumentOutOfRangeException(nameof(variant));
            }
            foreach (double f in frames)
            {
                bot.Advance(r.Run, f);
                actual.Add(Snapshot(r, bot.Steps));
            }
            Assert.False(bot.Stopped, "对拍的时长里自动机没有停手:" + bot.LogLine());
        }

        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
        {
            Assert.True(expected[i] == actual[i], "第 " + i + " 帧不一致:\n  原循环 " + expected[i] + "\n  被测   " + actual[i]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_default_path_never_touches_the_held_skill_keys_the_host_set(bool withFarAwayScript)
    {
        using var r = new Rig(ThreeMonsters, monsterSpeed: 222.5, hp: 40);
        HostedRoomBot bot = BotWith(withFarAwayScript ? "3000:attack+holdx,3600:none" : null);
        r.Run.SkillsHeld = SkillKeys.A | SkillKeys.Attack;

        for (int k = 0; k < 300; k++)
        {
            bot.Advance(r.Run, 16.0);
            Assert.Equal(SkillKeys.A | SkillKeys.Attack, r.Run.SkillsHeld);
        }
        Assert.False(r.Run.CommandsEnabled);
    }

    [Fact]
    public void The_key_script_property_defaults_to_null_and_returns_what_was_set()
    {
        var bot = new HostedRoomBot();
        Assert.Null(bot.KeyScript);
        CombatScript script = CombatScript.Parse("1:jump");
        bot.KeyScript = script;
        Assert.Same(script, bot.KeyScript);
        bot.KeyScript = null;
        Assert.Null(bot.KeyScript);
    }

    // ---------------------------------------------------------------------------------------------
    // 二、心跳钟:同一份时间表落在同一个心跳上,与帧长无关
    // ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(5.0)]
    [InlineData(16.0)]
    [InlineData(33.0)]
    [InlineData(100.0)]
    [InlineData(500.0)]
    public void The_jump_item_takes_effect_on_the_beat_the_clock_reaches_whatever_the_frame_length(double frameMs)
    {
        // 0.5 秒的 jump:第 30 个心跳(从 0 数)读到它,走完这个心跳 Steps 是 31。帧长 500 毫秒的一帧最多补 12 个心跳(欠账封顶),但累计的墙钟早就过了 500 毫秒——
        // 用累计时间或帧数当钟的实现会在第一帧就起跳(Steps 只有 12),这里钉死"钟是心跳数"
        using var r = new Rig(NoMonsters, jump: true);
        HostedRoomBot bot = BotWith("0.5:jump");
        int lastGroundedSteps = 0;
        int airborneSteps = -1;
        for (int frame = 0; frame < 3000 && airborneSteps < 0; frame++)
        {
            bot.Advance(r.Run, frameMs);
            if (r.Hero.IsAirborne)
            {
                airborneSteps = bot.Steps;
            }
            else
            {
                lastGroundedSteps = bot.Steps;
            }
        }

        Assert.True(airborneSteps > 0, "起跳了(" + frameMs + " 毫秒一帧)");
        Assert.True(lastGroundedSteps <= 30, "第 30 个心跳之前不能起跳:最后一次在地面时已走 " + lastGroundedSteps + " 个心跳(帧长 " + frameMs + ")");
        Assert.True(airborneSteps >= 31, "起跳不能早于第 30 个心跳:第一次看到腾空时已走 " + airborneSteps + " 个心跳(帧长 " + frameMs + ")");
        Assert.True(airborneSteps <= 30 + DungeonBot.MaxBeatsPerFrame, "一帧最多补 " + DungeonBot.MaxBeatsPerFrame + " 个心跳:" + airborneSteps);
    }

    [Theory]
    [InlineData("0:jump")]
    [InlineData("0.1:jump")]
    [InlineData("0.5:jump")]
    [InlineData("6:none,6.4:jump")]
    [InlineData("6.7:none,6.8:jump")]
    [InlineData("7.9:none,8:jump")]
    [InlineData("9.9:none,10:jump")]
    [InlineData("59.9:none,60:jump")]
    // 按心跳整数倍生成的整串小数(生成出来的时间表常长这样):朴素的"毫秒数除以步长向上取整"在这些点上会差一拍,窗口起止要按 Poll 同一个比较修正
    [InlineData("0.5166666666666667:jump")]                         // 第 31 拍;取整会判成第 32 拍(晚一拍)
    [InlineData("4.133333333333334:none,4.183333333333334:jump")]   // 第 248、251 拍;取整会判成 249、252
    [InlineData("0.05000000000000001:jump")]                        // 第 4 拍;取整会判成第 3 拍(早一拍)
    [InlineData("0.10000000000000002:jump")]                        // 第 7 拍;取整会判成第 6 拍
    public void Every_script_time_lands_on_the_first_beat_whose_clock_reaches_it_including_the_last_item(string text)
    {
        // 末项也要落在窗口里:8 秒 = 第 480 拍,480 × 步长在浮点里是 8000.000000000001(略大于 8000),若窗口按"拍时刻不超过末项时刻"算,窗口会少这一拍、末项的跳跃永远发不出去
        int fireBeat = BeatThatFiresTheJumpOf(text);
        using var r = new Rig(NoMonsters, jump: true);
        HostedRoomBot bot = BotWith(text, 1_200_000.0, 1_200_000.0);        // 空房间 60 秒没有结算就会 NoSettlement 停手:放宽上限,不让它抢在 60 秒那一拍之前停
        for (int k = 0; k <= fireBeat + 3; k++)
        {
            OneBeat(bot, r.Run);
            Assert.True((k >= fireBeat) == r.Hero.IsAirborne, "第 " + k + " 个心跳之后(" + text + ",应在第 " + fireBeat + " 拍起跳):腾空=" + r.Hero.IsAirborne);
        }
        Assert.Equal(fireBeat + 4, bot.Steps);
    }

    // ---------------------------------------------------------------------------------------------
    // 三、窗口边界:第一项之前是机器人的、第一到末项(含)是时间表的、末项之后机器人接着打
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void The_bot_walks_until_the_first_item_the_script_holds_the_hero_through_the_last_item_and_the_bot_walks_on_after_it()
    {
        // 怪物远在 900、不动:机器人一路向右走,每拍走 222.5 × 步长 / 1000 像素。窗口 "0.5:none,1:none" = 第 30 拍到第 60 拍(含):
        // 第 0 到 29 拍是机器人的(与没有时间表时一模一样),第 30 到 60 拍主角站住(机器人的"向右"被丢弃),第 61 拍起机器人接着走。
        // 注意窗口之后每拍的步幅与没有时间表时不同(机器人看到自己"走不动"触发了它自己的卡住检测、改走寻路,步子斜了),这是"决策丢弃但照常计时"的自然结果,这里只钉住"每拍都在向右走"
        const int firstBeat = 30;
        const int lastBeat = 60;
        using var plain = new Rig(new[] { (900, 100) });
        using var scripted = new Rig(new[] { (900, 100) });
        var plainBot = new HostedRoomBot();
        HostedRoomBot scriptedBot = BotWith("0.5:none,1:none");

        const int beats = 140;
        var xPlain = new double[beats];
        var xScripted = new double[beats];
        for (int k = 0; k < beats; k++)
        {
            OneBeat(plainBot, plain.Run);
            OneBeat(scriptedBot, scripted.Run);
            xPlain[k] = plain.Hero.X;
            xScripted[k] = scripted.Hero.X;
            Assert.Equal(k + 1, scriptedBot.Steps);                 // 窗口里机器人照样每拍决策一次:Steps 一拍不少、也没有重新来过
            Assert.Equal(plainBot.Steps, scriptedBot.Steps);
        }

        Assert.True(xPlain[beats - 1] > xPlain[0] + 300, "前提:没有时间表时机器人一路走");
        for (int k = 0; k < firstBeat; k++)
        {
            Assert.True(xPlain[k] == xScripted[k], "第 " + k + " 拍还是机器人的:与没有时间表时逐拍一致(" + xPlain[k] + " vs " + xScripted[k] + ")");
        }
        Assert.True(xScripted[firstBeat - 1] > xScripted[0], "前提:窗口之前机器人在走");
        for (int k = firstBeat; k <= lastBeat; k++)
        {
            Assert.True(xScripted[k] == xScripted[firstBeat - 1], "第 " + k + " 拍在窗口里:主角被时间表的 none 按住不动(" + xScripted[k] + " vs " + xScripted[firstBeat - 1] + ")");
        }
        for (int k = lastBeat + 1; k < beats; k++)
        {
            Assert.True(xScripted[k] > xScripted[k - 1], "第 " + k + " 拍窗口已过:机器人接着往右走(" + xScripted[k - 1] + " → " + xScripted[k] + ")");
        }
    }

    [Fact]
    public void Inside_the_window_the_bots_attack_is_dropped_and_after_it_the_bot_swings_again_without_starting_over()
    {
        // 怪物就在身边:没有时间表时机器人第 5 拍起出手。窗口 "0:none,0.5:none" = 第 0 拍到第 30 拍:整个窗口里主角一次也不挥(机器人每 6 拍一次的"出手"都被丢弃)
        using var control = new Rig(new[] { (340, 100) });
        var controlBot = new HostedRoomBot();
        bool controlSwung = false;
        for (int k = 0; k <= 30; k++)
        {
            OneBeat(controlBot, control.Run);
            controlSwung |= control.Hero.IsAttacking;
        }
        Assert.True(controlSwung, "前提:没有时间表时机器人在前 31 拍里就出手了");

        using var r = new Rig(new[] { (340, 100) });
        HostedRoomBot bot = BotWith("0:none,0.5:none");
        for (int k = 0; k <= 30; k++)
        {
            OneBeat(bot, r.Run);
            Assert.False(r.Hero.IsAttacking, "窗口里(第 " + k + " 拍)主角不该出手");
            Assert.Equal(0, r.Room.Hits);
        }

        int firstSwing = -1;
        for (int k = 31; k < 31 + 90; k++)
        {
            OneBeat(bot, r.Run);
            if (firstSwing < 0 && r.Hero.IsAttacking)
            {
                firstSwing = k;
            }
        }
        Assert.InRange(firstSwing, 31, 31 + 12);                    // 窗口一过机器人立刻接着打(它的出手节拍一直在走)
        Assert.True(r.Room.Hits > 0);
        Assert.Equal(31 + 90, bot.Steps);
    }

    [Fact]
    public void An_attack_item_swings_on_its_own_beat_and_not_before()
    {
        using var r = new Rig(NoMonsters);
        HostedRoomBot bot = BotWith("0.5:attack");                  // 单项:窗口只有第 30 拍
        for (int k = 0; k < 30; k++)
        {
            OneBeat(bot, r.Run);
            Assert.False(r.Hero.IsAttacking, "第 " + k + " 拍之前不该出手");
        }
        OneBeat(bot, r.Run);
        Assert.Equal(HeroMotion.Attack, r.Hero.Motion);
    }

    [Fact]
    public void Inside_the_window_the_minimum_clear_time_hold_does_not_apply_and_after_it_the_hold_is_back()
    {
        // 单房间只剩一只怪、最短清图时间 5 秒:机器人在 5 秒内不出手也不挪步(压制)。时间表里的 attack 与 right 在窗口里照样生效
        using var control = new Rig(new[] { (340, 100) });
        var controlBot = new HostedRoomBot { MinClearTimeMs = 5000.0 };
        for (int k = 0; k < 90; k++)
        {
            OneBeat(controlBot, control.Run);
            Assert.False(control.Hero.IsAttacking, "前提:压制期间机器人不出手(第 " + k + " 拍)");
        }

        using var r = new Rig(new[] { (340, 100) });
        HostedRoomBot bot = BotWith("0.5:attack,1:none");           // 窗口:第 30 拍到第 60 拍
        bot.MinClearTimeMs = 5000.0;
        for (int k = 0; k < 30; k++)
        {
            OneBeat(bot, r.Run);
            Assert.False(r.Hero.IsAttacking);
        }
        OneBeat(bot, r.Run);                                        // 第 30 拍:时间表的 attack,压制不管用
        Assert.Equal(HeroMotion.Attack, r.Hero.Motion);

        for (int k = 31; k < 150; k++)
        {
            OneBeat(bot, r.Run);
            if (k >= 70)                                            // 那一挥(约 24 拍)早已收完;窗口在第 60 拍结束,之后压制回来了,机器人一次也不出手
            {
                Assert.False(r.Hero.IsAttacking, "窗口之后压制回来了(第 " + k + " 拍)");
            }
        }
    }

    [Fact]
    public void Inside_the_window_the_walk_to_the_exit_does_not_run_so_a_gateless_room_only_gives_up_after_the_window()
    {
        // 没有怪的房间设了右侧出口、地图里却没有门:机器人在窗口之外第一拍就走不了、停手(NoExit)。窗口 "0:none,1:none" = 第 0 拍到第 60 拍,窗口里不走出口的走位,所以不会停;窗口一过(第 61 拍)才停
        using var control = new Rig(NoMonsters);
        control.Run.SetExit(GateSide.Right);
        var controlBot = new HostedRoomBot();
        controlBot.Advance(control.Run, Beat);
        Assert.Equal(HostedBotStop.NoExit, controlBot.Reason);      // 前提:没有时间表时第一拍就停

        using var r = new Rig(NoMonsters);
        r.Run.SetExit(GateSide.Right);
        HostedRoomBot bot = BotWith("0:none,1:none");
        for (int k = 0; k <= 60; k++)
        {
            OneBeat(bot, r.Run);
            Assert.Equal(HostedBotStop.None, bot.Reason);
        }
        bot.Advance(r.Run, Beat);                                   // 第 61 拍:窗口之外,走出口的老逻辑回来了
        Assert.Equal(HostedBotStop.NoExit, bot.Reason);
    }

    // ---------------------------------------------------------------------------------------------
    // 四、跳跃与技能
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void A_jump_item_makes_the_idle_hero_airborne_and_the_default_bot_never_jumps()
    {
        using var plain = new Rig(NoMonsters, jump: true);
        var plainBot = new HostedRoomBot();
        for (int k = 0; k < 200; k++)
        {
            OneBeat(plainBot, plain.Run);
            Assert.False(plain.Hero.IsAirborne);                    // 没有时间表:机器人从不跳
        }

        using var r = new Rig(NoMonsters, jump: true);
        HostedRoomBot bot = BotWith("0.5:jump");
        for (int k = 0; k < 30; k++)
        {
            OneBeat(bot, r.Run);
            Assert.False(r.Hero.IsAirborne);
        }
        OneBeat(bot, r.Run);
        Assert.True(r.Hero.IsAirborne);
        Assert.Equal(HeroMotion.Jump, r.Hero.Motion);
        for (int k = 0; k < 120; k++)
        {
            OneBeat(bot, r.Run);                                    // 落地之后窗口早已结束,机器人不会再起跳
        }
        Assert.False(r.Hero.IsAirborne);
        Assert.Equal(HeroMotion.Rest, r.Hero.Motion);
    }

    [Fact]
    public void A_jump_item_that_arrives_while_the_hero_is_swinging_is_swallowed_but_the_same_item_makes_an_idle_hero_jump()
    {
        // 反例:怪物在身边,机器人第 5 拍起出手、一直在挥。0.1 秒(第 6 拍)的 jump 落在挥击中,被会话吞掉(不会排到之后);同一份时间表在没有怪、主角闲着的房间里就起跳
        using var busy = new Rig(new[] { (340, 100) }, jump: true);
        HostedRoomBot busyBot = BotWith("0.1:jump");
        for (int k = 0; k < 120; k++)
        {
            OneBeat(busyBot, busy.Run);
            if (k == 6)
            {
                Assert.True(busy.Hero.IsAttacking, "前提:第 6 拍主角正在挥击");
            }
            Assert.False(busy.Hero.IsAirborne, "第 " + k + " 拍:挥击中的 jump 被吞,之后也不补");
        }

        using var idle = new Rig(NoMonsters, jump: true);
        HostedRoomBot idleBot = BotWith("0.1:jump");
        for (int k = 0; k <= 6; k++)
        {
            OneBeat(idleBot, idle.Run);
        }
        Assert.True(idle.Hero.IsAirborne);
    }

    [Theory]
    [InlineData("s", AvatarFixture.UpperSlashSkill)]
    [InlineData("a", AvatarFixture.HardAttackSkill)]
    public void A_skill_item_casts_the_skill_on_its_own_beat(string key, int expectedSkill)
    {
        using var r = new Rig(NoMonsters, skills: true);
        HostedRoomBot bot = BotWith("0.5:" + key);
        for (int k = 0; k < 30; k++)
        {
            OneBeat(bot, r.Run);
            Assert.Equal((HeroMotion.Rest, 0), (r.Hero.Motion, r.Room.SkillCasts));
        }
        OneBeat(bot, r.Run);
        Assert.Equal((HeroMotion.Skill, expectedSkill, 1), (r.Hero.Motion, r.Hero.SkillId, r.Room.SkillCasts));
    }

    [Fact]
    public void A_skill_cast_voids_the_attack_and_jump_pressed_on_the_same_beat_and_nothing_is_queued_after_it()
    {
        using var r = new Rig(NoMonsters, skills: true);
        HostedRoomBot bot = BotWith("0.5:s+attack+jump");
        for (int k = 0; k < 30; k++)
        {
            OneBeat(bot, r.Run);
        }
        OneBeat(bot, r.Run);
        Assert.Equal((HeroMotion.Skill, AvatarFixture.UpperSlashSkill, false), (r.Hero.Motion, r.Hero.SkillId, r.Hero.IsAirborne));

        for (int k = 0; k < 120; k++)
        {
            OneBeat(bot, r.Run);
            Assert.False(r.Hero.IsAirborne, "同一拍的跳跃键作废,不会在施法之后补跳");
        }
        Assert.Equal((HeroMotion.Rest, 1), (r.Hero.Motion, r.Room.SkillCasts));
    }

    // ---------------------------------------------------------------------------------------------
    // 五、按住的键
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void Hold_items_set_the_held_skill_keys_on_every_beat_of_the_window_and_the_first_beat_after_it_clears_them()
    {
        // 窗口:第 12 拍到第 36 拍(含)。末项仍然按着 holdx:窗口的最后一拍还是按着,窗口一过(第 37 拍)清成 None
        using var r = new Rig(NoMonsters);
        HostedRoomBot bot = BotWith("0.2:attack+holdx,0.4:holda+holdx,0.6:holdx");
        for (int k = 0; k < 46; k++)
        {
            OneBeat(bot, r.Run);
            SkillKeys expected = k < 12 ? SkillKeys.None
                : k < 24 ? SkillKeys.Attack
                : k < 36 ? SkillKeys.A | SkillKeys.Attack
                : k == 36 ? SkillKeys.Attack
                : SkillKeys.None;
            Assert.True(expected == r.Run.SkillsHeld, "第 " + k + " 拍后按住的键应是 " + expected + ",实际 " + r.Run.SkillsHeld);
            Assert.Equal(expected, r.Room.SkillsHeld);              // 会话读到的就是这个(攻击键的电平 = SkillsHeld 里的 Attack 位)
            Assert.False(r.Run.CommandsEnabled, "holdx 让时间表的 UsesCommands 为真,但机器人从不打开出招指令");
        }
    }

    [Fact]
    public void The_bot_never_opens_the_command_input_even_for_a_script_that_uses_commands_keys()
    {
        CombatScript script = CombatScript.Parse("0.2:attack+holdx,0.6:none");
        Assert.True(script.UsesCommands);                           // 前提:holdx 在解析时就标成用了出招指令
        using var r = new Rig(NoMonsters);
        var bot = new HostedRoomBot { KeyScript = script };
        for (int k = 0; k < 60; k++)
        {
            OneBeat(bot, r.Run);
            Assert.False(r.Run.CommandsEnabled);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // 六、停手之后不再发键
    // ---------------------------------------------------------------------------------------------

    public enum StopKind
    {
        Settled,
        TimedOut,
        NoSettlement,
        HeroDown,
        Failed,
    }

    [Theory]
    [InlineData(StopKind.Settled, HostedBotStop.Settled)]
    [InlineData(StopKind.TimedOut, HostedBotStop.TimedOut)]
    [InlineData(StopKind.NoSettlement, HostedBotStop.NoSettlement)]
    [InlineData(StopKind.HeroDown, HostedBotStop.HeroDown)]
    [InlineData(StopKind.Failed, HostedBotStop.Failed)]
    public void Once_the_bot_stops_inside_the_window_no_more_keys_are_sent_and_the_held_keys_are_released(StopKind kind, HostedBotStop expectedReason)
    {
        // 窗口 "0:right+holdx,50:none" = 第 0 拍到第 3000 拍:窗口里主角一直向右走、按住攻击键。自动机在窗口中途停手之后:按住的键当场松开、方向与攻击都不再发
        double total = kind == StopKind.TimedOut ? 1000.0 : HostedRoomBot.DefaultTotalLimitMs;
        double noProgress = kind == StopKind.NoSettlement ? 1000.0 : HostedRoomBot.DefaultNoProgressLimitMs;
        HostedRoomBot bot = BotWith("0:right+holdx,50:none", total, noProgress);
        bool dies = kind == StopKind.HeroDown || kind == StopKind.Failed;
        using var r = new Rig(kind == StopKind.NoSettlement ? NoMonsters : new[] { (900, 100) },
            vitals: dies ? new HeroVitals(1, 1000, 500, 0, 0, 0) : null);
        if (kind == StopKind.Failed)
        {
            r.Room.Revive = new HeroRevive(null, new ReviveCoins(0));       // 有复活窗口但没有币:只能等失败计时走完
        }

        int beats = 0;
        for (; beats < 2400 && !bot.Stopped; beats++)
        {
            if (kind == StopKind.Settled && beats == 40)
            {
                r.Settled = true;
            }
            if (dies && beats == 40)
            {
                r.Room.Vitals.Damage(r.Room.Vitals.Hp);                     // 与现有用例一样直接把血打光:主角倒下
            }
            bot.Advance(r.Run, Beat);
        }
        Assert.True(bot.Stopped, "自动机停手了(" + kind + "):" + bot.LogLine());
        Assert.Equal(expectedReason, bot.Reason);
        Assert.InRange(bot.Steps, 20, 2399);                        // 停在窗口(第 0 拍到第 3000 拍)中间,不是窗口结束之后

        // 停手的那一帧结束时,窗口里按住的键就已经松开了
        Assert.Equal(SkillKeys.None, r.Run.SkillsHeld);
        Assert.Equal(SkillKeys.None, r.Room.SkillsHeld);

        double x = r.Hero.X;
        double y = r.Hero.Y;
        int stepsAtStop = bot.Steps;
        long hits = r.Room.Hits;
        for (int k = 0; k < 200; k++)
        {
            bot.Advance(r.Run, Beat);
            Assert.Equal(SkillKeys.None, r.Run.SkillsHeld);
        }
        Assert.Equal(stepsAtStop, bot.Steps);                       // 停手后一步决策也不再做
        Assert.Equal((x, y), (r.Hero.X, r.Hero.Y));                 // 不再向右走
        Assert.Equal(hits, r.Room.Hits);                            // 不再出手
    }

    // ---------------------------------------------------------------------------------------------
    // 七、端到端(合成数据,不联网)
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void A_gunner_that_the_script_makes_jump_and_hold_attack_fires_air_bullets_through_the_hosted_bot()
    {
        // 枪手夹具(第 0 把标准枪、没有怪物):时间表 "0.5:jump,0.7:attack+holdx,2:none" = 第 30 拍起跳、第 42 拍按下攻击键并一直按住到第 120 拍。
        // 窗口里主角腾空、按住攻击键 → 空中序列放出空中子弹(日志行的 air 字段为 1);默认路径下机器人从不跳也不按住攻击键,所以一颗空中子弹也没有
        RoomCombatSession plain = _worlds.Session(GunnerWireKit.MaleJob, 0);
        var plainRun = new HostedRoomRun(plain, id => true, () => false, 0.0);
        var plainBot = new HostedRoomBot();
        for (int k = 0; k < 240; k++)
        {
            OneBeat(plainBot, plainRun);
        }
        Assert.Equal(0L, plain.HeroShotsFired);

        RoomCombatSession s = _worlds.Session(GunnerWireKit.MaleJob, 0);
        var run = new HostedRoomRun(s, id => true, () => false, 0.0);
        HostedRoomBot bot = BotWith("0.5:jump,0.7:attack+holdx,2:none");
        bool airborneSeen = false;
        for (int k = 0; k < 240; k++)
        {
            OneBeat(bot, run);
            airborneSeen |= s.Hero.IsAirborne;
            if (k < 30)
            {
                Assert.False(s.Hero.IsAirborne);
            }
        }

        Assert.True(airborneSeen, "窗口里的 jump 让主角腾空");
        Assert.True(s.HeroShotsFired >= 1, "按住攻击键的空中序列放出了子弹:" + s.HeroShotsFired);
        var lines = new List<string>();
        s.DrainGunShotLog(lines);
        Assert.NotEmpty(lines);
        string air = RoomCombatSession.GunShotLogLine(GunnerWireKit.MaleJob, 0, false, true);
        Assert.Contains(air, lines);                                // air=1:空中序列放的子弹(没有怪物,所以 hit=0)
        Assert.Equal(SkillKeys.None, run.SkillsHeld);               // 末项 none:窗口结束后没有残留的按住
        Assert.False(bot.Stopped);
    }

    [Fact]
    public void A_buff_skill_item_casts_through_the_hosted_bot_and_the_buff_lands_when_the_cast_motion_ends()
    {
        // 合成的限时增益槽放在 A 键上(与 M4 的增益用例同一套台子):时间表 "0.5:a,1.5:none" 在第 30 拍按下 A,放出增益(耗蓝、冷却、施法动作结束才挂)
        using var arena = new GunnerBuffKit.Arena(BuffSkills());
        RoomCombatSession s = arena.Session;
        var run = new HostedRoomRun(s, id => true, () => false, 0.0);
        HostedRoomBot bot = BotWith("0.5:a,1.5:none");
        for (int k = 0; k < 30; k++)
        {
            OneBeat(bot, run);
        }
        Assert.Equal((0, 0), (s.SkillCasts, s.BuffCasts));
        OneBeat(bot, run);
        Assert.Equal((1, 1, 0), (s.SkillCasts, s.BuffCasts, s.Buffs.Count));    // 放出来了,增益要等施法动作(300 毫秒)走完才挂
        Assert.Equal(HeroMotion.Skill, arena.Hero.Motion);
        for (int k = 0; k < 40; k++)
        {
            OneBeat(bot, run);
        }
        Assert.Equal((1, 1, 1), (s.SkillCasts, s.BuffCasts, s.Buffs.Count));
        Assert.False(bot.Stopped);
    }

    private static HeroSkills BuffSkills()
    {
        const int skillId = 901;
        SkillDef def = GunnerBuffKit.Def(skillId, 2, new[] { 3000, 3000 }, new[] { 20, 20 }, null, null,
            new[] { new[] { 4100, 11, 12, 13, 14, 15, 16 }, new[] { 4200, 21, 22, 23, 24, 25, 26 } });
        return new HeroSkills(new[] { new HeroSkillSlot(SkillKeys.A, skillId, 2, def) { Buff = SkillRecipes.GunnerBuffS21(skillId) } }, null, JobCombatProfile.GunnerJob);
    }
}
