using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 联网枪手进副本的"跳过原因"日志行(S-4:<see cref="JobCombatLook.WhyLogLines"/>、<see cref="RoomCombatSession.JobLookWhyLogLines"/>,
/// <c>DNF_ONLINE stage=dungeon event=lookwhy …</c>):建房时紧接在 <c>event=joblook</c> 之后写;格式与城镇的同名行相同(见 <see cref="OnlineLookWhyLogTests"/>),
/// 原因里多出副本才有的 <c>rule</c>(副本动作覆盖规则不让穿)。数据是 <see cref="GunnerShapedFixture"/> 的合成数据,期望值全是手算的字面串。
/// 外观链已失败(主角已退回基础外观,没有逐件原因)、没有外观链、没有跳过时都是空表。
/// </summary>
public sealed class JobCombatLookWhyTests
{
    private const string Dungeon = "DNF_ONLINE stage=dungeon event=lookwhy ";

    private static string JobLine(int job, string weapon, int wanted, int shown)
    {
        return "DNF_ONLINE stage=dungeon event=joblook job=" + job + " weapon=" + weapon + " avatars=" + wanted + " shown=" + shown + " skipped=" + (wanted - shown);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Every_skipped_part_and_the_weapon_get_a_dungeon_line_in_part_order_and_the_town_side_has_fewer(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        // 枪 GunHalf:第二层只有一帧,城镇画得出、副本放不全;帽子脚本被截断;脸、上衣照穿;胸饰图片不在图包里;腰饰只有一帧(城镇画得出、副本放不全);皮肤图不在图包里
        HeroProgress progress = w.NewHeroWearing(fx.GunHalf, fx.CapTruncated, fx.FaceA, fx.CoatA, fx.BreastNoImage, fx.WaistShort, fx.SkinNoImage);

        RoomCombatSession s = w.CreateSession(progress, false, 360);

        Assert.True(s.JobLookActive);
        Assert.Equal(JobLine(job, "skipped", 6, 2), s.JobLookLogLine);
        Assert.Equal(
            new[]
            {
                Dungeon + "part=0 reason=read",
                Dungeon + "part=6 reason=image layers=1 missing=1",
                Dungeon + "part=7 reason=rule",
                Dungeon + "part=8 reason=skinimage",
                Dungeon + "part=weapon reason=rule",
            },
            s.JobLookWhyLogLines);

        // 对照城镇那一侧(同一份进度、不给副本规则):枪与腰饰穿得上,所以只剩前面三条;格式是同一种,只有行首的阶段不同
        (AvatarSession town, _) = w.TownSide(progress);
        Assert.Equal(
            new[]
            {
                "DNF_ONLINE stage=town event=lookwhy part=0 reason=read",
                "DNF_ONLINE stage=town event=lookwhy part=6 reason=image layers=1 missing=1",
                "DNF_ONLINE stage=town event=lookwhy part=8 reason=skinimage",
            },
            OnlineTownLog.LookWhyLines(town.LookWhy));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void The_town_reasons_of_a_weapon_come_through_unchanged_in_the_dungeon(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;

        Assert.Equal(new[] { Dungeon + "part=weapon reason=image layers=1 missing=1" }, w.CreateSession(w.NewHeroWearing(fx.GunNoImage), false, 360).JobLookWhyLogLines);
        Assert.Equal(new[] { Dungeon + "part=weapon reason=read" }, w.CreateSession(w.NewHeroWearing(fx.GunTruncated), false, 360).JobLookWhyLogLines);
        Assert.Equal(new[] { Dungeon + "part=weapon reason=rule" }, w.CreateSession(w.NewHeroWearing(fx.GunShort), false, 360).JobLookWhyLogLines);
        Assert.Equal(new[] { Dungeon + "part=weapon reason=rule" }, w.CreateSession(w.NewHeroWearing(fx.GunHalfFirst), false, 360).JobLookWhyLogLines);
        // 皮肤:图包里没有的是 skinimage;只有一帧的城镇换、副本不换,是副本的规则拒绝(rule)
        Assert.Equal(new[] { Dungeon + "part=8 reason=skinimage" }, w.CreateSession(w.NewHeroWearing(fx.SkinNoImage), false, 360).JobLookWhyLogLines);
        Assert.Equal(new[] { Dungeon + "part=8 reason=rule" }, w.CreateSession(w.NewHeroWearing(fx.SkinShort), false, 360).JobLookWhyLogLines);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Nothing_skipped_or_nothing_worn_writes_no_line_and_the_joblook_line_is_unchanged(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;

        RoomCombatSession dressed = w.CreateSession(w.NewHeroWearing(fx.GunA, fx.CapA, fx.CoatA), false, 360);
        RoomCombatSession bare = w.CreateSession(w.NewHero(), false, 360);

        Assert.Equal(JobLine(job, "shown", 2, 2), dressed.JobLookLogLine);
        Assert.NotNull(dressed.JobLookWhyLogLines);
        Assert.Empty(dressed.JobLookWhyLogLines);
        Assert.Equal(JobLine(job, "none", 0, 0), bare.JobLookLogLine);
        Assert.NotNull(bare.JobLookWhyLogLines);
        Assert.Empty(bare.JobLookWhyLogLines);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Sessions_without_a_look_chain_have_an_empty_table_never_null(int job)
    {
        using var w = new GunnerLookWorld(job, alsoSwordman: true);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress online = w.NewHeroWearing(fx.GunShort, fx.CapA, fx.BreastNoImage);

        RoomCombatSession off = w.CreateDefaultSession(online, false, 360);                  // 开关关着:没有档案,走老路
        RoomSession room = DemoRoom.CreateRoom(w.Assets, GunnerLookWorld.EmptyMap(), new List<RoomGate>(), w.Fx.CreateOutfit(), 300, 100, false, w.Fx.ChrPath, null);
        RoomCombatSession swordman = RoomCombatSession.Create(
            w.Assets, room, 1, false, online, spawnPlan: map => Array.Empty<RoomMonsterSpawn>(), combatJob: EquipRules.SwordmanJob);
        RoomCombatSession offline = w.CreateSession(ExpTests.Progress(), false);              // 离线进度:有枪手档案也不走外观链
        RoomCombatSession noProgress = w.CreateSession(null, false);

        foreach (RoomCombatSession s in new[] { off, swordman, offline, noProgress })
        {
            Assert.False(s.JobLookActive);
            Assert.NotNull(s.JobLookWhyLogLines);
            Assert.Empty(s.JobLookWhyLogLines);
        }
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_failed_look_chain_has_no_per_item_reasons(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;

        // 枪的图片被截断:同步时抛异常,整条外观链失败、主角退回基础外观;记了"全部跳过"的 joblook 行,没有逐件原因
        RoomCombatSession failed = w.CreateSession(w.NewHeroWearing(fx.GunCorrupt, fx.CapA, fx.BreastNoImage), false, 360);
        Assert.False(failed.JobLookActive);
        Assert.Equal(JobLine(job, "skipped", 2, 0), failed.JobLookLogLine);
        Assert.NotNull(failed.JobLookWhyLogLines);
        Assert.Empty(failed.JobLookWhyLogLines);

        // 外观链造不出来(拿女枪手的数据问枪手的档案):同样没有逐件原因
        if (job == JobCombatProfile.FemaleGunnerJob)
        {
            TownHero hero = fx.CreateHero();
            JobCombatLook look = JobCombatLook.TryCreate(w.Assets, w.NewHeroWearing(fx.GunA, fx.CapA), JobCombatProfile.For(JobCombatProfile.GunnerJob), hero);
            Assert.NotNull(look);
            Assert.False(look.Active);
            Assert.Null(look.Session);
            Assert.Empty(look.WhyLogLines);
            Assert.NotNull(look.WhyLogLines);
        }
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void The_lines_follow_a_later_equipment_change_and_vanish_once_the_look_fails(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        HeroProgress progress = w.NewHeroWearing(fx.GunShort, fx.CapA);
        RoomCombatSession s = w.CreateSession(progress, false, 360);
        Assert.Equal(new[] { Dungeon + "part=weapon reason=rule" }, s.JobLookWhyLogLines);

        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunNoImage, fx.CapA, fx.BreastNoImage));
        s.SyncProgress();
        Assert.Equal(
            new[] { Dungeon + "part=6 reason=image layers=1 missing=1", Dungeon + "part=weapon reason=image layers=1 missing=1" },
            s.JobLookWhyLogLines);

        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunA, fx.CapA));
        s.SyncProgress();
        Assert.True(s.JobLookActive);
        Assert.Empty(s.JobLookWhyLogLines);

        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunShort, fx.CapA, fx.AuroraCorrupt));     // 灵气的图片被截断:同步抛异常,外观链失败
        s.SyncProgress();
        Assert.False(s.JobLookActive);
        Assert.Empty(s.JobLookWhyLogLines);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void The_lines_carry_only_enum_words_and_integers_and_nothing_a_log_validator_reads_as_a_failure(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        RoomCombatSession s = w.CreateSession(
            w.NewHeroWearing(fx.GunHalf, fx.CapTruncated, fx.FaceA, fx.CoatA, fx.BreastNoImage, fx.WaistShort, fx.SkinNoImage), false, 360);

        IReadOnlyList<string> lines = s.JobLookWhyLogLines;

        Assert.Equal(5, lines.Count);
        foreach (string line in lines)
        {
            Assert.Matches(OnlineLookWhyLogTests.Allowed, line);
            foreach (GunnerShapedFixture.LookItem item in fx.LookItems)
            {
                Assert.DoesNotContain(item.Code.ToString(), line);
                Assert.DoesNotContain(item.EquPath, line, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(System.IO.Path.GetFileNameWithoutExtension(item.EquPath), line, StringComparison.OrdinalIgnoreCase);
            }
            foreach (string name in new[] { "gunb", "gunc", "cap_a", "cap_b", "coat_a", "coat_b", "face_a", "breast_a", "waist_a", "hair_a", "aurora_a", "equipment", ".equ", ".img", "Hero900" })
            {
                Assert.DoesNotContain(name, line, StringComparison.OrdinalIgnoreCase);
            }
            foreach (string marker in OnlineLookWhyLogTests.FailMarkers)
            {
                Assert.DoesNotContain(marker, line);
            }
        }
    }
}
