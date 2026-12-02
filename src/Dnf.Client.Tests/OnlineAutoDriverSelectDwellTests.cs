using Dnf.Play;
using Dnf.Play.Tests;
using Dnf.Render;

namespace Dnf.Client.Tests;

/// <summary>
/// S-5 选角停留(<c>-dnfonlineauto-selectsec N</c>)在驱动器(<see cref="OnlineAutoDriver"/>)里的行为:
/// 真 <see cref="OnlineShellFlow"/> + 假后端把外壳带到选角页,驱动器的时钟全由测试传入的毫秒数决定(<c>elapsedMs</c>,不读系统时钟、不睡觉),停留边界精确到毫秒。
/// 每帧的调用顺序与宿主一致:外壳 <c>Poll</c> → 驱动器 <c>StepShell</c>。
/// 判断"回车是不是在这一帧按的":驱动器按下的回车要到外壳的下一次 <c>Poll</c> 才发出选角命令,所以每帧之后在同一时刻再 <c>Poll</c> 一次,看 <c>SelectCalls</c>。
/// 固定的顺序:列表就绪 → 选目标 → 角色门(拒绝当场收场、不等) → 光标走到目标 → 光标到位那一帧起算 → 已停留不少于 N 秒才按回车(停留期间什么键都不按)。全部是合成数据。
/// </summary>
public sealed class OnlineAutoDriverSelectDwellTests
{
    /// <summary>选角页第一帧的时刻(驱动器的 elapsedMs)。故意不是 0。</summary>
    private const long T0 = 5000;

    private const string Begin3 = "DNF_ONLINE_AUTO selectdwell=begin sec=3";
    private const string End = "DNF_ONLINE_AUTO selectdwell=end";

