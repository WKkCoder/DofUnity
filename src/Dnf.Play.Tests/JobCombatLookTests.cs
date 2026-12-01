using System.Text.RegularExpressions;
using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 G-1b:联网枪手(职业 2、女枪手 5)进副本,开关开着时穿服务端下发的武器与时装(<see cref="JobCombatLook"/>、<see cref="RoomCombatSession.JobLookActive"/> 等)。
/// 数据是 <see cref="GunnerShapedFixture"/> 的合成数据与它配套的合成物品目录(<see cref="GunnerLookWorld"/>),装备的编号、颜色、帧数都是编的;期望值都是手算的字面数:
/// 基础外观 = 皮肤 0 + 默认头发 + 默认上衣(图层键 650、2222、1111);穿上时装按部位原位替换(同部位)或按部位号从小到大排在武器之前,武器最后;图层按键升序、同键先来的先画。
/// 钉住的事:(a)穿的与城镇侧逐件相同;(b)副本动作覆盖不足的整件跳过而城镇照穿;(e)多房间同一份进度外观一致;(f)读不出、画不出、外观链出异常都退回基础外观与空手、战斗照常、会话照常造出来;
/// (g)日志行的格式与"没有外观链就是空"。装备变化、版本门、攻击面板、武器相关常量的在 <see cref="JobCombatLookCombatTests"/>。
/// </summary>
public sealed class JobCombatLookTests
{
    private static readonly Regex LineShape = new Regex(
        "^DNF_ONLINE stage=dungeon event=joblook job=(2|5) weapon=(shown|skipped|none) avatars=[0-9]+ shown=[0-9]+ skipped=[0-9]+$", RegexOptions.CultureInvariant);

    private static OnlineLookReport Rep(int job, OnlineWeaponLook weapon, int wanted, int shown) => new OnlineLookReport(job, weapon, wanted, shown);

    private static string Log(int job, string weapon, int wanted, int shown)
    {
        return "DNF_ONLINE stage=dungeon event=joblook job=" + job + " weapon=" + weapon + " avatars=" + wanted + " shown=" + shown + " skipped=" + (wanted - shown);
    }

