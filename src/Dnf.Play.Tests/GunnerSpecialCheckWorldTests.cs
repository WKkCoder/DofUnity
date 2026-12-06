using System.Text.RegularExpressions;
using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render;
using static Dnf.Cli.Analysis.GunnerSpecialCheck;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check special</c> 的采样器加判据,在测试的合成世界里整条跑通(<see cref="GunnerSpecialCheck.CheckWorld"/>):
/// 同一套采样代码(命令行里用本机数据造会话)这里用 <see cref="AttackRig"/> 的合成世界造会话,期望值全部手算(见 <see cref="SpecialShotData"/> 的底稿)。
/// 三件事:(1)合成世界里两个职业整套核对 0 失败(采样器没有造出假的失败,也没有绕开判据);(2)往会话里塞一个故意做错的改动,对应那一组判据必须红、别的组不受牵连
/// (采样器真的把错误带到了判据面前,不是只在纯函数层面对称);(3)输出里只有匿名号与"通过 / 失败",没有数字。
/// </summary>
public sealed class GunnerSpecialCheckWorldTests : IDisposable
{
    private static readonly string[] Others = { "S58", "S33", "S30", "S21" };

    private readonly List<AttackRig> _rigs = new();

    public void Dispose()
    {
        foreach (AttackRig rig in _rigs)
        {
            rig.Dispose();
        }
    }

    private static IReadOnlyDictionary<string, int> Ids()
    {
        return new Dictionary<string, int>
        {
            ["S46"] = SpecialShotData.S46Id,
            ["S47"] = SpecialShotData.S47Id,
            ["S48"] = SpecialShotData.S48Id,
            ["S49"] = SpecialShotData.S49Id,
            ["S58"] = AttackSkillData.S58Id,
            ["S33"] = AttackSkillData.S33Id,
            ["S30"] = AttackSkillData.S30Id,
            ["S21"] = AttackSkillData.S21Id,
        };
    }

    /// <summary>合成世界:请求里的技能按顺序进快捷格(S21 学 1 级,其余 2 级);怪物按出生点(300)加偏移摆在朝右的一侧;范围之外取 260(x = 560)。</summary>
    private SpecialWorld World(int job, Action<AttackRig> tweak = null, GunShotSpec spec = null, int gun = 0)
    {
        IReadOnlyDictionary<string, int> ids = Ids();
        return new SpecialWorld
        {
            Job = job,
            Name = "合成 " + job,
            Ids = ids,
            FarDx = 260,
            Make = request =>
            {
                int[] xs = request.MonsterDx.Select(dx => (int)AttackRig.StartX + dx).ToArray();
                (int, int)[] learn = request.Learn.Select(l => (ids[l], l == "S21" ? 1 : 2)).ToArray();
                AttackRig rig = AttackRig.Create(job, gun, xs, vitals: request.Vitals, spec: spec ?? GunShotSpec.WithSpecialShots, sync: SpecialShotData.Sync(learn));
                _rigs.Add(rig);
                tweak?.Invoke(rig);
                return rig.S;
            },
        };
    }

    private static HeroSkillSlot Slot(AttackRig rig, string label)
    {
        return rig.S.Skills.SlotOfSkill(Ids()[label]);
    }

    private static (GunnerShoot.Tally Tally, List<string> Lines) Run(SpecialWorld world)
    {
        var tally = new GunnerShoot.Tally();
        var lines = new List<string>();
        CheckWorld(world, tally, lines.Add);
        return (tally, lines);
    }

    /// <summary>某一行(以 <paramref name="prefix"/> 开头)里有没有"<paramref name="group"/> 失败"。</summary>
    private static bool Red(IEnumerable<string> lines, string prefix, string group)
    {
        string line = Assert.Single(lines, l => l.TrimStart().StartsWith(prefix, StringComparison.Ordinal));
        Assert.Contains(group + " ", line);
        return line.Contains(group + " 失败", StringComparison.Ordinal);
    }

    private static readonly string[] Groups = { "放出", "链形状", "时长", "子弹", "取消", "回归" };

