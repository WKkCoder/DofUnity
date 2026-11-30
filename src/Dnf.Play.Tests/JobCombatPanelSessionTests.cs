using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using static Dnf.Play.Tests.PlaceholderKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 G-1c:占位攻击数值在战斗会话里的接线(<see cref="RoomCombatSession.Create"/> 造面板、装备栏变了重算面板两个调用点)与它不进背包窗口数值的保证。
/// 数据全是 <see cref="GunnerShapedFixture"/> 的合成数据(见 <see cref="PlaceholderKit"/>:占位武器 100、60、2.5、1.5;真枪 40、7、0.5、0.25;戒指 5、3、0.25、0),
/// 1 级进度的面板物攻 50、魔攻 40(<see cref="ExpTests"/> 的成长表)。期望值是手算的字面数。
/// 钉住的事:没穿武器的枪手(职业 2、5)面板的装备加成就是占位的四个数;外观里有武器、装备栏里有武器各自都让占位让位;穿上去掉、脱下补回、戴戒指不受影响;外观里已有武器的会话在装备栏变了重算面板之后占位依旧让位;
/// 造面板与重算面板结果一致;升级保留;占位读不出或全零时与没有这一层逐项相同;鬼剑士档案与没有档案的会话没有占位;没有生命值的会话没有面板;
/// 背包窗口"实际穿戴的数值"不含占位。
/// </summary>
public sealed class JobCombatPanelSessionTests
{
    private static readonly (int, int, float, float) Placeholder = (100, 60, 2.5f, 1.5f);

    private static readonly (int, int, float, float) Gun = (40, 7, 0.5f, 0.25f);

    private static readonly (int, int, float, float) Nothing = (0, 0, 0f, 0f);

