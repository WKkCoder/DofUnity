using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using static Dnf.Play.Tests.PlaceholderKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 G-1c:没武器的联网枪手(职业 2、5)攻击面板的占位(<see cref="JobCombatPanel"/>、<see cref="JobCombatProfile.PlaceholderWeapon"/>)的单元测试。
/// 数值全是手写的小数(见 <see cref="PlaceholderKit"/>):占位武器 物攻 100、魔攻 60、物暴 2.5、魔暴 1.5;戒指 5、3、0.25、0;期望值是手算的字面数
/// (浮点都取二进制下精确的 0.25 的倍数,和不会有舍入)。职业只用编号。
/// 钉住的事:占位的路径与档案字段;"没穿武器"看外观与装备栏两处;范围外(没有档案、鬼剑士、穿着武器)原样返回且不读脚本;读不出、全零、抛数据格式或读文件异常都按没有占位;
/// 只抓这两种异常,别的异常照常往外抛;参数检查。
/// </summary>
public sealed class JobCombatPanelTests
{
    private static readonly Func<string, EquipmentStats> PlaceholderReader = path => path == JobCombatPanel.PlaceholderWeaponPath ? PlaceholderStats : default;

    // ------------------------------------------------------------------ 路径与档案字段

    [Fact]
    public void The_placeholder_path_names_the_swordman_starter_weapon_by_the_rule_the_weapon_swap_uses()
    {
        Assert.Equal(DemoHero.SwordmanEquipRoot + "/" + DemoHero.StarterWeapon, JobCombatPanel.PlaceholderWeaponPath);
        Assert.True(HeroLook.SameEquipPath(DemoHero.StarterWeapon, JobCombatPanel.PlaceholderWeaponPath));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_gunner_profile_has_no_starter_weapon_and_carries_the_placeholder_path(int job)
    {
        JobCombatProfile profile = JobCombatProfile.For(job);

        Assert.Null(profile.StarterWeapon);
        Assert.Equal(JobCombatPanel.PlaceholderWeaponPath, profile.PlaceholderWeapon);
        Assert.Equal(DemoHero.SwordmanEquipRoot + "/" + DemoHero.StarterWeapon, profile.PlaceholderWeapon);
    }

    [Fact]
    public void The_swordman_profile_has_a_starter_weapon_and_no_placeholder_and_other_jobs_have_no_profile()
    {
        JobCombatProfile swordman = JobCombatProfile.For(EquipRules.SwordmanJob);

        Assert.Equal(DemoHero.StarterWeapon, swordman.StarterWeapon);
        Assert.Null(swordman.PlaceholderWeapon);
        Assert.Null(JobCombatProfile.For(1));
        Assert.Null(JobCombatProfile.For(3));
        Assert.Null(JobCombatProfile.For(-1));
    }

    // ------------------------------------------------------------------ 有没有穿武器

    [Fact]
    public void A_weapon_counts_as_worn_when_it_is_in_the_outfit_or_in_the_weapon_slot_and_not_otherwise()
    {
        using GunnerShapedFixture fx = Fixture(JobCombatProfile.GunnerJob);
        TownHero bare = fx.CreateHero();
        HeroProgress empty = ExpTests.Progress();
        Assert.False(JobCombatPanel.WeaponWorn(bare, null));
        Assert.False(JobCombatPanel.WeaponWorn(bare, empty));
        Assert.False(JobCombatPanel.WeaponWorn(null, null));
        Assert.False(JobCombatPanel.WeaponWorn(null, empty));

        TownHero armed = fx.CreateHero();                                          // 只有外观里有
        Assert.True(HeroLook.TrySwapWeapon(fx.Assets, armed, GunPath(JobCombatProfile.GunnerJob)));
        Assert.True(JobCombatPanel.WeaponWorn(armed, null));
        Assert.True(JobCombatPanel.WeaponWorn(armed, empty));

        HeroProgress slot = ExpTests.Progress();                                   // 只有装备栏里有(脚本读不到,外观穿不出来)
        Wear(slot, Gear(1, UnreadableWeaponPath, EquipmentParts.Weapon));
        Assert.True(JobCombatPanel.WeaponWorn(bare, slot));
        Assert.True(JobCombatPanel.WeaponWorn(null, slot));

        HeroProgress ring = ExpTests.Progress();                                   // 装备栏里穿的不是武器
        Wear(ring, Gear(2, RingPath, EquipmentParts.Ring));
        Assert.False(JobCombatPanel.WeaponWorn(bare, ring));
    }

    [Fact]
    public void An_outfit_weapon_is_recognised_whatever_the_case_of_its_equipment_type()
    {
        using GunnerShapedFixture fx = Fixture(JobCombatProfile.GunnerJob);
        TownHero hero = fx.CreateHero();

        Assert.True(HeroLook.TrySwapWeapon(fx.Assets, hero, CasedWeaponPath));
        Assert.Equal("[Weapon]", hero.Outfit.Items.Single(i => i.EquPath == CasedWeaponPath).EquipmentType);      // 前提:脚本里写的是 [Weapon]
        Assert.True(JobCombatPanel.WeaponWorn(hero, null));
    }

    [Theory]
    [InlineData(-1, false, false, false)]
    [InlineData(0, false, false, false)]
    [InlineData(1, false, false, false)]
    [InlineData(JobCombatProfile.GunnerJob, false, false, true)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, false, false, true)]
    [InlineData(JobCombatProfile.GunnerJob, true, false, false)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, true, false, false)]
    [InlineData(JobCombatProfile.GunnerJob, false, true, false)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, false, true, false)]
    [InlineData(JobCombatProfile.GunnerJob, true, true, false)]
    [InlineData(0, true, false, false)]
    [InlineData(0, false, true, false)]
    public void The_placeholder_needs_a_gunner_profile_and_no_weapon_in_the_outfit_and_none_in_the_slot(int job, bool outfitWeapon, bool slotWeapon, bool expected)
    {
        using GunnerShapedFixture fx = Fixture(JobCombatProfile.GunnerJob);
        TownHero hero = fx.CreateHero();
        if (outfitWeapon)
        {
            Assert.True(HeroLook.TrySwapWeapon(fx.Assets, hero, GunPath(JobCombatProfile.GunnerJob)));
        }
        HeroProgress progress = ExpTests.Progress();
        if (slotWeapon)
        {
            Wear(progress, Gear(1, UnreadableWeaponPath, EquipmentParts.Weapon));
        }

        Assert.Equal(expected, JobCombatPanel.GivesPlaceholder(JobCombatProfile.For(job), hero, progress));
    }

    // ------------------------------------------------------------------ 加上去的数

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_bare_gunner_gets_the_placeholders_four_numbers_added_to_what_is_already_worn(int job)
    {
        using GunnerShapedFixture fx = Fixture(JobCombatProfile.GunnerJob);        // 只借一个空手的主角
        var reads = new List<string>();
        Func<string, EquipmentStats> read = path =>
        {
            reads.Add(path);
            return PlaceholderReader(path);
        };

        EquipmentStats alone = JobCombatPanel.WithPlaceholder(default, read, JobCombatProfile.For(job), fx.CreateHero(), null);
        EquipmentStats withRing = JobCombatPanel.WithPlaceholder(new EquipmentStats(7, 5, 0.5f, 0.25f), read, JobCombatProfile.For(job), fx.CreateHero(), ExpTests.Progress());

        Assert.Equal((100, 60, 2.5f, 1.5f), Of(alone));
        Assert.Equal((107, 65, 3.0f, 1.75f), Of(withRing));
        Assert.Equal(new[] { JobCombatPanel.PlaceholderWeaponPath, JobCombatPanel.PlaceholderWeaponPath }, reads);        // 每次只读占位那一件,一次
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(JobCombatProfile.GunnerJob, true)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, true)]
    public void Outside_the_scope_the_worn_numbers_come_back_untouched_and_no_script_is_read(int job, bool outfitWeapon)
    {
        using GunnerShapedFixture fx = Fixture(JobCombatProfile.GunnerJob);
        TownHero hero = fx.CreateHero();
        if (outfitWeapon)
        {
            Assert.True(HeroLook.TrySwapWeapon(fx.Assets, hero, GunPath(JobCombatProfile.GunnerJob)));
        }
        var reads = new List<string>();
        Func<string, EquipmentStats> read = path =>
        {
            reads.Add(path);
            return PlaceholderReader(path);
        };
        var worn = new EquipmentStats(7, 5, 0.5f, 0.25f);

        EquipmentStats got = JobCombatPanel.WithPlaceholder(worn, read, JobCombatProfile.For(job), hero, null);

        Assert.Equal((7, 5, 0.5f, 0.25f), Of(got));
        Assert.Empty(reads);
    }

    [Fact]
    public void A_missing_hero_and_a_missing_progress_still_count_as_wearing_no_weapon()
    {
        EquipmentStats got = JobCombatPanel.WithPlaceholder(default, PlaceholderReader, JobCombatProfile.For(JobCombatProfile.GunnerJob), null, null);

        Assert.Equal((100, 60, 2.5f, 1.5f), Of(got));
    }

    // ------------------------------------------------------------------ 读不出来

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void An_unreadable_or_all_zero_placeholder_changes_nothing_and_throws_nothing(int job)
    {
        using GunnerShapedFixture fx = Fixture(JobCombatProfile.GunnerJob);
        var readers = new Dictionary<string, Func<string, EquipmentStats>>
        {
            ["全零"] = path => default,
            ["数据格式异常"] = path => throw new DnfFormatException("坏脚本"),
            ["读文件异常"] = path => throw new IOException("读不了"),
            ["文件不存在"] = path => throw new FileNotFoundException("没有这个文件"),
        };
        var worn = new EquipmentStats(7, 5, 0.5f, 0.25f);

        foreach (KeyValuePair<string, Func<string, EquipmentStats>> reader in readers)
        {
            EquipmentStats got = JobCombatPanel.WithPlaceholder(worn, reader.Value, JobCombatProfile.For(job), fx.CreateHero(), null);
            Assert.True((7, 5, 0.5f, 0.25f) == Of(got), reader.Key);
        }
    }

    [Fact]
    public void Only_format_and_io_errors_are_swallowed_any_other_exception_goes_out()
    {
        using GunnerShapedFixture fx = Fixture(JobCombatProfile.GunnerJob);
        JobCombatProfile gunner = JobCombatProfile.For(JobCombatProfile.GunnerJob);

        Assert.Throws<InvalidOperationException>(() => JobCombatPanel.WithPlaceholder(default, path => throw new InvalidOperationException("别的错"), gunner, fx.CreateHero(), null));
        Assert.Throws<ArgumentNullException>(() => JobCombatPanel.WithPlaceholder(default, path => throw new ArgumentNullException("别的错"), gunner, fx.CreateHero(), null));
    }

    [Theory]
    [InlineData(0, 100, 60, 2.5f, 1.5f)]    // 占位武器的脚本在
    [InlineData(1, 0, 0, 0f, 0f)]           // 脚本在,但没有数值标签
    [InlineData(2, 0, 0, 0f, 0f)]           // 脚本不在
    public void The_assets_overload_reads_the_placeholder_script_from_the_data_and_unreadable_means_zero(int kind, int physical, int magical, float physicalCrit, float magicalCrit)
    {
        using GunnerShapedFixture fx = Fixture(JobCombatProfile.GunnerJob, (PlaceholderData)kind);

        EquipmentStats got = JobCombatPanel.WithPlaceholder(new EquipmentStats(1, 2, 0.5f, 0.25f), fx.Assets, JobCombatProfile.For(JobCombatProfile.GunnerJob), fx.CreateHero(), null);

        Assert.Equal((1 + physical, 2 + magical, 0.5f + physicalCrit, 0.25f + magicalCrit), Of(got));
    }

    // ------------------------------------------------------------------ 参数检查

    [Fact]
    public void Missing_readers_and_assets_are_rejected_even_when_the_profile_is_out_of_scope()
    {
        using GunnerShapedFixture fx = Fixture(JobCombatProfile.GunnerJob);
        TownHero hero = fx.CreateHero();

        Assert.Throws<ArgumentNullException>(() => JobCombatPanel.WithPlaceholder(default, (Func<string, EquipmentStats>)null, JobCombatProfile.For(JobCombatProfile.GunnerJob), hero, null));
        Assert.Throws<ArgumentNullException>(() => JobCombatPanel.WithPlaceholder(default, (Func<string, EquipmentStats>)null, null, hero, null));
        Assert.Throws<ArgumentNullException>(() => JobCombatPanel.WithPlaceholder(default, (DnfAssets)null, JobCombatProfile.For(JobCombatProfile.GunnerJob), hero, null));
        Assert.Throws<ArgumentNullException>(() => JobCombatPanel.WithPlaceholder(default, (DnfAssets)null, null, hero, null));
    }
}
