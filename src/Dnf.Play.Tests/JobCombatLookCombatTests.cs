using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 G-1b:联网枪手进副本穿服务端装备之后,"只管外观"的另一半:战斗不变(命中、手感、两段普攻),武器相关常量(命中停顿、命中延迟倍率、挥动与命中声)跟着枪走,
/// 攻击面板里外观件按 0 算;服务端装备或外观清单变了外观链随之更新、没变就什么也不做(不重读脚本、不重造外观、不分配)。
/// 数据同 <see cref="JobCombatLookTests"/>(<see cref="GunnerLookWorld"/>):枪 <c>GunA</c> 的武器常量是命中停顿 44、延迟倍率 0.5、四个声音(sw_a、sw_b、hit_a、hit_b),
/// <c>GunNeutral</c> 的是"中性"项(停顿 0、倍率 -1、静音,与空手逐项相同),<c>GunNoConst</c> 的 [sub type] 超出表(常量读不到)。
/// </summary>
public sealed class JobCombatLookCombatTests
{
    /// <summary>逐步的状态指纹:主角位置、动作、帧、命中数、击杀数、每只怪物的血量与击倒状态、这一步放出的声音。</summary>
    private static List<string> Trace(RoomCombatSession s, int totalMs, params int[] pressAt)
    {
        var rows = new List<string>();
        var cues = new List<SoundCue>();
        for (int t = 0; t < totalMs; t += 10)
        {
            s.Update(10, 0, 0, Array.IndexOf(pressAt, t) >= 0);
            cues.Clear();
            s.DrainSounds(cues);
            rows.Add(string.Join(
                "|",
                s.Hero.X,
                s.Hero.Y,
                s.Hero.Motion,
                s.Hero.CurrentFrame,
                s.Hits,
                s.Kills,
                string.Join(",", s.Monsters.Select(m => m.Hp + "/" + m.IsKnockedDown + "/" + m.IsAlive)),
                string.Join(",", cues.Select(c => c.Kind + ":" + c.Key))));
        }
        return rows;
    }

    private static List<SoundCue> RunCollecting(RoomCombatSession s, int totalMs, params int[] pressAt)
    {
        var all = new List<SoundCue>();
        var cues = new List<SoundCue>();
        s.DrainSounds(cues);
        cues.Clear();
        for (int t = 0; t < totalMs; t += 10)
        {
            s.Update(10, 0, 0, Array.IndexOf(pressAt, t) >= 0);
            cues.Clear();
            s.DrainSounds(cues);
            all.AddRange(cues);
        }
        return all;
    }

    private static string[] KeysOf(IEnumerable<SoundCue> cues) => cues.Select(c => c.Kind + ":" + c.Key).ToArray();

    /// <summary>先预热一次(JIT 与静态初始化的分配不计入),再连调 <paramref name="calls"/> 次,返回当前线程这段时间分配的字节数。</summary>
    private static long Allocated(Action action, int calls)
    {
        for (int i = 0; i < 20; i++)
        {
            action();
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < calls; i++)
        {
            action();
        }
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static long BestAllocated(Action action, int calls)
    {
        long best = long.MaxValue;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            best = Math.Min(best, Allocated(action, calls));
        }
        return best;
    }

