using Dnf.Game;
using static Dnf.Play.Tests.GunnerGrowthWorld;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M2:联网枪手(职业 2)与女枪手(职业 5)的属性成长取自<b>自己职业</b>的角色脚本,不再借鬼剑士的曲线(<see cref="HeroProgress.GrowthFromJob"/>);
/// 只换"成长来源"——<see cref="HeroProgress.Job"/>、<see cref="HeroProgress.Growtype"/>、<see cref="HeroProgress.Awakening"/>、技能目录与白送技能、
/// <see cref="HeroProgress.IsJobFallback"/> 都与以前一样;鬼剑士与其它职业(哪怕它们的角色脚本里有自己的成长)仍是鬼剑士的曲线;
/// 枪手自己的角色脚本读不到或没有 [initial value] 时退回鬼剑士曲线(不抛异常,<see cref="HeroProgress.GrowthFromJob"/> 为假)。
/// <para>
/// 合成数据(与原版无关)与标量 S 的算法见 <see cref="GunnerGrowthWorld"/>:期望值是按那里的规则逐项手算的。
/// </para>
/// </summary>
public sealed class OnlineGunnerGrowthTests
{
    // ───────────────────────── 规则 A:枪手取自己职业的成长 ─────────────────────────

    // 字节的低四位是成长类型、第 4 到 6 位是觉醒;S 的算法见 GunnerGrowthWorld 的说明(手算,逐行):
    //   枪手(初始 17,成长类型 1 = 19、成长类型 2 = 23、成长类型 3 = 37,觉醒 1 = 29、觉醒 2 = 31):1~14 级的增量都是 19,所以 15 级 = 17 + 14 × 19 = 283;
    //   成长类型 0、60 级 = 283 + 35 × 19 + 10 × 19 = 1138;成长类型 1:50 级 = 283 + 35 × 23 = 1088,51 级(第 50 级的增量取觉醒块)= 1088 + 29 = 1117,60 级 = 1088 + 10 × 29 = 1378;
    //   觉醒 2 = 1088 + 10 × 31 = 1398(字节 0x71 的觉醒号 7 夹成 2,同值);成长类型 2、没觉醒 = 283 + 45 × 37 = 1948;成长类型 2 + 觉醒 1:它没有觉醒块,50 级以后增量全 0 = 283 + 35 × 37 = 1578;
    //   成长类型 3 没有块(15 级以后增量全 0)= 283。
    //   女枪手(初始 41,43 / 47 / 61,53 / 59):15 级 = 41 + 14 × 43 = 643;成长类型 0、60 级 = 643 + 45 × 43 = 2578;成长类型 1:50 级 = 643 + 35 × 47 = 2288,觉醒 1、60 级 = 2288 + 530 = 2818,觉醒 2 = 2288 + 590 = 2878;
    //   成长类型 2 + 觉醒 1 = 643 + 35 × 61 = 2778。
    [Theory]
    [InlineData(Gunner, 0x00, 1, 17)]
    [InlineData(Gunner, 0x00, 15, 283)]
    [InlineData(Gunner, 0x00, 16, 302)]
    [InlineData(Gunner, 0x00, 50, 948)]
    [InlineData(Gunner, 0x00, 60, 1138)]
    [InlineData(Gunner, 0x01, 16, 306)]
    [InlineData(Gunner, 0x01, 50, 1088)]
    [InlineData(Gunner, 0x11, 50, 1088)]
    [InlineData(Gunner, 0x11, 51, 1117)]
    [InlineData(Gunner, 0x11, 60, 1378)]
    [InlineData(Gunner, 0x21, 60, 1398)]
    [InlineData(Gunner, 0x71, 60, 1398)]
    [InlineData(Gunner, 0x02, 60, 1948)]
    [InlineData(Gunner, 0x12, 60, 1578)]
    [InlineData(Gunner, 0x03, 60, 283)]
    [InlineData(Female, 0x00, 1, 41)]
    [InlineData(Female, 0x00, 15, 643)]
    [InlineData(Female, 0x00, 60, 2578)]
    [InlineData(Female, 0x01, 50, 2288)]
    [InlineData(Female, 0x11, 60, 2818)]
    [InlineData(Female, 0x21, 60, 2878)]
    [InlineData(Female, 0x12, 60, 2778)]
    public void A_gunner_takes_the_curve_of_its_own_chr_with_the_growtype_and_awakening_of_the_server_byte(int job, int growTypeByte, int level, int s)
    {
        HeroProgress progress = Hero(job, growTypeByte, level);

        Assert.True(progress.GrowthFromJob);
        AssertStats(s, progress.BaseStats);
        AssertStats(s, progress.Stats);                      // 没有装备与被动技能:面板属性 = 成长
    }

