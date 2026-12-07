using Dnf.Data;
using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 G-1 第 5 步:战斗会话按职业档案战斗的生产路径(<see cref="RoomCombatSession.Create"/> 的 <c>combatJob</c>、<see cref="HostedRoomCombat.CreateJobSession"/>、
/// <see cref="DemoCombat.CreateJobSession"/>)。数据全是 <see cref="GunnerShapedFixture"/> 的合成数据,角色脚本路径、职业标签、装备根目录都是运行时从职业档案里取的
/// (测试源码里没有真实路径与职业名,职业只用编号);期望值是手算的字面数:第 0 段普攻 100 + 100 + 放行值 150 = 350 毫秒、第 1 段 100 + 200 + 50 × 4 + 150 = 650 毫秒,
/// 两段攻击信息的击退像素 70 与 120。
/// 钉住的事:给了职业号才走新路径(没给就是 -1,与以前一字不变);新路径读这个职业的角色脚本、两段普攻、身体动画的攻击框命中并击倒、没有武器、不换鬼剑士的演示武器、
/// 缺项语音静音、技能表按这个职业排;没有档案的职业号被拒绝。
/// </summary>
public sealed class JobCombatSessionTests
{
    private static readonly int[] Gunners = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };

    /// <summary>角色脚本、职业标签与装备根目录取自职业档案的合成数据;<paramref name="alsoJobs"/> 里的职业号也登记到这份角色脚本上(造"没有档案的默认路径"对照会话用)。</summary>
    private static GunnerShapedFixture FixtureFor(int job, string demoWeaponPath = null, params int[] alsoJobs)
    {
        JobCombatProfile p = JobCombatProfile.For(job);
        var jobs = new List<int> { job };
        jobs.AddRange(alsoJobs);
        return new GunnerShapedFixture(p.ChrPath, p.JobTag, p.EquipRoot, false, demoWeaponPath, jobs.ToArray());
    }

    private static RoomMap EmptyMap()
    {
        var tiles = new List<TileFile>();
        for (int i = 0; i < 5; i++)
        {
            tiles.Add(new TileFile("t" + i, new List<KeyValuePair<string, int>>(), 80, new byte[14 * 6]));
        }
        return new RoomMap("map/test/job-session.map", "[normal]", tiles, 50, 80, 120, new List<RoomBackground>(), new List<MapAnimation>(),
            new List<int[]> { null, null, null, null }, null);
    }

    private static Func<RoomMap, IReadOnlyList<RoomMonsterSpawn>> PlanAt(params int[] xs)
    {
        RoomMonsterSpawn[] plan = xs.Select(x => HostedRoomFixture.Spawn(GunnerShapedFixture.MonsterCode, x)).ToArray();
        return map => plan;
    }

    /// <summary>走职业档案的生产路径(宿主拼房间的那条):主角站在 (300, 100) 朝右,主角没有生命值(怪物打不到他)。</summary>
    private static RoomCombatSession CreateJob(GunnerShapedFixture fx, int job, int[] monsterXs, HeroProgress progress = null)
    {
        RoomCombatSession s = HostedRoomCombat.CreateJobSession(fx.Assets, EmptyMap(), new List<RoomGate>(), 300, 100, false, 1, false, progress, PlanAt(monsterXs), job);
        Assert.NotNull(s);
        return s;
    }

    /// <summary>没有档案的默认路径(与鬼剑士同一条造法),用同一份合成数据当对照;数据里要登记了职业 0。</summary>
    private static RoomCombatSession CreateDefault(GunnerShapedFixture fx, int[] monsterXs, HeroProgress progress = null)
    {
        RoomSession room = DemoRoom.CreateRoom(fx.Assets, EmptyMap(), new List<RoomGate>(), fx.CreateOutfit(), 300, 100, false, fx.ChrPath, null);
        return HostedRoomCombat.CreateSession(fx.Assets, room, 1, false, progress, PlanAt(monsterXs));
    }

    private static void Run(RoomCombatSession s, int ms, params int[] pressAt)
    {
        for (int t = 0; t < ms; t += 10)
        {
            s.Update(10, 0, 0, Array.IndexOf(pressAt, t) >= 0);
        }
    }

    private static string[] KeysOf(IEnumerable<SoundCue> cues) => cues.Select(c => c.Kind + ":" + c.Key).ToArray();

    // ------------------------------------------------------------------ 新路径用这个职业的角色脚本

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void The_job_session_reads_the_job_script_with_two_stages_policy_and_no_weapon(int job)
    {
        using var fx = FixtureFor(job);
        JobCombatProfile profile = JobCombatProfile.For(job);

        RoomCombatSession s = CreateJob(fx, job, new[] { 360 });

        Assert.Equal(job, s.CombatJob);
        Assert.Equal(job, s.Character.Job);
        Assert.Equal(job, s.Skills.Job);
        Assert.Equal(2, s.Hero.AttackCount);                                       // 合成角色脚本的 [attack motion] 有两项
        Assert.Equal(2, s.Strikes.Count);
        Assert.All(s.Strikes, k => Assert.True(k.KnockDown));
        Assert.Equal(new[] { GunnerShapedFixture.Attack1PushAside, GunnerShapedFixture.Attack2PushAside }, s.Strikes.Select(k => k.PushAside).ToArray());
        Assert.Same(profile.HoldFramePolicy, s.Hero.HoldFramePolicy);
        Assert.Equal(new double[] { 350, 650 }, new[] { s.Hero.AttackDurationMs(0), s.Hero.AttackDurationMs(1) });
        Assert.Null(HeroLook.WeaponPathOf(s.Hero.Outfit));
        Assert.True(s.Hero.BattleStance);
        Assert.Single(s.Monsters);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void The_body_animation_attack_box_hits_once_and_knocks_the_monster_down_through_the_production_path(int job)
    {
        // 主角 (300, 100) 朝右:第 0 段攻击框(基础动画最后一帧)世界 x ∈ [320, 380]、y ∈ [90, 110];怪物 (360, 100) 受击框 x ∈ [330, 370]
        using var fx = FixtureFor(job);
        RoomCombatSession s = CreateJob(fx, job, new[] { 360 });
        MonsterActor m = s.Monsters[0];
        int hpBefore = m.Hp;
        bool knockedAtHit = false;
        for (int t = 0; t < 600; t += 10)
        {
            s.Update(10, 0, 0, t == 0);
            if (s.Hits > 0 && !knockedAtHit)
            {
                knockedAtHit = m.IsKnockedDown;
            }
        }

        Assert.Equal(1, s.Hits);                                                   // 同一击只算一次,无论那一帧停多久
        Assert.True(m.Hp < hpBefore);
        Assert.True(knockedAtHit);
        Assert.False(s.Hero.IsAttacking);                                          // 600 毫秒时一击早已放完(350)
    }

    [Fact]
    public void The_second_stage_is_chained_by_a_second_press_and_reaches_the_farther_monster()
    {
        // 怪物甲 (360, 100) 两段都够得着;乙 (420, 100)(受击框 x ∈ [390, 430])只有第 1 段的宽框(x ∈ [320, 460])够得着
        using var fx = FixtureFor(JobCombatProfile.GunnerJob);
        RoomCombatSession s = CreateJob(fx, JobCombatProfile.GunnerJob, new[] { 360, 420 });

        Run(s, 1200, 0, 100);                                                      // 起手后 100 毫秒再按一次:排队第 1 段

        MonsterActor a = s.Monsters[0], b = s.Monsters[1];
        Assert.True(a.Hp < a.HpMax || !a.IsAlive);
        Assert.True(b.Hp < b.HpMax || !b.IsAlive, "乙应当被第 1 段的宽框打到");
        Assert.True(s.Hits >= 2);
        Assert.False(s.Hero.IsAttacking);                                          // 350 + 650 = 1000 毫秒放完
    }

    // ------------------------------------------------------------------ 按地图路径造房间

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void DemoCombat_CreateJobSession_builds_the_map_room_with_the_job_hero_and_hits_the_map_monster(int job)
    {
        using var fx = FixtureFor(job);
        JobCombatProfile profile = JobCombatProfile.For(job);

        RoomCombatSession s = DemoCombat.CreateJobSession(fx.Assets, GunnerShapedFixture.RoomMapPath, job, heroVitals: false);

        Assert.NotNull(s);
        Assert.Equal(job, s.CombatJob);
        Assert.Equal(2, s.Hero.AttackCount);
        Assert.Same(profile.HoldFramePolicy, s.Hero.HoldFramePolicy);
        Assert.Null(HeroLook.WeaponPathOf(s.Hero.Outfit));
        MonsterActor m = Assert.Single(s.Monsters);
        Assert.Equal((GunnerShapedFixture.MapMonsterX, GunnerShapedFixture.MapMonsterY), ((int)m.X, (int)m.Y));
        Assert.Equal((330, GunnerShapedFixture.MapMonsterY), ((int)s.Hero.X, (int)s.Hero.Y));      // 出生在出生区中心
        bool knockedAtHit = false;
        for (int t = 0; t < 600; t += 10)                                          // 攻击框 x ∈ [350, 410],够得着 (360, 60) 的怪物
        {
            s.Update(10, 0, 0, t == 0);
            if (s.Hits > 0 && !knockedAtHit)
            {
                knockedAtHit = m.IsKnockedDown;
            }
        }
        Assert.Equal(1, s.Hits);
        Assert.True(knockedAtHit);
    }

    [Fact]
    public void A_job_whose_base_look_cannot_be_read_gives_null_so_the_host_can_fall_back_to_the_old_path()
    {
        // 数据只有职业 2 的角色脚本与外观;职业 5 的角色脚本与外观目录在这份数据里没有
        using var fx = FixtureFor(JobCombatProfile.GunnerJob);

        Assert.NotNull(JobCombatProfile.For(JobCombatProfile.GunnerJob).CreateBaseOutfit(fx.Assets));
        Assert.Null(JobCombatProfile.For(JobCombatProfile.FemaleGunnerJob).CreateBaseOutfit(fx.Assets));
        Assert.Null(DemoCombat.CreateJobSession(fx.Assets, GunnerShapedFixture.RoomMapPath, JobCombatProfile.FemaleGunnerJob));
        Assert.Null(HostedRoomCombat.CreateJobSession(fx.Assets, EmptyMap(), new List<RoomGate>(), 300, 100, false, 1, false, null, null,
            JobCombatProfile.FemaleGunnerJob));
        Assert.Throws<ArgumentNullException>(() => JobCombatProfile.For(JobCombatProfile.GunnerJob).CreateBaseOutfit(null));
    }

    // ------------------------------------------------------------------ 造房函数把参数原样交给下一层:主角有没有生命、等级进度、朝向、出口

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void DemoCombat_CreateJobSession_hands_the_vitals_flag_and_the_progress_on(int job)
    {
        using var fx = FixtureFor(job);
        HeroProgress progress = ExpTests.Progress();

        RoomCombatSession bare = DemoCombat.CreateJobSession(fx.Assets, GunnerShapedFixture.RoomMapPath, job, heroVitals: false);
        RoomCombatSession full = DemoCombat.CreateJobSession(fx.Assets, GunnerShapedFixture.RoomMapPath, job, 1, true, progress);

        Assert.Null(bare.Vitals);                                                  // 主角没有生命值:怪物打不到他
        Assert.Null(bare.Progress);
        Assert.NotNull(full.Vitals);
        Assert.Same(progress, full.Progress);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void HostedRoomCombat_CreateJobSession_hands_facing_exits_vitals_and_progress_on(int job)
    {
        using var fx = FixtureFor(job);
        HeroProgress progress = ExpTests.Progress();
        var gate = new RoomGate(fx.Assets, new GateObject(900, "synthetic/gate", "[normal]", new List<GatePart>(), null), GateSide.Right, 1096, 100);

        RoomCombatSession full = HostedRoomCombat.CreateJobSession(
            fx.Assets, EmptyMap(), new List<RoomGate> { gate }, 300, 100, true, 1, true, progress, PlanAt(), job);
        RoomCombatSession bare = HostedRoomCombat.CreateJobSession(
            fx.Assets, EmptyMap(), new List<RoomGate>(), 300, 100, false, 1, false, null, PlanAt(), job);

        Assert.True(full.Hero.FacingLeft);
        Assert.Same(gate, Assert.Single(full.Room.Content.Gates));                  // 宿主给的出口原样摆进房间(没有出口主角走不出去)
        Assert.NotNull(full.Vitals);
        Assert.Same(progress, full.Progress);

        Assert.False(bare.Hero.FacingLeft);
        Assert.Empty(bare.Room.Content.Gates);
        Assert.Null(bare.Vitals);
        Assert.Null(bare.Progress);
    }

    // ------------------------------------------------------------------ 没有档案:一字不变

    [Fact]
    public void Without_a_job_the_session_is_the_old_path_and_reports_no_combat_job()
    {
        using var fx = FixtureFor(JobCombatProfile.GunnerJob, null, EquipRules.SwordmanJob);

        RoomCombatSession s = CreateDefault(fx, new[] { 360 });

        Assert.Equal(JobCombatGate.None, s.CombatJob);
        Assert.Equal(-1, s.CombatJob);
        Assert.Equal(EquipRules.SwordmanJob, s.Skills.Job);
        Assert.Null(s.Hero.HoldFramePolicy);
    }

    [Fact]
    public void A_job_zero_profile_session_behaves_exactly_like_the_default_one_on_the_same_data()
    {
        // 职业 0 的档案是"鬼剑士的值逐项字面相等"的对照:换上它,角色脚本、技能表、语音与每一步的状态都不应有任何差别
        using var fx = FixtureFor(JobCombatProfile.GunnerJob, null, EquipRules.SwordmanJob);
        RoomCombatSession plain = CreateDefault(fx, new[] { 360, 420 });
        RoomSession zeroRoom = DemoRoom.CreateRoom(fx.Assets, EmptyMap(), new List<RoomGate>(), fx.CreateOutfit(), 300, 100, false, fx.ChrPath, null);
        RoomCombatSession zero = RoomCombatSession.Create(fx.Assets, zeroRoom, 1, false, null, spawnPlan: PlanAt(360, 420), combatJob: EquipRules.SwordmanJob);
        Assert.Equal(EquipRules.SwordmanJob, zero.CombatJob);
        Assert.Equal(JobCombatGate.None, plain.CombatJob);

        Assert.Equal(plain.Skills.Slots.Select(k => k.SkillId).ToArray(), zero.Skills.Slots.Select(k => k.SkillId).ToArray());
        Assert.Equal(plain.Skills.Job, zero.Skills.Job);
        Assert.Equal(plain.Strikes.Count, zero.Strikes.Count);
        Assert.Equal(plain.Character.Job, zero.Character.Job);

        var plainCues = new List<SoundCue>();
        var zeroCues = new List<SoundCue>();
        for (int t = 0; t < 3000; t += 10)
        {
            bool jump = t == 0;                                                      // 先起跳,在空中按攻击(空中攻击);落地后再在地面按一次(这一份数据没有策略,地面这一击会锁住)
            bool press = t == 200 || t == 2000;
            plain.Update(10, 0, 0, press, jump);
            zero.Update(10, 0, 0, press, jump);
            plain.DrainSounds(plainCues);
            zero.DrainSounds(zeroCues);
            Assert.Equal(
                (plain.Hero.X, plain.Hero.Y, plain.Hero.Motion, plain.Hero.CurrentFrame, plain.Hits, plain.Kills, plain.Monsters[0].Hp, plain.Monsters[1].Hp),
                (zero.Hero.X, zero.Hero.Y, zero.Hero.Motion, zero.Hero.CurrentFrame, zero.Hits, zero.Kills, zero.Monsters[0].Hp, zero.Monsters[1].Hp));
        }
        Assert.Equal(KeysOf(plainCues), KeysOf(zeroCues));
        Assert.Contains(plainCues, c => c.Key == SwordmanVoice.Jump);                // 这条轨迹确实跳过、空中攻击过、地面打过(不是空转)
        Assert.Contains(plainCues, c => c.Key == SwordmanVoice.JumpAttack);
        Assert.Contains(plainCues, c => c.Key == SwordmanVoice.Attack);
        Assert.True(plain.Hits >= 1);
    }

    [Fact]
    public void A_job_without_a_combat_profile_is_rejected_by_every_entry_point()
    {
        using var fx = FixtureFor(JobCombatProfile.GunnerJob, null, 1, 99);
        RoomSession room = DemoRoom.CreateRoom(fx.Assets, EmptyMap(), new List<RoomGate>(), fx.CreateOutfit(), 300, 100, false, fx.ChrPath, null);

        foreach (int bad in new[] { 1, 3, 10, 99, -2 })
        {
            // 异常里带着出错的参数名与出错的职业号(调用方据此知道是哪个参数、哪个值)
            var viaCreate = Assert.Throws<ArgumentOutOfRangeException>(() => RoomCombatSession.Create(fx.Assets, room, combatJob: bad));
            var viaDemo = Assert.Throws<ArgumentOutOfRangeException>(() => DemoCombat.CreateJobSession(fx.Assets, GunnerShapedFixture.RoomMapPath, bad));
            var viaHosted = Assert.Throws<ArgumentOutOfRangeException>(() =>
                HostedRoomCombat.CreateJobSession(fx.Assets, EmptyMap(), new List<RoomGate>(), 300, 100, false, 1, false, null, null, bad));
            foreach (ArgumentOutOfRangeException e in new[] { viaCreate, viaDemo, viaHosted })
            {
                Assert.Equal("combatJob", e.ParamName);
                Assert.Equal(bad, e.ActualValue);
            }
        }
    }

    // ------------------------------------------------------------------ 声音:缺项静音,不借用鬼剑士的

    [Fact]
    public void A_gunner_swing_and_jump_use_the_gunner_table_and_the_missing_voices_are_silent_while_the_default_path_keeps_the_swordman_ones()
    {
        using var fx = FixtureFor(JobCombatProfile.GunnerJob, null, EquipRules.SwordmanJob);

        RoomCombatSession gunner = CreateJob(fx, JobCombatProfile.GunnerJob, new[] { 360 });
        var cues = new List<SoundCue>();
        gunner.DrainSounds(cues);
        cues.Clear();
        gunner.Update(10, 0, 0, true);                                              // 普攻起手:攻击喊声与武器挥动声都是缺项
        gunner.DrainSounds(cues);
        Assert.True(gunner.Hero.IsAttacking);
        Assert.DoesNotContain(cues, c => c.Kind == SoundCueKind.Voice);
        Assert.DoesNotContain(cues, c => c.Key == SwordmanVoice.Attack);

        RoomCombatSession jumper = CreateJob(fx, JobCombatProfile.GunnerJob, new int[0]);
        jumper.DrainSounds(cues);
        cues.Clear();
        jumper.Update(10, 0, 0, false, true);                                       // 起跳:起跳声是通用音效,跳跃喊声是缺项
        jumper.DrainSounds(cues);
        Assert.Equal(new[] { "Effect:" + SwordmanVoice.JumpStart }, KeysOf(cues));

        // 对照:没有档案的默认路径,同一份数据、同样的操作,放的是鬼剑士的语音
        RoomCombatSession plain = CreateDefault(fx, new[] { 360 });
        cues.Clear();
        plain.DrainSounds(cues);
        cues.Clear();
        plain.Update(10, 0, 0, true);
        plain.DrainSounds(cues);
        Assert.Contains("Voice:" + SwordmanVoice.Attack, KeysOf(cues));
        RoomCombatSession plainJumper = CreateDefault(fx, new int[0]);
        plainJumper.DrainSounds(cues);
        cues.Clear();
        plainJumper.Update(10, 0, 0, false, true);
        plainJumper.DrainSounds(cues);
        Assert.Equal(new[] { "Effect:" + SwordmanVoice.JumpStart, "Voice:" + SwordmanVoice.Jump }, KeysOf(cues));
    }

    [Fact]
    public void A_gunner_jump_attack_is_animation_only_and_its_voice_is_silent()
    {
        // 空中攻击:合成数据里它的动画没有攻击框,所以不造成伤害;喊声是缺项
        using var fx = FixtureFor(JobCombatProfile.GunnerJob);
        RoomCombatSession s = CreateJob(fx, JobCombatProfile.GunnerJob, new[] { 330 });
        var cues = new List<SoundCue>();
        s.Update(10, 0, 0, false, true);
        s.DrainSounds(cues);
        cues.Clear();
        for (int i = 0; i < 80 && s.Hero.Motion != HeroMotion.JumpAttack; i++)
        {
            s.Update(10, 0, 0, i > 20, false);
            s.DrainSounds(cues);
        }
        Assert.Equal(HeroMotion.JumpAttack, s.Hero.Motion);
        Assert.DoesNotContain(cues, c => c.Kind == SoundCueKind.Voice);
        for (int i = 0; i < 300; i++)
        {
            s.Update(10, 0, 0, false, false);
        }
        Assert.Equal(0, s.Hits);
        Assert.Equal(s.Monsters[0].HpMax, s.Monsters[0].Hp);
    }

    // ------------------------------------------------------------------ 装备栏变了也不去换演示武器

    [Fact]
    public void The_wanted_weapon_is_the_worn_one_then_the_profile_starter_weapon_and_a_gunner_has_none()
    {
        HeroProgress bare = ExpTests.Progress();
        Assert.Equal(DemoHero.StarterWeapon, HeroLook.WantedWeapon(bare, null));
        Assert.Equal(DemoHero.StarterWeapon, HeroLook.WantedWeapon(bare, JobCombatProfile.For(EquipRules.SwordmanJob)));
        Assert.Null(HeroLook.WantedWeapon(bare, JobCombatProfile.For(JobCombatProfile.GunnerJob)));
        Assert.Null(HeroLook.WantedWeapon(bare, JobCombatProfile.For(JobCombatProfile.FemaleGunnerJob)));

        HeroProgress armed = ExpTests.Progress();
        armed.AddItem(Gear(1, "equipment/test/wp_worn.equ", EquipmentParts.Weapon));
        Assert.Equal(EquipResult.Ok, armed.Equip(0));
        foreach (JobCombatProfile p in new[] { null, JobCombatProfile.For(0), JobCombatProfile.For(2), JobCombatProfile.For(5) })
        {
            Assert.Equal("equipment/test/wp_worn.equ", HeroLook.WantedWeapon(armed, p));
        }
        Assert.Throws<ArgumentNullException>(() => HeroLook.WantedWeapon(null, null));
    }

    private static ItemInfo Gear(int code, string path, int part)
    {
        var item = new ItemInfo(code, path, ItemKind.Equipment) { Part = part, MinimumLevel = 1 };
        item.UsableJobs.Add(EquipRules.JobTag(EquipRules.SwordmanJob));
        return item;
    }

    [Fact]
    public void A_changed_equipment_bar_puts_the_demo_weapon_on_the_default_path_but_never_on_a_gunner()
    {
        // 数据里在"生产代码找演示武器的位置"上放了一件武器:没有这一层判断时,装备栏一变(没穿武器)就会被换上它
        string demoWeapon = DemoHero.SwordmanEquipRoot + "/" + DemoHero.StarterWeapon;
        using var fx = FixtureFor(JobCombatProfile.GunnerJob, demoWeapon, EquipRules.SwordmanJob);

        HeroProgress gunnerProgress = ExpTests.Progress();
        RoomCombatSession gunner = CreateJob(fx, JobCombatProfile.GunnerJob, new int[0], gunnerProgress);
        Assert.Same(gunnerProgress, gunner.Progress);                               // 会话确实接着这份进度(下面的 SyncProgress 才有东西可同步)
        gunnerProgress.AddItem(Gear(2, "equipment/test/ring.equ", EquipmentParts.Ring));
        Assert.Equal(EquipResult.Ok, gunnerProgress.Equip(0));                      // 戒指:装备栏变了,但没穿武器
        gunner.SyncProgress();
        Assert.Null(HeroLook.WeaponPathOf(gunner.Hero.Outfit));

        HeroProgress plainProgress = ExpTests.Progress();
        RoomCombatSession plain = CreateDefault(fx, new int[0], plainProgress);
        Assert.Null(HeroLook.WeaponPathOf(plain.Hero.Outfit));
        plainProgress.AddItem(Gear(2, "equipment/test/ring.equ", EquipmentParts.Ring));
        Assert.Equal(EquipResult.Ok, plainProgress.Equip(0));
        plain.SyncProgress();
        Assert.True(HeroLook.SameEquipPath(demoWeapon, HeroLook.WeaponPathOf(plain.Hero.Outfit)));   // 默认路径:没穿武器就退回演示武器(对照)
    }

    // ------------------------------------------------------------------ 技能:基类共享的五个,加上神枪手线 M4 登记的增益九条、M5a 登记的主动技能、M5c-1 登记的单发特殊射击(没有别的)

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Only_the_five_shared_base_skills_the_nine_registered_buffs_the_registered_attack_skills_and_the_registered_special_shots_are_castable_for_a_gunner(int job)
    {
        var expected = new SortedSet<int> { SkillIds.BackStep, SkillIds.QuickStand };
        foreach (BuffRecipe buff in SkillRecipes.Default.AllBuffs)
        {
            expected.Add(buff.SkillId);
        }
        Assert.Equal(5, expected.Count);
        // 神枪手线 M4 之前这里只有上面五个;现在另加这个职业自己登记的增益九条(五条限时增益 + 四条弹药制投掷),按登记表取,不写真实技能号
        foreach (JobBuffEntry entry in SkillRecipes.Default.AllJobBuffs)
        {
            if (entry.Job == job)
            {
                expected.Add(entry.Recipe.SkillId);
            }
        }
        foreach (JobThrowEntry entry in SkillRecipes.Default.AllJobThrows)
        {
            if (entry.Job == job)
            {
                expected.Add(entry.Recipe.SkillId);
            }
        }
        // 神枪手线 M5a:另加这个职业登记的普通主动技能配方(M5a 三条:S58、S33 与 S30;M5b-1 起第四条 S31),同样按登记表取
        int attackSkills = 0;
        foreach (JobRecipeEntry entry in SkillRecipes.Default.AllJobRecipes)
        {
            if (entry.Job == job)
            {
                expected.Add(entry.Recipe.SkillId);
                attackSkills++;
            }
        }
        // 神枪手线 M5c-1:另加这个职业登记的单发特殊射击(第五类作用域登记),同样按登记表取
        int shotSkills = 0;
        foreach (JobShotEntry entry in SkillRecipes.Default.AllJobShots)
        {
            if (entry.Job == job)
            {
                expected.Add(entry.Spec.SkillId);
                shotSkills++;
            }
        }
        var actual = new SortedSet<int>();
        for (int id = -5; id <= 3000; id++)
        {
            if (HeroSkills.IsImplemented(job, id))
            {
                actual.Add(id);
            }
        }

        Assert.Equal(4, attackSkills);                      // 登记恰好四条(M5a 三条,M5b-1 加 S31;数量钉死:多登一条或漏一条这里都变红)
        Assert.Equal(4, shotSkills);                        // M5c-1 登记的单发特殊射击:S46、S49,第二优先的 S48 与第三优先的 S47(同样钉死数量)
        Assert.Equal(5 + 9 + 4 + 4, expected.Count);        // 号不撞:五条共享 + 九条增益 + 四条主动技能 + 四条单发特殊射击,各不相同
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Every_gunner_job_number_has_an_enabled_profile_and_the_others_do_not()
    {
        Assert.All(Gunners, job => Assert.True(JobCombatProfile.For(job).CombatEnabled));
        Assert.All(Gunners, job => Assert.True(JobCombatProfile.IsGunner(job)));
        Assert.Null(JobCombatProfile.For(1));
    }
}