    /// <summary>某条技能那一行里,恰好 <paramref name="red"/> 里列出的组是红的,别的组都是绿的。</summary>
    private static void AssertRedGroups(IEnumerable<string> lines, string label, params string[] red)
    {
        foreach (string group in Groups)
        {
            Assert.Equal(red.Contains(group), Red(lines, label + ":", group));
        }
    }

    // ------------------------------------------------------------------ 没有故障:整套通过

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void TheWholeCheckPassesOnTheSyntheticWorld(int job)
    {
        (GunnerShoot.Tally tally, List<string> lines) = Run(World(job));
        Assert.Equal(0, tally.Failures);
        Assert.True(tally.Checks > 150, "判据数太少:" + tally.Checks);
        Assert.Equal(5, lines.Count);                  // 四条技能各一行加取消一行
        Assert.All(lines, l => Assert.DoesNotContain("失败", l));
        Assert.StartsWith("S46:", lines[0].TrimStart());
        Assert.StartsWith("S47:", lines[1].TrimStart());
        Assert.StartsWith("S48:", lines[2].TrimStart());
        Assert.StartsWith("S49:", lines[3].TrimStart());
    }

    // ------------------------------------------------------------------ 故意做错一处:对应那一组红,别的组与另一条技能不受牵连

    private static GunnerSpecialShotSpec Respec(GunnerSpecialShotSpec s, int? rate = null, int? fixedColumn = null, int? factor = null, int? baseIndex = null, bool? endsStanding = null,
        bool keepAlias = true, int? swingAdd = null)
    {
        return new GunnerSpecialShotSpec(s.SkillId, rate ?? s.RateColumn, fixedColumn ?? s.FixedColumn, factor ?? s.SwingFactorColumn, baseIndex ?? s.FinisherBaseStaticIndex,
            endsStanding ?? s.EndsStanding, keepAlias ? s.AliasOfSkillId : 0, s.Unwired.ToArray(), swingAdd ?? s.SwingAddColumn);
    }

