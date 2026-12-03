using System.Text.RegularExpressions;
using Dnf.Game;
using Dnf.Render;
using static Dnf.Play.Tests.GunnerCloneKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 联网枪手进副本的"克隆时装"(S-7,假设 H 待真服验证:服务端时装槽里的"清除装扮号"是被克隆那件时装的物品编号):
/// 容器(只有 <c>[equipment type]</c>、没有动画职业块的透明底座)本职业读不到变体时,改画它指向的那件;
/// 副本里被指向的那件还要过副本动作覆盖规则(<see cref="DungeonLookRule"/>),所以城镇画得出来的,副本可能放不全(<c>skipped why=rule</c>)。
/// 日志:<see cref="JobCombatLook.CloneLogLines"/>、<see cref="RoomCombatSession.JobLookCloneLogLines"/>(<c>DNF_ONLINE stage=dungeon event=lookclone part=… clear=…</c>),
/// 建房时紧接在 <c>event=joblook</c> 与 <c>lookwhy</c> 之后写,格式与城镇的同名行相同(见 <see cref="OnlineLookCloneLogTests"/>),只有枚举词与整数。
/// 数据是 <see cref="GunnerShapedFixture"/> 的合成数据加上 <see cref="GunnerCloneKit"/> 的四个容器,期望值全是手算的字面串。
/// 外观链已失败、没有外观链、没有容器没画出来的部位时都是空表。
/// </summary>
public sealed class JobCombatLookCloneTests
{
    private const string Clone = "DNF_ONLINE stage=dungeon event=lookclone ";
    private const string Why = "DNF_ONLINE stage=dungeon event=lookwhy ";
    private const string TownClone = "DNF_ONLINE stage=town event=lookclone ";

    private static string JobLine(int job, string weapon, int wanted, int shown)
    {
        return "DNF_ONLINE stage=dungeon event=joblook job=" + job + " weapon=" + weapon + " avatars=" + wanted + " shown=" + shown + " skipped=" + (wanted - shown);
    }

    /// <summary>枪手系的合成世界 + 四个克隆容器与它们登记进去的物品目录。</summary>
    private sealed class CloneGunner : IDisposable
    {
        public CloneGunner(int job, bool alsoSwordman = false)
        {
            Job = job;
            World = new GunnerLookWorld(job, alsoSwordman, Gear(JobCombatProfile.For(job).EquipRoot));
            Data = BuildGameData(World.Fx);
        }

        public int Job { get; }

        public GunnerLookWorld World { get; }

        public GunnerShapedFixture Fx => World.Fx;

        public GameData Data { get; }

        public string PathOfContainer(Box box) => PathOf(Fx.EquipRoot, box).ToLowerInvariant();

        public HeroProgress Hero(params OnlineItemSlotEntry[] avatars) => NewHero(Data, Job, avatars);

        public RoomCombatSession Session(HeroProgress progress) => World.CreateSession(progress, false, 360);

        public void Dispose() => World.Dispose();
    }

