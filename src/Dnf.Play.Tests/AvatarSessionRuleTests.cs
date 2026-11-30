using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 G-1b:<see cref="AvatarSession.ForJob(DnfAssets, HeroProgress, JobLook, Func{AvatarOutfit}, IAvatarLookRule)"/> 的可注入规则(<see cref="IAvatarLookRule"/>)本身的行为,
/// 与具体的"动作覆盖"规则(<see cref="DungeonLookRule"/>)无关:用记录调用的假规则,钉住"过了城镇那一关才问规则、整件跳过、每件变了才问一次、问的是哪个部位"。
/// 数据同 <see cref="GunnerLookWorld"/>(合成装备)。
/// </summary>
public sealed class AvatarSessionRuleTests
{
    private sealed class RecordingRule : IAvatarLookRule
    {
        private readonly Func<string, bool> _allows;

        public RecordingRule(Func<string, bool> allows = null)
        {
            _allows = allows ?? (_ => true);
        }

        /// <summary>每次被问到的记录:<c>weapon:装备脚本路径</c> 或 <c>avatar:部位:装备脚本路径</c>(路径小写)。</summary>
        public List<string> Calls { get; } = new List<string>();

        public bool AllowsWeapon(AvatarItem weapon)
        {
            string path = weapon.EquPath.ToLowerInvariant();
            Calls.Add("weapon:" + path);
            return _allows(path);
        }

        public bool AllowsAvatar(AvatarItem avatar, int part)
        {
            string path = avatar.EquPath.ToLowerInvariant();
            Calls.Add("avatar:" + part + ":" + path);
            return _allows(path);
        }
    }