    /// <summary>每个会话里(学到了这条技能的)把 <paramref name="label"/> 那一格改一下;没学到的会话不动。</summary>
    private static Action<AttackRig> OnSlot(string label, Action<HeroSkillSlot> change)
    {
        return rig =>
        {
            HeroSkillSlot slot = Slot(rig, label);
            if (slot != null)
            {
                change(slot);
            }
        };
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void AFoldedRateOneOffTheSkillDataColumnMakesTheBulletGroupOfThatSkillRedAndNothingElse(int job)
    {
        (GunnerShoot.Tally tally, List<string> lines) = Run(World(job, OnSlot("S46", s => s.ShotRatePercent += 1)));
        AssertRedGroups(lines, "S46", "子弹");
        AssertRedGroups(lines, "S47");
        AssertRedGroups(lines, "S48");
        AssertRedGroups(lines, "S49");
        Assert.True(tally.Failures >= 1);
        (_, List<string> low) = Run(World(job, OnSlot("S49", s => s.ShotRatePercent -= 1)));
        AssertRedGroups(low, "S46");
        AssertRedGroups(low, "S47");
        AssertRedGroups(low, "S48");
        AssertRedGroups(low, "S49", "子弹");
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void AFoldedFixedPartOneOffTheSkillDataColumnMakesTheBulletGroupRedOnBothSides(int job)
    {
        (_, List<string> high) = Run(World(job, OnSlot("S49", s => s.ShotFixed += 1)));
        AssertRedGroups(high, "S49", "子弹");
        AssertRedGroups(high, "S46");
        AssertRedGroups(high, "S47");
        AssertRedGroups(high, "S48");
        (_, List<string> low) = Run(World(job, OnSlot("S49", s => s.ShotFixed -= 1)));
        AssertRedGroups(low, "S49", "子弹");
        AssertRedGroups(low, "S46");
        AssertRedGroups(low, "S47");
        AssertRedGroups(low, "S48");
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void ASpecWithoutADamageColumnMeansNoOverrideAndMakesTheBulletGroupRed(int job)
    {
        (_, List<string> lines) = Run(World(job, OnSlot("S46", s => s.Shot = Respec(s.Shot, rate: -1, fixedColumn: -1))));
        AssertRedGroups(lines, "S46", "子弹");
        AssertRedGroups(lines, "S47");
        AssertRedGroups(lines, "S48");
        AssertRedGroups(lines, "S49");
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void AReloadingSkillThatEndsStandingLosesItsReloadStepAndTheReloadProbeAndNothingElseGoesRed(int job)
    {
        (_, List<string> lines) = Run(World(job, OnSlot("S46", s => s.Shot = Respec(s.Shot, endsStanding: true))));
        AssertRedGroups(lines, "S46", "链形状", "取消");        // 取消那一组要探测换弹步,链里没有这一步,探测摆不出
        AssertRedGroups(lines, "S47");
        AssertRedGroups(lines, "S48");
        AssertRedGroups(lines, "S49");
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void AStandingEndSkillThatReloadsGrowsAnExtraStepAndOnlyTheShapeGroupGoesRed(int job)
    {
        (_, List<string> lines) = Run(World(job, OnSlot("S49", s => s.Shot = Respec(s.Shot, endsStanding: false))));
        AssertRedGroups(lines, "S49", "链形状");
        AssertRedGroups(lines, "S46");
        AssertRedGroups(lines, "S47");
        AssertRedGroups(lines, "S48");
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void ASwingFactorTakenFromTheWrongColumnMakesTheShapeGroupRedAndNothingElse(int job)
    {
        (_, List<string> lines) = Run(World(job, OnSlot("S46", s => s.Shot = Respec(s.Shot, factor: 0))));         // 列 0 是伤害百分比,不是挥击因子
        AssertRedGroups(lines, "S46", "链形状");
        AssertRedGroups(lines, "S47");
        AssertRedGroups(lines, "S48");
        AssertRedGroups(lines, "S49");
        (_, List<string> none) = Run(World(job, OnSlot("S46", s => s.Shot = Respec(s.Shot, factor: -1))));          // 没有因子列:因子恒为 1.0,而数据里有因子
        AssertRedGroups(none, "S46", "链形状");
        AssertRedGroups(none, "S47");
        AssertRedGroups(none, "S48");
        AssertRedGroups(none, "S49");
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void AFinisherTailBaseThatIsNotTheSkillsOwnMakesTheDurationGroupRedAndNothingElse(int job)
    {
        (_, List<string> lines) = Run(World(job, OnSlot("S49", s => s.Shot = Respec(s.Shot, baseIndex: -1))));        // 退回普通链的尾量
        AssertRedGroups(lines, "S49", "时长");
        AssertRedGroups(lines, "S46");
        AssertRedGroups(lines, "S47");
        AssertRedGroups(lines, "S48");
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void ACancelGateThatRefusesMembersMakesTheCancelGroupRedAndTheSummaryClauseSaysSo(int job)
    {
        (_, List<string> lines) = Run(World(job, rig => rig.Hero.ShotCancelGate = _ => false));
        AssertRedGroups(lines, "S46", "取消");
        AssertRedGroups(lines, "S47", "取消");            // S47 在普通链里放不出(闸门全关),加速链里的特殊射击也放不出
        AssertRedGroups(lines, "S48");                    // 条件类本来就该在链里被挡:闸门全关它的取消那一组仍是绿的
        AssertRedGroups(lines, "S49", "取消");
        string summary = lines[^1];
        Assert.Contains("放得出、特殊链起来 失败", summary);
        Assert.Contains("被挡 通过", summary);
        Assert.Contains("成员被冷却或蓝量挡住时链继续 通过", summary);
        Assert.Contains("特殊链每一步按别的键被挡 通过", summary);
        Assert.Contains("按 S47 放得出、加速的普通链起来 失败", summary);
        Assert.Contains("加速链每一步按别的键照普通链办 失败", summary);
    }

    [Fact]
    public void AGateThatLetsEverythingThroughStillKeepsTheSpecialChainClosedBecauseTheGateIsNotAskedInsideIt()
    {
        // 闸门全开:普通链里成员照常放得出;特殊链里闸门根本不被问,别的键仍然被挡(链继续)
        (GunnerShoot.Tally tally, List<string> lines) = Run(World(JobCombatProfile.GunnerJob, rig => rig.Hero.ShotCancelGate = _ => true));
        string summary = lines[^1];
        Assert.Contains("放得出、特殊链起来 通过", summary);
        Assert.Contains("特殊链每一步按别的键被挡 通过", summary);
        Assert.DoesNotContain("特殊链每一步按别的键被挡 失败", summary);
        Assert.True(tally.Checks > 150);
        // 闸门全开时条件类也被放进了普通链:S48 在链里不再是忙,它那一行的取消组红,而无条件的两条仍是绿的
        AssertRedGroups(lines, "S46");
        AssertRedGroups(lines, "S47", "取消");            // 加速链也问闸门:条件类的 S48 被放进来了,而期望是忙
        AssertRedGroups(lines, "S48", "取消");
        AssertRedGroups(lines, "S49");
        Assert.Contains("被挡 失败", summary);
        Assert.Contains("按 S47 放得出、加速的普通链起来 通过", summary);
        Assert.Contains("加速链每一步按别的键照普通链办 失败", summary);
    }

    // ------------------------------------------------------------------ 别名技能(S48)的专门故障

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void AnAliasWhoseMpSourceIsItselfCostsItsOwnNothingAndOnlyItsOwnGroupsGoRed(int job)
    {
        // 别名的"魔法值来源"指回自己:耗蓝成了自己的 0(数据里没有这一项),而检查按 S46 那一槽自己的耗蓝给期望值;同时挥击因子也改取自己的列(自己没有因子列)
        (_, List<string> lines) = Run(World(job, OnSlot("S48", s => s.MpSourceSlot = s)));
        Assert.True(Red(lines, "S48:", "放出"));
        Assert.True(Red(lines, "S48:", "链形状"));
        AssertRedGroups(lines, "S46");
        AssertRedGroups(lines, "S47");
        AssertRedGroups(lines, "S49");
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void AnAliasThatLostItsAliasMarkerCastsWithoutItsSourceAndOnlyTheCastGroupGoesRed(int job)
    {
        // 规格丢了别名号:S46 没学会时按 S48 的键不再是"没绑定",而是照放(耗自己的 0),"放出"那一组里的"没学会"样本红
        (_, List<string> lines) = Run(World(job, OnSlot("S48", s => s.Shot = Respec(s.Shot, keepAlias: false))));
        AssertRedGroups(lines, "S46");
        AssertRedGroups(lines, "S47");
        AssertRedGroups(lines, "S48", "放出");
        AssertRedGroups(lines, "S49");
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void AnAliasWithoutItsOwnRateColumnIsRedOnTheBulletGroupOnly(int job)
    {
        (_, List<string> lines) = Run(World(job, OnSlot("S48", s => s.Shot = Respec(s.Shot, rate: -1))));
        AssertRedGroups(lines, "S46");
        AssertRedGroups(lines, "S47");
        AssertRedGroups(lines, "S48", "子弹");
        AssertRedGroups(lines, "S49");
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, 0)]
    [InlineData(JobCombatProfile.GunnerJob, -1)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 0)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, -1)]
    public void AnAliasWhoseSwingFactorColumnIsWrongOrMissingIsRedOnTheShapeGroupOnly(int job, int column)
    {
        (_, List<string> lines) = Run(World(job, OnSlot("S48", s => s.Shot = Respec(s.Shot, factor: column))));       // 列 0 是伤害百分比;-1 没有因子列
        AssertRedGroups(lines, "S46");
        AssertRedGroups(lines, "S47");
        AssertRedGroups(lines, "S48", "链形状");
        AssertRedGroups(lines, "S49");
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void ARegisteredCancelClassThatDoesNotMatchTheExpectedOneIsSeenInTheNormalChainOnBothSides(int job)
    {
        // 条件类被登记成无条件:S48 在普通链里放得出来了,它的取消组红(期望是忙)
        (_, List<string> up) = Run(World(job, OnSlot("S48", s => s.ShotCancel = GunnerShotCancelClass.Unconditional)));
        AssertRedGroups(up, "S46");
        AssertRedGroups(up, "S47", "取消");               // 加速链也问闸门:被放进来的 S48 在加速链里该是忙
        AssertRedGroups(up, "S48", "取消");
        AssertRedGroups(up, "S49");
        Assert.Contains("被挡 失败", up[^1]);
        // 无条件被登记成条件类:S46 在普通链里被挡了,它的取消组红(期望放得出),别的不受牵连
        (_, List<string> down) = Run(World(job, OnSlot("S46", s => s.ShotCancel = GunnerShotCancelClass.ConditionalOnObject)));
        AssertRedGroups(down, "S46", "取消");
        AssertRedGroups(down, "S47", "取消");             // 加速链里按 S46 的键本该放得出
        AssertRedGroups(down, "S48");
        AssertRedGroups(down, "S49");
        Assert.Contains("放得出、特殊链起来 失败", down[^1]);
    }

    // ------------------------------------------------------------------ 冷却比链短的技能(S47):冷却内的样本只取冷却还没过的链步

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void ASkillWhoseCooldownIsOverBeforeTheChainEndsKeepsTheEarlyCoolingSamplesAndTheWholeCheckStaysGreen(int job)
    {
        // S47 冷却 600 毫秒:放出之后普通链的第 1 步(挥击 1)在 0.3 秒之内,冷却还没过;换弹步在一秒多以后,冷却早过了,按它自己的键又放得出来(重新起一轮加速链)——这是本机数据里真实出现的形状
        GunShotSpec spec = GunShotSpec.WithSpecialShotsAndBoostCooldown(600);
        (GunnerShoot.Tally tally, List<string> lines) = Run(World(job, null, spec));
        Assert.Equal(0, tally.Failures);
        Assert.All(lines, l => Assert.DoesNotContain("失败", l));
        SpecialWorld world = World(job, null, spec);
        (SpecialCancelObs early, int earlyElapsed, int cooldownMs) = SampleCooling(world, "S47", GroundShotStep.Swing1);
        Assert.Equal(600, cooldownMs);
        Assert.True(CoolingStillRunning(cooldownMs, earlyElapsed), "挥击 1 步该还在冷却内,过去 " + earlyElapsed + " 毫秒");
        Assert.Equal(SkillCastResult.Cooldown, early.Press.Result);
        (SpecialCancelObs late, int lateElapsed, _) = SampleCooling(world, "S47", GroundShotStep.Reload);
        Assert.False(CoolingStillRunning(cooldownMs, lateElapsed), "换弹步该已经过了冷却,过去 " + lateElapsed + " 毫秒");
        Assert.Equal(SkillCastResult.Cast, late.Press.Result);      // 冷却过了,按自己的键放得出来(不是被挡)
        Assert.Equal(GroundShotStep.Swing1, late.StepAfter);        // 重新起一轮从挥击 1 起手的加速链
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void ASkillWhoseCooldownIsOverBeforeAnyChainStepCanBeSampledFailsOnlyTheCoverageCriterionOfItsCancelGroup(int job)
    {
        // 冷却 100 毫秒:放出之后一步的间隔里还没过(加速链里第 1 步按自己的键仍是冷却内的样本),但普通链五步都在 0.3 秒之后,没有一步取得到冷却内的样本:
        // "冷却内取消"那一组记一项失败(没有任何样本的核对不能算通过),别的组都是绿的
        GunShotSpec spec = GunShotSpec.WithSpecialShotsAndBoostCooldown(100);
        (GunnerShoot.Tally tally, List<string> lines) = Run(World(job, null, spec));
        AssertRedGroups(lines, "S46");
        AssertRedGroups(lines, "S47", "取消");
        AssertRedGroups(lines, "S48");
        AssertRedGroups(lines, "S49");
        Assert.Equal(1, tally.Failures);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void ASkillWhoseCooldownIsOverBeforeEvenTheFirstBoostedStepFailsTheCoverageCriteriaOfBothCoolingGroups(int job)
    {
        // 冷却 20 毫秒(恰为两步的余量):加速链第 1 步按自己的键时剩 20 毫秒,也不算还没过,于是"冷却内取消"与"加速链里按自己的键"两组都没有样本,各记一项失败;
        // 这么短的冷却连放出之后紧接着再按都挡不住,"放出"那一组也红(别的技能不受牵连)。覆盖判据本身的单点失败见上一条(冷却 100 毫秒)
        GunShotSpec spec = GunShotSpec.WithSpecialShotsAndBoostCooldown(20);
        (GunnerShoot.Tally tally, List<string> lines) = Run(World(job, null, spec));
        AssertRedGroups(lines, "S46");
        AssertRedGroups(lines, "S47", "放出", "取消");
        AssertRedGroups(lines, "S48");
        AssertRedGroups(lines, "S49");
        string summary = lines[^1];
        Assert.Contains("成员被冷却或蓝量挡住时链继续 失败", summary);
        Assert.Contains("加速链每一步按别的键照普通链办 失败", summary);       // 只有"按自己的键没有样本"这一项能让这一句红
        Assert.Contains("按 S47 放得出、加速的普通链起来 通过", summary);
        Assert.True(tally.Failures >= 3, "失败项太少:" + tally.Failures);
    }

    // ------------------------------------------------------------------ 挥击变速(S47)的专门故障

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, 1)]
    [InlineData(JobCombatProfile.GunnerJob, 2)]
    [InlineData(JobCombatProfile.GunnerJob, 9)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 1)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 2)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 9)]
    public void AWrongOrMissingSwingAddColumnMakesTheDurationGroupOfS47RedAndNothingElse(int job, int column)
    {
        // 列 1、2 是没人读的填充(值 7 与 8),列 9 超出了表宽(读到 0):加项都对不上数据里第 0 列的值,两个挥击步的时长比例红
        (_, List<string> lines) = Run(World(job, OnSlot("S47", s => s.Shot = Respec(s.Shot, swingAdd: column))));
        AssertRedGroups(lines, "S46");
        AssertRedGroups(lines, "S47", "时长");
        AssertRedGroups(lines, "S48");
        AssertRedGroups(lines, "S49");
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void AnS47RegisteredAsAConditionalCancelIsBlockedInTheOrdinaryChainAndOnlyItsCancelGroupGoesRed(int job)
    {
        (_, List<string> lines) = Run(World(job, OnSlot("S47", s => s.ShotCancel = GunnerShotCancelClass.ConditionalOnObject)));
        AssertRedGroups(lines, "S46");
        AssertRedGroups(lines, "S47", "取消");
        AssertRedGroups(lines, "S48");
        AssertRedGroups(lines, "S49");
        string summary = lines[^1];
        Assert.Contains("按 S47 放得出、加速的普通链起来 失败", summary);
        Assert.Contains("放得出、特殊链起来 通过", summary);
        Assert.Contains("加速链每一步按别的键照普通链办 通过", summary);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void AnS47ThatLostItsBoostMarkerBecomesAPlainSpecialShotAndTheGroupsOfThatKindGoRed(int job)
    {
        // 规格丢了"挥击速度加项列":S47 按"没有任何列的特殊射击"处理,起的是特殊链(从挥击 2 起手)而不是加速的普通链:放出(链的种类不对)、链形状、时长、取消都红
        (_, List<string> lines) = Run(World(job, OnSlot("S47", s => s.Shot = new GunnerSpecialShotSpec(s.Shot.SkillId, -1, -1, -1, -1, false, 0, s.Shot.Unwired.ToArray()))));
        Assert.True(Red(lines, "S47:", "放出"));
        Assert.True(Red(lines, "S47:", "链形状"));
        Assert.True(Red(lines, "S47:", "时长"));
        Assert.True(Red(lines, "S47:", "取消"));
        AssertRedGroups(lines, "S46");
        AssertRedGroups(lines, "S48");
        AssertRedGroups(lines, "S49");
    }

    // ------------------------------------------------------------------ 会话造不出或抛异常:每一组记一项失败,异常不逃出

    [Fact]
    public void EveryGroupRecordsExactlyOneFailureWhenItsSampleCannotBeBuiltAndNothingThrows()
    {
        SpecialWorld world = World(JobCombatProfile.GunnerJob);
        world.Make = _ => null;
        (GunnerShoot.Tally tally, List<string> lines) = Run(world);
        // 四条技能各八组(放出、链形状、时长、子弹、取消三组、回归)+ 一个非成员 × 五个链步 = 37
        Assert.Equal(37, tally.Failures);
        Assert.Equal(37, tally.Checks);
        Assert.Equal(5, lines.Count);
        Assert.All(lines.Take(4), l => Assert.Equal(6, Regex.Matches(l, "失败").Count));
    }

    [Fact]
    public void ASessionBuilderThatThrowsIsRecordedAsFailuresInsteadOfEscaping()
    {
        SpecialWorld world = World(JobCombatProfile.FemaleGunnerJob);
        world.Make = _ => throw new InvalidOperationException("合成的故障");
        (GunnerShoot.Tally tally, List<string> lines) = Run(world);
        Assert.Equal(37, tally.Failures);
        Assert.Equal(5, lines.Count);
    }

    [Fact]
    public void AWorldWithoutTheSkillIdsChecksNothingForThemAndSaysNothingAboutThem()
    {
        // 技能号表里一个本批的匿名号都没有:没有逐条技能的行(命令里这种缺口由"在登记表或技能目录里找不到"那一项记失败,不在这里)
        SpecialWorld world = World(JobCombatProfile.GunnerJob);
        world.Ids = new Dictionary<string, int>();
        (GunnerShoot.Tally tally, List<string> lines) = Run(world);
        Assert.Equal(0, tally.Failures);
        Assert.Single(lines);
        Assert.StartsWith("    取消:", lines[0]);
    }

    // ------------------------------------------------------------------ 输出

    [Fact]
    public void TheLinesNameOnlyAnonymousLabelsAndPassOrFailWords()
    {
        (_, List<string> lines) = Run(World(JobCombatProfile.GunnerJob));
        Assert.Equal("    S46:放出 通过、链形状 通过、时长 通过、子弹 通过、取消 通过、回归 通过", lines[0]);
        Assert.Equal("    S47:放出 通过、链形状 通过、时长 通过、子弹 通过、取消 通过、回归 通过", lines[1]);
        Assert.Equal("    S48:放出 通过、链形状 通过、时长 通过、子弹 通过、取消 通过、回归 通过", lines[2]);
        Assert.Equal("    S49:放出 通过、链形状 通过、时长 通过、子弹 通过、取消 通过、回归 通过", lines[3]);
        Assert.Equal("    取消:普通链五步按成员 S46 S49 放得出、特殊链起来 通过;按非成员 S21 与条件类 S48 被挡 通过;成员被冷却或蓝量挡住时链继续 通过;特殊链每一步按别的键被挡 通过;"
            + "按 S47 放得出、加速的普通链起来 通过;加速链每一步按别的键照普通链办 通过", lines[4]);
        Assert.All(lines, l => Assert.DoesNotMatch(@"\d", Regex.Replace(l, @"S\d\d", "")));       // 去掉匿名号(S 加两位数)之后一行里没有任何数字:不打印数值、技能号、枪表整数
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, 1)]
    [InlineData(JobCombatProfile.GunnerJob, 2)]
    [InlineData(JobCombatProfile.GunnerJob, 3)]
    [InlineData(JobCombatProfile.GunnerJob, 4)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 1)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 2)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 3)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, 4)]
    public void TheWholeCheckPassesForEveryOtherSyntheticGunWhoseSwingAndReloadSpeedsDiffer(int job, int gun)
    {
        (GunnerShoot.Tally tally, List<string> lines) = Run(World(job, gun: gun));
        Assert.Equal(0, tally.Failures);
        Assert.All(lines, l => Assert.DoesNotContain("失败", l));
    }
}