    // ------------------------------------------------------------------ 造会话时

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_gunner_with_no_weapon_gets_the_placeholder_as_the_equipment_of_the_attack_panel(int job)
    {
        using GunnerShapedFixture fx = Fixture(job);
        HeroProgress progress = ExpTests.Progress();

        RoomCombatSession s = CreateJob(fx, job, progress);

        Assert.Equal(Placeholder, Of(s.Panel.Equipment));
        AttackerPanel attacker = s.Panel.ToAttacker();
        Assert.Equal(Placeholder, (attacker.PhysicalBonusBase, attacker.MagicalBonusBase, attacker.PhysicalCritical, attacker.MagicalCritical));
        Assert.Equal((1, 50, 40), (s.Panel.Level, s.Panel.PhysicalAttack, s.Panel.MagicalAttack));          // 等级成长的那部分原样:1 级物攻 50、魔攻 40
        Assert.Null(HeroLook.WeaponPathOf(s.Hero.Outfit));                                                  // 占位不是穿戴:外观仍然空手
        Assert.Equal(0, progress.EquippedCount);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Without_a_progress_the_chr_panel_gets_the_placeholder_too(int job)
    {
        using GunnerShapedFixture fx = Fixture(job);

        RoomCombatSession s = CreateJob(fx, job, null);

        Assert.Equal(Placeholder, Of(s.Panel.Equipment));
        Assert.Equal((1, 0, 0), (s.Panel.Level, s.Panel.PhysicalAttack, s.Panel.MagicalAttack));            // 合成的角色脚本没写面板攻击力
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_weapon_already_in_the_outfit_makes_the_placeholder_step_aside(int job)
    {
        using GunnerShapedFixture fx = Fixture(job);
        JobCombatProfile profile = JobCombatProfile.For(job);
        AvatarOutfit armed = OutfitWithWeapon(fx, profile.CreateBaseOutfit(fx.Assets), GunPath(job));

        RoomCombatSession noProgress = CreateWith(fx, armed, profile.ChrPath, profile.HoldFramePolicy, null, job);
        RoomCombatSession emptySlots = CreateWith(fx, armed, profile.ChrPath, profile.HoldFramePolicy, ExpTests.Progress(), job);

        Assert.Equal(Gun, Of(noProgress.Panel.Equipment));                                                  // 只有真枪的数,没有占位
        Assert.Equal(Gun, Of(emptySlots.Panel.Equipment));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_weapon_in_the_weapon_slot_makes_the_placeholder_step_aside_even_when_the_outfit_shows_none(int job)
    {
        using GunnerShapedFixture fx = Fixture(job);
        HeroProgress progress = ExpTests.Progress();
        Wear(progress, Gear(1, UnreadableWeaponPath, EquipmentParts.Weapon));                                // 这件武器读不出外观,也读不到数值

        RoomCombatSession s = CreateJob(fx, job, progress);

        Assert.Null(HeroLook.WeaponPathOf(s.Hero.Outfit));                                                  // 前提:外观里没有武器
        Assert.Equal(Nothing, Of(s.Panel.Equipment));                                                       // 没有占位(占位是 100)
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_gun_worn_in_the_slot_shows_in_the_outfit_and_is_counted_once_without_the_placeholder(int job)
    {
        using GunnerShapedFixture fx = Fixture(job);
        HeroProgress progress = ExpTests.Progress();
        Wear(progress, Gear(1, GunPath(job), EquipmentParts.Weapon));

        RoomCombatSession s = CreateJob(fx, job, progress);

        Assert.True(HeroLook.SameEquipPath(GunPath(job), HeroLook.WeaponPathOf(s.Hero.Outfit)));            // 前提:外观上也是这把枪
        Assert.Equal(Gun, Of(s.Panel.Equipment));                                                           // 外观与装备栏里是同一件,只算一次;没有占位
    }

    // ------------------------------------------------------------------ 装备栏变了

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Wearing_a_weapon_drops_the_placeholder_and_taking_it_off_brings_it_back(int job)
    {
        using GunnerShapedFixture fx = Fixture(job);
        HeroProgress progress = ExpTests.Progress();
        RoomCombatSession s = CreateJob(fx, job, progress);
        Assert.Equal(Placeholder, Of(s.Panel.Equipment));

        Wear(progress, Gear(1, UnreadableWeaponPath, EquipmentParts.Weapon));                                // 穿上武器
        s.SyncProgress();
        Assert.Null(HeroLook.WeaponPathOf(s.Hero.Outfit));
        Assert.Equal(Nothing, Of(s.Panel.Equipment));                                                       // 占位让位

        Assert.True(progress.Unequip(EquipmentParts.Weapon));                                               // 脱下
        s.SyncProgress();
        Assert.Equal(Placeholder, Of(s.Panel.Equipment));                                                   // 占位补回来

        Wear(progress, Gear(1, UnreadableWeaponPath, EquipmentParts.Weapon));                                // 再穿再脱,依旧如此
        s.SyncProgress();
        Assert.Equal(Nothing, Of(s.Panel.Equipment));
        Assert.True(progress.Unequip(EquipmentParts.Weapon));
        s.SyncProgress();
        Assert.Equal(Placeholder, Of(s.Panel.Equipment));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Wearing_something_that_is_not_a_weapon_keeps_the_placeholder_and_adds_that_piece(int job)
    {
        using GunnerShapedFixture fx = Fixture(job);
        HeroProgress progress = ExpTests.Progress();
        RoomCombatSession s = CreateJob(fx, job, progress);

        Wear(progress, Gear(2, RingPath, EquipmentParts.Ring));
        s.SyncProgress();

        Assert.Equal((105, 63, 2.75f, 1.5f), Of(s.Panel.Equipment));                                        // 占位 + 戒指(5、3、0.25、0)
        Assert.True(progress.Unequip(EquipmentParts.Ring));
        s.SyncProgress();
        Assert.Equal(Placeholder, Of(s.Panel.Equipment));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_weapon_in_the_outfit_keeps_the_placeholder_away_when_an_equipment_change_recomputes_the_panel(int job)
    {
        using GunnerShapedFixture fx = Fixture(job);
        JobCombatProfile profile = JobCombatProfile.For(job);
        AvatarOutfit armed = OutfitWithWeapon(fx, profile.CreateBaseOutfit(fx.Assets), GunPath(job));
        HeroProgress progress = ExpTests.Progress();
        RoomCombatSession s = CreateWith(fx, armed, profile.ChrPath, profile.HoldFramePolicy, progress, job);
        Assert.Equal(Gun, Of(s.Panel.Equipment));                                                           // 前提:造的时候只有真枪的数

        Wear(progress, Gear(2, RingPath, EquipmentParts.Ring));                                              // 戴戒指:装备栏版本变了,会话重算面板
        s.SyncProgress();

        // 前提:装备栏里没有武器、档案没有起手武器,重算时不去换外观,外观里的枪还在(若以后"脱下武器退回空手"改了这一点,这条前提要跟着改)
        Assert.True(HeroLook.SameEquipPath(GunPath(job), HeroLook.WeaponPathOf(s.Hero.Outfit)));
        Assert.Equal((45, 10, 0.75f, 0.25f), Of(s.Panel.Equipment));                                        // 真枪 + 戒指(5、3、0.25、0),重算后占位依旧让位
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void The_panel_made_at_creation_equals_the_panel_recomputed_by_an_equipment_change_on_the_same_state(int job)
    {
        using GunnerShapedFixture fx = Fixture(job);
        HeroProgress progress = ExpTests.Progress();
        RoomCombatSession s = CreateJob(fx, job, progress);
        HeroPanel created = s.Panel;

        Wear(progress, Gear(2, RingPath, EquipmentParts.Ring));                                              // 穿上再脱下:装备栏版本变了,会话重算面板,最后的状态与开始时一样
        Assert.True(progress.Unequip(EquipmentParts.Ring));
        s.SyncProgress();

        Assert.NotSame(created, s.Panel);                                                                   // 确实重算过
        Assert.Equal(Of(created.Equipment), Of(s.Panel.Equipment));
        Assert.Equal((created.Level, created.PhysicalAttack, created.MagicalAttack), (s.Panel.Level, s.Panel.PhysicalAttack, s.Panel.MagicalAttack));
        Assert.Equal(Placeholder, Of(s.Panel.Equipment));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_level_up_keeps_the_placeholder_in_the_panel(int job)
    {
        using GunnerShapedFixture fx = Fixture(job);
        HeroProgress progress = ExpTests.Progress();
        RoomCombatSession s = CreateJob(fx, job, progress);

        progress.Gain(100);                                                                                  // 升到 2 级:物攻 60、魔攻 48
        s.SyncProgress();

        Assert.Equal((2, 60, 48), (s.Panel.Level, s.Panel.PhysicalAttack, s.Panel.MagicalAttack));
        Assert.Equal(Placeholder, Of(s.Panel.Equipment));
    }

    // ------------------------------------------------------------------ 读不出来

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, 1)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 1)]
    [InlineData(JobCombatProfile.GunnerJob, 2)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 2)]
    public void An_all_zero_or_missing_placeholder_leaves_the_panel_exactly_as_it_was_without_this_layer(int job, int kind)
    {
        using GunnerShapedFixture fx = Fixture(job, (PlaceholderData)kind);
        HeroProgress progress = ExpTests.Progress();

        RoomCombatSession s = CreateJob(fx, job, progress);
        Assert.Equal(Nothing, Of(s.Panel.Equipment));
        Assert.Equal((0, 0), (s.Panel.ToAttacker().PhysicalBonusBase, s.Panel.ToAttacker().MagicalBonusBase));

        Wear(progress, Gear(2, RingPath, EquipmentParts.Ring));
        s.SyncProgress();
        Assert.Equal(Of(RingStats), Of(s.Panel.Equipment));                                                 // 重算也一样:只有戒指
        Assert.Equal(Of(HeroPanel.WornEquipment(fx.Assets, s.Hero, progress)), Of(s.Panel.Equipment));      // 与没有这一层时的算法逐项相同
    }

    // ------------------------------------------------------------------ 范围外

    [Fact]
    public void The_swordman_profile_and_a_session_without_a_profile_never_get_the_placeholder()
    {
        using GunnerShapedFixture fx = Fixture(JobCombatProfile.GunnerJob, PlaceholderData.Normal, false, EquipRules.SwordmanJob);
        JobCombatProfile gunner = JobCombatProfile.For(JobCombatProfile.GunnerJob);
        AvatarOutfit bare = gunner.CreateBaseOutfit(fx.Assets);

        // 占位武器的脚本就在数据里,外观空手、装备栏空:只有 job 2 的档案会补
        RoomCombatSession swordmanProfile = CreateWith(fx, bare, fx.ChrPath, null, ExpTests.Progress(), EquipRules.SwordmanJob);
        RoomCombatSession noProfile = CreateWith(fx, bare, fx.ChrPath, null, ExpTests.Progress());
        RoomCombatSession swordmanNoProgress = CreateWith(fx, bare, fx.ChrPath, null, null, EquipRules.SwordmanJob);
        RoomCombatSession noProfileNoProgress = CreateWith(fx, bare, fx.ChrPath, null, null);
        RoomCombatSession gunnerSession = CreateWith(fx, bare, fx.ChrPath, null, ExpTests.Progress(), JobCombatProfile.GunnerJob);

        Assert.Equal(EquipRules.SwordmanJob, swordmanProfile.CombatJob);
        Assert.Equal(JobCombatGate.None, noProfile.CombatJob);
        Assert.Equal(Nothing, Of(swordmanProfile.Panel.Equipment));
        Assert.Equal(Nothing, Of(noProfile.Panel.Equipment));
        Assert.Equal(Nothing, Of(swordmanNoProgress.Panel.Equipment));
        Assert.Equal(Nothing, Of(noProfileNoProgress.Panel.Equipment));
        Assert.Equal(Placeholder, Of(gunnerSession.Panel.Equipment));                                       // 对照:同一份数据、同一个空手外观,档案是枪手就有
    }

    [Fact]
    public void A_swordman_with_a_weapon_in_the_outfit_keeps_exactly_that_weapons_numbers()
    {
        using GunnerShapedFixture fx = Fixture(JobCombatProfile.GunnerJob, PlaceholderData.Normal, false, EquipRules.SwordmanJob);
        AvatarOutfit armed = OutfitWithWeapon(fx, JobCombatProfile.For(JobCombatProfile.GunnerJob).CreateBaseOutfit(fx.Assets), JobCombatPanel.PlaceholderWeaponPath);

        RoomCombatSession plain = CreateWith(fx, armed, fx.ChrPath, null, ExpTests.Progress());
        RoomCombatSession swordman = CreateWith(fx, armed, fx.ChrPath, null, ExpTests.Progress(), EquipRules.SwordmanJob);

        Assert.Equal(Placeholder, Of(plain.Panel.Equipment));                                               // 鬼剑士起手武器自己的数(只算一次,没有被再加一遍)
        Assert.Equal(Placeholder, Of(swordman.Panel.Equipment));
    }

    [Fact]
    public void A_session_without_vitals_has_no_panel_so_nothing_is_added()
    {
        using GunnerShapedFixture fx = Fixture(JobCombatProfile.GunnerJob);
        JobCombatProfile gunner = JobCombatProfile.For(JobCombatProfile.GunnerJob);

        RoomCombatSession s = CreateWith(fx, gunner.CreateBaseOutfit(fx.Assets), gunner.ChrPath, gunner.HoldFramePolicy, ExpTests.Progress(), JobCombatProfile.GunnerJob, vitals: false);

        Assert.Null(s.Panel);
        Assert.False(s.UsesFormulaDamage);
    }

    // ------------------------------------------------------------------ 背包窗口不显示占位

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void The_bag_window_shows_the_numbers_of_what_is_really_worn_and_never_the_placeholder(int job)
    {
        using GunnerShapedFixture fx = Fixture(job);
        HeroProgress progress = ExpTests.Progress();
        RoomCombatSession s = CreateJob(fx, job, progress);
        Wear(progress, Gear(2, RingPath, EquipmentParts.Ring));
        s.SyncProgress();
        Assert.Equal((105, 63, 2.75f, 1.5f), Of(s.Panel.Equipment));                                        // 会话的面板:占位 + 戒指

        EquipmentStats shownByTheHost = HeroPanel.WornEquipment(fx.Assets, s.Hero, progress);               // 宿主给背包窗口的"实际穿戴的数值"用的就是这个函数
        var bag = new BagWindow();
        bag.Show(GameStage.Town);
        List<SceneSprite> host = BagWindowArt.Build(bag, progress, null, new OverlayArt(), shownByTheHost);
        List<SceneSprite> onlyRing = BagWindowArt.Build(bag, progress, null, new OverlayArt(), RingStats);
        List<SceneSprite> withPlaceholder = BagWindowArt.Build(bag, progress, null, new OverlayArt(), s.Panel.Equipment);

        Assert.Equal((5, 3, 0.25f, 0f), Of(shownByTheHost));                                                // 只有戒指:占位不在里面
        Assert.Equal(StatLines(onlyRing), StatLines(host));                                                 // "ATK P +5"、"ATK M +3" 画出来的像素一样
        Assert.NotEqual(StatLines(withPlaceholder), StatLines(host));                                       // 对照:真带上占位会画成别的数
    }

    /// <summary>背包窗口左下角主角数据三行("LEVEL"、"ATK P"、"ATK M")的像素。</summary>
    private static List<string> StatLines(List<SceneSprite> sprites)
    {
        return sprites.Where(sprite => sprite.AnimationPath == "bag-stat").Select(sprite => Convert.ToHexString(sprite.Frame.Rgba)).ToList();
    }
}