    // 成长块的下标用档案值夹取:成长类型不小于 0(没有上限,越界的块按成长类型 0 取,既有规则)、觉醒夹在 0 到 2(越界的觉醒号按 2)。
    // 60 级、枪手:(1, 0) = 1088 + 10 × 23 = 1318;(1, 2) = 1398;(9, 0) 越界按成长类型 0 = 1138;(9, 2) 越界按成长类型 0 的觉醒块(没有)= 17 + 14 × 19 + 35 × 19 = 948;
    // 成长类型 5 没有块 = 283。
    [Theory]
    [InlineData(0, 0, 0, 0, 1138)]
    [InlineData(1, 0, 1, 0, 1318)]
    [InlineData(1, 2, 1, 2, 1398)]
    [InlineData(1, 3, 1, 2, 1398)]
    [InlineData(1, 9, 1, 2, 1398)]
    [InlineData(-3, 0, 0, 0, 1138)]
    [InlineData(1, -2, 1, 0, 1318)]
    [InlineData(-1, -1, 0, 0, 1138)]
    [InlineData(9, 0, 9, 0, 1138)]
    [InlineData(9, 2, 9, 2, 948)]
    [InlineData(5, 0, 5, 0, 283)]
    public void The_growth_indices_follow_the_profile_with_the_existing_clamps(int growType, int awakening, int expectedGrowtype, int expectedAwakening, int s)
    {
        var profile = new OnlineHeroProfile(0, 9301, 9302, Gunner, 0, growType, awakening, 60, "GrowthHero", "GrowthClass", 0, null, default, null);

        HeroProgress progress = HeroProgress.CreateOnline(MakeData(), null, profile);

        Assert.NotNull(progress);
        Assert.True(progress.GrowthFromJob);
        Assert.Equal(expectedGrowtype, progress.GrowthGrowtype);
        Assert.Equal(expectedAwakening, progress.GrowthAwakening);
        AssertStats(s, progress.BaseStats);
        Assert.Equal(0, progress.Growtype);                  // 技能侧的两个值不跟着档案走
        Assert.Equal(0, progress.Awakening);
    }

    // ───────────────────────── 规则 B:别的都不变 ─────────────────────────

    // 鬼剑士自己:成长类型与觉醒生效,曲线是鬼剑士的(初始 11,2 / 3 / 13,5 / 7):成长类型 0、60 级 = 11 + 14 × 2 + 35 × 2 + 10 × 2 = 129;
    // 成长类型 1 = 11 + 28 + 35 × 3 + 10 × 3 = 174,觉醒 1 = 11 + 28 + 105 + 50 = 194,觉醒 2 = 11 + 28 + 105 + 70 = 214;成长类型 2 + 觉醒 1(没有觉醒块)= 11 + 28 + 35 × 13 = 494。
    // 别的职业(哪怕有自己的角色脚本和成长,单位量与鬼剑士都不同)与以前一样:成长类型与觉醒按 0/0、曲线是鬼剑士的:60 级 129、16 级 11 + 28 + 2 = 41、1 级 11。
    [Theory]
    [InlineData(Slayer, 0x00, 60, 129)]
    [InlineData(Slayer, 0x01, 60, 174)]
    [InlineData(Slayer, 0x11, 60, 194)]
    [InlineData(Slayer, 0x21, 60, 214)]
    [InlineData(Slayer, 0x12, 60, 494)]
    [InlineData(Slayer, 0x00, 1, 11)]
    [InlineData(1, 0x73, 60, 129)]
    [InlineData(3, 0x73, 60, 129)]
    [InlineData(3, 0x21, 16, 41)]
    [InlineData(4, 0x11, 60, 129)]
    [InlineData(6, 0x01, 60, 129)]
    [InlineData(7, 0x12, 1, 11)]
    [InlineData(8, 0x22, 60, 129)]
    [InlineData(9, 0x03, 60, 129)]
    [InlineData(10, 0xF3, 60, 129)]
    public void The_swordman_and_every_other_job_keep_the_swordman_curve(int job, int growTypeByte, int level, int s)
    {
        HeroProgress progress = Hero(job, growTypeByte, level);

        Assert.False(progress.GrowthFromJob);
        Assert.Equal(progress.Growtype, progress.GrowthGrowtype);
        Assert.Equal(progress.Awakening, progress.GrowthAwakening);
        AssertStats(s, progress.BaseStats);
    }

