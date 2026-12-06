using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render;
using static Dnf.Cli.Analysis.GunnerAttackCheck;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check attack</c> 的判据(<see cref="GunnerAttackCheck"/> 里不依赖游戏数据的纯函数)的两侧测试:
/// M4W-F1 的教训是"只拦一侧的判据会放过另一侧的同类错误",所以这里每个比较位置都有"刚好够"的通过样例与"差一点"的失败样例,上下两侧各一份
/// (整数边界差 1、毫秒边界差一步、浮点边界差一个容差),而且每个失败样例都只让它对应的那一项红(<see cref="AssertOnly"/>),不会被别的项顺带抓到而掩盖这一项漏拦。
/// 样例数值全是合成的(与本机数据无关);要用引擎常量的地方(前向像素、高度)一律写常量名。
/// </summary>
public sealed class GunnerAttackCheckTests
{
    // ------------------------------------------------------------------ 工具

    private static string[] Failed(IEnumerable<(bool Ok, string What)> checks)
    {
        return checks.Where(c => !c.Ok).Select(c => c.What).ToArray();
    }

    private static void AssertGreen(IEnumerable<(bool Ok, string What)> checks)
    {
        string[] failed = Failed(checks);
        Assert.True(failed.Length == 0, "期望全部通过,实际红了 " + failed.Length + " 项:" + string.Join(" / ", failed));
    }

    /// <summary>恰好一项判据红,而且说明里带 <paramref name="phrase"/>。</summary>
    private static void AssertOnly(IEnumerable<(bool Ok, string What)> checks, string phrase)
    {
        string[] failed = Failed(checks);
        Assert.True(failed.Length == 1 && failed[0].Contains(phrase, StringComparison.Ordinal),
            "期望恰有一项失败且含「" + phrase + "」,实际红了 " + failed.Length + " 项:" + string.Join(" / ", failed));
    }

    /// <summary>至少有一项红,而且其中一项的说明带 <paramref name="phrase"/>(一个坏样例同时违反两个条件时用)。</summary>
    private static void AssertFails(IEnumerable<(bool Ok, string What)> checks, string phrase)
    {
        string[] failed = Failed(checks);
        Assert.True(failed.Any(w => w.Contains(phrase, StringComparison.Ordinal)), "期望有一项失败含「" + phrase + "」,实际红了 " + failed.Length + " 项:" + string.Join(" / ", failed));
    }

    // ------------------------------------------------------------------ 登记