    private static void AssertSanitized(string line)
    {
        Assert.NotNull(line);
        Assert.Matches(LineShape, line);
        Assert.DoesNotContain(" event=fail", line, StringComparison.Ordinal);
        Assert.DoesNotContain(" result=fail ", line, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception:", line, StringComparison.Ordinal);
        Assert.DoesNotContain("/", line, StringComparison.Ordinal);                                              // 没有路径
        Assert.DoesNotContain(GunnerShapedFixture.LookCodeBase.ToString(), line, StringComparison.Ordinal);      // 没有物品编号
    }

    private static string[] KeysOf(IEnumerable<SoundCue> cues) => cues.Select(c => c.Kind + ":" + c.Key).ToArray();

    // ------------------------------------------------------------------ (a) 穿上服务端的武器与时装

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void The_dungeon_hero_wears_the_server_weapon_and_avatars_part_by_part_and_matches_the_town_side(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress progress = w.NewHeroWearing(fx.GunA, fx.CapA, fx.FaceA, fx.CoatA, fx.PantsA, fx.ShoesA, fx.SkinA);

        RoomCombatSession s = w.CreateSession(progress, false, 360);

        Assert.True(s.JobLookActive);
        // 底座 [默认头发, 默认上衣]:上衣(部位 3)被 CoatA 原位替换,头发(部位 1)没有时装、保留;
        // 底座里没有的部位按部位号从小到大排在武器前:帽子(0)、脸(2)、裤子(4)、鞋(5);皮肤(8)不进装备清单,只换皮肤图编号(0 → 9);武器最后。
        // 图层按键升序:皮肤 650 < 鞋 700 < 裤子 800 < 上衣 1111 < 1112 < 脸 1500 < 枪 2000 < 2100 < 头发 2222 < 帽子 3000 < 3100
        string[] expected = GunnerLookWorld.Expected(
            9,
            new[]
            {
                LookExpect.HairDefault(w),
                w.Equ("avatar/coat/g1b_coat_a.equ"),
                w.Equ("avatar/cap/g1b_cap_a.equ"),
                w.Equ("avatar/face/g1b_face_a.equ"),
                w.Equ("avatar/pants/g1b_pants_a.equ"),
                w.Equ("avatar/shoes/g1b_shoes_a.equ"),
                w.Equ("weapon/gun/g1b_gun_a.equ"),
            },
            new[]
            {
                LookExpect.Skin(w, 9),
                LookExpect.Layer(w, 700, "shoes_a", "shoes/gt_shoes0202a.img"),
                LookExpect.Layer(w, 800, "pants_a", "pants/gt_pants0201a.img"),
                LookExpect.Layer(w, 1111, "coat_a", "coat/gt_coat0106a.img"),
                LookExpect.Layer(w, 1112, "coat_b", "coat/gt_coat0106b.img"),
                LookExpect.Layer(w, 1500, "face_a", "face/gt_face0003a.img"),
                LookExpect.WeaponLayer(w, 2000, "gunb", "gun/gun0002b.img"),
                LookExpect.WeaponLayer(w, 2100, "gunc", "gun/gun0002c.img"),
                LookExpect.HairDefaultLayer(w),
                LookExpect.Layer(w, 3000, "cap_a", "cap/gt_cap0102a.img"),
                LookExpect.Layer(w, 3100, "cap_b", "cap/gt_cap0102b.img"),
            });
        Assert.Equal(expected, GunnerLookWorld.Print(s.Hero.Outfit));
        Assert.True(HeroLook.SameEquipPath(w.Equ("weapon/gun/g1b_gun_a.equ"), HeroLook.WeaponPathOf(s.Hero.Outfit)));

        // 全部画得全时,与城镇那一侧(同一份进度、同一条链、不给副本规则)逐件相同,对账也相同
        (AvatarSession town, TownHero townHero) = w.TownSide(progress);
        Assert.Equal(GunnerLookWorld.Print(townHero.Outfit), GunnerLookWorld.Print(s.Hero.Outfit));
        Assert.Equal<OnlineLookReport?>(town.LookReport, s.JobLookReport);
        Assert.Equal<OnlineLookReport?>(Rep(job, OnlineWeaponLook.Shown, 6, 6), s.JobLookReport);
        Assert.Equal(Log(job, "shown", 6, 6), s.JobLookLogLine);
        AssertSanitized(s.JobLookLogLine);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Only_the_weapon_or_only_avatars_leave_the_rest_of_the_base_look_alone(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;

        // 只有武器:底座 + 枪(最后);枪的两个图层键 2000、2100 插在上衣 1111 与头发 2222 之间
        RoomCombatSession armed = w.CreateSession(w.NewHeroWearing(fx.GunA), false, 360);
        Assert.Equal(
            GunnerLookWorld.Expected(
                0,
                new[] { LookExpect.HairDefault(w), LookExpect.CoatDefault(w), w.Equ("weapon/gun/g1b_gun_a.equ") },
                new[]
                {
                    LookExpect.Skin(w, 0),
                    LookExpect.CoatDefaultLayer(w),
                    LookExpect.WeaponLayer(w, 2000, "gunb", "gun/gun0002b.img"),
                    LookExpect.WeaponLayer(w, 2100, "gunc", "gun/gun0002c.img"),
                    LookExpect.HairDefaultLayer(w),
                }),
            GunnerLookWorld.Print(armed.Hero.Outfit));
        Assert.Equal<OnlineLookReport?>(Rep(job, OnlineWeaponLook.Shown, 0, 0), armed.JobLookReport);

        // 只有时装:头发(部位 1)原位替换默认头发,帽子(部位 0)是新部位排在最后;没有武器、空手
        RoomCombatSession dressed = w.CreateSession(w.NewHeroWearing(fx.HairB, fx.CapA), false, 360);
        Assert.Equal(
            GunnerLookWorld.Expected(
                0,
                new[] { w.Equ("avatar/hair/g1b_hair_b.equ"), LookExpect.CoatDefault(w), w.Equ("avatar/cap/g1b_cap_a.equ") },
                new[]
                {
                    LookExpect.Skin(w, 0),
                    LookExpect.CoatDefaultLayer(w),
                    LookExpect.Layer(w, 2222, "hair_a", "hair/gt_hair0004a.img"),
                    LookExpect.Layer(w, 3000, "cap_a", "cap/gt_cap0102a.img"),
                    LookExpect.Layer(w, 3100, "cap_b", "cap/gt_cap0102b.img"),
                }),
            GunnerLookWorld.Print(dressed.Hero.Outfit));
        Assert.Null(HeroLook.WeaponPathOf(dressed.Hero.Outfit));
        Assert.Equal<OnlineLookReport?>(Rep(job, OnlineWeaponLook.None, 2, 2), dressed.JobLookReport);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Nothing_worn_keeps_the_base_look_and_the_very_same_outfit_object(int job)
    {
        using var w = new GunnerLookWorld(job);

        RoomCombatSession s = w.CreateSession(w.NewHero(), false, 360);
        Assert.True(s.JobLookActive);
        Assert.Equal(LookExpect.Base(w), GunnerLookWorld.Print(s.Hero.Outfit));
        Assert.Equal<OnlineLookReport?>(Rep(job, OnlineWeaponLook.None, 0, 0), s.JobLookReport);
        Assert.Equal(Log(job, "none", 0, 0), s.JobLookLogLine);

        // 直接造外观链:没有服务端装备时主角的外观对象一动不动(同一个对象),同步一次也不换
        TownHero hero = w.Fx.CreateHero();
        AvatarOutfit before = hero.Outfit;
        JobCombatLook look = JobCombatLook.TryCreate(w.Assets, w.NewHero(), w.Profile, hero);
        Assert.NotNull(look);
        Assert.True(look.Active);
        Assert.Same(before, hero.Outfit);
        Assert.False(look.Sync(hero));
        Assert.False(look.IsStale());
        Assert.Equal(Rep(job, OnlineWeaponLook.None, 0, 0), look.Report);
    }

    // ------------------------------------------------------------------ (b) 副本动作覆盖:不够的整件跳过,城镇照穿

    private static void AssertSides(GunnerLookWorld w, HeroProgress progress, string[] dungeonPrint, OnlineLookReport dungeonReport, string[] townPrint, OnlineLookReport townReport)
    {
        RoomCombatSession s = w.CreateSession(progress, false, 360);
        Assert.True(s.JobLookActive);
        Assert.Equal(dungeonPrint, GunnerLookWorld.Print(s.Hero.Outfit));
        Assert.Equal<OnlineLookReport?>(dungeonReport, s.JobLookReport);
        Assert.Equal(dungeonReport.ToString(), s.JobLookLogLine.Substring("DNF_ONLINE stage=dungeon event=joblook ".Length));

        (AvatarSession town, TownHero townHero) = w.TownSide(progress);
        Assert.Equal(townPrint, GunnerLookWorld.Print(townHero.Outfit));
        Assert.Equal<OnlineLookReport?>(townReport, town.LookReport);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void An_avatar_that_runs_out_of_frames_in_a_dungeon_motion_is_skipped_whole_while_the_town_still_wears_it(int job)
    {
        // 腰饰 WaistShort 只有一帧:城镇(站立、行走、奔跑只用第 0 帧)穿得出,副本里别的动作要第 1 帧 → 整件跳过,别的照穿
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress progress = w.NewHeroWearing(fx.GunA, fx.CapA, fx.WaistShort, fx.CoatA);

        string[] dungeon = GunnerLookWorld.Expected(
            0,
            new[] { LookExpect.HairDefault(w), w.Equ("avatar/coat/g1b_coat_a.equ"), w.Equ("avatar/cap/g1b_cap_a.equ"), w.Equ("weapon/gun/g1b_gun_a.equ") },
            new[]
            {
                LookExpect.Skin(w, 0),
                LookExpect.Layer(w, 1111, "coat_a", "coat/gt_coat0106a.img"),
                LookExpect.Layer(w, 1112, "coat_b", "coat/gt_coat0106b.img"),
                LookExpect.WeaponLayer(w, 2000, "gunb", "gun/gun0002b.img"),
                LookExpect.WeaponLayer(w, 2100, "gunc", "gun/gun0002c.img"),
                LookExpect.HairDefaultLayer(w),
            }.Concat(LookExpect.CapLayers(w)).ToArray());
        // 城镇多穿腰饰(部位 7,新部位排在帽子 0 之后、武器之前),它的图层键 900 排在皮肤 650 与上衣 1111 之间
        string[] town = GunnerLookWorld.Expected(
            0,
            new[]
            {
                LookExpect.HairDefault(w), w.Equ("avatar/coat/g1b_coat_a.equ"), w.Equ("avatar/cap/g1b_cap_a.equ"), w.Equ("avatar/waist/g1b_waist_short.equ"),
                w.Equ("weapon/gun/g1b_gun_a.equ"),
            },
            new[]
            {
                LookExpect.Skin(w, 0),
                LookExpect.Layer(w, 900, "waist_a", "waist/gt_waist0101a.img"),
                LookExpect.Layer(w, 1111, "coat_a", "coat/gt_coat0106a.img"),
                LookExpect.Layer(w, 1112, "coat_b", "coat/gt_coat0106b.img"),
                LookExpect.WeaponLayer(w, 2000, "gunb", "gun/gun0002b.img"),
                LookExpect.WeaponLayer(w, 2100, "gunc", "gun/gun0002c.img"),
                LookExpect.HairDefaultLayer(w),
            }.Concat(LookExpect.CapLayers(w)).ToArray());

        AssertSides(w, progress, dungeon, Rep(job, OnlineWeaponLook.Shown, 3, 2), town, Rep(job, OnlineWeaponLook.Shown, 3, 3));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_weapon_that_runs_out_of_frames_is_skipped_whole_to_empty_hands_while_the_town_still_holds_it(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;

        // 一层、一帧的枪 GunShort:副本跳过(空手),城镇照拿
        AssertSides(
            w,
            w.NewHeroWearing(fx.GunShort, fx.CapA),
            GunnerLookWorld.Expected(
                0,
                new[] { LookExpect.HairDefault(w), LookExpect.CoatDefault(w), w.Equ("avatar/cap/g1b_cap_a.equ") },
                new[] { LookExpect.Skin(w, 0), LookExpect.CoatDefaultLayer(w), LookExpect.HairDefaultLayer(w) }.Concat(LookExpect.CapLayers(w)).ToArray()),
            Rep(job, OnlineWeaponLook.Skipped, 1, 1),
            GunnerLookWorld.Expected(
                0,
                new[] { LookExpect.HairDefault(w), LookExpect.CoatDefault(w), w.Equ("avatar/cap/g1b_cap_a.equ"), w.Equ("weapon/gun/g1b_gun_short.equ") },
                new[]
                {
                    LookExpect.Skin(w, 0),
                    LookExpect.CoatDefaultLayer(w),
                    LookExpect.WeaponLayer(w, 2000, "gunb", "gun/gun0005b.img"),
                    LookExpect.HairDefaultLayer(w),
                }.Concat(LookExpect.CapLayers(w)).ToArray()),
            Rep(job, OnlineWeaponLook.Shown, 1, 1));

        // 两层的枪 GunHalf:gunb 两帧(够)、gunc 一帧(不够)→ 整把跳过,连够用的那一层也不画;城镇两层都画
        AssertSides(
            w,
            w.NewHeroWearing(fx.GunHalf, fx.CapA),
            GunnerLookWorld.Expected(
                0,
                new[] { LookExpect.HairDefault(w), LookExpect.CoatDefault(w), w.Equ("avatar/cap/g1b_cap_a.equ") },
                new[] { LookExpect.Skin(w, 0), LookExpect.CoatDefaultLayer(w), LookExpect.HairDefaultLayer(w) }.Concat(LookExpect.CapLayers(w)).ToArray()),
            Rep(job, OnlineWeaponLook.Skipped, 1, 1),
            GunnerLookWorld.Expected(
                0,
                new[] { LookExpect.HairDefault(w), LookExpect.CoatDefault(w), w.Equ("avatar/cap/g1b_cap_a.equ"), w.Equ("weapon/gun/g1b_gun_half.equ") },
                new[]
                {
                    LookExpect.Skin(w, 0),
                    LookExpect.CoatDefaultLayer(w),
                    LookExpect.WeaponLayer(w, 2000, "gunb", "gun/gun0009b.img"),
                    LookExpect.WeaponLayer(w, 2100, "gunc", "gun/gun0009c.img"),
                    LookExpect.HairDefaultLayer(w),
                }.Concat(LookExpect.CapLayers(w)).ToArray()),
            Rep(job, OnlineWeaponLook.Shown, 1, 1));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void An_item_whose_image_is_missing_is_skipped_in_the_town_and_the_dungeon_alike(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        string[] skipped = GunnerLookWorld.Expected(
            0,
            new[] { LookExpect.HairDefault(w), LookExpect.CoatDefault(w), w.Equ("avatar/cap/g1b_cap_a.equ") },
            new[] { LookExpect.Skin(w, 0), LookExpect.CoatDefaultLayer(w), LookExpect.HairDefaultLayer(w) }.Concat(LookExpect.CapLayers(w)).ToArray());

        // 胸饰与枪的图片都不在图包里;只有帽子穿上
        AssertSides(w, w.NewHeroWearing(fx.GunNoImage, fx.BreastNoImage, fx.CapA), skipped, Rep(job, OnlineWeaponLook.Skipped, 2, 1), skipped, Rep(job, OnlineWeaponLook.Skipped, 2, 1));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_skin_is_judged_by_the_body_image_it_switches_to(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        string[] items = { LookExpect.HairDefault(w), LookExpect.CoatDefault(w) };

        // 身体图编号 9(两帧):副本与城镇都换
        string[] nine = GunnerLookWorld.Expected(9, items, new[] { LookExpect.Skin(w, 9), LookExpect.CoatDefaultLayer(w), LookExpect.HairDefaultLayer(w) });
        AssertSides(w, w.NewHeroWearing(fx.SkinA), nine, Rep(job, OnlineWeaponLook.None, 1, 1), nine, Rep(job, OnlineWeaponLook.None, 1, 1));

        // 身体图编号 8(一帧):副本不换(皮肤保持 0),城镇换
        string[] eight = GunnerLookWorld.Expected(8, items, new[] { LookExpect.Skin(w, 8), LookExpect.CoatDefaultLayer(w), LookExpect.HairDefaultLayer(w) });
        AssertSides(w, w.NewHeroWearing(fx.SkinShort), LookExpect.Base(w), Rep(job, OnlineWeaponLook.None, 1, 0), eight, Rep(job, OnlineWeaponLook.None, 1, 1));

        // 身体图编号 7(图不在):都不换
        AssertSides(w, w.NewHeroWearing(fx.SkinNoImage), LookExpect.Base(w), Rep(job, OnlineWeaponLook.None, 1, 0), LookExpect.Base(w), Rep(job, OnlineWeaponLook.None, 1, 0));
    }

    // ------------------------------------------------------------------ (e) 多房间:同一份进度,每个房间的外观逐件一致

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Rooms_built_from_the_same_progress_look_identical_and_a_later_room_follows_the_latest_equipment(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress progress = w.NewHeroWearing(fx.GunA, fx.CapA, fx.CoatA, fx.ShoesA);

        RoomCombatSession first = w.CreateSession(progress, false, 360);
        RoomCombatSession second = w.CreateSession(progress, false, 420, 480);

        Assert.True(first.JobLookActive);
        Assert.Equal(GunnerLookWorld.Print(first.Hero.Outfit), GunnerLookWorld.Print(second.Hero.Outfit));
        Assert.Equal(first.JobLookReport, second.JobLookReport);
        Assert.Equal(first.JobLookLogLine, second.JobLookLogLine);
        Assert.Equal((first.WeaponStunMs, first.WeaponDelayRate, first.HeroWeaponSound.SwingA), (second.WeaponStunMs, second.WeaponDelayRate, second.HeroWeaponSound.SwingA));

        // 两个房间之间换了装备(枪换中性枪、上衣换另一件、脱了鞋):下一间按新装备穿;已经在打的那一间同步之后与它一致
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunNeutral, fx.CapA, fx.CoatB));
        RoomCombatSession third = w.CreateSession(progress, false, 360);
        Assert.NotEqual(GunnerLookWorld.Print(second.Hero.Outfit), GunnerLookWorld.Print(third.Hero.Outfit));
        second.SyncProgress();
        first.SyncProgress();
        Assert.Equal(GunnerLookWorld.Print(third.Hero.Outfit), GunnerLookWorld.Print(second.Hero.Outfit));
        Assert.Equal(GunnerLookWorld.Print(third.Hero.Outfit), GunnerLookWorld.Print(first.Hero.Outfit));
        Assert.Equal(third.JobLookReport, first.JobLookReport);
        Assert.Equal((third.WeaponStunMs, third.WeaponDelayRate), (first.WeaponStunMs, first.WeaponDelayRate));
    }

    // ------------------------------------------------------------------ (f) 失败退路:读不出、画不出、外观链出异常

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void An_unreadable_weapon_or_avatar_script_skips_that_item_only_and_the_look_stays_active(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;

        // 枪的脚本被截断(读它抛格式错误):整把跳过、空手;帽子照穿;常量按空手
        HeroProgress weaponBroken = w.NewHeroWearing(fx.GunTruncated, fx.CapA);
        RoomCombatSession a = w.CreateSession(weaponBroken, false, 360);
        Assert.True(a.JobLookActive);
        Assert.Equal(
            GunnerLookWorld.Expected(
                0,
                new[] { LookExpect.HairDefault(w), LookExpect.CoatDefault(w), w.Equ("avatar/cap/g1b_cap_a.equ") },
                new[] { LookExpect.Skin(w, 0), LookExpect.CoatDefaultLayer(w), LookExpect.HairDefaultLayer(w) }.Concat(LookExpect.CapLayers(w)).ToArray()),
            GunnerLookWorld.Print(a.Hero.Outfit));
        Assert.Equal<OnlineLookReport?>(Rep(job, OnlineWeaponLook.Skipped, 1, 1), a.JobLookReport);
        Assert.Equal(Log(job, "skipped", 1, 1), a.JobLookLogLine);
        Assert.Equal((0, -1f, true), (a.WeaponStunMs, a.WeaponDelayRate, a.HeroWeaponSound.IsEmpty));
        LookExpect.AssertCombatFeel(xs => w.CreateSession(weaponBroken, false, xs));

        // 帽子的脚本被截断:这一件跳过,脸照穿(计 2 件、穿上 1 件、跳过 1 件)
        HeroProgress avatarBroken = w.NewHeroWearing(fx.CapTruncated, fx.FaceA);
        RoomCombatSession b = w.CreateSession(avatarBroken, false, 360);
        Assert.True(b.JobLookActive);
        Assert.Equal(
            GunnerLookWorld.Expected(
                0,
                new[] { LookExpect.HairDefault(w), LookExpect.CoatDefault(w), w.Equ("avatar/face/g1b_face_a.equ") },
                new[]
                {
                    LookExpect.Skin(w, 0),
                    LookExpect.CoatDefaultLayer(w),
                    LookExpect.Layer(w, 1500, "face_a", "face/gt_face0003a.img"),
                    LookExpect.HairDefaultLayer(w),
                }),
            GunnerLookWorld.Print(b.Hero.Outfit));
        Assert.Equal<OnlineLookReport?>(Rep(job, OnlineWeaponLook.None, 2, 1), b.JobLookReport);
        Assert.Equal(Log(job, "none", 2, 1), b.JobLookLogLine);
        LookExpect.AssertCombatFeel(xs => w.CreateSession(avatarBroken, false, xs));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void An_exception_in_the_look_chain_falls_back_to_the_base_look_with_empty_hands_and_combat_goes_on(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;

        // 枪的图片是被截断的 IMG:读帧表时抛格式错误,不是"画不出来"的返回值而是异常,一路冒到外观链最外层
        HeroProgress weaponBlows = w.NewHeroWearing(fx.GunCorrupt, fx.CapA);
        RoomCombatSession a = w.CreateSession(weaponBlows, false, 360);            // 会话照常造出来(不抛、不返回 null)
        Assert.False(a.JobLookActive);
        Assert.Equal(LookExpect.Base(w), GunnerLookWorld.Print(a.Hero.Outfit));
        Assert.Null(HeroLook.WeaponPathOf(a.Hero.Outfit));
        Assert.Equal<OnlineLookReport?>(Rep(job, OnlineWeaponLook.Skipped, 1, 0), a.JobLookReport);
        Assert.Equal(Log(job, "skipped", 1, 0), a.JobLookLogLine);
        AssertSanitized(a.JobLookLogLine);
        Assert.Equal((0, -1f, true), (a.WeaponStunMs, a.WeaponDelayRate, a.HeroWeaponSound.IsEmpty));
        Assert.Equal(job, a.CombatJob);                                            // 仍是这个职业的战斗路径
        Assert.Equal(2, a.Hero.AttackCount);
        LookExpect.AssertCombatFeel(xs => w.CreateSession(weaponBlows, false, xs));

        // 灵气的图片是被截断的 IMG:时装这一侧同样;脸先穿上了,出错后整个退回(连脸也脱掉),没有武器记 none
        HeroProgress avatarBlows = w.NewHeroWearing(fx.FaceA, fx.AuroraCorrupt);
        RoomCombatSession b = w.CreateSession(avatarBlows, false, 360);
        Assert.False(b.JobLookActive);
        Assert.Equal(LookExpect.Base(w), GunnerLookWorld.Print(b.Hero.Outfit));
        Assert.Equal<OnlineLookReport?>(Rep(job, OnlineWeaponLook.None, 2, 0), b.JobLookReport);
        Assert.Equal(Log(job, "none", 2, 0), b.JobLookLogLine);
        LookExpect.AssertCombatFeel(xs => w.CreateSession(avatarBlows, false, xs));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void An_exception_after_the_look_was_working_falls_back_for_good_and_the_old_path_keeps_the_gunner_status_quo(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress progress = w.NewHeroWearing(fx.GunA, fx.CapA);
        RoomCombatSession s = w.CreateSession(progress, false, 360);
        Assert.True(s.JobLookActive);
        Assert.Equal((GunnerShapedFixture.GunStunMs, GunnerShapedFixture.GunDelayRate), (s.WeaponStunMs, s.WeaponDelayRate));

        // 服务端换了一把读到会抛异常的枪:退回基础外观,常量退回空手(G-1 的老样子);记为已失败
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunCorrupt, fx.CapA));
        s.SyncProgress();

        Assert.False(s.JobLookActive);
        Assert.Equal(LookExpect.Base(w), GunnerLookWorld.Print(s.Hero.Outfit));
        Assert.Equal((0, -1f, true), (s.WeaponStunMs, s.WeaponDelayRate, s.HeroWeaponSound.IsEmpty));
        Assert.Equal<OnlineLookReport?>(Rep(job, OnlineWeaponLook.Skipped, 1, 0), s.JobLookReport);
        LookExpect.AssertCombatFeel(xs => w.CreateSession(progress, false, xs));

        // 此后不再重试:换回一把好枪也不再穿(失败是整场战斗的),报告不变,老路继续按基础外观办
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunA, fx.CapA, fx.FaceA));
        s.SyncProgress();
        Assert.False(s.JobLookActive);
        Assert.Equal(LookExpect.Base(w), GunnerLookWorld.Print(s.Hero.Outfit));
        Assert.Equal((0, -1f, true), (s.WeaponStunMs, s.WeaponDelayRate, s.HeroWeaponSound.IsEmpty));
        Assert.Equal<OnlineLookReport?>(Rep(job, OnlineWeaponLook.Skipped, 1, 0), s.JobLookReport);
    }

    [Fact]
    public void A_look_chain_that_cannot_be_built_is_a_failed_look_not_an_exception_and_leaves_the_hero_alone()
    {
        // 拿女枪手的数据去问枪手的档案:枪手的角色脚本在这份数据里没有,读副本动作集合时抛格式错误;外观链不能抛,返回"已失败"的对象
        Assert.NotEqual(JobCombatProfile.For(JobCombatProfile.GunnerJob).ChrPath, JobCombatProfile.For(JobCombatProfile.FemaleGunnerJob).ChrPath);
        using var w = new GunnerLookWorld(JobCombatProfile.FemaleGunnerJob);
        JobCombatProfile other = JobCombatProfile.For(JobCombatProfile.GunnerJob);
        TownHero hero = w.Fx.CreateHero();
        AvatarOutfit before = hero.Outfit;
        HeroProgress progress = w.NewHeroWearing(w.Fx.GunA, w.Fx.CapA);

        JobCombatLook look = JobCombatLook.TryCreate(w.Assets, progress, other, hero);

        Assert.NotNull(look);
        Assert.False(look.Active);
        Assert.Null(look.Session);
        Assert.Same(before, hero.Outfit);
        Assert.Equal(Rep(JobCombatProfile.GunnerJob, OnlineWeaponLook.Skipped, 1, 0), look.Report);
        Assert.Equal(Log(JobCombatProfile.GunnerJob, "skipped", 1, 0), look.LogLine);
        Assert.False(look.IsStale());                                              // 已失败的不再重试
        Assert.False(look.Sync(hero));
        Assert.Same(before, hero.Outfit);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_hero_without_a_base_outfit_gets_a_failed_look_with_the_right_report_not_an_exception(int job)
    {
        // 主角没有基础外观(Outfit 为空)时没有底座可以穿服务端的装备:外观链不抛,返回"已失败"的对象(职业号与对账照实记),主角仍是没有外观,之后的同步什么也不做
        using var w = new GunnerLookWorld(job);
        TownHero hero = w.Fx.CreateHero();
        hero.Outfit = null;
        HeroProgress progress = w.NewHeroWearing(w.Fx.GunA, w.Fx.CapA);

        JobCombatLook look = JobCombatLook.TryCreate(w.Assets, progress, w.Profile, hero);

        Assert.NotNull(look);
        Assert.False(look.Active);
        Assert.Null(look.Session);
        Assert.Null(hero.Outfit);
        Assert.Equal(Rep(job, OnlineWeaponLook.Skipped, 1, 0), look.Report);
        Assert.Equal(Log(job, "skipped", 1, 0), look.LogLine);
        Assert.False(look.IsStale());                                              // 已失败的不再重试
        Assert.False(look.Sync(hero));
        Assert.Null(hero.Outfit);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_data_failure_that_is_not_a_format_error_while_building_the_chain_is_also_a_failed_look_not_an_exception(int job)
    {
        // 造外观链要先读副本里各个动作的动画文件。数据源在这时出错、抛的又不是格式错误(这里是数据文件被关掉:读时抛 ObjectDisposedException;
        // 真机上是读文件的 IO 错误),外观链照样不抛,返回"已失败"的对象,主角保持原来的基础外观(与"读到格式错误"一样)
        using var w = new GunnerLookWorld(job);
        TownHero hero = w.Fx.CreateHero();
        AvatarOutfit before = hero.Outfit;
        HeroProgress progress = w.NewHeroWearing(w.Fx.GunA, w.Fx.CapA);
        w.Assets.Dispose();
        Assert.Throws<ObjectDisposedException>(() => DungeonMotionSet.Read(w.Assets, w.Profile.ChrPath));      // 前提:这里抛的确实不是格式错误

        JobCombatLook look = JobCombatLook.TryCreate(w.Assets, progress, w.Profile, hero);

        Assert.NotNull(look);
        Assert.False(look.Active);
        Assert.Null(look.Session);
        Assert.Same(before, hero.Outfit);
        Assert.Equal(Rep(job, OnlineWeaponLook.Skipped, 1, 0), look.Report);
        Assert.Equal(Log(job, "skipped", 1, 0), look.LogLine);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_data_failure_that_is_not_a_format_error_while_syncing_also_marks_the_look_failed_and_restores_the_base_look(int job)
    {
        // 同步时要读服务端新给的时装脚本;数据源在这时出错、抛的又不是格式错误(数据文件被关掉:ObjectDisposedException):
        // 外观链照样拦住、不外传,记为失败、主角退回开始前的基础外观(与"读到格式错误"一样),此后不再重试
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        TownHero hero = fx.CreateHero();
        AvatarOutfit before = hero.Outfit;
        HeroProgress progress = w.NewHeroWearing(fx.GunA, fx.CapA);
        JobCombatLook look = JobCombatLook.TryCreate(w.Assets, progress, w.Profile, hero);
        Assert.True(look.Active);
        AvatarOutfit worn = hero.Outfit;
        Assert.NotSame(before, worn);
        w.Assets.Dispose();
        Assert.Throws<ObjectDisposedException>(() => w.Assets.ReadScript(fx.FaceA.EquPath));                  // 前提:这件时装的脚本这时读不了,抛的不是格式错误
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunA, fx.FaceA));                                    // 服务端换了一件时装(脸):要读它的脚本
        Assert.True(look.IsStale());

        bool changed = look.Sync(hero);

        Assert.True(changed);
        Assert.False(look.Active);
        Assert.Same(before, hero.Outfit);
        Assert.False(look.IsStale());
        Assert.Equal(Rep(job, OnlineWeaponLook.Skipped, 1, 0), look.Report);
        Assert.False(look.Sync(hero));
        Assert.Same(before, hero.Outfit);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_failure_while_reading_worn_stats_marks_the_look_failed_and_restores_the_base_look(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        TownHero hero = w.Fx.CreateHero();
        AvatarOutfit before = hero.Outfit;
        HeroProgress progress = w.NewHeroWearing(fx.GunA, fx.CapA);
        JobCombatLook look = JobCombatLook.TryCreate(w.Assets, progress, w.Profile, hero);
        Assert.True(look.Active);
        Assert.NotSame(before, hero.Outfit);

        // 装备栏里的枪换成脚本被截断的那把:读它的数值时抛格式错误。外观链拦住、记为失败、主角退回基础外观,
        // 再按老算法算一遍(老算法同样读不出,异常照旧外传——与 G-1 没有外观链时完全一样)
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunTruncated));
        Assert.ThrowsAny<Dnf.Data.DnfFormatException>(() => look.WornStats(w.Assets, hero, progress));

        Assert.False(look.Active);
        Assert.Same(before, hero.Outfit);

        // 记为失败之后,即使服务端又给了好装备,直接同步也不再重试、不再动主角
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunA, fx.CapA));
        Assert.False(look.IsStale());
        Assert.False(look.Sync(hero));
        Assert.False(look.Active);
        Assert.Same(before, hero.Outfit);
    }

    [Fact]
    public void Worn_stats_without_a_hero_never_throw_out_of_the_look_chain_and_mark_it_failed()
    {
        // 没有主角(取外观上的武器时空引用)属于"任何异常都退回":不抛,按老算法(只看装备栏)给数,外观链记为失败
        using var w = new GunnerLookWorld(JobCombatProfile.GunnerJob);
        GunnerShapedFixture fx = w.Fx;
        TownHero hero = fx.CreateHero();
        HeroProgress progress = w.NewHeroWearing(fx.CapA);
        JobCombatLook look = JobCombatLook.TryCreate(w.Assets, progress, w.Profile, hero);
        Assert.True(look.Active);

        EquipmentStats stats = look.WornStats(w.Assets, null, progress);

        Assert.Equal(HeroPanel.WornEquipment(w.Assets, null, progress), stats);
        Assert.False(look.Active);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Syncing_without_a_hero_does_nothing_reconciles_nothing_and_leaves_the_look_active(int job)
    {
        // 没有主角:什么也不做、不抛(同城镇那条链);外观链不因此记为失败,也不把"已对账"记下来——之后给了主角照样对上服务端
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        TownHero hero = fx.CreateHero();
        HeroProgress progress = w.NewHeroWearing(fx.GunA, fx.CapA);
        JobCombatLook look = JobCombatLook.TryCreate(w.Assets, progress, w.Profile, hero);
        Assert.True(look.Active);
        AvatarOutfit worn = hero.Outfit;
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunA));                 // 服务端摘了帽子:外观链该跟着变
        Assert.True(look.IsStale());

        Assert.False(look.Sync(null));

        Assert.True(look.Active);
        Assert.True(look.IsStale());                                              // 没有对账,仍然是"变了"
        Assert.Same(worn, hero.Outfit);
        Assert.True(look.Sync(hero));
        Assert.False(look.IsStale());
        Assert.True(look.Active);
        Assert.NotSame(worn, hero.Outfit);
        Assert.Equal(Rep(job, OnlineWeaponLook.Shown, 0, 0), look.Report);
    }