    // 鬼剑士路径的夹取与改动前相同(同一份夹取表达式现在由鬼剑士的进度与枪手的成长块两处共用):档案里的成长类型不小于 0、觉醒夹在 0 到 2。
    // 直接给档案里的整数(服务端字节拆出来永远在范围内,走不到这几个值);成长类型越界时取块的规则会把它当 0(既有规则),所以这里看 Growtype/Awakening 本身。
    // 负数的下限在这条路径上有两层:CreateOnline 夹一次,HeroProgress 构造函数对 Growtype/Awakening 再夹一次(改动前就是这样),所以负数那几组本身分不出
    // 是哪一层夹的;只有觉醒的上限(5 夹成 2)只在 CreateOnline 里。枪手的成长下标直接存夹取后的值、构造函数不管它,那条路的下限由枪手的用例盯着。
    [Theory]
    [InlineData(-3, 0, 0, 0)]
    [InlineData(-1, -1, 0, 0)]
    [InlineData(1, -4, 1, 0)]
    [InlineData(2, 5, 2, 2)]
    public void A_swordman_clamps_the_profile_growtype_and_awakening_as_before(int growType, int awakening, int expectedGrowtype, int expectedAwakening)
    {
        var profile = new OnlineHeroProfile(0, 9301, 9302, Slayer, 0, growType, awakening, 60, "GrowthHero", "GrowthClass", 0, null, default, null);

        HeroProgress progress = HeroProgress.CreateOnline(MakeData(), null, profile);

        Assert.NotNull(progress);
        Assert.False(progress.GrowthFromJob);
        Assert.False(progress.IsJobFallback);
        Assert.Equal(expectedGrowtype, progress.Growtype);
        Assert.Equal(expectedAwakening, progress.Awakening);
        Assert.Equal(expectedGrowtype, progress.GrowthGrowtype);
        Assert.Equal(expectedAwakening, progress.GrowthAwakening);
    }

    [Theory]
    [InlineData(Gunner)]
    [InlineData(Female)]
    public void A_gunner_stays_a_swordman_fallback_in_everything_but_the_growth_source(int job)
    {
        foreach (int growTypeByte in new[] { 0x00, 0x11, 0x73 })
        {
            HeroProgress progress = Hero(job, growTypeByte, 52);

            Assert.True(progress.IsOnline);
            Assert.True(progress.IsJobFallback);
            Assert.True(progress.GrowthFromJob);
            Assert.Equal(0, progress.Job);
            Assert.Equal(job, progress.OnlineJob);
            Assert.Equal(0, progress.Growtype);
            Assert.Equal(0, progress.Awakening);
            Assert.Equal(52, progress.Level);
            Assert.Equal("GrowthHero", progress.HeroName);
        }
    }