    private static readonly int[] Jobs = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };

    private static readonly string[] Labels = { "S58", "S33", "S30" };

    private static readonly ScopeProbe Clean = new ScopeProbe(0, 0, 0);

    private static List<RegisteredEntry> FullRegistration()
    {
        return Jobs.SelectMany(j => Labels.Select(l => new RegisteredEntry(j, l))).ToList();
    }

    private static List<(bool Ok, string What)> Registration(IReadOnlyList<RegisteredEntry> entries, ScopeProbe probe)
    {
        return CheckRegistration(entries, Jobs, Labels, probe);
    }

    [Fact]
    public void ACompleteRegistrationWithACleanProbeIsGreen()
    {
        AssertGreen(Registration(FullRegistration(), Clean));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, "S58")]
    [InlineData(JobCombatProfile.GunnerJob, "S33")]
    [InlineData(JobCombatProfile.GunnerJob, "S30")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S58")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S33")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S30")]
    public void ARegistrationMissingOneEntryOfOneJobIsRed(int job, string label)
    {
        List<RegisteredEntry> entries = FullRegistration();
        entries.Remove(new RegisteredEntry(job, label));
        AssertOnly(Registration(entries, Clean), "职业 " + job + " 的登记里少了 " + label);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, "S30")]
    [InlineData(JobCombatProfile.FemaleGunnerJob, "S58")]
    public void ARegistrationWithOneEntryTwiceIsRed(int job, string label)
    {
        List<RegisteredEntry> entries = FullRegistration();
        entries.Add(new RegisteredEntry(job, label));
        AssertOnly(Registration(entries, Clean), "职业 " + job + " 的登记里 " + label + " 重复了");
    }

    [Fact]
    public void AnEntryOutsideTheExpectedSetIsRedAndEachExtraIsCounted()
    {
        List<RegisteredEntry> one = FullRegistration();
        one.Add(new RegisteredEntry(JobCombatProfile.GunnerJob, "S99"));
        AssertOnly(Registration(one, Clean), "多了 1 条");

        List<RegisteredEntry> two = FullRegistration();
        two.Add(new RegisteredEntry(JobCombatProfile.GunnerJob, "S99"));
        two.Add(new RegisteredEntry(JobCombatProfile.GunnerJob, "S98"));
        AssertOnly(Registration(two, Clean), "多了 2 条");
    }

    [Fact]
    public void AnEntryUnderANonGunnerJobIsRedAndCounted()
    {
        List<RegisteredEntry> entries = FullRegistration();
        entries.Add(new RegisteredEntry(0, "S58"));
        AssertOnly(Registration(entries, Clean), "枪手系之外的职业下的项有 1 条");
        entries.Add(new RegisteredEntry(3, "S33"));
        AssertOnly(Registration(entries, Clean), "枪手系之外的职业下的项有 2 条");
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void AnEntryWithoutALabelIsRed(string label)
    {
        List<RegisteredEntry> entries = FullRegistration();
        entries.Add(new RegisteredEntry(JobCombatProfile.FemaleGunnerJob, label));
        AssertFails(Registration(entries, Clean), "有 1 条登记没有匿名号");
    }

    [Fact]
    public void EachCounterOfTheScopeProbeTurnsExactlyItsOwnCheckRed()
    {
        AssertOnly(Registration(FullRegistration(), new ScopeProbe(1, 0, 0)), "被别的职业或不带职业的查询查到了 1 次");
        AssertOnly(Registration(FullRegistration(), new ScopeProbe(0, 1, 0)), "被自己的职业查不到 1 次");
        AssertOnly(Registration(FullRegistration(), new ScopeProbe(0, 0, 1)), "首职业的查询与不带职业的查询结果不一致 1 次");
        AssertOnly(Registration(FullRegistration(), new ScopeProbe(3, 0, 0)), "查到了 3 次");
    }

    [Fact]
    public void AnEmptyRegistrationIsRedForEveryMissingEntry()
    {
        string[] failed = Failed(Registration(new List<RegisteredEntry>(), Clean));
        Assert.Equal(Jobs.Length * Labels.Length, failed.Count(w => w.Contains("少了", StringComparison.Ordinal)));
        Assert.Equal(Jobs.Length * Labels.Length, failed.Length);
    }

    // ------------------------------------------------------------------ 登记采样(对真的登记表)

    [Fact]
    public void TheDefaultRegistryIsSampledAsTheExpectedSetWithACleanScope()
    {
        // M5b-1 起默认表里每个枪手职业登记四条(多了 S31),预期集合是 RegisteredLabels(上面合成登记用的三个匿名号 Labels 是函数的参数,判据本身不变)
        (List<RegisteredEntry> entries, ScopeProbe probe) = SampleRegistration(SkillRecipes.Default);
        Assert.Equal(Jobs.Length * RegisteredLabels.Length, entries.Count);
        foreach (int job in Jobs)
        {
            Assert.Equal(RegisteredLabels.OrderBy(x => x), entries.Where(e => e.Job == job).Select(e => e.Label).OrderBy(x => x));
        }
        Assert.Equal(new ScopeProbe(0, 0, 0), probe);
        AssertGreen(CheckRegistration(entries, Jobs, RegisteredLabels, probe));
    }

    private static JobRecipeEntry Fake(int job, int id, string label)
    {
        return new JobRecipeEntry(job, SkillRecipes.GunnerAttackS33(id), label, GunnerShotCancelClass.Unconditional);
    }

    /// <summary>一份完整的合成登记(两个职业各三个匿名号,技能号各不相同),可以追加别的条目。</summary>
    private static SkillRecipes SyntheticRegistry(params JobRecipeEntry[] more)
    {
        var entries = new List<JobRecipeEntry>();
        int id = 910000;
        foreach (int job in Jobs)
        {
            foreach (string label in Labels)
            {
                entries.Add(Fake(job, ++id, label));
            }
        }
        entries.AddRange(more);
        return new SkillRecipes(Array.Empty<SkillRecipe>()).WithJobScoped(jobRecipes: entries);
    }

    [Fact]
    public void ASyntheticCompleteRegistryIsGreenWhichProvesTheSamplerDoesNotInventFailures()
    {
        (List<RegisteredEntry> entries, ScopeProbe probe) = SampleRegistration(SyntheticRegistry());
        Assert.Equal(new ScopeProbe(0, 0, 0), probe);
        AssertGreen(Registration(entries, probe));
    }

    [Fact]
    public void AnExtraEntryInTheRegistryIsSampledAndTurnsTheRegistrationRed()
    {
        (List<RegisteredEntry> entries, ScopeProbe probe) = SampleRegistration(SyntheticRegistry(Fake(JobCombatProfile.GunnerJob, 919001, "S99")));
        Assert.Equal(Jobs.Length * Labels.Length + 1, entries.Count);
        AssertOnly(Registration(entries, probe), "多了 1 条");
    }

    [Fact]
    public void AMissingEntryInTheRegistryIsSampledAndTurnsTheRegistrationRed()
    {
        var entries = new List<JobRecipeEntry>();
        int id = 910100;
        foreach (int job in Jobs)
        {
            foreach (string label in Labels.Where(l => !(job == JobCombatProfile.FemaleGunnerJob && l == "S33")))
            {
                entries.Add(Fake(job, ++id, label));
            }
        }
        SkillRecipes registry = new SkillRecipes(Array.Empty<SkillRecipe>()).WithJobScoped(jobRecipes: entries);
        (List<RegisteredEntry> sampled, ScopeProbe probe) = SampleRegistration(registry);
        AssertOnly(Registration(sampled, probe), "职业 " + JobCombatProfile.FemaleGunnerJob + " 的登记里少了 S33");
    }

    [Fact]
    public void AnEntryUnderTheSwordsmanJobIsSampledAsALeakAndAsABaseMismatch()
    {
        // 登记在职业 0 下:职业 0 的查询查得到它(越界),而不带职业的查询查不到(与职业 0 的结果不一致)
        (List<RegisteredEntry> entries, ScopeProbe probe) = SampleRegistration(SyntheticRegistry(Fake(0, 919002, "S58")));
        Assert.Equal(1, probe.LeakedToOtherJobs);
        Assert.Equal(0, probe.LookupMisses);
        Assert.Equal(1, probe.BaseDiffers);
        string[] failed = Failed(Registration(entries, probe));
        Assert.Contains(failed, w => w.Contains("枪手系之外的职业下的项有 1 条", StringComparison.Ordinal));
        Assert.Contains(failed, w => w.Contains("被别的职业或不带职业的查询查到了 1 次", StringComparison.Ordinal));
        Assert.Contains(failed, w => w.Contains("首职业的查询与不带职业的查询结果不一致 1 次", StringComparison.Ordinal));
        Assert.Equal(3, failed.Length);
    }

    [Fact]
    public void ARecipeAlsoRegisteredWithoutAJobIsSampledAsLeakingThroughBothDoors()
    {
        // 同一个配方对象既登记在枪手职业下、又放在不带职业的老表里:不带职业的查询查得到它,职业 0 也回退到它——各算一次
        SkillRecipe shared = SkillRecipes.GunnerAttackS33(919003);
        var entries = new List<JobRecipeEntry>();
        int id = 910200;
        foreach (int job in Jobs)
        {
            foreach (string label in Labels)
            {
                entries.Add(job == JobCombatProfile.GunnerJob && label == "S33"
                    ? new JobRecipeEntry(job, shared, label, GunnerShotCancelClass.Unconditional)
                    : Fake(job, ++id, label));
            }
        }
        SkillRecipes registry = new SkillRecipes(new[] { shared }).WithJobScoped(jobRecipes: entries);
        (List<RegisteredEntry> sampled, ScopeProbe probe) = SampleRegistration(registry);
        Assert.Equal(2, probe.LeakedToOtherJobs);
        Assert.Equal(0, probe.LookupMisses);
        Assert.Equal(0, probe.BaseDiffers);
        AssertOnly(Registration(sampled, probe), "被别的职业或不带职业的查询查到了 2 次");
    }

    // ------------------------------------------------------------------ 放出

    private static CastObs GoodCast => new CastObs(SkillCastResult.Cast, true, 100, 70, 70, 30, 10000.0, 10000);

    [Fact]
    public void AGoodCastIsGreenAndSoIsACooldownlessSkill()
    {
        AssertGreen(CheckCast(GoodCast, "T"));
        AssertGreen(CheckCast(GoodCast with { CooldownAfterCast = 0.0, CooldownMs = 0 }, "T"));       // 没有冷却的技能:没启动也对
    }

    [Theory]
    [InlineData(SkillCastResult.NotBound)]
    [InlineData(SkillCastResult.Cooldown)]
    [InlineData(SkillCastResult.NoMp)]
    [InlineData(SkillCastResult.Busy)]
    [InlineData(SkillCastResult.NotImplemented)]
    [InlineData((SkillCastResult)(-1))]        // 声明之外的未知结果也红:只有 Cast 一个值是绿(不是"不大于 Cast 的都算")
    public void ACastThatDidNotHappenIsRed(SkillCastResult result)
    {
        AssertOnly(CheckCast(GoodCast with { Result = result }, "T"), "放不出来(结果是 " + result + ")");
    }

    [Fact]
    public void ACastThatDidNotEnterTheSkillMotionIsRed()
    {
        AssertOnly(CheckCast(GoodCast with { InSkill = false }, "T"), "没有进技能动作");
    }

    [Fact]
    public void TheManaSpentMustBeExactlyTheRegisteredCostFromBothSides()
    {
        AssertOnly(CheckCast(GoodCast with { MpAfterCast = 71, MpAtEnd = 71 }, "T"), "耗蓝扣少了");       // 少扣 1
        AssertOnly(CheckCast(GoodCast with { MpAfterCast = 69, MpAtEnd = 69 }, "T"), "耗蓝扣多了");       // 多扣 1
        AssertOnly(CheckCast(GoodCast with { MpAfterCast = 100, MpAtEnd = 100 }, "T"), "耗蓝扣少了");     // 一点没扣
        AssertOnly(CheckCast(GoodCast with { MpAfterCast = 0, MpAtEnd = 0 }, "T"), "耗蓝扣多了");         // 全扣光
    }

    [Fact]
    public void TheManaMayNotKeepFallingAfterTheCastButMayRegenerate()
    {
        AssertOnly(CheckCast(GoodCast with { MpAtEnd = 69 }, "T"), "魔法值还在往下掉");                   // 又掉了 1
        AssertGreen(CheckCast(GoodCast with { MpAtEnd = 70 }, "T"));                                      // 不变
        AssertGreen(CheckCast(GoodCast with { MpAtEnd = 85 }, "T"));                                      // 恢复变多
    }

    [Fact]
    public void TheCooldownMustStartAndStartExactlyAtTheRegisteredValueWithinOneStep()
    {
        AssertFails(CheckCast(GoodCast with { CooldownAfterCast = 0.0 }, "T"), "冷却没有启动");
        AssertOnly(CheckCast(GoodCast with { CooldownAfterCast = 10001.0 }, "T"), "冷却的起点比登记的冷却还长");
        AssertGreen(CheckCast(GoodCast with { CooldownAfterCast = 10000.0 }, "T"));
        AssertGreen(CheckCast(GoodCast with { CooldownAfterCast = 9990.0 }, "T"));                                // 刚好少一步:合法
        AssertOnly(CheckCast(GoodCast with { CooldownAfterCast = 9989.0 }, "T"), "短了一步以上");
        AssertOnly(CheckCast(GoodCast with { CooldownAfterCast = 1.0 }, "T"), "短了一步以上");                     // 启动了,但起点离登记值差得远
    }

    [Fact]
    public void ARegisteredCooldownThatIsNotPositiveDoesNotDemandThatTheCooldownStarted()
    {
        // 槽位的冷却在构造时夹成非负,采样器不会喂负数;这里钉的是判据的写法:登记冷却 ≤ 0 就不要求"冷却启动"(负值也一样,不只是恰为 0);
        // 负值时另外两条边界照旧:起点 0 比登记值 -1 还长 → 只红"起点还长"那一项,"冷却没有启动"那一项绿
        AssertOnly(CheckCast(GoodCast with { CooldownAfterCast = 0.0, CooldownMs = -1 }, "T"), "冷却的起点比登记的冷却还长");
    }

    // ------------------------------------------------------------------ 被挡住

    private static RefusalObs GoodRefusal => new RefusalObs(SkillCastResult.Cooldown, false, 70, 70, 9000.0, 8990.0, 10);

    [Fact]
    public void AGoodRefusalIsGreen()
    {
        AssertGreen(CheckRefusal(GoodRefusal, SkillCastResult.Cooldown, true, "T"));
        AssertGreen(CheckRefusal(GoodRefusal, SkillCastResult.Cooldown, false, "T"));
    }

    [Theory]
    [InlineData(SkillCastResult.Cast)]
    [InlineData(SkillCastResult.Busy)]
    [InlineData(SkillCastResult.NoMp)]
    public void ARefusalWhoseResultIsNotTheExpectedOneIsRed(SkillCastResult result)
    {
        AssertOnly(CheckRefusal(GoodRefusal with { Result = result }, SkillCastResult.Cooldown, true, "T"), "被挡住时的结果不是 Cooldown(是 " + result + ")");
        AssertOnly(CheckRefusal(GoodRefusal with { Result = SkillCastResult.Cooldown }, result, true, "T"), "被挡住时的结果不是 " + result);
    }

    [Fact]
    public void ARefusedHeroInTheSkillMotionIsRedOnlyWhenTheSampleDemandsBeingOutOfIt()
    {
        AssertOnly(CheckRefusal(GoodRefusal with { InSkill = true }, SkillCastResult.Cooldown, true, "T"), "却进了技能动作");
        AssertGreen(CheckRefusal(GoodRefusal with { InSkill = true }, SkillCastResult.Cooldown, false, "T"));     // 冷却内再按:第一次放的技能还在放,可以在技能动作里
    }

    [Fact]
    public void ARefusalMayNotSpendManaButManaMayRegenerate()
    {
        AssertOnly(CheckRefusal(GoodRefusal with { MpAfter = 69 }, SkillCastResult.Cooldown, true, "T"), "还扣了魔法值");
        AssertGreen(CheckRefusal(GoodRefusal with { MpAfter = 71 }, SkillCastResult.Cooldown, true, "T"));
        AssertGreen(CheckRefusal(GoodRefusal with { MpAfter = 70 }, SkillCastResult.Cooldown, true, "T"));
    }

    [Fact]
    public void ARefusalMustLeaveTheCooldownRunningAtWallClockSpeedWithinOneStepOnBothSides()
    {
        const string phrase = "冷却被动过";
        // 冷却前 9000、过去 10 毫秒:应当是 8990;容差一步
        AssertGreen(CheckRefusal(GoodRefusal with { CooldownAfter = 8990.0 }, SkillCastResult.Cooldown, true, "T"));
        AssertGreen(CheckRefusal(GoodRefusal with { CooldownAfter = 8980.0 }, SkillCastResult.Cooldown, true, "T"));       // 偏快刚好一步
        AssertOnly(CheckRefusal(GoodRefusal with { CooldownAfter = 8979.0 }, SkillCastResult.Cooldown, true, "T"), phrase);  // 偏快一步多
        AssertGreen(CheckRefusal(GoodRefusal with { CooldownAfter = 9000.0 }, SkillCastResult.Cooldown, true, "T"));       // 偏慢刚好一步(没走)
        AssertOnly(CheckRefusal(GoodRefusal with { CooldownAfter = 9001.0 }, SkillCastResult.Cooldown, true, "T"), phrase);  // 偏慢一步多
        AssertOnly(CheckRefusal(GoodRefusal with { CooldownAfter = 10000.0 }, SkillCastResult.Cooldown, true, "T"), phrase); // 重置
        AssertOnly(CheckRefusal(GoodRefusal with { CooldownAfter = 0.0 }, SkillCastResult.Cooldown, true, "T"), phrase);     // 清零
        AssertOnly(CheckRefusal(GoodRefusal with { CooldownBefore = 0.0, CooldownAfter = 10000.0 }, SkillCastResult.Cooldown, true, "T"), phrase);   // 新启动
    }

    [Fact]
    public void ARefusalThatTookNoTimeAtAllMayNotMoveTheCooldownByMoreThanOneStep()
    {
        RefusalObs still = new RefusalObs(SkillCastResult.NoMp, false, 70, 70, 9000.0, 9000.0, 0);
        AssertGreen(CheckRefusal(still, SkillCastResult.NoMp, true, "T"));
        AssertGreen(CheckRefusal(still with { CooldownAfter = 8990.0 }, SkillCastResult.NoMp, true, "T"));
        AssertGreen(CheckRefusal(still with { CooldownAfter = 9010.0 }, SkillCastResult.NoMp, true, "T"));
        AssertOnly(CheckRefusal(still with { CooldownAfter = 8989.0 }, SkillCastResult.NoMp, true, "T"), "冷却被动过");
        AssertOnly(CheckRefusal(still with { CooldownAfter = 9011.0 }, SkillCastResult.NoMp, true, "T"), "冷却被动过");
    }

    // ------------------------------------------------------------------ 对象

    private const double Start = 340.5;            // 合成的"对象帧开头的墙钟时刻"(不落在步边界上):第一个不早于它的步边界是 350

    private static int Forward => GunnerAttackRules.S58ForwardX;

    private static int Height => GunnerAttackRules.S58HeightMale;

    private static ObjectObs GoodObject => new ObjectObs(1, true, 350, 100.0, 0.0, 100.0 + Forward, Height, false);

    private static List<(bool Ok, string What)> Objects(ObjectObs o, int expected = 1, double start = Start, int height = -1)
    {
        return CheckObjects(o, expected, start, Forward, height < 0 ? Height : height, "T");
    }

    [Fact]
    public void AGoodObjectIsGreenFacingRightAndFacingLeft()
    {
        AssertGreen(Objects(GoodObject));
        AssertGreen(Objects(GoodObject with { FacingLeft = true, ObjX = 100.0 - Forward }));
        AssertGreen(Objects(GoodObject with { HeroX = -40.0, ObjX = -40.0 + Forward }));          // 位置按相对主角算,不是绝对
        AssertGreen(Objects(GoodObject with { HeroZ = 20.0, ObjZ = 20.0 + Height }));
    }

    [Fact]
    public void TheNumberOfObjectsMustBeExactlyTheExpectedOneFromBothSides()
    {
        AssertOnly(Objects(GoodObject with { Spawned = 0 }), "放出的对象个数比期望少");
        AssertOnly(Objects(GoodObject with { Spawned = 2 }), "放出的对象个数比期望多");
        AssertOnly(Objects(GoodObject with { Spawned = 3 }), "放出的对象个数比期望多");
        AssertOnly(Objects(GoodObject, expected: 0), "放出的对象个数比期望多");                     // 期望不放对象却放了 1 个
        AssertOnly(Objects(GoodObject, expected: 2), "放出的对象个数比期望少");                     // 期望 2 个只放了 1 个
    }

    [Fact]
    public void WhenNoObjectIsExpectedNothingElseAboutObjectsIsCheckedEvenIfTheSampleIsGarbage()
    {
        var none = new ObjectObs(0, false, 0, 0.0, 0.0, 0.0, 0.0, false);
        List<(bool Ok, string What)> checks = Objects(none, expected: 0);
        Assert.Equal(2, checks.Count);
        AssertGreen(checks);
        Assert.Equal(2, Objects(none with { CreateMs = 99999, ObjX = -5000.0, ObjZ = 77.0 }, expected: 0).Count);
        Assert.Equal(2, Objects(none, expected: -1).Count);                                         // 期望个数不为正都算"不期望放对象":负数与 0 一样,只剩个数两项,别的一概不查
        Assert.Equal(3, Objects(GoodObject with { Seen = false }).Count);                         // 期望放对象:个数两项加"读得到"一项,读不到时不再比位置与时刻
    }

    [Fact]
    public void AnObjectThatCannotBeReadAtTheMomentItWasCreatedIsRed()
    {
        AssertOnly(Objects(GoodObject with { Seen = false }), "放出的对象在放出那一步读不到");
    }

    [Fact]
    public void AnObjectCreatedBeforeTheFrameStartIsRedAndTheBoundariesAreExact()
    {
        AssertOnly(Objects(GoodObject with { CreateMs = 340 }), "对象放早了");                                // 帧开头 340.5,在 340 就放了
        AssertOnly(Objects(GoodObject with { CreateMs = 330 }), "对象放早了");
        AssertGreen(Objects(GoodObject with { CreateMs = 340 }, start: 340.0));                           // 帧开头正好落在步边界上:当步放出是对的
        AssertGreen(Objects(GoodObject with { CreateMs = 340 }, start: 340.0000005));                     // 差不到一个浮点容差(1e-6):算够了
        AssertOnly(Objects(GoodObject with { CreateMs = 340 }, start: 340.000002), "对象放早了");           // 差了 2e-6:早了
    }

    [Fact]
    public void AnObjectCreatedMoreThanOneStepAfterTheFrameStartIsRedAndTheBoundariesAreExact()
    {
        AssertGreen(Objects(GoodObject));                                                                 // 350 − 340.5 = 9.5:第一个步边界
        AssertOnly(Objects(GoodObject with { CreateMs = 360 }), "对象放晚了");                                // 19.5:整整多等了一步
        AssertOnly(Objects(GoodObject with { CreateMs = 400 }), "对象放晚了");
        AssertGreen(Objects(GoodObject with { CreateMs = 350 }, start: 340.0));                           // 帧开头 340.0、当步没放、下一步 350 才放:差正好一步(浮点累加差一点没到),容许
        AssertOnly(Objects(GoodObject with { CreateMs = 360 }, start: 340.0), "对象放晚了");                // 差两步
        AssertOnly(Objects(GoodObject with { CreateMs = 350 }, start: 339.999998), "对象放晚了");           // 10.000002:超过一步加容差
        AssertGreen(Objects(GoodObject with { CreateMs = 350 }, start: 339.9999995));                     // 10.0000005:在容差内
    }

    [Fact]
    public void TheLateAndEarlyChecksAreIndependentOfEachOther()
    {
        // 早的样本不会被"晚"的判据误当成合格、晚的样本也不会被"早"的判据放过
        AssertOnly(Objects(GoodObject with { CreateMs = 330 }), "对象放早了");
        AssertOnly(Objects(GoodObject with { CreateMs = 380 }), "对象放晚了");
    }

    [Fact]
    public void TheSideOfTheObjectMustFollowTheFacingFromBothSides()
    {
        AssertOnly(Objects(GoodObject with { FacingLeft = true }), "没有随朝向");                         // 朝左,偏移却是正的
        AssertOnly(Objects(GoodObject with { ObjX = 100.0 - Forward }), "没有随朝向");                    // 朝右,偏移却是负的
        AssertFails(Objects(GoodObject with { ObjX = 100.0 }), "没有随朝向");                              // 没有偏移
        AssertFails(Objects(GoodObject with { FacingLeft = true, ObjX = 100.0 }), "没有随朝向");
    }

    [Fact]
    public void TheForwardDistanceMustMatchWithinOnePixelOnBothSidesAndBothFacings()
    {
        foreach (bool left in new[] { false, true })
        {
            double sign = left ? -1.0 : 1.0;
            ObjectObs at(int dx) => GoodObject with { FacingLeft = left, ObjX = 100.0 + sign * dx };
            AssertGreen(Objects(at(Forward)));
            AssertGreen(Objects(at(Forward + 1)));
            AssertGreen(Objects(at(Forward - 1)));
            AssertOnly(Objects(at(Forward + 2)), "前向距离不等于登记的前向像素");
            AssertOnly(Objects(at(Forward - 2)), "前向距离不等于登记的前向像素");
            AssertOnly(Objects(at(Forward * 2)), "前向距离不等于登记的前向像素");
        }
    }

    [Fact]
    public void TheHeightMustMatchWithinOnePixelOnBothSides()
    {
        ObjectObs at(int dz) => GoodObject with { ObjZ = dz };
        AssertGreen(Objects(at(Height)));
        AssertGreen(Objects(at(Height + 1)));
        AssertGreen(Objects(at(Height - 1)));
        AssertOnly(Objects(at(Height + 2)), "高度不等于按职业的登记值");
        AssertOnly(Objects(at(Height - 2)), "高度不等于按职业的登记值");
        AssertOnly(Objects(at(0)), "高度不等于按职业的登记值");
    }

    [Fact]
    public void TheMaleAndFemaleHeightsDifferAndSwappingThemIsRedInBothDirections()
    {
        int male = GunnerAttackRules.S58HeightMale;
        int female = GunnerAttackRules.S58HeightFemale;
        Assert.NotEqual(male, female);
        AssertOnly(Objects(GoodObject with { ObjZ = female }, height: male), "高度不等于按职业的登记值");     // 男枪手要男高度,量到女高度
        AssertOnly(Objects(GoodObject with { ObjZ = male }, height: female), "高度不等于按职业的登记值");     // 女枪手要女高度,量到男高度
        AssertGreen(Objects(GoodObject with { ObjZ = female }, height: female));
    }

    // ------------------------------------------------------------------ 命中

    private static HitObs GoodHits => new HitObs(new[] { 1, 1, 0, 0 }, new[] { 0 }, new[] { 0 });

    [Fact]
    public void GoodHitSamplesAreGreen()
    {
        AssertGreen(CheckHits(GoodHits, "T"));
        AssertGreen(CheckHits(new HitObs(new[] { 0, 0, 1 }, new[] { 0, 0 }, new[] { 0, 0, 0 }), "T"));
        AssertGreen(CheckHits(new HitObs(new[] { 1 }, new[] { 0 }, new[] { 0 }), "T"));
    }

    [Fact]
    public void ASampleThatWasNotLaidOutIsRedForEachOfTheThreeGroups()
    {
        AssertFails(CheckHits(GoodHits with { Front = Array.Empty<int>() }, "T"), "样本没有摆出来");
        AssertOnly(CheckHits(GoodHits with { Behind = Array.Empty<int>() }, "T"), "样本没有摆出来");
        AssertOnly(CheckHits(GoodHits with { Far = Array.Empty<int>() }, "T"), "样本没有摆出来");
    }

    [Fact]
    public void EnemiesInFrontThatAreNeverHitAreRed()
    {
        AssertOnly(CheckHits(GoodHits with { Front = new[] { 0, 0, 0 } }, "T"), "一次都没被打到");
    }

    [Fact]
    public void AnEnemyInFrontHitTwiceOrMoreByOneCastIsRedAndOnceIsFine()
    {
        AssertOnly(CheckHits(GoodHits with { Front = new[] { 1, 2 } }, "T"), "打了两次以上");
        AssertOnly(CheckHits(GoodHits with { Front = new[] { 2 } }, "T"), "打了两次以上");
        AssertOnly(CheckHits(GoodHits with { Front = new[] { 0, 0, 5 } }, "T"), "打了两次以上");
        AssertGreen(CheckHits(GoodHits with { Front = new[] { 1, 1, 1 } }, "T"));
    }

    [Fact]
    public void AnEnemyBehindTheHeroThatIsHitIsRedForAnySampleInTheGroup()
    {
        AssertOnly(CheckHits(GoodHits with { Behind = new[] { 1 } }, "T"), "身后的怪被打到了");
        AssertOnly(CheckHits(GoodHits with { Behind = new[] { 0, 1 } }, "T"), "身后的怪被打到了");
        AssertGreen(CheckHits(GoodHits with { Behind = new[] { 0, 0 } }, "T"));
    }

    [Fact]
    public void AnEnemyOutOfRangeThatIsHitIsRedForAnySampleInTheGroup()
    {
        AssertOnly(CheckHits(GoodHits with { Far = new[] { 1 } }, "T"), "范围之外的怪被打到了");
        AssertOnly(CheckHits(GoodHits with { Far = new[] { 0, 2 } }, "T"), "范围之外的怪被打到了");
        AssertGreen(CheckHits(GoodHits with { Far = new[] { 0, 0 } }, "T"));
    }

    [Fact]
    public void TheBehindAndFarChecksAreIndependentOfEachOther()
    {
        string[] failed = Failed(CheckHits(GoodHits with { Behind = new[] { 1 }, Far = new[] { 1 } }, "T"));
        Assert.Equal(2, failed.Length);
        Assert.Contains(failed, w => w.Contains("身后", StringComparison.Ordinal));
        Assert.Contains(failed, w => w.Contains("范围之外", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ 时长

    [Fact]
    public void TheMeasuredEndMustBeNoEarlierThanTheFormulaAndLessThanOneStepLater()
    {
        AssertGreen(CheckDuration(new DurationObs(1000, 1000), "T"));
        AssertGreen(CheckDuration(new DurationObs(1009, 1000), "T"));                                // 公式值不在步边界上:量到的结束时刻落在 [公式值, 公式值 + 一步)
        AssertOnly(CheckDuration(new DurationObs(1010, 1000), "T"), "状态结束得比公式晚");            // 整整晚一步
        AssertOnly(CheckDuration(new DurationObs(999, 1000), "T"), "状态结束得比公式早");              // 早 1
        AssertOnly(CheckDuration(new DurationObs(500, 1000), "T"), "状态结束得比公式早");
        AssertOnly(CheckDuration(new DurationObs(2000, 1000), "T"), "状态结束得比公式晚");
        AssertGreen(CheckDuration(new DurationObs(1010, 1001), "T"));                                // 期望 1001:量到 1010 是合法的第一个步边界
    }

    [Theory]
    [InlineData(300, 1000, 710, 1000, 1010L)]          // 倍率 1、收枪速度 1000:300 + 710
    [InlineData(300, 500, 710, 1000, 1310L)]           // 倍率 0.5:300 动画毫秒走 600 墙钟毫秒
    [InlineData(300, 2000, 710, 1000, 860L)]           // 倍率 2:150
    [InlineData(300, 1000, 710, 500, 1720L)]           // 收枪速度 500:710 × 1000 ÷ 500 = 1420
    [InlineData(300, 1000, 710, 2000, 655L)]           // 收枪速度 2000:355
    [InlineData(300, 0, 710, 0, 1010L)]                // 千分不为正:都按 1000
    [InlineData(300, -1, 710, -1, 1010L)]
    [InlineData(300, 1000, -7, 1000, 300L)]            // 恢复值为负:按 0
    [InlineData(300, 1000, 0, 1000, 300L)]
    [InlineData(300, 1000, 7, 3000, 302L)]             // 7 × 1000 ÷ 3000 = 2.33,整数除法截断
    [InlineData(300, 1000, 8, 3000, 302L)]             // 2.67 也截断成 2(不是四舍五入)
    [InlineData(300, 989, 720, 1000, 1023L)]           // 倍率 0.989:300 ÷ 0.989 = 303.3,折墙钟时向下取整成 303(再加 720)
    [InlineData(0, 1000, 710, 1000, 710L)]             // 从第 0 帧起
    [InlineData(300, 1000, 710, 1, 710300L)]           // 收枪速度 1:710 × 1000
    [InlineData(300, 1, 710, 1000, 300710L)]           // 挥击速度千分为 1:"为正"的最小值,倍率 0.001,300 动画毫秒走 300000 墙钟毫秒
    [InlineData(5000, 500, 0, 1000, 10000L)]           // 对象帧靠后:倍率 0.5 把 5000 折成 10000(千分换算的除数是 1000,不是别的数,只有帧开头大一点才分得出来)
    [InlineData(3000, 989, 0, 1000, 3033L)]            // 3000 ÷ 0.989 = 3033.4,向下取整
    [InlineData(10000, 2000, 0, 1000, 5000L)]          // 倍率 2:一半
    [InlineData(300, 1000, 1000, 0, 1300L)]            // 收枪速度千分不为正按 1000:恢复值取大一点才分得出 1000 与相邻的数(按 999 算会多出 1)
    [InlineData(300, 1000, 1000, -5, 1300L)]
    public void TheHoldFormulaIsComputedIndependentlyAndMatchesTheHandWorkedValues(int frameStartAnimMs, int swingPermille, int value, int reloadPermille, long expected)
    {
        Assert.Equal(expected, ExpectedHoldMs(frameStartAnimMs, swingPermille, value, reloadPermille));
    }

    [Fact]
    public void TheHoldFormulaDoesNotOverflowForAHugeRecoveryValue()
    {
        Assert.Equal(300L + int.MaxValue, ExpectedHoldMs(300, 1000, int.MaxValue, 1000));
    }

    // ------------------------------------------------------------------ 开枪链里的取消:允许一侧

    private static CancelObs GoodAllowed => new CancelObs(new RefusalObs(SkillCastResult.Cast, true, 100, 70, 0.0, 10000.0, 10),
        GroundShotStep.Burst, GroundShotStep.None, false, GroundShotStep.Swing1);

    private const int AllowedCost = 30;

    [Fact]
    public void AGoodCancelIsGreenAtEveryStepOfTheChain()
    {
        foreach (GroundShotStep step in ChainSteps)
        {
            AssertGreen(CheckCancelAllowed(GoodAllowed with { Step = step }, AllowedCost, "T"));
        }
    }

    [Theory]
    [InlineData(SkillCastResult.Busy)]
    [InlineData(SkillCastResult.Cooldown)]
    [InlineData(SkillCastResult.NoMp)]
    [InlineData(SkillCastResult.NotBound)]
    [InlineData((SkillCastResult)(-1))]        // 同上:未知结果也红
    public void AMemberKeyThatWasRefusedInTheChainIsRed(SkillCastResult result)
    {
        AssertOnly(CheckCancelAllowed(GoodAllowed with { Press = GoodAllowed.Press with { Result = result } }, AllowedCost, "T"), "链里按成员技能键没有放出来(结果是 " + result + ")");
    }

    [Fact]
    public void ACancelThatDidNotEnterTheSkillMotionIsRed()
    {
        AssertOnly(CheckCancelAllowed(GoodAllowed with { Press = GoodAllowed.Press with { InSkill = false } }, AllowedCost, "T"), "放出之后主角没有进技能动作");
    }

    [Fact]
    public void TheChainMustBeVoidedAfterACancelOnBothConditions()
    {
        AssertOnly(CheckCancelAllowed(GoodAllowed with { ChainActive = true }, AllowedCost, "T"), "开枪链没有作废");
        AssertOnly(CheckCancelAllowed(GoodAllowed with { StepAfter = GroundShotStep.Burst }, AllowedCost, "T"), "开枪链没有作废");
        AssertOnly(CheckCancelAllowed(GoodAllowed with { StepAfter = GroundShotStep.Swing1 }, AllowedCost, "T"), "开枪链没有作废");
        AssertOnly(CheckCancelAllowed(GoodAllowed with { ChainActive = true, StepAfter = GroundShotStep.Reload }, AllowedCost, "T"), "开枪链没有作废");
        AssertOnly(CheckCancelAllowed(GoodAllowed with { StepAfter = (GroundShotStep)(-2) }, AllowedCost, "T"), "开枪链没有作废");   // 比 None 还小的未知步号也不算"没有步":只有 None 一个值算
    }

    [Fact]
    public void ACancelMustSpendTheManaExactlyOnceFromBothSides()
    {
        AssertOnly(CheckCancelAllowed(GoodAllowed with { Press = GoodAllowed.Press with { MpAfter = 71 } }, AllowedCost, "T"), "耗蓝扣少了");
        AssertOnly(CheckCancelAllowed(GoodAllowed with { Press = GoodAllowed.Press with { MpAfter = 69 } }, AllowedCost, "T"), "耗蓝扣多了");
        AssertOnly(CheckCancelAllowed(GoodAllowed with { Press = GoodAllowed.Press with { MpAfter = 100 } }, AllowedCost, "T"), "耗蓝扣少了");
        AssertOnly(CheckCancelAllowed(GoodAllowed with { Press = GoodAllowed.Press with { MpAfter = 40 } }, AllowedCost, "T"), "耗蓝扣多了");
    }

    [Fact]
    public void TheCooldownMustHaveStartedAfterACancel()
    {
        AssertOnly(CheckCancelAllowed(GoodAllowed with { Press = GoodAllowed.Press with { CooldownAfter = 0.0 } }, AllowedCost, "T"), "冷却没有启动");
        AssertOnly(CheckCancelAllowed(GoodAllowed with { Press = GoodAllowed.Press with { CooldownBefore = 5.0, CooldownAfter = 5.0 } }, AllowedCost, "T"), "冷却没有启动");
        AssertOnly(CheckCancelAllowed(GoodAllowed with { Press = GoodAllowed.Press with { CooldownBefore = 5.0, CooldownAfter = 1.0 } }, AllowedCost, "T"), "冷却没有启动");
        AssertGreen(CheckCancelAllowed(GoodAllowed with { Press = GoodAllowed.Press with { CooldownBefore = 0.0, CooldownAfter = 1.0 } }, AllowedCost, "T"));
    }

    [Fact]
    public void AfterTheSkillEndsTheChainMustRestartFromTheFirstStepNotFromElsewhere()
    {
        AssertOnly(CheckCancelAllowed(GoodAllowed with { RestartStep = GroundShotStep.None }, AllowedCost, "T"), "没有从第 1 步重新起手");     // 没有重新起手
        AssertOnly(CheckCancelAllowed(GoodAllowed with { RestartStep = GroundShotStep.Burst }, AllowedCost, "T"), "没有从第 1 步重新起手");    // 从中间接上
        AssertOnly(CheckCancelAllowed(GoodAllowed with { RestartStep = GroundShotStep.Swing2 }, AllowedCost, "T"), "没有从第 1 步重新起手");
        AssertOnly(CheckCancelAllowed(GoodAllowed with { RestartStep = GroundShotStep.Reload }, AllowedCost, "T"), "没有从第 1 步重新起手");
    }

    // ------------------------------------------------------------------ 开枪链里的取消:拒绝一侧

    private static CancelObs GoodDenied => new CancelObs(new RefusalObs(SkillCastResult.Busy, false, 100, 100, 5000.0, 4990.0, 10),
        GroundShotStep.Burst, GroundShotStep.Burst, true, GroundShotStep.None);

    [Fact]
    public void AGoodDenialIsGreenWhetherTheChainStayedOnTheStepOrMovedOn()
    {
        AssertGreen(CheckCancelDenied(GoodDenied, SkillCastResult.Busy, "T"));
        AssertGreen(CheckCancelDenied(GoodDenied with { StepAfter = GroundShotStep.Swing2 }, SkillCastResult.Busy, "T"));
        AssertGreen(CheckCancelDenied(GoodDenied with { StepAfter = GroundShotStep.Reload }, SkillCastResult.Busy, "T"));
        foreach (GroundShotStep step in ChainSteps)
        {
            AssertGreen(CheckCancelDenied(GoodDenied with { Step = step, StepAfter = step }, SkillCastResult.Busy, "T"));
        }
    }

    [Fact]
    public void ADenialThatBrokeTheChainIsRed()
    {
        AssertOnly(CheckCancelDenied(GoodDenied with { ChainActive = false }, SkillCastResult.Busy, "T"), "开枪链却断了");
    }

    [Fact]
    public void ADenialThatMovedTheChainBackwardsIsRedAndStayingOrAdvancingIsNot()
    {
        AssertOnly(CheckCancelDenied(GoodDenied with { StepAfter = GroundShotStep.Swing1 }, SkillCastResult.Busy, "T"), "开枪链却倒退了");
        AssertOnly(CheckCancelDenied(GoodDenied with { StepAfter = GroundShotStep.None }, SkillCastResult.Busy, "T"), "开枪链却倒退了");
        AssertOnly(CheckCancelDenied(GoodDenied with { Step = GroundShotStep.Reload, StepAfter = GroundShotStep.Finisher }, SkillCastResult.Busy, "T"), "开枪链却倒退了");
    }

    [Fact]
    public void ADenialSharesTheRefusalRulesAndDemandsTheHeroStaysOutOfTheSkill()
    {
        AssertOnly(CheckCancelDenied(GoodDenied with { Press = GoodDenied.Press with { InSkill = true } }, SkillCastResult.Busy, "T"), "却进了技能动作");
        AssertOnly(CheckCancelDenied(GoodDenied with { Press = GoodDenied.Press with { MpAfter = 99 } }, SkillCastResult.Busy, "T"), "还扣了魔法值");
        AssertOnly(CheckCancelDenied(GoodDenied with { Press = GoodDenied.Press with { CooldownAfter = 9000.0 } }, SkillCastResult.Busy, "T"), "冷却被动过");
        AssertOnly(CheckCancelDenied(GoodDenied with { Press = GoodDenied.Press with { Result = SkillCastResult.Cast } }, SkillCastResult.Busy, "T"), "被挡住时的结果不是 Busy(是 Cast)");
        // 期望的结果类别传得进去:同一份样本按"冷却"检就红、按"忙"检就绿
        AssertOnly(CheckCancelDenied(GoodDenied, SkillCastResult.Cooldown, "T"), "被挡住时的结果不是 Cooldown(是 Busy)");
        AssertOnly(CheckCancelDenied(GoodDenied, SkillCastResult.NoMp, "T"), "被挡住时的结果不是 NoMp(是 Busy)");
    }

    // ------------------------------------------------------------------ 小函数与常量

    [Theory]
    [InlineData("S58", 1, true)]
    [InlineData("S33", 0, false)]
    [InlineData("S30", 0, false)]
    [InlineData("S21", 0, false)]
    [InlineData("s58", 0, false)]
    [InlineData("", 0, false)]
    public void OnlyTheObjectSkillExpectsAnObjectAndHasAHoldRule(string label, int objects, bool hold)
    {
        Assert.Equal(objects, ExpectedObjects(label));
        Assert.Equal(hold, HasHoldRule(label));
    }

    [Fact]
    public void TheExpectedHeightFollowsTheJobAndMaleAndFemaleAreNotSwapped()
    {
        Assert.Equal(GunnerAttackRules.S58HeightMale, ExpectedHeight(JobCombatProfile.GunnerJob));
        Assert.Equal(GunnerAttackRules.S58HeightFemale, ExpectedHeight(JobCombatProfile.FemaleGunnerJob));
        Assert.NotEqual(ExpectedHeight(JobCombatProfile.GunnerJob), ExpectedHeight(JobCombatProfile.FemaleGunnerJob));
        Assert.Equal(GunnerAttackRules.S58HeightMale, ExpectedHeight(JobCombatProfile.FemaleGunnerJob + 1));       // 只有女枪手那一个职业号取女高,更大的职业号不是(不是"从女枪手起往上都算")
    }

    [Fact]
    public void TheSetsTheCheckCoversAreTheDocumentedOnes()
    {
        Assert.Equal(new[] { "S58", "S33", "S30" }, MemberLabels);                       // M5a 的三个成员:special 检查借它当"其他技能键",M5b-1 加 S31 时不动
        Assert.Equal(new[] { "S58", "S33", "S30", "S31" }, RegisteredLabels);            // 本命令自己的成员表:多一个 S31(字面集合,删一项或多一项都红)
        Assert.Equal(new[] { "S21", "S04" }, OutsiderLabels);
        Assert.Equal(new[] { GroundShotStep.Swing1, GroundShotStep.Burst, GroundShotStep.Swing2, GroundShotStep.Finisher, GroundShotStep.Reload }, ChainSteps);
        Assert.True(DefaultHitGaps.Zip(DefaultHitGaps.Skip(1), (a, b) => a < b).All(x => x), "命中候选距离应从近到远");
        Assert.True(DefaultHitGaps.All(g => g > 0 && g < FarDistance), "候选距离都在范围之外的距离以内");
    }

    [Fact]
    public void TheJobFilterSelectsOneGunnerJobOrBothAndNothingForAnythingElse()
    {
        Assert.Equal(new[] { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob }, SelectedJobs(-1));
        Assert.Equal(new[] { JobCombatProfile.GunnerJob }, SelectedJobs(JobCombatProfile.GunnerJob));
        Assert.Equal(new[] { JobCombatProfile.FemaleGunnerJob }, SelectedJobs(JobCombatProfile.FemaleGunnerJob));
        Assert.Empty(SelectedJobs(0));
        Assert.Empty(SelectedJobs(3));
    }

    // ------------------------------------------------------------------ 机械扫描补上的边界与"失败即关"样例

    [Fact]
    public void ANegativeCounterOfTheScopeProbeIsNeverTakenForZero()
    {
        // 计数只会是 0 或正数,可是判据要的是"恰为 0":带负号的值也不能当通过
        AssertOnly(Registration(FullRegistration(), new ScopeProbe(-1, 0, 0)), "被别的职业或不带职业的查询查到了 -1 次");
        AssertOnly(Registration(FullRegistration(), new ScopeProbe(0, -1, 0)), "被自己的职业查不到 -1 次");
        AssertOnly(Registration(FullRegistration(), new ScopeProbe(0, 0, -1)), "首职业的查询与不带职业的查询结果不一致 -1 次");
    }

    [Fact]
    public void ACooldownThatNeverStartedIsRedEvenForAOneMillisecondCooldownAndANegativeRemainderIsNotAStart()
    {
        AssertOnly(CheckCast(GoodCast with { CooldownAfterCast = 0.0, CooldownMs = 1 }, "T"), "冷却没有启动");     // 登记 1 毫秒也得启动:"没有冷却"只指登记值不为正
        AssertFails(CheckCast(GoodCast with { CooldownAfterCast = -1.0 }, "T"), "冷却没有启动");                // 剩余为负不是"启动了"
        AssertFails(CheckCast(GoodCast with { CooldownAfterCast = -10000.0 }, "T"), "冷却没有启动");
    }

    [Fact]
    public void TheCreationWindowIncludesTheFloatingPointToleranceExactlyAtBothEdges()
    {
        // 下沿:帧开头比创建那一步晚正好一个容差(浮点上恰好相等):算够了,含等号
        double lowEdge = 350 + TimingEpsilonMs;
        Assert.Equal(350.0, lowEdge - TimingEpsilonMs);                                                   // 自检:这里构造出来的就是精确的边界
        AssertGreen(Objects(GoodObject with { CreateMs = 350 }, start: lowEdge));

        // 上沿:创建时刻比帧开头晚正好一步加一个容差(浮点上恰好相等):算不晚,含等号
        const int createMs = 20;
        double highEdge = createMs - (CreationWindowMs + TimingEpsilonMs);
        Assert.Equal(CreationWindowMs + TimingEpsilonMs, createMs - highEdge);                            // 自检
        AssertGreen(Objects(GoodObject with { CreateMs = createMs }, start: highEdge));
    }

    [Fact]
    public void ANegativeHitCountIsNeverTakenForSilenceOrForAHit()
    {
        AssertOnly(CheckHits(GoodHits with { Behind = new[] { -1 } }, "T"), "身后的怪被打到了");
        AssertOnly(CheckHits(GoodHits with { Far = new[] { -1 } }, "T"), "范围之外的怪被打到了");
        AssertOnly(CheckHits(GoodHits with { Front = new[] { -1, 0 } }, "T"), "一次都没被打到");
    }
}