    // ------------------------------------------------------------------ (g) 没有外观链的会话:什么都不变;日志行只在有外观链时有

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Sessions_without_a_look_chain_ignore_the_server_equipment_and_report_nothing(int job)
    {
        using var w = new GunnerLookWorld(job, alsoSwordman: true);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress online = w.NewHeroWearing(fx.GunA, fx.CapA, fx.CoatA);

        // 开关关着(宿主不给职业号):没有档案,走老路;服务端的枪与时装一概不画
        RoomCombatSession off = w.CreateDefaultSession(online, false, 360);
        Assert.False(off.JobLookActive);
        Assert.Null(off.JobLookReport);
        Assert.Null(off.JobLookLogLine);
        Assert.Equal(JobCombatGate.None, off.CombatJob);
        Assert.Equal(GunnerLookWorld.Print(w.Fx.CreateOutfit()), GunnerLookWorld.Print(off.Hero.Outfit));

        // 鬼剑士的档案(职业 0):不是枪手系,不走副本换装
        RoomSession room = DemoRoom.CreateRoom(w.Assets, GunnerLookWorld.EmptyMap(), new List<RoomGate>(), w.Fx.CreateOutfit(), 300, 100, false, w.Fx.ChrPath, null);
        RoomCombatSession swordman = RoomCombatSession.Create(
            w.Assets, room, 1, false, online, spawnPlan: map => Array.Empty<RoomMonsterSpawn>(), combatJob: EquipRules.SwordmanJob);
        Assert.Equal(EquipRules.SwordmanJob, swordman.CombatJob);
        Assert.False(swordman.JobLookActive);
        Assert.Null(swordman.JobLookReport);
        Assert.Null(swordman.JobLookLogLine);
        Assert.Equal(GunnerLookWorld.Print(w.Fx.CreateOutfit()), GunnerLookWorld.Print(swordman.Hero.Outfit));

        // 离线进度(没有服务端外观):有枪手档案也不走;没有进度同理
        RoomCombatSession offline = w.CreateSession(ExpTests.Progress(), false);
        Assert.Equal(job, offline.CombatJob);
        Assert.False(offline.JobLookActive);
        Assert.Null(offline.JobLookReport);
        Assert.Null(offline.JobLookLogLine);
        Assert.Equal(LookExpect.Base(w), GunnerLookWorld.Print(offline.Hero.Outfit));
        RoomCombatSession noProgress = w.CreateSession(null, false);
        Assert.Equal(job, noProgress.CombatJob);
        Assert.False(noProgress.JobLookActive);
        Assert.Null(noProgress.JobLookLogLine);
        Assert.Equal(LookExpect.Base(w), GunnerLookWorld.Print(noProgress.Hero.Outfit));
    }