    // 技能侧不跟着成长来源动:主技能簿是鬼剑士的目录(901 到 903,不是枪手的 931、932),白送技能按鬼剑士脚本的成长类型 0(只有初始块的 901);
    // 枪手脚本里写的白送(903、901、902)一概不进(它们都在鬼剑士目录里,用错脚本会立刻看出来);档案里的成长类型与觉醒不会让鬼剑士脚本的成长类型 2、3 块的白送(902、903)提前给出。
    [Theory]
    [InlineData(Gunner, 0x00)]
    [InlineData(Gunner, 0x01)]
    [InlineData(Gunner, 0x12)]
    [InlineData(Gunner, 0x73)]
    [InlineData(Female, 0x00)]
    [InlineData(Female, 0x01)]
    [InlineData(Female, 0x22)]
    public void The_skill_side_of_a_gunner_does_not_move_with_the_growth_source(int job, int growTypeByte)
    {
        HeroProgress own = Hero(job, growTypeByte, 52);
        HeroProgress retreated = Hero(job, growTypeByte, 52, MakeDataWith(job, ChrState.JobTagOnly));

        Assert.True(own.GrowthFromJob);
        Assert.False(retreated.GrowthFromJob);
        Assert.Equal(3, own.Skills.Catalog.Count);
        Assert.NotNull(own.Skills.Catalog.Find(901));
        Assert.Null(own.Skills.Catalog.Find(931));
        Assert.Equal(new[] { 901, 1 }, LearnedFlat(own));
        Assert.Equal(1, own.Skills.GivenLevelOf(901));
        Assert.Equal(0, own.Skills.LevelOf(902));
        Assert.Equal(0, own.Skills.LevelOf(903));
        Assert.Equal(LearnedFlat(retreated), LearnedFlat(own));
        Assert.Equal(retreated.Skills.Catalog.Count, own.Skills.Catalog.Count);
        Assert.Equal(retreated.SkillPoints, own.SkillPoints);
        Assert.Equal(retreated.AwakeningPoints, own.AwakeningPoints);
        Assert.Equal(retreated.IsJobFallback, own.IsJobFallback);
        Assert.Equal(retreated.Growtype, own.Growtype);
        Assert.Equal(retreated.Awakening, own.Awakening);
    }

    // 对照:同一份合成数据里的真鬼剑士,字节 0x01 时成长类型 2 块的白送(902)确实会给出——上面的"不给"不是数据没写。
    [Fact]
    public void The_same_world_does_give_the_swordman_the_growtype_gift_which_the_gunner_never_gets()
    {
        HeroProgress slayer = Hero(Slayer, 0x01, 52);

        Assert.Equal(new[] { 901, 1, 902, 1 }, LearnedFlat(slayer));
    }

    // ───────────────────────── 退路:枪手自己的角色脚本读不到或没有 [initial value] ─────────────────────────

    // 退回鬼剑士曲线,与改动前逐项相同(成长类型与觉醒按 0/0,与档案的字节无关):60 级 129、16 级 41、1 级 11;不抛异常;另一个枪手系职业不受影响。
    [Theory]
    [InlineData(Gunner, ChrState.NotListed)]
    [InlineData(Gunner, ChrState.FileMissing)]
    [InlineData(Gunner, ChrState.NoInitial)]
    [InlineData(Gunner, ChrState.JobTagOnly)]
    [InlineData(Female, ChrState.NotListed)]
    [InlineData(Female, ChrState.FileMissing)]
    [InlineData(Female, ChrState.NoInitial)]
    [InlineData(Female, ChrState.JobTagOnly)]
    public void A_gunner_without_a_usable_own_chr_retreats_to_the_swordman_curve(int job, ChrState state)
    {
        GameData data = MakeDataWith(job, state);

        foreach ((int level, int s) in new[] { (60, 129), (16, 41), (1, 11) })
        {
            HeroProgress progress = Hero(job, 0x11, level, data);

            Assert.False(progress.GrowthFromJob);
            Assert.True(progress.IsJobFallback);
            Assert.Equal(0, progress.Job);
            Assert.Equal(job, progress.OnlineJob);
            Assert.Equal(0, progress.Growtype);
            Assert.Equal(0, progress.Awakening);
            Assert.Equal(0, progress.GrowthGrowtype);
            Assert.Equal(0, progress.GrowthAwakening);
            AssertStats(s, progress.BaseStats);
        }

        int sibling = job == Gunner ? Female : Gunner;
        HeroProgress other = Hero(sibling, 0x00, 60, data);
        Assert.True(other.GrowthFromJob);
        AssertStats(sibling == Gunner ? 1138 : 2578, other.BaseStats);
    }