    // ------------------------------------------------------------------ 画上被指向的那件

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_container_the_dungeon_cannot_read_is_drawn_as_the_item_it_points_to(int job)
    {
        using var c = new CloneGunner(job);
        GunnerShapedFixture fx = c.Fx;
        HeroProgress progress = c.Hero(Entry(Coat, Points(fx.CoatA)));

        RoomCombatSession s = c.Session(progress);

        Assert.True(s.JobLookActive);
        Assert.Equal(JobLine(job, "none", 1, 1), s.JobLookLogLine);
        Assert.Empty(s.JobLookWhyLogLines);                       // 画上了:该部位不再有"没画出来"的原因
        Assert.Equal(new[] { Clone + "part=3 clear=used" }, s.JobLookCloneLogLines);

        // 画出来的就是被指向的那件:与"直接穿着它"的一局逐件相同(装备序列、图层序列),对账结果也相同;容器自己不在外观里
        RoomCombatSession direct = c.Session(c.World.NewHeroWearing(fx.CoatA));
        Assert.Equal(GunnerLookWorld.Print(direct.Hero.Outfit), GunnerLookWorld.Print(s.Hero.Outfit));
        Assert.Equal<OnlineLookReport?>(direct.JobLookReport, s.JobLookReport);
        Assert.Contains(fx.CoatA.EquPath.ToLowerInvariant(), GunnerLookWorld.ItemPaths(s.Hero.Outfit));
        Assert.DoesNotContain(c.PathOfContainer(Coat), GunnerLookWorld.ItemPaths(s.Hero.Outfit));
        Assert.Empty(direct.JobLookCloneLogLines);                // 直接穿着没有克隆

        // 城镇那一侧(同一份进度、不给副本规则):同一件、同一个词,只有行首的阶段不同
        (AvatarSession town, TownHero townHero) = c.World.TownSide(progress);
        Assert.Equal(GunnerLookWorld.Print(townHero.Outfit), GunnerLookWorld.Print(s.Hero.Outfit));
        Assert.Equal(new[] { TownClone + "part=3 clear=used" }, OnlineTownLog.LookCloneLines(town.LookClone));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void The_dungeon_rule_rejecting_the_pointed_to_item_is_written_as_skipped_why_rule_and_the_town_still_draws_it(int job)
    {
        using var c = new CloneGunner(job);
        GunnerShapedFixture fx = c.Fx;
        // 腰饰只有一帧:城镇画得出来(没有规则),副本动作覆盖规则放不全
        HeroProgress progress = c.Hero(Entry(Waist, Points(fx.WaistShort)));

        RoomCombatSession s = c.Session(progress);

        Assert.True(s.JobLookActive);
        Assert.Equal(JobLine(job, "none", 1, 0), s.JobLookLogLine);
        Assert.Equal(new[] { Why + "part=7 reason=novariation varjobs=none" }, s.JobLookWhyLogLines);   // 容器自己的原因照旧
        Assert.Equal(new[] { Clone + "part=7 clear=skipped why=rule" }, s.JobLookCloneLogLines);
        Assert.Equal(LookExpect.Base(c.World), GunnerLookWorld.Print(s.Hero.Outfit));                  // 什么也没换上:基础外观

        (AvatarSession town, TownHero townHero) = c.World.TownSide(progress);
        Assert.Equal<OnlineLookReport?>(new OnlineLookReport(job, OnlineWeaponLook.None, 1, 1), town.LookReport);
        Assert.Equal(new[] { TownClone + "part=7 clear=used" }, OnlineTownLog.LookCloneLines(town.LookClone));
        Assert.Contains(fx.WaistShort.EquPath.ToLowerInvariant(), GunnerLookWorld.ItemPaths(townHero.Outfit));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, "breast", 6, "image")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "breast", 6, "image")]
    [InlineData(JobCombatProfile.GunnerJob, "cap", 0, "read")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "cap", 0, "read")]
    public void A_pointed_to_item_that_cannot_be_drawn_keeps_the_container_reason_and_names_why(int job, string which, int part, string word)
    {
        using var c = new CloneGunner(job);
        GunnerShapedFixture fx = c.Fx;
        // 胸饰的图片不在图包里;帽子的脚本被截断(读它抛格式错误)
        OnlineItemSlotEntry entry = which == "breast" ? Entry(Breast, Points(fx.BreastNoImage)) : Entry(Cap, Points(fx.CapTruncated));

        RoomCombatSession s = c.Session(c.Hero(entry));

        Assert.True(s.JobLookActive);
        Assert.Equal(JobLine(job, "none", 1, 0), s.JobLookLogLine);
        Assert.Equal(new[] { Why + "part=" + part + " reason=novariation varjobs=none" }, s.JobLookWhyLogLines);
        Assert.Equal(new[] { Clone + "part=" + part + " clear=skipped why=" + word }, s.JobLookCloneLogLines);
        Assert.Equal(LookExpect.Base(c.World), GunnerLookWorld.Print(s.Hero.Outfit));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Every_state_is_written_in_part_order_next_to_a_used_one(int job)
    {
        using var c = new CloneGunner(job);
        GunnerShapedFixture fx = c.Fx;
        HeroProgress progress = c.Hero(
            Entry(Waist, Points(fx.ShoesA)),                 // 号码指向的是鞋(部位 5),容器是腰饰(部位 7):part
            Entry(Breast, UnknownCode),                      // 目录里没有的号:absent
            Entry(Coat, Points(fx.CoatA)),                   // 画上了:used
            Entry(Cap, 0));                                  // 没有号:zero

        RoomCombatSession s = c.Session(progress);

        Assert.True(s.JobLookActive);
        Assert.Equal(JobLine(job, "none", 4, 1), s.JobLookLogLine);
        Assert.Equal(
            new[]
            {
                Why + "part=0 reason=novariation varjobs=none",
                Why + "part=6 reason=novariation varjobs=none",
                Why + "part=7 reason=novariation varjobs=none",
            },
            s.JobLookWhyLogLines);
        Assert.Equal(
            new[]
            {
                Clone + "part=0 clear=zero",
                Clone + "part=3 clear=used",
                Clone + "part=6 clear=absent",
                Clone + "part=7 clear=part",
            },
            s.JobLookCloneLogLines);
        Assert.Equal<OnlineLookReport?>(new OnlineLookReport(job, OnlineWeaponLook.None, 4, 1), s.JobLookReport);
    }

    // ------------------------------------------------------------------ 没有要写的时候一行都不写

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Nothing_is_written_when_every_worn_part_is_drawn_by_itself_or_nothing_is_worn(int job)
    {
        using var c = new CloneGunner(job);
        GunnerShapedFixture fx = c.Fx;

        RoomCombatSession dressed = c.Session(c.World.NewHeroWearing(fx.GunA, fx.CapA, fx.CoatA));
        RoomCombatSession bare = c.Session(c.World.NewHero());

        Assert.Equal(JobLine(job, "shown", 2, 2), dressed.JobLookLogLine);
        Assert.NotNull(dressed.JobLookCloneLogLines);
        Assert.Empty(dressed.JobLookCloneLogLines);
        Assert.Equal(JobLine(job, "none", 0, 0), bare.JobLookLogLine);
        Assert.NotNull(bare.JobLookCloneLogLines);
        Assert.Empty(bare.JobLookCloneLogLines);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Sessions_without_a_look_chain_have_an_empty_clone_table_never_null(int job)
    {
        using var c = new CloneGunner(job, alsoSwordman: true);
        HeroProgress online = c.Hero(Entry(Coat, Points(c.Fx.CoatA)));

        RoomCombatSession off = c.World.CreateDefaultSession(online, false, 360);              // 开关关着:没有档案,走老路
        RoomSession room = DemoRoom.CreateRoom(c.World.Assets, GunnerLookWorld.EmptyMap(), new List<RoomGate>(), c.Fx.CreateOutfit(), 300, 100, false, c.Fx.ChrPath, null);
        RoomCombatSession swordman = RoomCombatSession.Create(
            c.World.Assets, room, 1, false, online, spawnPlan: map => Array.Empty<RoomMonsterSpawn>(), combatJob: EquipRules.SwordmanJob);
        RoomCombatSession offline = c.World.CreateSession(ExpTests.Progress(), false);        // 离线进度:有枪手档案也不走外观链
        RoomCombatSession noProgress = c.World.CreateSession(null, false);

        foreach (RoomCombatSession s in new[] { off, swordman, offline, noProgress })
        {
            Assert.False(s.JobLookActive);
            Assert.NotNull(s.JobLookCloneLogLines);
            Assert.Empty(s.JobLookCloneLogLines);
        }
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_failed_look_chain_writes_no_clone_lines(int job)
    {
        using var c = new CloneGunner(job);
        GunnerShapedFixture fx = c.Fx;

        // 枪的图片被截断:同步时抛异常,整条外观链失败、主角退回基础外观;容器与指向它的号都在,但没有逐件的解析
        HeroProgress progress = HeroProgress.CreateOnline(c.Data, null, OnlineProfile(job));
        progress.RestrictCombatWeapon(_ => false);
        progress.ApplyOnlineItems(Sync(new[] { Entry(fx.GunCorrupt) }, new[] { Entry(Coat, Points(fx.CoatA)) }));
        RoomCombatSession failed = c.Session(progress);

        Assert.False(failed.JobLookActive);
        Assert.Equal(JobLine(job, "skipped", 1, 0), failed.JobLookLogLine);
        Assert.Empty(failed.JobLookWhyLogLines);
        Assert.NotNull(failed.JobLookCloneLogLines);
        Assert.Empty(failed.JobLookCloneLogLines);
        Assert.Equal(LookExpect.Base(c.World), GunnerLookWorld.Print(failed.Hero.Outfit));

        // 外观链造不出来(拿女枪手的数据问枪手的档案):同样没有
        if (job == JobCombatProfile.FemaleGunnerJob)
        {
            TownHero hero = fx.CreateHero();
            JobCombatLook look = JobCombatLook.TryCreate(c.World.Assets, c.Hero(Entry(Coat, Points(fx.CoatA))), JobCombatProfile.For(JobCombatProfile.GunnerJob), hero);
            Assert.NotNull(look);
            Assert.False(look.Active);
            Assert.Null(look.Session);
            Assert.NotNull(look.CloneLogLines);
            Assert.Empty(look.CloneLogLines);
        }
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void The_clone_lines_vanish_once_the_look_chain_fails_later(int job)
    {
        using var c = new CloneGunner(job);
        GunnerShapedFixture fx = c.Fx;
        HeroProgress progress = c.Hero(Entry(Coat, UnknownCode));
        TownHero hero = fx.CreateHero();
        JobCombatLook look = JobCombatLook.TryCreate(c.World.Assets, progress, JobCombatProfile.For(job), hero);
        Assert.NotNull(look);
        Assert.True(look.Active);
        Assert.Equal(new[] { Clone + "part=3 clear=absent" }, look.CloneLogLines);

        // 灵气的图片被截断:同步时抛异常,外观链失败。上衣容器那一条(清单与号码都没变,不重判)的记录还留在里面那条城镇的链里,
        // 但已失败的外观链不再写任何逐件的行(主角退回基础外观,joblook 那一行已经记了"全部跳过")
        progress.ApplyOnlineItems(Sync(Array.Empty<OnlineItemSlotEntry>(), new[] { Entry(Coat, UnknownCode), Entry(fx.AuroraCorrupt) }));
        look.Sync(hero);

        Assert.False(look.Active);
        Assert.Equal(new[] { new AvatarCloneLook(3, AvatarCloneState.Absent, false, AvatarSkipReason.None) }, look.Session.LookClone);
        Assert.NotNull(look.CloneLogLines);
        Assert.Empty(look.CloneLogLines);
        Assert.Empty(look.WhyLogLines);
    }

    // ------------------------------------------------------------------ 跟着进度走

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_change_of_the_clear_number_alone_is_picked_up_by_a_running_room(int job)
    {
        using var c = new CloneGunner(job);
        GunnerShapedFixture fx = c.Fx;
        HeroProgress progress = c.Hero(Entry(Coat, UnknownCode));
        RoomCombatSession s = c.Session(progress);

        Assert.Equal(new[] { Clone + "part=3 clear=absent" }, s.JobLookCloneLogLines);
        Assert.Equal<OnlineLookReport?>(new OnlineLookReport(job, OnlineWeaponLook.None, 1, 0), s.JobLookReport);
        Assert.Equal(LookExpect.Base(c.World), GunnerLookWorld.Print(s.Hero.Outfit));

        // 服务端的容器没变、只是清除装扮号变了(指向上衣 CoatA):下一次同步把它画上
        progress.ApplyOnlineItems(Sync(Array.Empty<OnlineItemSlotEntry>(), new[] { Entry(Coat, Points(fx.CoatA)) }));
        s.SyncProgress();

        Assert.Equal(new[] { Clone + "part=3 clear=used" }, s.JobLookCloneLogLines);
        Assert.Empty(s.JobLookWhyLogLines);
        Assert.Equal<OnlineLookReport?>(new OnlineLookReport(job, OnlineWeaponLook.None, 1, 1), s.JobLookReport);
        Assert.Equal(GunnerLookWorld.Print(c.Session(c.World.NewHeroWearing(fx.CoatA)).Hero.Outfit), GunnerLookWorld.Print(s.Hero.Outfit));

        // 号码清零:回到基础外观,写 zero
        progress.ApplyOnlineItems(Sync(Array.Empty<OnlineItemSlotEntry>(), new[] { Entry(Coat, 0) }));
        s.SyncProgress();

        Assert.Equal(new[] { Clone + "part=3 clear=zero" }, s.JobLookCloneLogLines);
        Assert.Equal(LookExpect.Base(c.World), GunnerLookWorld.Print(s.Hero.Outfit));

        // 容器脱下:没有这个部位了,一行都不写
        progress.ApplyOnlineItems(Sync(Array.Empty<OnlineItemSlotEntry>(), Array.Empty<OnlineItemSlotEntry>()));
        s.SyncProgress();

        Assert.Empty(s.JobLookCloneLogLines);
        Assert.Empty(s.JobLookWhyLogLines);
        Assert.Equal(JobLine(job, "none", 0, 0), "DNF_ONLINE stage=dungeon event=joblook " + s.JobLookReport);
    }

    // ------------------------------------------------------------------ 日志里只有枚举词与整数

    private static readonly Regex Allowed = new Regex(
        "^DNF_ONLINE stage=dungeon event=lookclone part=[0-9] clear=(zero|absent|notequip|part|used|skipped why=(none|read|part|novariation|nolayers|image|skinimage|rule|wear))$",
        RegexOptions.CultureInvariant);

    private static readonly string[] FailMarkers = { " event=fail", " result=fail ", "Exception:", "Exception at" };

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void The_clone_lines_carry_only_enum_words_and_part_numbers(int job)
    {
        using var c = new CloneGunner(job);
        GunnerShapedFixture fx = c.Fx;
        var lines = new List<string>();
        foreach (HeroProgress progress in new[]
        {
            c.Hero(Entry(Waist, Points(fx.ShoesA)), Entry(Breast, UnknownCode), Entry(Coat, Points(fx.CoatA)), Entry(Cap, 0)),
            c.Hero(Entry(Waist, Points(fx.WaistShort)), Entry(Breast, Points(fx.BreastNoImage)), Entry(Cap, Points(fx.CapTruncated))),
        })
        {
            lines.AddRange(c.Session(progress).JobLookCloneLogLines);
        }

        Assert.Equal(7, lines.Count);
        foreach (string line in lines)
        {
            Assert.Matches(Allowed, line);
            foreach (string marker in FailMarkers)
            {
                Assert.DoesNotContain(marker, line, StringComparison.Ordinal);
            }

            // 号码、物品编号、路径、层名、容器与被指向的那件的任何痕迹都不在行里
            Assert.DoesNotContain(UnknownCode.ToString(), line, StringComparison.Ordinal);
            foreach (Box box in All)
            {
                Assert.DoesNotContain(box.Code.ToString(), line, StringComparison.Ordinal);
            }
            foreach (GunnerShapedFixture.LookItem item in fx.LookItems)
            {
                Assert.DoesNotContain(item.Code.ToString(), line, StringComparison.Ordinal);
            }
            foreach (string forbidden in new[] { ".equ", "/", "equipment", "avatar", "coat_a", "cap_a", "gt_" })
            {
                Assert.DoesNotContain(forbidden, line, StringComparison.Ordinal);
            }
        }
    }
}