    private static AvatarSession Session(GunnerLookWorld w, HeroProgress progress, IAvatarLookRule rule)
    {
        AvatarSession session = AvatarSession.ForJob(w.Assets, progress, JobLook.For(w.Job), null, rule);
        Assert.True(session.Ready);
        return session;
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void The_rule_is_asked_only_after_the_town_gates_once_per_changed_item_and_with_the_slot_of_the_item(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        // 胸饰 BreastNoImage 的图包里没有图:城镇那一关(读得出、穿得出)就过不去,规则不会被问到
        HeroProgress progress = w.NewHeroWearing(fx.GunA, fx.CapA, fx.CoatA, fx.BreastNoImage);
        var rule = new RecordingRule();
        AvatarSession session = Session(w, progress, rule);
        TownHero hero = fx.CreateHero();

        session.Sync(hero);

        string gun = w.Equ("weapon/gun/g1b_gun_a.equ");
        string cap = w.Equ("avatar/cap/g1b_cap_a.equ");
        string coat = w.Equ("avatar/coat/g1b_coat_a.equ");
        string face = w.Equ("avatar/face/g1b_face_a.equ");
        Assert.Equal(new[] { "weapon:" + gun, "avatar:0:" + cap, "avatar:3:" + coat }, rule.Calls);
        Assert.Equal<OnlineLookReport?>(new OnlineLookReport(job, OnlineWeaponLook.Shown, 3, 2), session.LookReport);

        // 没变:什么也不再问
        Assert.False(session.Sync(hero));
        Assert.Equal(3, rule.Calls.Count);

        // 多穿一件脸:只问这一件(部位 2),武器与其他时装不再问
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunA, fx.CapA, fx.CoatA, fx.BreastNoImage, fx.FaceA));
        Assert.True(session.Sync(hero));
        Assert.Equal(new[] { "weapon:" + gun, "avatar:0:" + cap, "avatar:3:" + coat, "avatar:2:" + face }, rule.Calls);
        Assert.Equal<OnlineLookReport?>(new OnlineLookReport(job, OnlineWeaponLook.Shown, 4, 3), session.LookReport);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_rule_that_says_no_skips_the_whole_item_and_a_refused_weapon_or_avatar_is_not_asked_again(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        string gun = w.Equ("weapon/gun/g1b_gun_a.equ");
        string gunB = w.Equ("weapon/gun/g1b_gun_b.equ");
        string cap = w.Equ("avatar/cap/g1b_cap_a.equ");
        string coat = w.Equ("avatar/coat/g1b_coat_a.equ");
        var rule = new RecordingRule(path => path != gun && path != cap);
        HeroProgress progress = w.NewHeroWearing(fx.GunA, fx.CapA, fx.CoatA);
        AvatarSession session = Session(w, progress, rule);
        TownHero hero = fx.CreateHero();

        session.Sync(hero);

        // 枪与帽子被拒:整件不穿(枪的两个图层、帽子的两个图层都不在);上衣照穿
        string[] items = GunnerLookWorld.ItemPaths(hero.Outfit);
        string[] layers = GunnerLookWorld.LayerPrints(hero.Outfit);
        Assert.Contains(coat, items);
        Assert.DoesNotContain(cap, items);
        Assert.DoesNotContain(gun, items);
        Assert.Null(HeroLook.WeaponPathOf(hero.Outfit));
        Assert.Contains(LookExpect.Layer(w, 1111, "coat_a", "coat/gt_coat0106a.img"), layers);
        Assert.Contains(LookExpect.Layer(w, 1112, "coat_b", "coat/gt_coat0106b.img"), layers);
        Assert.DoesNotContain(LookExpect.CapLayers(w)[0], layers);
        Assert.DoesNotContain(LookExpect.CapLayers(w)[1], layers);
        Assert.DoesNotContain(LookExpect.WeaponLayer(w, 2000, "gunb", "gun/gun0002b.img"), layers);
        Assert.DoesNotContain(LookExpect.WeaponLayer(w, 2100, "gunc", "gun/gun0002c.img"), layers);
        Assert.Equal<OnlineLookReport?>(new OnlineLookReport(job, OnlineWeaponLook.Skipped, 2, 1), session.LookReport);
        Assert.Equal(new[] { "weapon:" + gun, "avatar:0:" + cap, "avatar:3:" + coat }, rule.Calls);

        // 同一把被拒的枪、同一件被拒的帽子,版本没变时不再问(被拒的也记着)
        session.Sync(hero);
        Assert.Equal(3, rule.Calls.Count);

        // 换一把规则放行的枪:问一次,穿上
        progress.ApplyOnlineItems(GunnerLookWorld.Sync(fx.GunNeutral, fx.CapA, fx.CoatA));
        session.Sync(hero);
        Assert.Equal(4, rule.Calls.Count);
        Assert.Equal("weapon:" + gunB, rule.Calls[3]);
        Assert.True(HeroLook.SameEquipPath(gunB, HeroLook.WeaponPathOf(hero.Outfit)));
        Assert.Equal<OnlineLookReport?>(new OnlineLookReport(job, OnlineWeaponLook.Shown, 2, 1), session.LookReport);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void No_rule_and_a_null_rule_are_the_town_behaviour_and_wear_what_the_town_gates_let_through(int job)
    {
        using var w = new GunnerLookWorld(job);
        GunnerShapedFixture fx = w.Fx;
        // GunShort 与 WaistShort 只有一帧:城镇那一关(第 0 帧画得出来)放行,副本的动作覆盖规则才会拒
        HeroProgress progress = w.NewHeroWearing(fx.GunShort, fx.WaistShort, fx.CapA);

        AvatarSession plain = AvatarSession.ForJob(w.Assets, progress, JobLook.For(job));
        AvatarSession withNull = Session(w, progress, null);
        TownHero plainHero = fx.CreateHero();
        TownHero nullHero = fx.CreateHero();
        plain.Sync(plainHero);
        withNull.Sync(nullHero);

        Assert.Equal(GunnerLookWorld.Print(plainHero.Outfit), GunnerLookWorld.Print(nullHero.Outfit));
        Assert.Equal(plain.LookReport, withNull.LookReport);
        Assert.Equal<OnlineLookReport?>(new OnlineLookReport(job, OnlineWeaponLook.Shown, 2, 2), plain.LookReport);
        Assert.True(HeroLook.SameEquipPath(w.Equ("weapon/gun/g1b_gun_short.equ"), HeroLook.WeaponPathOf(plainHero.Outfit)));
    }
}