    // ------------------------------------------------------------------ (c) 武器与手感

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Wearing_the_neutral_gun_and_a_full_set_of_avatars_changes_nothing_in_combat(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress bareProgress = w.NewHero();
        HeroProgress dressedProgress = w.NewHeroWearing(fx.GunNeutral, fx.CapA, fx.FaceA, fx.CoatA, fx.PantsA, fx.ShoesA, fx.SkinA);
        RoomCombatSession bare = w.CreateSession(bareProgress, false, 360, 420);
        RoomCombatSession dressed = w.CreateSession(dressedProgress, false, 360, 420);

        // 前提:穿的确实穿上了(外观不同),constants 与空手逐项相同(中性项)
        Assert.True(dressed.JobLookActive);
        Assert.NotEqual(GunnerLookWorld.Print(bare.Hero.Outfit), GunnerLookWorld.Print(dressed.Hero.Outfit));
        Assert.True(HeroLook.SameEquipPath(w.Equ("weapon/gun/g1b_gun_b.equ"), HeroLook.WeaponPathOf(dressed.Hero.Outfit)));
        Assert.Equal((0, -1f, true), (dressed.WeaponStunMs, dressed.WeaponDelayRate, dressed.HeroWeaponSound.IsEmpty));
        Assert.Equal((bare.WeaponStunMs, bare.WeaponDelayRate, bare.HeroWeaponSound.IsEmpty), (dressed.WeaponStunMs, dressed.WeaponDelayRate, dressed.HeroWeaponSound.IsEmpty));

        // G-1 的三条手感,空手与穿着各跑一遍(一击时长、命中击倒、两段普攻)
        LookExpect.AssertCombatFeel(xs => w.CreateSession(bareProgress, false, xs));
        LookExpect.AssertCombatFeel(xs => w.CreateSession(dressedProgress, false, xs));

        // 逐步轨迹完全相同:起手、接第二段、隔一会再起手(位置、动作、帧、命中、击杀、怪物血量与击倒、声音),且这条轨迹确实打到了东西
        List<string> bareTrace = Trace(bare, 2000, 0, 100, 700);
        List<string> dressedTrace = Trace(dressed, 2000, 0, 100, 700);
        Assert.Equal(bareTrace, dressedTrace);
        Assert.True(bare.Hits >= 2);
        Assert.Equal(bare.Hits, dressed.Hits);
        Assert.Equal(bare.Kills, dressed.Kills);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_gun_with_weapon_constants_brings_the_original_constants_and_keeps_the_combat_feel(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress armed = w.NewHeroWearing(fx.GunA, fx.CapA);

        RoomCombatSession s = w.CreateSession(armed, false, 360, 420);
        RoomCombatSession bare = w.CreateSession(w.NewHero(), false, 360, 420);

        // 穿着枪:常量读到了枪在角色脚本里的那一项(命中停顿 44、延迟倍率 0.5、四个声音);空手:G-1 的 0、-1、静音
        Assert.Equal((GunnerShapedFixture.GunStunMs, GunnerShapedFixture.GunDelayRate), (s.WeaponStunMs, s.WeaponDelayRate));
        Assert.Equal(new[] { "sw_a", "sw_b", "hit_a", "hit_b" }, new[] { s.HeroWeaponSound.SwingA, s.HeroWeaponSound.SwingB, s.HeroWeaponSound.HitA, s.HeroWeaponSound.HitB });
        Assert.Equal((0, -1f, true), (bare.WeaponStunMs, bare.WeaponDelayRate, bare.HeroWeaponSound.IsEmpty));

        // 穿着枪时命中、击倒、两段普攻的结果与空手一样(命中停顿只会让动作多停几十毫秒,不改命中与击倒)
        LookExpect.AssertCombatFeel(xs => w.CreateSession(armed, false, xs));

        // 声音:第 0 段挥动 A、命中 A;连招最后一段(第 1 段)挥动 B、命中 B;空手一概没有武器声
        List<SoundCue> armedCues = RunCollecting(s, 1400, 0, 100);
        List<SoundCue> bareCues = RunCollecting(bare, 1400, 0, 100);
        string[] armedKeys = KeysOf(armedCues);
        Assert.Contains("Effect:sw_a", armedKeys);
        Assert.Contains("Effect:sw_b", armedKeys);
        Assert.Contains("Effect:hit_a", armedKeys);
        Assert.Contains("Effect:hit_b", armedKeys);
        Assert.True(Array.IndexOf(armedKeys, "Effect:sw_a") < Array.IndexOf(armedKeys, "Effect:sw_b"));
        Assert.DoesNotContain(bareCues, c => c.Key.StartsWith("sw_", StringComparison.Ordinal) || c.Key.StartsWith("hit_", StringComparison.Ordinal));
        Assert.Equal(bare.Hits, s.Hits);
        Assert.Equal(bare.Kills, s.Kills);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_gun_whose_weapon_constants_cannot_be_read_keeps_the_empty_hand_values_while_the_gun_is_still_drawn(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;

        // GunNoConst 的 [sub type] 是 5,角色脚本的武器命中表与武器声音表只有两项:读不到 → 与空手时一样(0、-1、静音);枪照画
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(fx.GunNoConst), false, 360);

        Assert.True(HeroLook.SameEquipPath(w.Equ("weapon/gun/g1b_gun_c.equ"), HeroLook.WeaponPathOf(s.Hero.Outfit)));
        Assert.Equal<OnlineLookReport?>(new OnlineLookReport(job, OnlineWeaponLook.Shown, 0, 0), s.JobLookReport);
        Assert.Equal((0, -1f, true), (s.WeaponStunMs, s.WeaponDelayRate, s.HeroWeaponSound.IsEmpty));
        LookExpect.AssertCombatFeel(xs => w.CreateSession(w.NewHeroWearing(fx.GunNoConst), false, xs));
    }

    // ------------------------------------------------------------------ (d) 装备变了,外观随之更新

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_change_of_server_equipment_updates_the_look_the_constants_and_the_report_step_by_step(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress progress = w.NewHero();
        RoomCombatSession s = w.CreateSession(progress, false, 360);
        Assert.Equal(LookExpect.Base(w), GunnerLookWorld.Print(s.Hero.Outfit));

        // 1) 穿上枪 GunA 与帽子:枪的两个图层键 2000、2100,帽子 3000、3100;常量换成枪的
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunA, fx.CapA));
        s.SyncProgress();
        Assert.Equal(
            GunnerLookWorld.Expected(
                0,
                new[] { LookExpect.HairDefault(w), LookExpect.CoatDefault(w), w.Equ("avatar/cap/g1b_cap_a.equ"), w.Equ("weapon/gun/g1b_gun_a.equ") },
                new[]
                {
                    LookExpect.Skin(w, 0),
                    LookExpect.CoatDefaultLayer(w),
                    LookExpect.WeaponLayer(w, 2000, "gunb", "gun/gun0002b.img"),
                    LookExpect.WeaponLayer(w, 2100, "gunc", "gun/gun0002c.img"),
                    LookExpect.HairDefaultLayer(w),
                }.Concat(LookExpect.CapLayers(w)).ToArray()),
            GunnerLookWorld.Print(s.Hero.Outfit));
        Assert.Equal<OnlineLookReport?>(new OnlineLookReport(job, OnlineWeaponLook.Shown, 1, 1), s.JobLookReport);
        Assert.Equal((GunnerShapedFixture.GunStunMs, GunnerShapedFixture.GunDelayRate, "sw_a"), (s.WeaponStunMs, s.WeaponDelayRate, s.HeroWeaponSound.SwingA));

