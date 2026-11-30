using System.Text;
using Dnf.Game;
using Dnf.Game.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// G-1 第 4 步:<see cref="HeroProgress.OnlineJob"/>(联网主角的真实职业号,只读)。合成数据:一个只有职业标签的角色脚本、
/// 每级门槛 = (级 − 1) × 100 的经验表、每级 3 点的技能点表(与既有的联网进度测试同一种合成法,但只放这里要用的东西)。
/// 钉住三件事:联网主角的 <see cref="HeroProgress.OnlineJob"/> 就是档案里的职业号;<see cref="HeroProgress.Job"/> 的语义没变(联网也一律是 0);离线主角是 0。
/// </summary>
public sealed class OnlineJobTests
{
    private const string ChrInList = "jt/test.chr";
    private const string Chr = "character/jt/test.chr";

    private static GameData Data()
    {
        var thresholds = new int[99];
        for (int i = 0; i < thresholds.Length; i++)
        {
            thresholds[i] = (i + 1) * 100;
        }
        var fx = new Fixture();
        fx.List(GameData.CharacterListPath, (EquipRules.SwordmanJob, ChrInList))
            .Tokens(Chr, w => w.Tag("[job]").Str("[job-zero]"))
            .Tokens(ExpTable.Path, w => w.Ints(thresholds))
            .Tokens(SpTable.Path, w =>
            {
                w.Tag("[sp table]");
                for (int level = 1; level <= 60; level++)
                {
                    w.Int(level).Int(3);
                }
            });
        return new GameData(fx.Build());
    }

    private static OnlineHeroProfile Profile(int job, int level = 52)
    {
        var entry = new OnlineCharacterEntry(9301, Encoding.UTF8.GetBytes("测试角色1"), 0, (byte)job, 0, (byte)level,
            0, 0, null, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        return OnlineHeroProfile.FromEntry(entry, 0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    public void An_online_hero_reports_the_job_of_its_server_profile(int job)
    {
        HeroProgress progress = HeroProgress.CreateOnline(Data(), null, Profile(job));

        Assert.NotNull(progress);
        Assert.True(progress.IsOnline);
        Assert.Equal(job, progress.OnlineJob);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(2, true)]
    [InlineData(5, true)]
    [InlineData(7, true)]
    public void Job_keeps_its_old_meaning_online_heroes_are_always_job_zero_with_the_fallback_flag(int job, bool fallback)
    {
        HeroProgress progress = HeroProgress.CreateOnline(Data(), null, Profile(job));

        Assert.Equal(0, progress.Job);
        Assert.Equal(fallback, progress.IsJobFallback);
    }

    [Fact]
    public void An_offline_hero_reports_job_zero()
    {
        GameData data = Data();

        var ctor = new HeroProgress(data.ExpTable, data.SpTable, CharacterGrowth.Parse(null), MobRewardTable.Placeholder(data.ExpTable), ExpRates.Neutral, 3);
        HeroProgress factory = HeroProgress.Create(data, data.GetCharacter(EquipRules.SwordmanJob), null, level: 5);

        Assert.False(ctor.IsOnline);
        Assert.Equal(0, ctor.OnlineJob);
        Assert.False(factory.IsOnline);
        Assert.Equal(0, factory.OnlineJob);
    }

    [Fact]
    public void The_online_job_has_no_public_setter()
    {
        var setter = typeof(HeroProgress).GetProperty(nameof(HeroProgress.OnlineJob))!.SetMethod;

        Assert.True(setter == null || !setter.IsPublic);
    }

    [Fact]
    public void Changing_the_level_or_name_of_an_online_hero_does_not_touch_the_online_job()
    {
        HeroProgress progress = HeroProgress.CreateOnline(Data(), null, Profile(5, level: 12));

        progress.HeroName = "测试角色2";
        progress.Job = 0;

        Assert.Equal(5, progress.OnlineJob);
    }
}
