using Dnf.Game;
using Dnf.Render;
using static Dnf.Play.Tests.ExpTests;
using static Dnf.Play.Tests.HudArtTests;

namespace Dnf.Play.Tests;

/// <summary>
/// 城镇底栏上的技能图标(T-E):联网的非鬼剑士(<see cref="HeroProgress.IsJobFallback"/>)技能表是鬼剑士的,不是他的职业的,
/// 底栏上不画技能图标(槽位留空;底栏图自带的热键字母照旧),鬼剑士与离线主角一个像素都不变。
/// 精灵是合成的纯色块(同 <see cref="TownHudTests"/>)。
/// </summary>
public class TownHudJobFallbackTests
{
    private const string SkillIcon = "Character/Test/SkillIcon.img";

    private static FakeSprites Sprites()
    {
        FakeSprites sprites = Hud();
        sprites.Frames[("sprite/character/test/skillicon.img", 10)] = Coded(28, 28, 50);
        sprites.Frames[("sprite/character/test/skillicon.img", 11)] = Coded(28, 28, 51);
        return sprites;
    }

    private static TownHud Town()
    {
        SkillDef def = SkillWithIcon(5, SkillIcon, 10, 11);
        var skills = new HeroSkills(new[]
        {
            new HeroSkillSlot(SkillKeys.A, 5, 3, def),
            new HeroSkillSlot(SkillKeys.S, 6, 5, def),
        });
        return new TownHud(HudArt.For(Sprites()), skills);
    }

    private static List<SceneSprite> Build(TownHud hud, HeroProgress progress)
    {
        var list = new List<SceneSprite>();
        int order = 0;
        Assert.True(hud.Build(list, ref order, progress));
        return list;
    }

    private static bool IsSkillIcon(SceneSprite sprite) => sprite.AnimationPath.StartsWith("hud-skill", StringComparison.Ordinal);

    [Fact]
    public void AnOfflineHeroKeepsItsSkillIcons()
    {
        List<SceneSprite> list = Build(Town(), Progress());

        Assert.Equal(2, list.Count(s => s.AnimationPath == "hud-skill"));
        Assert.Equal(4, list.Count(s => s.AnimationPath == "hud-skill-level"));
    }

    [Fact]
    public void AnOnlineSwordmanKeepsItsSkillIcons()
    {
        using var world = new LookWorld();
        HeroProgress swordman = world.NewOnlineHero(0);

        List<SceneSprite> list = Build(Town(), swordman);

        Assert.False(swordman.IsJobFallback);
        Assert.Equal(2, list.Count(s => s.AnimationPath == "hud-skill"));
        Assert.Equal(4, list.Count(s => s.AnimationPath == "hud-skill-level"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(10)]
    public void AnOnlineHeroOfAnotherJobGetsNoSkillIconsOfTheSwordman(int job)
    {
        using var world = new LookWorld();
        HeroProgress hero = world.NewOnlineHero(job);

        List<SceneSprite> list = Build(Town(), hero);

        Assert.True(hero.IsJobFallback);
        Assert.DoesNotContain(list, IsSkillIcon);                                        // 一个技能图标、等级数字、冷却罩都没有
        Assert.Contains(list, s => s.AnimationPath == "hud-bar");                        // 底栏本身照画
        Assert.Contains(list, s => s.AnimationPath == "hud-key");                        // 热键字母是底栏的一部分,留着
        Assert.Contains(list, s => s.AnimationPath == "hud-hp");
    }

    [Fact]
    public void EverythingElseOnTheBarIsTheSameForAFallbackHeroAndASwordman()
    {
        using var world = new LookWorld();
        HeroProgress swordman = world.NewOnlineHero(0);
        HeroProgress gunner = world.NewOnlineHero(2);

        (string, int, int, int, int)[] Rest(HeroProgress progress) => Build(Town(), progress)
            .Where(s => !IsSkillIcon(s))
            .Select(s => (s.AnimationPath, s.ScreenX, s.ScreenY, s.Frame.Width, s.Frame.Height))
            .ToArray();

        Assert.Equal(Rest(swordman), Rest(gunner));
    }

    [Fact]
    public void ABarWithoutAProgressStillDrawsNothing()
    {
        var list = new List<SceneSprite>();
        int order = 0;

        Assert.False(Town().Build(list, ref order, null));
        Assert.Empty(list);
    }
}