    [Fact]
    public void The_look_chain_applies_to_online_gunner_profiles_only()
    {
        using var w = new GunnerLookWorld(JobCombatProfile.GunnerJob, alsoSwordman: true);
        HeroProgress online = w.NewHero();
        HeroProgress offline = ExpTests.Progress();
        JobCombatProfile gunner = JobCombatProfile.For(JobCombatProfile.GunnerJob);
        JobCombatProfile female = JobCombatProfile.For(JobCombatProfile.FemaleGunnerJob);
        JobCombatProfile swordman = JobCombatProfile.For(EquipRules.SwordmanJob);

        Assert.True(JobCombatLook.AppliesTo(gunner, online));
        Assert.True(JobCombatLook.AppliesTo(female, online));
        Assert.False(JobCombatLook.AppliesTo(swordman, online));        // 鬼剑士不是枪手系
        Assert.False(JobCombatLook.AppliesTo(gunner, offline));         // 离线
        Assert.False(JobCombatLook.AppliesTo(gunner, null));            // 没有进度
        Assert.False(JobCombatLook.AppliesTo(null, online));            // 没有档案

        // TryCreate 对不适用的一律返回 null、不碰主角;参数缺失也返回 null 而不是抛
        TownHero hero = w.Fx.CreateHero();
        AvatarOutfit before = hero.Outfit;
        Assert.Null(JobCombatLook.TryCreate(w.Assets, offline, gunner, hero));
        Assert.Null(JobCombatLook.TryCreate(w.Assets, online, swordman, hero));
        Assert.Null(JobCombatLook.TryCreate(w.Assets, online, null, hero));
        Assert.Null(JobCombatLook.TryCreate(null, online, gunner, hero));
        Assert.Null(JobCombatLook.TryCreate(w.Assets, online, gunner, null));
        Assert.Same(before, hero.Outfit);
    }