        // 2) 换成中性枪(一个图层):外观里旧枪的两个图层都没了,新枪的 gunb 在;常量退回空手的值(中性项)
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunNeutral, fx.CapA));
        s.SyncProgress();
        Assert.Equal(
            GunnerLookWorld.Expected(
                0,
                new[] { LookExpect.HairDefault(w), LookExpect.CoatDefault(w), w.Equ("avatar/cap/g1b_cap_a.equ"), w.Equ("weapon/gun/g1b_gun_b.equ") },
                new[]
                {
                    LookExpect.Skin(w, 0),
                    LookExpect.CoatDefaultLayer(w),
                    LookExpect.WeaponLayer(w, 2000, "gunb", "gun/gun0003b.img"),
                    LookExpect.HairDefaultLayer(w),
                }.Concat(LookExpect.CapLayers(w)).ToArray()),
            GunnerLookWorld.Print(s.Hero.Outfit));
        Assert.Equal((0, -1f, true), (s.WeaponStunMs, s.WeaponDelayRate, s.HeroWeaponSound.IsEmpty));

        // 3) 枪换回 GunA,帽子换成上衣 CoatA(原位替换默认上衣):帽子脱掉
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunA, fx.CoatA));
        s.SyncProgress();
        Assert.Equal(
            GunnerLookWorld.Expected(
                0,
                new[] { LookExpect.HairDefault(w), w.Equ("avatar/coat/g1b_coat_a.equ"), w.Equ("weapon/gun/g1b_gun_a.equ") },
                new[]
                {
                    LookExpect.Skin(w, 0),
                    LookExpect.Layer(w, 1111, "coat_a", "coat/gt_coat0106a.img"),
                    LookExpect.Layer(w, 1112, "coat_b", "coat/gt_coat0106b.img"),
                    LookExpect.WeaponLayer(w, 2000, "gunb", "gun/gun0002b.img"),
                    LookExpect.WeaponLayer(w, 2100, "gunc", "gun/gun0002c.img"),
                    LookExpect.HairDefaultLayer(w),
                }),
            GunnerLookWorld.Print(s.Hero.Outfit));
        Assert.Equal((GunnerShapedFixture.GunStunMs, GunnerShapedFixture.GunDelayRate), (s.WeaponStunMs, s.WeaponDelayRate));

        // 4) 常量读不到的枪 + 另一件上衣:枪照穿,常量退回空手的值
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunNoConst, fx.CoatB));
        s.SyncProgress();
        Assert.Equal(
            GunnerLookWorld.Expected(
                0,
                new[] { LookExpect.HairDefault(w), w.Equ("avatar/coat/g1b_coat_b.equ"), w.Equ("weapon/gun/g1b_gun_c.equ") },
                new[]
                {
                    LookExpect.Skin(w, 0),
                    LookExpect.Layer(w, 1111, "coat_a", "coat/gt_coat0107a.img"),
                    LookExpect.WeaponLayer(w, 2000, "gunb", "gun/gun0004b.img"),
                    LookExpect.HairDefaultLayer(w),
                }),
            GunnerLookWorld.Print(s.Hero.Outfit));
        Assert.Equal((0, -1f, true), (s.WeaponStunMs, s.WeaponDelayRate, s.HeroWeaponSound.IsEmpty));

        // 5) 全脱了:回到基础外观与空手的常量
        progress.ApplyOnlineItems(GunnerLookWorld.Sync());
        s.SyncProgress();
        Assert.Equal(LookExpect.Base(w), GunnerLookWorld.Print(s.Hero.Outfit));
        Assert.Equal<OnlineLookReport?>(new OnlineLookReport(job, OnlineWeaponLook.None, 0, 0), s.JobLookReport);
        Assert.Equal((0, -1f, true), (s.WeaponStunMs, s.WeaponDelayRate, s.HeroWeaponSound.IsEmpty));
        Assert.True(s.JobLookActive);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_session_created_in_server_equipment_gives_the_constants_and_the_look_back_when_everything_is_taken_off(int job)
    {
        // 起步就穿着枪(常量在造会话时取好、"上次取常量时的武器"是这把枪):之后全脱了,常量退回空手的值、外观回到基础外观
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress progress = w.NewHeroWearing(fx.GunA, fx.CapA);
        RoomCombatSession s = w.CreateSession(progress, false, 360);
        Assert.Equal((GunnerShapedFixture.GunStunMs, GunnerShapedFixture.GunDelayRate, "hit_b"), (s.WeaponStunMs, s.WeaponDelayRate, s.HeroWeaponSound.HitB));

        progress.ApplyOnlineItems(GunnerLookWorld.Sync());
        s.SyncProgress();

        Assert.Equal(LookExpect.Base(w), GunnerLookWorld.Print(s.Hero.Outfit));
        Assert.Equal((0, -1f, true), (s.WeaponStunMs, s.WeaponDelayRate, s.HeroWeaponSound.IsEmpty));
        Assert.Equal<OnlineLookReport?>(new OnlineLookReport(job, OnlineWeaponLook.None, 0, 0), s.JobLookReport);

        // 再穿回去:常量再回到枪的
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunA));
        s.SyncProgress();
        Assert.Equal((GunnerShapedFixture.GunStunMs, GunnerShapedFixture.GunDelayRate, "sw_b"), (s.WeaponStunMs, s.WeaponDelayRate, s.HeroWeaponSound.SwingB));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Installing_no_look_chain_does_nothing_and_leaves_an_installed_one_in_place(int job)
    {
        // UseJobLook 的约定:外观链为 null 什么也不做(造会话时只调一次,但约定不该靠"只调一次"成立)
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress progress = w.NewHeroWearing(fx.GunA, fx.CapA);
        RoomCombatSession s = w.CreateSession(progress, false, 360);
        Assert.True(s.JobLookActive);
        OnlineLookReport? report = s.JobLookReport;
        string line = s.JobLookLogLine;
        Assert.NotNull(report);

        s.UseJobLook(null);

        Assert.True(s.JobLookActive);
        Assert.Equal<OnlineLookReport?>(report, s.JobLookReport);
        Assert.Equal(line, s.JobLookLogLine);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Without_a_character_script_a_weapon_change_leaves_the_weapon_constants_alone_as_the_old_path_does(int job)
    {
        // 跟武器走的常量要从角色脚本里读;会话没有角色脚本(Character 为 null)时没有地方可读,老路(ApplyEquipment)什么也不改,外观链这一支同样:常量保持原值,不退回空手的值。
        // 生产里 Character 只在造会话时赋一次、与外观链同一个职业,碰不到这一格;这里手动清掉它,钉住两条路的一致。
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress progress = w.NewHeroWearing(fx.GunA, fx.CapA);
        RoomCombatSession s = w.CreateSession(progress, false, 360);
        Assert.Equal((GunnerShapedFixture.GunStunMs, GunnerShapedFixture.GunDelayRate), (s.WeaponStunMs, s.WeaponDelayRate));

        s.Character = null;
        progress.ApplyOnlineItems(GunnerLookWorld.Sync());      // 全脱:枪没了、外观回到基础外观
        s.SyncProgress();

        Assert.Equal(LookExpect.Base(w), GunnerLookWorld.Print(s.Hero.Outfit));                                                  // 外观照样换了
        Assert.Equal((GunnerShapedFixture.GunStunMs, GunnerShapedFixture.GunDelayRate), (s.WeaponStunMs, s.WeaponDelayRate));     // 常量没动
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_change_that_does_not_move_the_weapon_does_not_read_the_weapon_tables_again(int job)
    {
        // 武器没换(外观里的武器路径与上次取常量时相同)就不重取:装备栏里戴上一枚戒指,外观链重新同步,但手上还是同一把枪,常量保持。
        // 把角色脚本里这把枪那一项(下标 1)的命中停顿悄悄改掉(手动改表,生产里表只读),若重取了就会看到新值。
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress progress = w.NewHeroWearing(fx.GunA);
        RoomCombatSession s = w.CreateSession(progress, false, 360);
        Assert.Equal((GunnerShapedFixture.GunStunMs, GunnerShapedFixture.GunDelayRate), (s.WeaponStunMs, s.WeaponDelayRate));

        s.Character.WeaponHitInfos[1] = new WeaponHitInfo("[blow]", false, GunnerShapedFixture.GunStunMs + 55, 0.25f);
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunA, fx.RingA));      // 戴上戒指:装备栏变了,枪没动
        s.SyncProgress();

        Assert.True(HeroLook.SameEquipPath(fx.GunA.EquPath, HeroLook.WeaponPathOf(s.Hero.Outfit)));
        Assert.Equal((GunnerShapedFixture.GunStunMs, GunnerShapedFixture.GunDelayRate), (s.WeaponStunMs, s.WeaponDelayRate));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_look_that_fails_on_a_change_hands_that_same_change_to_the_old_path_in_the_same_call(int job)
    {
        // 外观链出错的那一次换装由老路接着办(ApplyJobLookEquipment 返回 false):老路按装备栏里穿着的武器给基础外观换枪、重取常量。
        // 生产路径的进度带战斗用武器筛子(装备栏里的枪不当战斗武器),老路在那里什么也不换;这里造一个不带筛子的进度,老路才有枪可换,看得出接力。
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress progress = w.NewHero(productionFilter: false);
        RoomCombatSession s = w.CreateSession(progress, false, 360);
        Assert.True(s.JobLookActive);
        Assert.Equal(LookExpect.Base(w), GunnerLookWorld.Print(s.Hero.Outfit));

        // 枪(画得出来)与灵气(图片被截断,抛异常)同一次下发:外观链先穿上枪、在时装一侧出错 → 退回基础外观并记为已失败
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunA, fx.AuroraCorrupt));
        s.SyncProgress();

        Assert.False(s.JobLookActive);
        Assert.Equal<OnlineLookReport?>(new OnlineLookReport(job, OnlineWeaponLook.Skipped, 1, 0), s.JobLookReport);
        Assert.True(HeroLook.SameEquipPath(w.Equ("weapon/gun/g1b_gun_a.equ"), HeroLook.WeaponPathOf(s.Hero.Outfit)));   // 老路换上的
        Assert.Equal((GunnerShapedFixture.GunStunMs, GunnerShapedFixture.GunDelayRate), (s.WeaponStunMs, s.WeaponDelayRate));
        Assert.DoesNotContain(w.Equ("avatar/aurora/g1b_aurora_corrupt.equ"), GunnerLookWorld.ItemPaths(s.Hero.Outfit));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Without_an_attack_panel_an_equipment_change_does_not_read_the_worn_stats_so_an_unreadable_gun_cannot_fail_the_look(int job)
    {
        // 没有攻击面板(主角没有生命值)的会话,装备变了不用算面板,也就不去读装备数值(老路 ApplyEquipment 同样只在有面板时才读)。
        // 装备栏里换上一把数值读不出的枪(脚本被截断)时,外观链照样接管这次换装:这把枪读不出整件跳过,但外观链不记失败、仍然活动,帽子照穿
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        Assert.ThrowsAny<Dnf.Data.DnfFormatException>(() => EquipmentStats.Read(w.Assets, fx.GunTruncated.EquPath));      // 前提:这把枪的数值确实读不出
        HeroProgress progress = w.NewHeroWearing(fx.GunA, fx.CapA);
        RoomCombatSession s = w.CreateSession(progress, false, 360);
        Assert.True(s.JobLookActive);

        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunTruncated, fx.CapA));
        s.SyncProgress();

        Assert.True(s.JobLookActive);
        Assert.Equal<OnlineLookReport?>(new OnlineLookReport(job, OnlineWeaponLook.Skipped, 1, 1), s.JobLookReport);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_change_that_only_moves_the_avatar_list_or_only_the_seed_weapon_still_reaches_the_dungeon_look(int job)
    {
        // 装备栏版本没动的两种外观变化:时装清单(服务端的时装一类)与只靠角色列表紧凑记录起步的武器——SyncProgress 里"装备版本没动"的那条分支要接住它们
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress progress = w.NewHero();
        RoomCombatSession s = w.CreateSession(progress, false, 360);
        int equipBefore = progress.EquipVersion;

        progress.SeedOnlineLook(new[] { GunnerLookWorld.Slot(fx.CapA) });
        Assert.Equal(equipBefore, progress.EquipVersion);
        s.SyncProgress();
        Assert.Equal(
            GunnerLookWorld.Expected(
                0,
                new[] { LookExpect.HairDefault(w), LookExpect.CoatDefault(w), w.Equ("avatar/cap/g1b_cap_a.equ") },
                new[] { LookExpect.Skin(w, 0), LookExpect.CoatDefaultLayer(w), LookExpect.HairDefaultLayer(w) }.Concat(LookExpect.CapLayers(w)).ToArray()),
            GunnerLookWorld.Print(s.Hero.Outfit));

        progress.SeedOnlineLook(new[] { GunnerLookWorld.Slot(fx.CapA), GunnerLookWorld.Slot(fx.GunA) });
        Assert.Equal(equipBefore, progress.EquipVersion);
        s.SyncProgress();
        Assert.True(HeroLook.SameEquipPath(w.Equ("weapon/gun/g1b_gun_a.equ"), HeroLook.WeaponPathOf(s.Hero.Outfit)));
        Assert.Equal((GunnerShapedFixture.GunStunMs, GunnerShapedFixture.GunDelayRate), (s.WeaponStunMs, s.WeaponDelayRate));
        Assert.Equal<OnlineLookReport?>(new OnlineLookReport(job, OnlineWeaponLook.Shown, 1, 1), s.JobLookReport);

        // 装备数据到了,以它为准:起步的枪作废(装备栏里没有武器),这时装备栏版本也没动(没有任何穿着变化)——只有"穿着的武器路径变了"这一条能发现
        string seededWeapon = progress.WornWeaponPath;
        Assert.NotNull(seededWeapon);
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.CapA));
        Assert.Equal(equipBefore, progress.EquipVersion);
        Assert.Null(progress.WornWeaponPath);
        s.SyncProgress();
        Assert.Null(HeroLook.WeaponPathOf(s.Hero.Outfit));
        Assert.Equal((0, -1f, true), (s.WeaponStunMs, s.WeaponDelayRate, s.HeroWeaponSound.IsEmpty));
        Assert.Equal<OnlineLookReport?>(new OnlineLookReport(job, OnlineWeaponLook.None, 1, 1), s.JobLookReport);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void The_stale_check_flips_for_each_kind_of_server_change_on_its_own_and_for_nothing_else(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;

        // 装备栏版本(戒指:装备栏变了,武器与时装清单都没变)
        {
            HeroProgress progress = w.NewHero();
            TownHero hero = fx.CreateHero();
            JobCombatLook look = JobCombatLook.TryCreate(w.Assets, progress, w.Profile, hero);
            Assert.False(look.IsStale());
            int equip = progress.EquipVersion, avatars = progress.OnlineAvatarVersion;
            string weapon = progress.WornWeaponPath;
            progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.RingA));
            Assert.NotEqual(equip, progress.EquipVersion);
            Assert.Equal(avatars, progress.OnlineAvatarVersion);
            Assert.Equal(weapon, progress.WornWeaponPath);
            Assert.True(look.IsStale());
            Assert.False(look.Sync(hero));                                          // 外观没变(戒指不画),只是登记看过了
            Assert.False(look.IsStale());
        }

        // 时装清单版本
        {
            HeroProgress progress = w.NewHero();
            TownHero hero = fx.CreateHero();
            JobCombatLook look = JobCombatLook.TryCreate(w.Assets, progress, w.Profile, hero);
            int equip = progress.EquipVersion, avatars = progress.OnlineAvatarVersion;
            string weapon = progress.WornWeaponPath;
            progress.SeedOnlineLook(new[] { GunnerLookWorld.Slot(fx.CapA) });
            Assert.Equal(equip, progress.EquipVersion);
            Assert.NotEqual(avatars, progress.OnlineAvatarVersion);
            Assert.Equal(weapon, progress.WornWeaponPath);
            Assert.True(look.IsStale());
            Assert.True(look.Sync(hero));
            Assert.False(look.IsStale());
        }

        // 穿着的武器路径(只靠紧凑记录起步的武器:装备栏与时装清单版本都不动)
        {
            HeroProgress progress = w.NewHero();
            TownHero hero = fx.CreateHero();
            JobCombatLook look = JobCombatLook.TryCreate(w.Assets, progress, w.Profile, hero);
            int equip = progress.EquipVersion, avatars = progress.OnlineAvatarVersion;
            progress.SeedOnlineLook(new[] { GunnerLookWorld.Slot(fx.GunA) });
            Assert.Equal(equip, progress.EquipVersion);
            Assert.Equal(avatars, progress.OnlineAvatarVersion);
            Assert.NotNull(progress.WornWeaponPath);
            Assert.True(look.IsStale());
            Assert.True(look.Sync(hero));
            Assert.False(look.IsStale());
        }
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Unchanged_progress_rebuilds_nothing_and_allocates_nothing(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress progress = w.NewHeroWearing(fx.GunA, fx.CapA, fx.CoatA, fx.RingA);
        RoomCombatSession s = w.CreateSession(progress, true, 360);          // 有攻击面板:每次误走换装路径都会造新面板(分配),分配测试才抓得到
        Assert.True(s.JobLookActive);
        Assert.NotNull(s.Panel);
        AvatarOutfit outfit = s.Hero.Outfit;
        HeroPanel panel = s.Panel;

        // 量表自己要灵(每次调用分配 256 字节的动作,100 次至少量出 25600 字节),再量"进度没变"的每帧同步:误走换装路径每帧都会造新面板、重读脚本,
        // 5000 帧是几兆字节;正常路径一个字节也不分配(取五次里最小的一次:个别次会被运行时自己在这条线程上的分配搅进来,真有逐帧分配的话五次都不会是 0)
        byte[] keep = null;
        Assert.True(Allocated(() => keep = new byte[256], 100) >= 100 * 256);
        GC.KeepAlive(keep);
        Assert.Equal(0L, BestAllocated(s.SyncProgress, 5000));
        Assert.Same(outfit, s.Hero.Outfit);
        Assert.Same(panel, s.Panel);

        // 外观链自己:没变时不换外观、衣柜版本不动、同步返回 false、"变没变"的检查不分配
        TownHero hero = fx.CreateHero();
        JobCombatLook look = JobCombatLook.TryCreate(w.Assets, progress, w.Profile, hero);
        AvatarOutfit worn = hero.Outfit;
        int wardrobeVersion = look.Session.Wardrobe.Version;
        Assert.False(look.IsStale());
        for (int i = 0; i < 20; i++)
        {
            Assert.False(look.Sync(hero));
        }
        Assert.Same(worn, hero.Outfit);
        Assert.Equal(wardrobeVersion, look.Session.Wardrobe.Version);
        bool stale = false;
        Assert.Equal(0L, BestAllocated(() => stale |= look.IsStale(), 5000));
        Assert.False(stale);

        // 服务端把同样的数据又发了一遍(物品编号没变):外观对象不换,常量不变
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunA, fx.CapA, fx.CoatA, fx.RingA));
        s.SyncProgress();
        Assert.Same(outfit, s.Hero.Outfit);
        Assert.Equal((GunnerShapedFixture.GunStunMs, GunnerShapedFixture.GunDelayRate), (s.WeaponStunMs, s.WeaponDelayRate));
    }

    // ------------------------------------------------------------------ 攻击面板:装备栏的数值算,外观件按 0

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void The_attack_panel_counts_the_worn_equipment_but_never_the_avatars_or_a_seed_only_weapon(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;

        // 装备栏里穿着枪(攻击 777)与戒指(33),时装里有上衣(脚本写了 50)与帽子:面板的装备加成是 777 + 33 = 810,时装的 50 不算
        HeroProgress progress = w.NewHeroWearing(fx.GunA, fx.RingA, fx.CoatA, fx.CapA);
        RoomCombatSession s = w.CreateSession(progress, true, 360);
        Assert.True(s.JobLookActive);
        Assert.Equal(810, s.Panel.Equipment.PhysicalAttack);
        // 与 G-1 的老算法逐项相同(基础外观的主角 + 同一份进度:装备栏的件加总,外观件里的默认头发与上衣本身没有数值)
        EquipmentStats old = HeroPanel.WornEquipment(w.Assets, fx.CreateHero(), progress);
        Assert.Equal((old.PhysicalAttack, old.MagicalAttack, old.PhysicalCritical, old.MagicalCritical),
            (s.Panel.Equipment.PhysicalAttack, s.Panel.Equipment.MagicalAttack, s.Panel.Equipment.PhysicalCritical, s.Panel.Equipment.MagicalCritical));

        // 只靠紧凑记录起步的枪(不在装备栏里)与时装:面板一点也不加
        HeroProgress seeded = w.NewHero();
        seeded.SeedOnlineLook(new[] { GunnerLookWorld.Slot(fx.GunA), GunnerLookWorld.Slot(fx.CoatA) });
        RoomCombatSession seededSession = w.CreateSession(seeded, true, 360);
        Assert.True(HeroLook.SameEquipPath(w.Equ("weapon/gun/g1b_gun_a.equ"), HeroLook.WeaponPathOf(seededSession.Hero.Outfit)));   // 枪是画上了的
        Assert.Equal(0, seededSession.Panel.Equipment.PhysicalAttack);
        Assert.Equal(HeroPanel.WornEquipment(w.Assets, fx.CreateHero(), seeded).PhysicalAttack, seededSession.Panel.Equipment.PhysicalAttack);

        // 什么也没穿:0
        Assert.Equal(0, w.CreateSession(w.NewHero(), true, 360).Panel.Equipment.PhysicalAttack);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void An_equipment_change_recomputes_the_attack_panel_from_the_equipment_bar_alone(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress progress = w.NewHero();
        RoomCombatSession s = w.CreateSession(progress, true, 360);
        Assert.Equal(0, s.Panel.Equipment.PhysicalAttack);

        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.RingA, fx.CoatA));        // 戒指 33;上衣是时装,不算
        s.SyncProgress();
        Assert.Equal(33, s.Panel.Equipment.PhysicalAttack);

        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.RingA, fx.GunA, fx.CoatA));   // 再穿枪 777
        s.SyncProgress();
        Assert.Equal(810, s.Panel.Equipment.PhysicalAttack);
        Assert.Equal((GunnerShapedFixture.GunStunMs, GunnerShapedFixture.GunDelayRate), (s.WeaponStunMs, s.WeaponDelayRate));

        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunNeutral));               // 中性枪没写攻击:0;戒指脱了
        s.SyncProgress();
        Assert.Equal(0, s.Panel.Equipment.PhysicalAttack);
    }
}