    private static OnlineCharacterEntry Entry(ushort uid, byte job, byte level)
    {
        return new OnlineCharacterEntry(uid, new byte[] { (byte)'H', (byte)'1' }, 0, job, 0, level, 0, 0,
            Array.Empty<OnlineCharacterEquip>(), 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
    }

    private static OnlineCharacterEntry[] Roster(int count)
    {
        var list = new OnlineCharacterEntry[count];
        for (int i = 0; i < count; i++)
        {
            list[i] = Entry((ushort)(901 + i), job: 0, level: 5);
        }
        return list;
    }

    private static OnlineAutoOptions Dwell(int seconds, int slot = 0)
    {
        return new OnlineAutoOptions(characterSlot: slot, selectSeconds: seconds);
    }

    /// <summary>一个已经落在城镇的游戏流程(没有进副本的理由),带选角界面(回选角用)。</summary>
    private static GameFlow NewTownGame()
    {
        var world = new OnlineSettlementGapAKit.RecordingTownWorld(new TownPlace(1, 0), new TownPlace(1, 0));
        var entries = new[] { new DungeonEntry("dungeon/test/d1.dgn", "D1", new DungeonCard(9101, 100, 100, 0, null, 0, 1)) };
        var game = new GameFlow(
            world,
            (p, _) => throw new InvalidOperationException("没有进副本的理由"),
            entries,
            characterSelect: () => new CharacterSelectScreen(CharacterRoster.Local(1)));
        game.EnterTown("boot");
        return game;
    }

    private sealed class Rig
    {
        public readonly FakeOnlineBackend Backend = new FakeOnlineBackend();
        public readonly OnlineShellFlow Shell;
        public readonly OnlineAutoDriver Driver;
        public readonly List<string> Logs = new List<string>();

        /// <summary>每条日志写下的那一刻的 <see cref="Now"/>。</summary>
        public readonly List<long> LogTimes = new List<long>();

        /// <summary>每条日志写下的那一刻,选角命令已经发出了几次:0 = 这条日志写在回车之前(回车的效果在外壳的 Poll 里才落地)。</summary>
        public readonly List<int> SelectCallsAtLog = new List<int>();

        public GameFlow Game;
        public long Now;
        public int ReselectPumps;

        /// <summary>false = 宿主不替游戏流程把外壳带回选角(模拟宿主那一步没做)。</summary>
        public bool HostPumpsReselect = true;

        /// <summary>登录用合成账号;选服、选频道自动放行;<paramref name="roster"/> 是服务端给的角色表。</summary>
        public Rig(OnlineAutoOptions options, params OnlineCharacterEntry[] roster)
            : this(options, roster, null, true)
        {
        }

        /// <summary>带创建/删除角色的后端与素材,角色表是给定名字的几个合成角色(职业 0、等级 10 起)。</summary>
        public static Rig Managed(OnlineAutoOptions options, params string[] names)
        {
            return new Rig(options, null, names, true);
        }

        /// <summary>驱动器不带日志接收者(<c>new OnlineAutoDriver(options)</c>):宿主没接日志时的形态。</summary>
        public static Rig WithoutLogSink(OnlineAutoOptions options, params OnlineCharacterEntry[] roster)
        {
            return new Rig(options, roster, null, false);
        }

        private Rig(OnlineAutoOptions options, OnlineCharacterEntry[] roster, string[] managedNames, bool withLogSink)
        {
            bool manage = managedNames != null;
            if (manage)
            {
                Backend.AllowCharacterWrite = true;
                var seeded = new (string Name, byte Job, byte Level)[managedNames.Length];
                for (int i = 0; i < managedNames.Length; i++)
                {
                    seeded[i] = (managedNames[i], (byte)0, (byte)(10 + i));
                }
                Backend.SeedManagedRoster(seeded);
            }
            else
            {
                var list = new OnlineCharacterList(0, 0, 0, 0, roster, 0);
                Backend.OnConnect = (t, ct) => Task.FromResult(OnlineConnectOutcome.Ok(list));
                Backend.OnSwitch = (t, ct) => Task.FromResult(OnlineConnectOutcome.Ok(list));
            }
            Shell = new OnlineShellFlow(Backend, new OnlineShellOptions
            {
                Configured = true,
                AutoPassPlaceholders = true,
                CharacterSelect = new OnlineCharacterSelectOptions(),
                CharacterManage = manage ? Backend : null,
                Fonts = manage ? new SizedFonts() : null,
                Art = manage ? new CharacterSelectScene(new ShellFakeSprites()) : null,
            });
            Shell.Login.Prefill("syn_user", "syn_pass");
            Driver = withLogSink ? new OnlineAutoDriver(options, OnLog) : new OnlineAutoDriver(options);
        }

        private void OnLog(string line)
        {
            Logs.Add(line);
            LogTimes.Add(Now);
            Shell.Poll(Now);                                     // 探针:按下的回车在 Poll 里落地,所以这一刻选角命令的次数说明这行日志写在回车之前还是之后
            SelectCallsAtLog.Add(Backend.SelectCalls);
        }

        /// <summary>登录、选服、选频道照常由驱动器走(时刻全是 0),停到外壳刚显示选角页、驱动器还没看到它的那一刻。</summary>
        public void ReachCharacterSelect()
        {
            Now = 0;
            for (int i = 0; i < 300; i++)
            {
                Shell.Poll(0);
                if (Shell.Stage == OnlineShellStage.CharacterSelect)
                {
                    break;
                }
                Driver.StepShell(Shell, 0);
                Assert.False(Driver.Finished, "驱动器在到达选角页之前就收尾了:" + Driver.ResultLine);
            }
            Assert.Equal(OnlineShellStage.CharacterSelect, Shell.Stage);
            Assert.Equal(0, Backend.SelectCalls);
            Assert.Empty(Logs);
        }

        /// <summary>在 <paramref name="elapsedMs"/> 时刻推一帧(外壳与驱动用同一个时钟);与宿主的每帧顺序一致。</summary>
        public void At(long elapsedMs)
        {
            Now = elapsedMs;
            if (HostPumpsReselect && Game != null && Shell.Stage == OnlineShellStage.InGame && Game.Stage == GameStage.CharacterSelect)
            {
                ReselectPumps++;
                Shell.ReturnToCharacterSelect();
            }
            Shell.Poll(Now);
            Driver.StepShell(Shell, Now);
            if (!Driver.Finished && Shell.Stage == OnlineShellStage.InGame)
            {
                if (Game == null)
                {
                    Game = NewTownGame();
                }
                Driver.StepGame(Game, null, null, 16.0, Now);
                Game.Poll();
            }
        }

        public void Tick(long stepMs = 16)
        {
            At(Now + stepMs);
        }

        /// <summary>在 <paramref name="elapsedMs"/> 时刻推一帧,再在同一时刻 Poll 一次让这一帧里按下的回车落地;返回选角命令是不是已经发出(= 回车在这一帧或更早按下过)。</summary>
        public bool PressedAt(long elapsedMs)
        {
            At(elapsedMs);
            Shell.Poll(Now);
            return Backend.SelectCalls > 0;
        }

        /// <summary>玩家点"删除"并输入第 0 个角色的准确名字:删除确认面板打开(还没提交)。</summary>
        public void OpenDeleteConfirmation(string exactName, long atMs)
        {
            Now = atMs;
            var rect = CharacterSelectArt.ButtonRect(CharacterSelectButton.Delete);
            Shell.Click(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
            Shell.Poll(Now);
            Assert.True(Shell.HasCharacterModalOpen);
            Shell.Type(exactName);
            Assert.True(Shell.DeleteModal.IsNameMatched);
        }

        /// <summary>玩家在确认面板里按回车提交删除。</summary>
        public void SubmitDelete(long atMs)
        {
            Now = atMs;
            Shell.Key(OnlineShellKey.Enter);
            Shell.Poll(Now);
        }

        /// <summary>玩家按 Esc 取消在途的删除请求,再按一次 Esc 关掉面板。</summary>
        public void CancelAndClosePanel(long atMs)
        {
            Now = atMs;
            Shell.Key(OnlineShellKey.Escape);
            Shell.Poll(Now);
            Shell.Key(OnlineShellKey.Escape);
            Shell.Poll(Now);
        }
    }

    // ------------------------------------------------------------------ 没给 / 0:原样立刻按回车

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public void Without_a_dwell_the_enter_is_pressed_in_the_very_frame_the_list_is_ready_and_nothing_is_logged(int? seconds)
    {
        var rig = new Rig(new OnlineAutoOptions(selectSeconds: seconds), Entry(901, job: 0, level: 7));
        rig.ReachCharacterSelect();

        Assert.True(rig.PressedAt(T0));

        Assert.Equal(1, rig.Backend.SelectCalls);
        Assert.Equal(0, rig.Backend.LastSlot);
        Assert.Empty(rig.Logs);

        for (int i = 1; i <= 40 && rig.Shell.Stage != OnlineShellStage.InGame; i++)
        {
            rig.At(T0 + i * 16);
        }
        Assert.Equal(OnlineShellStage.InGame, rig.Shell.Stage);   // 之后照常进游戏
        Assert.Equal(1, rig.Backend.SelectCalls);
        Assert.Empty(rig.Logs);                                   // 一行都不多
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public void Without_a_dwell_a_walk_to_the_target_is_exactly_the_old_one_key_per_frame_then_enter(int? seconds)
    {
        // 槽 7:右一格、下一格各占一帧,第三帧按回车(和没有这个选项之前一样),没有任何日志
        var rig = new Rig(new OnlineAutoOptions(characterSlot: 7, selectSeconds: seconds), Roster(8));
        rig.ReachCharacterSelect();

        Assert.False(rig.PressedAt(T0));
        Assert.False(rig.PressedAt(T0 + 16));
        Assert.True(rig.PressedAt(T0 + 32));

        Assert.Equal(7, rig.Backend.LastSlot);
        Assert.Empty(rig.Logs);
    }

    // ------------------------------------------------------------------ 停留:光标本来就在目标上

    [Fact]
    public void The_enter_waits_for_the_dwell_from_the_first_frame_with_the_cursor_on_the_target_and_presses_nothing_meanwhile()
    {
        var rig = new Rig(Dwell(3), Entry(901, job: 0, level: 7));
        rig.ReachCharacterSelect();

        Assert.False(rig.PressedAt(T0));                          // 列表就绪、光标已在目标上:这一帧起算,不按
        Assert.Equal(new[] { Begin3 }, rig.Logs);
        Assert.Equal(new long[] { T0 }, rig.LogTimes);

        for (long t = T0 + 16; t < T0 + 3000; t += 16)
        {
            Assert.False(rig.PressedAt(t), "停留期间不该按回车:已停 " + (t - T0) + " 毫秒");
        }
        Assert.False(rig.PressedAt(T0 + 2999));                   // 差 1 毫秒
        Assert.Equal(new[] { Begin3 }, rig.Logs);                 // 停留期间日志不再多一行
        Assert.Equal(0, rig.Backend.SelectCalls);

        Assert.True(rig.PressedAt(T0 + 3000));                    // 恰好 3 秒

        Assert.Equal(new[] { Begin3, End }, rig.Logs);
        Assert.Equal(new long[] { T0, T0 + 3000 }, rig.LogTimes);
        Assert.Equal(new[] { 0, 0 }, rig.SelectCallsAtLog);       // begin 与 end 都写在回车之前
        Assert.Equal(1, rig.Backend.SelectCalls);
        Assert.Equal(0, rig.Backend.LastSlot);
    }

    [Theory]
    [InlineData(1, 1000, "DNF_ONLINE_AUTO selectdwell=begin sec=1")]
    [InlineData(2, 2000, "DNF_ONLINE_AUTO selectdwell=begin sec=2")]
    [InlineData(8, 8000, "DNF_ONLINE_AUTO selectdwell=begin sec=8")]
    [InlineData(60, 60000, "DNF_ONLINE_AUTO selectdwell=begin sec=60")]
    public void The_dwell_is_the_requested_whole_seconds_exactly(int seconds, long ms, string beginLine)
    {
        var rig = new Rig(Dwell(seconds), Entry(901, job: 0, level: 7));
        rig.ReachCharacterSelect();

        Assert.False(rig.PressedAt(T0));
        Assert.False(rig.PressedAt(T0 + ms - 1));                 // 差 1 毫秒不按
        Assert.Equal(new[] { beginLine }, rig.Logs);
        Assert.True(rig.PressedAt(T0 + ms));                      // 恰好到点就按

        Assert.Equal(new[] { beginLine, End }, rig.Logs);
        Assert.Equal(new long[] { T0, T0 + ms }, rig.LogTimes);
    }

    [Theory]
    [InlineData(3001)]
    [InlineData(3016)]
    [InlineData(120000)]
    public void A_frame_after_the_due_time_presses_at_once_and_does_not_wait_again(long afterMs)
    {
        var rig = new Rig(Dwell(3), Entry(901, job: 0, level: 7));
        rig.ReachCharacterSelect();
        Assert.False(rig.PressedAt(T0));

        Assert.True(rig.PressedAt(T0 + afterMs));                 // 帧间隔大于 1 毫秒时:到点之后的第一帧就按(已停留不少于 3 秒)

        Assert.Equal(new[] { Begin3, End }, rig.Logs);
        Assert.Equal(new long[] { T0, T0 + afterMs }, rig.LogTimes);
        Assert.Equal(new[] { 0, 0 }, rig.SelectCallsAtLog);
    }

    [Fact]
    public void A_first_frame_at_time_zero_still_starts_the_clock_and_later_frames_do_not_push_it_back()
    {
        // 起算点靠"还没起算"(-1)判断:到位那一帧恰好是 0 毫秒也算起算,后面的帧不能再把它往后推。
        var rig = new Rig(Dwell(3), Entry(901, job: 0, level: 7));
        rig.ReachCharacterSelect();

        Assert.False(rig.PressedAt(0));
        Assert.False(rig.PressedAt(1000));
        Assert.False(rig.PressedAt(2999));
        Assert.Equal(new[] { Begin3 }, rig.Logs);                 // 起算只写一次
        Assert.True(rig.PressedAt(3000));

        Assert.Equal(new[] { Begin3, End }, rig.Logs);
        Assert.Equal(new long[] { 0, 3000 }, rig.LogTimes);
    }

    // ------------------------------------------------------------------ 停留:光标要走

    [Fact]
    public void When_the_cursor_has_to_walk_the_dwell_counts_from_the_arrival_frame_not_from_the_list_ready_frame_nor_the_last_key()
    {
        var rig = new Rig(Dwell(3, slot: 7), Roster(8));
        rig.ReachCharacterSelect();

        Assert.False(rig.PressedAt(T0));                          // 列表就绪:向右一格
        Assert.False(rig.PressedAt(T0 + 16));                     // 向下一格(光标到了目标,但这一帧还在按方向键)
        Assert.Empty(rig.Logs);                                   // 走光标的帧里没有 begin
        Assert.False(rig.PressedAt(T0 + 32));                     // 到位的那一帧:起算
        Assert.Equal(new[] { Begin3 }, rig.Logs);
        Assert.Equal(new long[] { T0 + 32 }, rig.LogTimes);

        Assert.False(rig.PressedAt(T0 + 3000));                   // 从列表就绪那一帧算的话,这里就该按了
        Assert.False(rig.PressedAt(T0 + 3016));                   // 从最后一次方向键那一帧算的话,这里就该按了
        Assert.False(rig.PressedAt(T0 + 3031));                   // 差 1 毫秒
        Assert.Equal(new[] { Begin3 }, rig.Logs);
        Assert.True(rig.PressedAt(T0 + 3032));

        Assert.Equal(new[] { Begin3, End }, rig.Logs);
        Assert.Equal(new long[] { T0 + 32, T0 + 3032 }, rig.LogTimes);
        Assert.Equal(7, rig.Backend.LastSlot);                    // 回车按在了真正的目标上(驱动器记的光标位置与外壳的一致)
        Assert.Equal(1, rig.Backend.SelectCalls);
    }

    [Fact]
    public void A_single_key_step_also_counts_from_the_frame_after_the_key()
    {
        var rig = new Rig(Dwell(2, slot: 1), Roster(3));
        rig.ReachCharacterSelect();

        Assert.False(rig.PressedAt(T0));                          // 向右一格
        Assert.Empty(rig.Logs);
        Assert.False(rig.PressedAt(T0 + 16));                     // 到位:起算
        Assert.Equal(new[] { "DNF_ONLINE_AUTO selectdwell=begin sec=2" }, rig.Logs);

        Assert.False(rig.PressedAt(T0 + 16 + 1999));
        Assert.True(rig.PressedAt(T0 + 16 + 2000));

        Assert.Equal(new[] { "DNF_ONLINE_AUTO selectdwell=begin sec=2", End }, rig.Logs);
        Assert.Equal(1, rig.Backend.LastSlot);
    }

    // ------------------------------------------------------------------ 角色门先于停留

    [Fact]
    public void A_gate_rejection_finishes_in_the_first_frame_with_no_dwell_line_and_no_wait()
    {
        var rig = new Rig(new OnlineAutoOptions(maxLevel: 10, selectSeconds: 5), Entry(901, job: 0, level: 11));
        rig.ReachCharacterSelect();

        Assert.False(rig.PressedAt(T0));

        Assert.True(rig.Driver.Finished);
        Assert.True(rig.Driver.GateRejected);
        Assert.False(rig.Driver.Succeeded);
        Assert.Equal(3, rig.Driver.ExitCode);
        Assert.Equal(new[]
        {
            "DNF_ONLINE_AUTO gate=reject reason=level job=0 level=11",
            "DNF_ONLINE result=gate-reject stage=charselect elapsedMs=5000",
        }, rig.Logs);                                             // 没有 selectdwell 行:门拒绝不起算、不等
        Assert.Equal(0, rig.Backend.SelectCalls);

        rig.At(T0 + 5000);                                        // 过了停留时间之后也没有任何动作
        rig.At(T0 + 60000);
        Assert.Equal(2, rig.Logs.Count);
        Assert.Equal(0, rig.Backend.SelectCalls);
        Assert.Equal(OnlineShellStage.CharacterSelect, rig.Shell.Stage);
    }

    [Fact]
    public void A_gate_rejection_for_a_far_slot_comes_before_any_cursor_key_and_before_any_dwell()
    {
        // 槽 7 是职业 1(只许鬼剑士时不合格):门在走光标之前判定,第一帧就拒绝
        OnlineCharacterEntry[] roster = Roster(7).Append(Entry(908, job: 1, level: 5)).ToArray();
        var rig = new Rig(new OnlineAutoOptions(characterSlot: 7, requireSlayer: true, selectSeconds: 5), roster);
        rig.ReachCharacterSelect();

        Assert.False(rig.PressedAt(T0));

        Assert.True(rig.Driver.GateRejected);
        Assert.Equal(new[]
        {
            "DNF_ONLINE_AUTO gate=reject reason=job job=1 level=5",
            "DNF_ONLINE result=gate-reject stage=charselect elapsedMs=5000",
        }, rig.Logs);
        Assert.Equal(0, rig.Backend.SelectCalls);
    }

    [Fact]
    public void A_character_that_passes_the_gate_dwells_and_the_gate_adds_no_line_of_its_own()
    {
        var rig = new Rig(new OnlineAutoOptions(maxLevel: 10, requireSlayer: true, selectSeconds: 3), Entry(901, job: 0, level: 10));
        rig.ReachCharacterSelect();

        Assert.False(rig.PressedAt(T0));
        Assert.False(rig.PressedAt(T0 + 2999));
        Assert.Equal(new[] { Begin3 }, rig.Logs);
        Assert.True(rig.PressedAt(T0 + 3000));

        Assert.Equal(new[] { Begin3, End }, rig.Logs);
        Assert.False(rig.Driver.GateRejected);
        Assert.Equal(0, rig.Backend.LastSlot);
    }

    // ------------------------------------------------------------------ 外壳忙

    [Fact]
    public void A_busy_flow_in_the_middle_of_the_dwell_does_not_restart_the_clock()
    {
        var pending = new TaskCompletionSource<OnlineCharacterManageOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var rig = Rig.Managed(Dwell(3), "HeroA", "HeroB");
        rig.Backend.OnDeleteCharacter = (slot, name, ct) => pending.Task;
        rig.ReachCharacterSelect();

        Assert.False(rig.PressedAt(T0));                          // 起算
        Assert.Equal(new[] { Begin3 }, rig.Logs);

        // 玩家点"删除"、输入准确的名字、回车提交:删除请求挂住,外壳忙
        rig.OpenDeleteConfirmation("HeroA", T0 + 100);
        rig.SubmitDelete(T0 + 200);
        Assert.Equal(1, rig.Backend.DeleteCalls);
        Assert.True(rig.Shell.Busy);

        Assert.False(rig.PressedAt(T0 + 500));                    // 忙:驱动器什么都不做
        Assert.False(rig.PressedAt(T0 + 1500));
        Assert.True(rig.Shell.Busy);
        Assert.Equal(new[] { Begin3 }, rig.Logs);

        // Esc 取消在途请求、再按一次 Esc 关面板:外壳不忙了
        rig.CancelAndClosePanel(T0 + 1800);
        Assert.False(rig.Shell.Busy);
        Assert.False(rig.Shell.HasCharacterModalOpen);

        Assert.False(rig.PressedAt(T0 + 2000));
        Assert.False(rig.PressedAt(T0 + 2999));                  // 要是忙过一次就重新起算,到点就会晚
        Assert.True(rig.PressedAt(T0 + 3000));                    // 计时起点没动:仍然是 T0 + 3000

        Assert.Equal(new[] { Begin3, End }, rig.Logs);
        Assert.Equal(new long[] { T0, T0 + 3000 }, rig.LogTimes);
        Assert.Equal(1, rig.Backend.SelectCalls);
        Assert.Equal(0, rig.Backend.LastSlot);
    }

    [Fact]
    public void A_flow_that_is_busy_when_the_dwell_falls_due_gets_its_enter_in_the_first_idle_frame_without_a_second_wait()
    {
        var pending = new TaskCompletionSource<OnlineCharacterManageOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var rig = Rig.Managed(Dwell(3), "HeroA", "HeroB");
        rig.Backend.OnDeleteCharacter = (slot, name, ct) => pending.Task;
        rig.ReachCharacterSelect();
        Assert.False(rig.PressedAt(T0));
        rig.OpenDeleteConfirmation("HeroA", T0 + 100);
        rig.SubmitDelete(T0 + 200);
        Assert.True(rig.Shell.Busy);

        Assert.False(rig.PressedAt(T0 + 3000));                   // 到点了,但外壳忙:不按,也不写 end
        Assert.False(rig.PressedAt(T0 + 3500));
        Assert.Equal(new[] { Begin3 }, rig.Logs);

        rig.CancelAndClosePanel(T0 + 3600);
        Assert.False(rig.Shell.Busy);
        Assert.False(rig.Shell.HasCharacterModalOpen);
        Assert.Equal(0, rig.Backend.SelectCalls);

        Assert.True(rig.PressedAt(T0 + 4000));                    // 闲下来的第一帧就按:停留早就够了,不再等一轮

        Assert.Equal(new[] { Begin3, End }, rig.Logs);
        Assert.Equal(new long[] { T0, T0 + 4000 }, rig.LogTimes);
        Assert.Equal(1, rig.Backend.SelectCalls);
    }

    [Fact]
    public void A_flow_that_is_busy_before_the_cursor_is_on_the_target_starts_the_clock_in_the_first_idle_frame()
    {
        var pending = new TaskCompletionSource<OnlineCharacterManageOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var rig = Rig.Managed(Dwell(3), "HeroA", "HeroB");
        rig.Backend.OnDeleteCharacter = (slot, name, ct) => pending.Task;
        rig.ReachCharacterSelect();
        rig.OpenDeleteConfirmation("HeroA", 100);                 // 驱动器还一次都没看过选角页,外壳就忙了
        rig.SubmitDelete(200);
        Assert.True(rig.Shell.Busy);

        Assert.False(rig.PressedAt(T0));                          // 忙:列表还没"就绪",不起算、不写 begin
        Assert.False(rig.PressedAt(T0 + 1000));
        Assert.Empty(rig.Logs);

        rig.CancelAndClosePanel(T0 + 1500);
        Assert.False(rig.PressedAt(T0 + 2000));                   // 第一个闲的帧:起算
        Assert.Equal(new[] { Begin3 }, rig.Logs);
        Assert.Equal(new long[] { T0 + 2000 }, rig.LogTimes);

        Assert.False(rig.PressedAt(T0 + 2000 + 2999));
        Assert.True(rig.PressedAt(T0 + 2000 + 3000));
        Assert.Equal(new[] { Begin3, End }, rig.Logs);
    }

    [Fact]
    public void A_page_rebuild_in_the_middle_of_the_dwell_resets_the_cursor_model_but_not_the_clock()
    {
        // 停留中玩家删掉了第 0 个角色:外壳用刷新后的名册重建选角页(阶段序号变了),驱动器把它的光标模型归零(目标槽 0 仍然存在,光标本来就在 0)。
        // 计时起点只记第一次到位的时刻:重建不重置它,到点照按,begin 不重写。
        var rig = Rig.Managed(Dwell(3), "HeroA", "HeroB");
        rig.ReachCharacterSelect();
        Assert.False(rig.PressedAt(T0));
        Assert.Equal(new[] { Begin3 }, rig.Logs);
        int serialBefore = rig.Shell.StageSerial;

        rig.OpenDeleteConfirmation("HeroA", T0 + 100);
        rig.SubmitDelete(T0 + 200);
        rig.Shell.Poll(T0 + 216);                                 // 假后端立刻成功:外壳收下刷新后的名册、重建选角页
        Assert.NotEqual(serialBefore, rig.Shell.StageSerial);
        Assert.Single(rig.Shell.Characters.Entries);
        Assert.False(rig.Shell.Busy);
        Assert.False(rig.Shell.HasCharacterModalOpen);

        Assert.False(rig.PressedAt(T0 + 1000));
        Assert.False(rig.PressedAt(T0 + 2999));
        Assert.Equal(new[] { Begin3 }, rig.Logs);                 // 重建之后没有第二个 begin
        Assert.True(rig.PressedAt(T0 + 3000));

        Assert.Equal(new[] { Begin3, End }, rig.Logs);
        Assert.Equal(new long[] { T0, T0 + 3000 }, rig.LogTimes);
        Assert.Equal(0, rig.Backend.LastSlot);
        Assert.Equal(1, rig.Backend.SelectCalls);
    }

    // ------------------------------------------------------------------ 只按一次

    [Fact]
    public void After_the_enter_the_driver_never_presses_again_and_never_writes_the_end_line_twice()
    {
        // 玩家先打开了删除确认面板(名字已输入;删除请求立刻以失败收场:面板保持打开、外壳不忙)。
        // 驱动器那一次回车落在面板上(提交了一次删除)——此后不论过多久、跑多少帧,都不再按、end 也不再写。
        var rig = Rig.Managed(Dwell(2), "HeroA", "HeroB");
        rig.Backend.OnDeleteCharacter = (slot, name, ct) =>
            Task.FromResult(OnlineCharacterManageOutcome.Fail(OnlineCharacterManageStatus.DatabaseOrUnknownError, 0x02));
        rig.ReachCharacterSelect();
        rig.OpenDeleteConfirmation("HeroA", 100);

        Assert.False(rig.PressedAt(T0));
        Assert.Equal(new[] { "DNF_ONLINE_AUTO selectdwell=begin sec=2" }, rig.Logs);
        rig.At(T0 + 1999);
        Assert.Equal(0, rig.Backend.DeleteCalls);

        rig.At(T0 + 2000);                                        // 到点:驱动器按回车(落在面板上)
        rig.At(T0 + 2016);                                        // 外壳的下一次 Poll 把这次提交发出去
        Assert.Equal(1, rig.Backend.DeleteCalls);
        for (int i = 2; i <= 40; i++)
        {
            rig.At(T0 + 2000 + i * 16);
        }
        rig.At(T0 + 90000);

        Assert.Equal(1, rig.Backend.DeleteCalls);                 // 没有第二次回车
        Assert.Equal(0, rig.Backend.SelectCalls);
        Assert.Equal(new[] { "DNF_ONLINE_AUTO selectdwell=begin sec=2", End }, rig.Logs);
        Assert.Equal(new long[] { T0, T0 + 2000 }, rig.LogTimes);
        Assert.True(rig.Shell.HasCharacterModalOpen);
        Assert.False(rig.Driver.Finished);
    }

    // ------------------------------------------------------------------ 收场之后不再动

    [Fact]
    public void A_disconnect_in_the_middle_of_the_dwell_fails_the_run_and_nothing_more_happens_afterwards()
    {
        var rig = new Rig(Dwell(3), Entry(901, job: 0, level: 7));
        rig.ReachCharacterSelect();
        Assert.False(rig.PressedAt(T0));
        Assert.False(rig.PressedAt(T0 + 1000));

        rig.Backend.RaiseDisconnected();
        Assert.False(rig.PressedAt(T0 + 1100));                   // 外壳回到登录页并带着"掉线"提示:驱动器按失败收场

        Assert.True(rig.Driver.Finished);
        Assert.False(rig.Driver.Succeeded);
        Assert.Equal(1, rig.Driver.ExitCode);
        Assert.Equal("login", rig.Driver.Stage);
        Assert.Equal(OnlineShellStage.Login, rig.Shell.Stage);
        Assert.Equal(new[] { Begin3, "DNF_ONLINE result=fail stage=login elapsedMs=6100" }, rig.Logs);   // 没有 end 行

        rig.At(T0 + 3000);                                        // 过了停留时间、再过很久:没有任何动作
        rig.At(T0 + 90000);
        Assert.Equal(2, rig.Logs.Count);
        Assert.Equal(0, rig.Backend.SelectCalls);
        Assert.Equal("DNF_ONLINE result=fail stage=login elapsedMs=6100", rig.Driver.ResultLine);
    }

    // ------------------------------------------------------------------ 日志形态

    [Fact]
    public void Without_a_log_sink_the_dwell_works_the_same_and_throws_nothing()
    {
        var rig = Rig.WithoutLogSink(Dwell(3), Entry(901, job: 0, level: 7));
        rig.ReachCharacterSelect();

        Assert.False(rig.PressedAt(T0));
        Assert.False(rig.PressedAt(T0 + 2999));
        Assert.True(rig.PressedAt(T0 + 3000));

        Assert.Empty(rig.Logs);
        Assert.Equal(0, rig.Backend.LastSlot);
        Assert.Equal(1, rig.Backend.SelectCalls);
    }

    [Fact]
    public void The_dwell_lines_carry_only_enum_words_and_integers()
    {
        var rig = new Rig(Dwell(8), Entry(901, job: 0, level: 7));
        rig.ReachCharacterSelect();
        rig.PressedAt(T0);
        rig.PressedAt(T0 + 8000);

        Assert.Equal(new[] { "DNF_ONLINE_AUTO selectdwell=begin sec=8", "DNF_ONLINE_AUTO selectdwell=end" }, rig.Logs);
        foreach (string line in rig.Logs)
        {
            Assert.Matches("^DNF_ONLINE_AUTO selectdwell=(begin sec=[0-9]{1,2}|end)$", line);
        }
    }

    // ------------------------------------------------------------------ 超时核对:停留不被任何超时误判,也不挪动别的时钟

    [Fact]
    public void An_idle_character_select_page_for_the_longest_dwell_trips_no_shell_or_driver_timeout()
    {
        var rig = new Rig(Dwell(60), Entry(901, job: 0, level: 7));
        rig.ReachCharacterSelect();

        for (long t = T0; t < T0 + 60000; t += 500)               // 外壳与驱动器的时钟一起走满 60 秒,每半秒一帧
        {
            rig.At(t);
            Assert.False(rig.Driver.Finished, "t=" + (t - T0) + ":" + rig.Driver.ResultLine);
            Assert.Equal(OnlineShellStage.CharacterSelect, rig.Shell.Stage);
            Assert.Null(rig.Shell.Notice);
            Assert.False(rig.Shell.Busy);
            Assert.Equal(0, rig.Backend.SelectCalls);
        }
        Assert.False(rig.PressedAt(T0 + 59999));

        Assert.True(rig.PressedAt(T0 + 60000));
        Assert.Equal(new[] { "DNF_ONLINE_AUTO selectdwell=begin sec=60", End }, rig.Logs);
    }

    [Fact]
    public void With_the_town_only_stay_and_the_reselect_the_dwell_applies_to_the_first_visit_only()
    {
        var options = new OnlineAutoOptions(townOnly: true, townSeconds: 2, townReselect: true, selectSeconds: 5);
        var rig = new Rig(options, Entry(901, job: 0, level: 7));
        rig.ReachCharacterSelect();

        Assert.False(rig.PressedAt(T0));
        Assert.False(rig.PressedAt(T0 + 4999));
        Assert.True(rig.PressedAt(T0 + 5000));

        for (int i = 0; i < 600 && !rig.Driver.Finished; i++)
        {
            rig.Tick();                                           // 进游戏、城镇停留 2 秒、回选角、成功收场
        }

        Assert.True(rig.Driver.Succeeded);
        Assert.Equal(OnlineShellStage.CharacterSelect, rig.Shell.Stage);   // 第二次进选角:没有停留、也没有再按回车
        Assert.Equal(1, rig.ReselectPumps);
        Assert.Equal(1, rig.Backend.SelectCalls);
        Assert.Equal(3, rig.Logs.Count);
        Assert.Equal("DNF_ONLINE_AUTO selectdwell=begin sec=5", rig.Logs[0]);
        Assert.Equal(End, rig.Logs[1]);
        Assert.Equal(rig.Driver.ResultLine, rig.Logs[2]);
        Assert.Matches("^DNF_ONLINE result=ok stage=done elapsedMs=[0-9]+$", rig.Driver.ResultLine);
    }

    [Fact]
    public void A_full_sixty_second_dwell_leaves_the_town_stay_and_the_reselect_wait_limit_exactly_where_they_were()
    {
        var options = new OnlineAutoOptions(townOnly: true, townSeconds: 2, townReselect: true, selectSeconds: 60);
        var rig = new Rig(options, Entry(901, job: 0, level: 7)) { HostPumpsReselect = false };   // 宿主不替游戏流程回选角:回选角永远等不到
        rig.ReachCharacterSelect();

        Assert.False(rig.PressedAt(T0));
        Assert.False(rig.PressedAt(T0 + 59999));
        Assert.True(rig.PressedAt(T0 + 60000));

        for (int i = 0; i < 400 && rig.Game == null && !rig.Driver.Finished; i++)
        {
            rig.Tick();
        }
        Assert.NotNull(rig.Game);
        long townStart = rig.Now;                                 // 第一帧城镇:城镇停留从这里起算,不从进程开始、也不含 60 秒停留

        rig.At(townStart + 1999);
        Assert.False(rig.Driver.Finished);
        Assert.Equal(GameStage.Town, rig.Game.Stage);
        rig.At(townStart + 2000);
        Assert.Equal(GameStage.CharacterSelect, rig.Game.Stage); // 停留到点,请求了回选角
        long requestedAt = rig.Now;

        rig.At(requestedAt + OnlineAutoDriver.ReselectWaitMs - 1);
        Assert.False(rig.Driver.Finished);
        rig.At(requestedAt + OnlineAutoDriver.ReselectWaitMs);

        Assert.True(rig.Driver.Finished);
        Assert.False(rig.Driver.Succeeded);
        Assert.Equal("reselect", rig.Driver.Stage);
        Assert.Equal("DNF_ONLINE result=fail stage=reselect elapsedMs=" + (requestedAt + 30000), rig.Driver.ResultLine);
        Assert.Equal(3, rig.Logs.Count);
        Assert.Equal("DNF_ONLINE_AUTO selectdwell=begin sec=60", rig.Logs[0]);
        Assert.Equal(End, rig.Logs[1]);
        Assert.Equal(rig.Driver.ResultLine, rig.Logs[2]);
    }
}