    // ------------------------------------------------------------------ (g) 日志行

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void The_log_line_has_the_agreed_shape_and_carries_only_the_job_number_and_counts(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;

        RoomCombatSession none = w.CreateSession(w.NewHero(), false, 360);
        RoomCombatSession some = w.CreateSession(w.NewHeroWearing(fx.GunA, fx.CapA, fx.FaceA, fx.BreastNoImage), false, 360);
        RoomCombatSession skipped = w.CreateSession(w.NewHeroWearing(fx.GunShort), false, 360);
        RoomCombatSession failed = w.CreateSession(w.NewHeroWearing(fx.GunCorrupt, fx.CapA), false, 360);

        Assert.Equal("DNF_ONLINE stage=dungeon event=joblook job=" + job + " weapon=none avatars=0 shown=0 skipped=0", none.JobLookLogLine);
        Assert.Equal("DNF_ONLINE stage=dungeon event=joblook job=" + job + " weapon=shown avatars=3 shown=2 skipped=1", some.JobLookLogLine);
        Assert.Equal("DNF_ONLINE stage=dungeon event=joblook job=" + job + " weapon=skipped avatars=0 shown=0 skipped=0", skipped.JobLookLogLine);
        Assert.Equal("DNF_ONLINE stage=dungeon event=joblook job=" + job + " weapon=skipped avatars=1 shown=0 skipped=1", failed.JobLookLogLine);
        foreach (RoomCombatSession s in new[] { none, some, skipped, failed })
        {
            AssertSanitized(s.JobLookLogLine);
        }

        // 外观链对象自己的那一行与会话给的是同一行(宿主写的就是会话给的)
        TownHero hero = w.Fx.CreateHero();
        JobCombatLook look = JobCombatLook.TryCreate(w.Assets, w.NewHeroWearing(fx.GunA, fx.CapA), w.Profile, hero);
        Assert.Equal(Log(job, "shown", 1, 1), look.LogLine);
    }

    [Fact]
    public void Voices_and_sounds_of_a_gunner_with_a_look_chain_still_follow_the_gunner_table()
    {
        // 外观只管画面:语音表仍是枪手的(缺项静音),穿了枪也一样(挥动声来自枪的武器声音表,不是语音)
        using var w = new GunnerLookWorld(JobCombatProfile.GunnerJob);
        RoomCombatSession s = w.CreateSession(w.NewHeroWearing(w.Fx.GunNeutral, w.Fx.CapA), false, 360);
        var cues = new List<SoundCue>();
        s.DrainSounds(cues);
        cues.Clear();
        s.Update(10, 0, 0, true);
        s.DrainSounds(cues);
        Assert.True(s.Hero.IsAttacking);
        Assert.DoesNotContain(cues, c => c.Kind == SoundCueKind.Voice);
        Assert.Empty(KeysOf(cues));
    }
}
