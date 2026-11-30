using Dnf.Game;

namespace Dnf.Play.Tests;

/// <summary>
/// 技能窗口(K 键,城镇)对联网非鬼剑士的拒绝(I-2):窗口里是鬼剑士主技能簿的技能树,学、退都落在那一本上,
/// 而联网非鬼剑士(合成的职业 2,枪手的位置)的真技能只显示在底栏的视图里,所以窗口暂不为它打开,并计次数(宿主按计数写日志)。
/// 鬼剑士联网主角与离线主角照旧能打开。数据全是合成的(<see cref="OnlineSkillWorld"/>),期望值手算。
/// </summary>
public class OnlineSkillWindowTests
{
    private static HeroProgress Gunner() => OnlineSkillWorld.Hero(OnlineSkillWorld.GunnerJob);

    private static HeroProgress Slayer() => OnlineSkillWorld.Hero(OnlineSkillWorld.SlayerJob);

    private static SkillWindow WindowFor(HeroProgress hero)
    {
        var window = new SkillWindow();
        window.Use(hero);
        return window;
    }

    private static GameFlow TownFlow(HeroProgress hero)
    {
        var entry = new DungeonEntry("dungeon/test/a.dgn", "AAA");
        var flow = new GameFlow(() => new GameFlowTests.FakeHero("town"), (path, run) => throw new InvalidOperationException("这个测试不进副本"), new[] { entry });
        flow.Skills.Use(hero);
        flow.EnterTown();
        return flow;
    }

    [Fact]
    public void ANonSlayerOnlineHeroKeepsTheWindowShutAndEveryPressIsCounted()
    {
        HeroProgress hero = Gunner();
        Assert.True(hero.IsJobFallback);
        Assert.True(hero.HasSkillData);                                                       // 前提:主簿是鬼剑士的目录(有数据),只靠 IsJobFallback 才拦得住
        SkillWindow window = WindowFor(hero);

        Assert.False(window.Show(GameStage.Town));
        Assert.False(window.Open);
        Assert.Equal(1, window.UnsupportedRefusals);
        Assert.Equal(0, window.Opens);

        Assert.False(window.Show(GameStage.Town));                                            // 再按一次:再记一次
        Assert.False(window.Open);
        Assert.Equal(2, window.UnsupportedRefusals);
        Assert.Equal(0, window.Opens);
        Assert.Equal(string.Empty, window.Message);
    }

    [Fact]
    public void TheRefusalAlsoHoldsWhenTheHeroHasAnAppliedSkillView()
    {
        HeroProgress hero = Gunner();
        hero.ApplyOnlineSkills(OnlineSkillWorld.Sync(40, 1,
            new[] { OnlineSkillWorld.Row(231, 1, 0), OnlineSkillWorld.Row(232, 1, 1) },
            new[] { 231, 232, 0, 0, 0, 0 }));
        Assert.NotNull(hero.OnlineSkillView);
        SkillWindow window = WindowFor(hero);

        Assert.False(window.Show(GameStage.Town));
        Assert.False(window.Open);
        Assert.Equal(1, window.UnsupportedRefusals);
    }

    [Fact]
    public void OutsideTheTownTheCounterDoesNotMove()
    {
        SkillWindow window = WindowFor(Gunner());

        Assert.False(window.Show(GameStage.Dungeon));
        Assert.False(window.Show(GameStage.DungeonSelect));
        Assert.False(window.Show(GameStage.Loading));
        Assert.Equal(0, window.UnsupportedRefusals);                                          // 只有在城镇里按 K 才算被拒绝

        Assert.False(window.Show(GameStage.Town));
        Assert.Equal(1, window.UnsupportedRefusals);
    }

    [Fact]
    public void AWindowWithoutAHeroOrWithoutSkillDataDoesNotCountEither()
    {
        var empty = new SkillWindow();
        Assert.False(empty.Show(GameStage.Town));
        Assert.Equal(0, empty.UnsupportedRefusals);

        HeroProgress noCatalog = OnlineSkillWorld.Hero(OnlineSkillWorld.GunnerJob, OnlineSkillWorld.Data(slayerSkills: false));
        Assert.False(noCatalog.HasSkillData);
        SkillWindow window = WindowFor(noCatalog);
        Assert.False(window.Show(GameStage.Town));
        Assert.Equal(0, window.UnsupportedRefusals);                                          // 本来就没有技能数据:老规矩打不开,不算"暂未支持"
    }

    [Fact]
    public void AnOnlineSlayerStillOpensTheWindowAsBefore()
    {
        HeroProgress hero = Slayer();
        Assert.False(hero.IsJobFallback);
        SkillWindow window = WindowFor(hero);

        Assert.True(window.Show(GameStage.Town));
        Assert.True(window.Open);
        Assert.Equal(1, window.Opens);
        Assert.Equal(0, window.UnsupportedRefusals);
    }

    [Fact]
    public void AnOfflineHeroStillOpensTheWindowAsBefore()
    {
        HeroProgress hero = SkillWindowTests.Hero();
        Assert.False(hero.IsJobFallback);
        SkillWindow window = WindowFor(hero);

        Assert.True(window.Show(GameStage.Town));
        Assert.Equal(1, window.Opens);
        Assert.Equal(0, window.UnsupportedRefusals);
    }

    [Fact]
    public void TheKKeyInTheFlowIsRefusedForANonSlayerAndWorksForASlayer()
    {
        GameFlow gunnerFlow = TownFlow(Gunner());
        Assert.False(gunnerFlow.ToggleSkills());                                              // K:不处理,窗口不开
        Assert.False(gunnerFlow.Skills.Open);
        Assert.Equal(1, gunnerFlow.Skills.UnsupportedRefusals);
        Assert.False(gunnerFlow.ToggleSkills());
        Assert.Equal(2, gunnerFlow.Skills.UnsupportedRefusals);

        GameFlow slayerFlow = TownFlow(Slayer());
        Assert.True(slayerFlow.ToggleSkills());
        Assert.True(slayerFlow.Skills.Open);
        Assert.Equal(0, slayerFlow.Skills.UnsupportedRefusals);
        Assert.True(slayerFlow.ToggleSkills());                                               // 再按一次照旧关上
        Assert.False(slayerFlow.Skills.Open);
    }

    [Fact]
    public void TheRefusalLineHasTheDocumentedShapeAndNothingElse()
    {
        Assert.Equal("DNF_ONLINE stage=town event=skillwindow outcome=unsupported refused=1 note=技能窗口暂未支持该职业", OnlineSkillTownLog.WindowRefused(1));
        Assert.Equal("DNF_ONLINE stage=town event=skillwindow outcome=unsupported refused=12 note=技能窗口暂未支持该职业", OnlineSkillTownLog.WindowRefused(12));
        Assert.Equal("技能窗口暂未支持该职业", OnlineSkillTownLog.WindowRefusedNote);

        string line = OnlineSkillTownLog.WindowRefused(3);
        Assert.Matches(new System.Text.RegularExpressions.Regex(@"^DNF_ONLINE stage=([a-z]+) event=([a-z]+)\b"), line);   // 联网端到端校验脚本认的形状
        Assert.DoesNotContain(" event=fail", line);
        Assert.DoesNotContain(" result=fail ", line);
        Assert.DoesNotContain("Exception:", line);
    }
}