    // 只要有 [initial value] 就算数(哪怕后面一个成长块都没有):整条曲线是初始值,不再增长。枪手 17、女枪手 41。
    [Theory]
    [InlineData(Gunner, 17)]
    [InlineData(Female, 41)]
    public void A_gunner_chr_with_only_an_initial_block_is_enough_and_never_grows(int job, int s)
    {
        GameData data = MakeDataWith(job, ChrState.InitialOnly);

        foreach (int level in new[] { 1, 16, 60 })
        {
            HeroProgress progress = Hero(job, 0x11, level, data);

            Assert.True(progress.GrowthFromJob);
            AssertStats(s, progress.BaseStats);
        }
    }

    // ───────────────────────── 下游:生命魔法与面板读到的就是自己的成长 ─────────────────────────

    // 枪手、字节 0x11、60 级:S = 1378。生命上限 = S,魔法上限 = 2S,物防 = 4S,魔防 = 6S,受击恢复 = 9S,魔法回复 = 8S;面板物攻 = 3S、魔攻 = 5S(十分之一数 ÷ 10)。
    [Fact]
    public void The_vitals_and_the_panel_read_the_growth_of_the_gunner()
    {
        HeroProgress progress = Hero(Gunner, 0x11, 60);

        HeroVitals vitals = HeroVitals.FromStats(progress.Level, progress.Stats);
        Assert.Equal(1378, vitals.HpMax);
        Assert.Equal(2 * 1378, vitals.MpMax);
        Assert.Equal(4.0 * 1378, vitals.PhysicalDefense);
        Assert.Equal(6.0 * 1378, vitals.MagicalDefense);
        Assert.Equal(9 * 1378, vitals.HitRecovery);
        Assert.Equal(8.0 * 1378, vitals.MpRegenPerMinute);
        HeroPanel panel = HeroPanel.FromStats(progress.Level, progress.Stats, default);
        Assert.Equal(3 * 1378, panel.PhysicalAttack);
        Assert.Equal(5 * 1378, panel.MagicalAttack);
    }

    // 升级后沿同一条曲线、同一个成长类型走:枪手字节 0x01,15 级 S = 283,涨到 16 级 S = 283 + 23 = 306(第 15 级的增量取成长类型 2 的块)。
    [Fact]
    public void Leveling_up_a_gunner_follows_its_own_curve_with_the_pinned_growtype()
    {
        HeroProgress progress = Hero(Gunner, 0x01, 15);
        AssertStats(283, progress.BaseStats);

        progress.Gain(100);                                  // 经验从 15 级的门槛起算,差 100 点升到 16 级

        Assert.Equal(16, progress.Level);
        AssertStats(306, progress.BaseStats);
        Assert.Equal(0, progress.Growtype);
        Assert.Equal(1, progress.GrowthGrowtype);
    }

    // ───────────────────────── 离线主角与直接构造:成长下标就是 Growtype、Awakening ─────────────────────────

    // 离线主角(没有联网档案)的成长类型与觉醒就是它自己的:鬼剑士曲线,成长类型 1 觉醒 2、60 级 = 214。
    [Fact]
    public void An_offline_hero_has_no_job_growth_and_its_growth_indices_are_its_own()
    {
        GameData data = MakeData();
        CharacterGrowth growth = data.GetGrowth(data.GetCharacter(Slayer));
        var hero = new HeroProgress(data.ExpTable, data.SpTable, growth, null, data.ExpRates, 60, -1, 1, 2);

        Assert.False(hero.GrowthFromJob);
        Assert.Equal(1, hero.GrowthGrowtype);
        Assert.Equal(2, hero.GrowthAwakening);
        AssertStats(214, hero.BaseStats);
    }
}
