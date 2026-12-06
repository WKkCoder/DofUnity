using Dnf.Cli.Analysis;
using Dnf.Game;
using static Dnf.Cli.Analysis.GunnerStatusCheck;
using static Dnf.Play.Tests.GunnerStatusJobKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 MS-1-F2 K 条(MS-1 验收留下的检查命令判据缝隙;只补测试与抽出可注入的缝,产品行为不变),全是合成数据:
/// C043 二级的怪物已有"更低的状态等级"可取、C055 载荷里持续恰为 1 毫秒仍算为正、C057 剩余毫秒与预期恰差一个容差仍算相等、
/// C058 未接线清单只数本职业登记的 S05 与 S33、C017 清空记录与死亡记录里每一位读的是各自那只怪物、C032 技能同步包每个要放的技能一行、C033 取样会话的圆形散布关掉。
/// 每条都构造"改坏那一处就会不同"的样例(两侧各一个),不靠"整套判据绿"。
/// </summary>
public sealed class GunnerStatusKGapTests
{
    private static List<string> Reds(List<(bool Ok, string What)> checks) => checks.Where(c => !c.Ok).Select(c => c.What).ToList();

    private static void Green(List<(bool Ok, string What)> checks)
    {
        List<string> reds = Reds(checks);
        Assert.True(reds.Count == 0, "不该红:" + string.Join(" / ", reds));
    }

    private static void RedWith(List<(bool Ok, string What)> checks, string fragment)
    {
        Assert.True(checks.Any(c => !c.Ok && c.What.Contains(fragment)), "应当有一条含\"" + fragment + "\"的判据变红;实际红的:" + string.Join(" / ", Reds(checks)));
    }

    // ------------------------------------------------------------------ C043:二级怪物的降低方向

    [Fact]
    public void ASecondLevelMonsterAlreadyHasALowerStatusLevelToSampleSoThePoolMustContainALoweringSample()
    {
        // 怪物等级恰为 2:状态等级 1 比它低、可取(0 级的槽不算更低),所以没有降低方向的样本就红;一级的怪物才没有可取的"更低"等级(另一条测试钉)
        var levelTwo = new List<LevelTrial>
        {
            new(12, 2, 0.525, true),         // 高 10 级:50% × 1.1 = 55%,0.525 挂上
            new(2, 2, 0.4975, true),         // 相等:不改,0.4975 < 0.5
            new(2, 2, 0.5025, false),
            new(0, 2, 0.4975, false),        // 状态等级 0:对怪物不生效
            new(0, 2, 0.0, false),
        };
        RedWith(CheckLevelDirection(levelTwo, 50.0, "x"), "没有\"状态等级低于怪物\"");
        levelTwo.Add(new LevelTrial(1, 2, 0.4975, false));          // 低 1 级:50% × 0.99 = 49.5%,0.4975 挂不上(不修正是 0.5,挂得上)
        Green(CheckLevelDirection(levelTwo, 50.0, "x"));
    }

    // ------------------------------------------------------------------ C055:载荷持续恰为 1 毫秒

    private static IReadOnlyList<IReadOnlyList<ActiveStatusEntry>> Stages(params ActiveStatusEntry[][] stages) => stages.Select(s => (IReadOnlyList<ActiveStatusEntry>)s).ToList();

    [Fact]
    public void AStatusSlotWhoseDurationIsExactlyOneMillisecondIsStillPositiveButZeroIsNot()
    {
        ActiveStatusEntry one = ActiveStatusEntry.Create(ActiveStatusKind.Stun, 50f, 3, 1);
        ActiveStatusEntry zero = ActiveStatusEntry.Create(ActiveStatusKind.Stun, 50f, 3, 0);
        Green(CheckSlotPayload(Stages(new[] { one }), ActiveStatusKind.Stun, "x"));                // 恰 1 毫秒:是正数,通过("大于 1"的写法会误红)
        RedWith(CheckSlotPayload(Stages(new[] { zero }), ActiveStatusKind.Stun, "x"), "持续不为正");   // 0 毫秒:不是正数
    }

    // ------------------------------------------------------------------ C057:剩余毫秒恰差一个容差

    [Fact]
    public void ARemainingTimeThatDiffersFromTheExpectedByExactlyTheToleranceStillPassesAndMoreDoesNot()
    {
        var obs = new DeathObs(false, false, 0, true, 0.0, 0.0);
        Green(CheckDeath(obs, "x"));
        Green(CheckDeath(obs with { OtherRemainingMs = Epsilon }, "x"));                           // 恰差一个容差:算相等(小于号写法会误红)
        Green(CheckDeath(obs with { OtherRemainingMs = -Epsilon }, "x"));                          // 负方向同理(取绝对值)
        RedWith(CheckDeath(obs with { OtherRemainingMs = 2 * Epsilon }, "x"), "受控剩余时间被改动");   // 超出容差:红
        RedWith(CheckDeath(obs with { OtherRemainingMs = -2 * Epsilon }, "x"), "受控剩余时间被改动");
    }

    // ------------------------------------------------------------------ C058:未接线清单只数本职业

    [Fact]
    public void TheUnwiredListCountsOnlyThisJobsFreezeHoldingAndStunRecipeUnderTheirOwnLabels()
    {
        // 职业 2:S05 的静态位里 1 个非接线项、S33 的登记项里 1 个非接线项;职业 5:S05 的静态位 2 个、S33 的登记项 3 个;
        // 职业 2 还登记了别的匿名号(S06、S34)的非接线项,它们不算
        UnwiredColumn[] stunPlus2 = StunColumns().Append(new UnwiredColumn(false, 9, UnwiredCategory.ObjectParam)).ToArray();
        UnwiredColumn[] stunPlus5 = StunColumns().Append(new UnwiredColumn(false, 7, UnwiredCategory.ReservedColumn)).Append(new UnwiredColumn(false, 8, UnwiredCategory.ReservedColumn))
            .Append(new UnwiredColumn(false, 9, UnwiredCategory.ReservedColumn)).ToArray();
        JobThrowEntry[] throws =
        {
            FreezeEntry(job: 2, unwired: new[] { new UnwiredColumn(true, 5, UnwiredCategory.FloatPower) }),
            FreezeEntry(job: 5, unwired: new[] { new UnwiredColumn(true, 6, UnwiredCategory.HitRate), new UnwiredColumn(true, 7, UnwiredCategory.HitRate) }),
            FreezeEntry(job: 2, label: "S06", unwired: new[] { new UnwiredColumn(true, 8, UnwiredCategory.ShotCap) }),
        };
        JobRecipeEntry[] recipes =
        {
            StunEntry(job: 2, columns: stunPlus2),
            StunEntry(job: 5, columns: stunPlus5),
            StunEntry(job: 2, label: "S34", columns: new[] { new UnwiredColumn(false, 4, UnwiredCategory.ExplosionCap) }),
        };
        Assert.Equal(new[] { UnwiredCategory.FloatPower, UnwiredCategory.ObjectParam }, UnwiredOf(throws, recipes, 2).ToArray());        // 先持有物后配方;接线的六个类别词不算
        Assert.Equal(
            new[] { UnwiredCategory.HitRate, UnwiredCategory.HitRate, UnwiredCategory.ReservedColumn, UnwiredCategory.ReservedColumn, UnwiredCategory.ReservedColumn },
            UnwiredOf(throws, recipes, 5).ToArray());
        Assert.Empty(UnwiredOf(throws, recipes, 9));                                                                                      // 没登记的职业什么也没有
    }

    // ------------------------------------------------------------------ C017:清空记录与死亡记录里每一位读各自的怪物

    private static (RoomCombatTests.Arena Arena, MonsterActor Locked, MonsterActor Dead) LockedAndDead()
    {
        RoomCombatTests.Arena arena = MonsterStatusKit.Arena(new[] { 600, 700 });
        MonsterActor locked = arena.Session.Monsters[0];
        MonsterActor dead = arena.Session.Monsters[1];
        Assert.Equal(ActiveStatusApply.Applied, locked.ApplyStatus(MonsterStatusKit.Entry(ActiveStatusKind.Stun, ActiveStatusFormulas.CertainProbability, 1, 5000), MonsterStatusKit.Table(), 0.0));
        dead.ApplyHit(dead.Hp, false, 0.0, false);
        Assert.True(locked.IsAlive && locked.ControlLocked && locked.Status != null && locked.Status.Active.Count == 1);
        Assert.True(!dead.IsAlive && !dead.ControlLocked && (dead.Status == null || dead.Status.Active.Count == 0));
        return (arena, locked, dead);
    }

    [Fact]
    public void TheClearRecordReadsEachMonstersOwnLockedActiveAndAliveStateInItsOwnField()
    {
        (_, MonsterActor locked, MonsterActor dead) = LockedAndDead();
        // 一只活着受控且集合里有一个状态,另一只已死、不受控、集合空:六位彼此都不同,读错那一只(换位)就会不同
        Assert.Equal(new ClearObs(true, false, 1, 0, true, false), ObserveClear(locked, dead));
        Assert.Equal(new ClearObs(false, true, 0, 1, false, true), ObserveClear(dead, locked));
    }

    [Fact]
    public void TheClearRecordOfASessionReadsItsFirstMonsterAsTheFirstAndItsSecondAsTheSecond()
    {
        (RoomCombatTests.Arena arena, _, _) = LockedAndDead();
        using (arena)
        {
            // 会话里第 0 只活着受控、第 1 只已死不受控:两位读串(都读第 0 只或都读第 1 只)、前后调换,六位里都有不同
            Assert.Equal(new ClearObs(true, false, 1, 0, true, false), ObserveClear(arena.Session.Monsters));
        }
    }

    [Fact]
    public void TheDeathRecordReadsTheDeadOnesThreeBitsAndTheOthersLockedAndRemainingTimeApart()
    {
        (_, MonsterActor locked, MonsterActor dead) = LockedAndDead();
        double lockedRemaining = locked.ControlRemainingMs;
        Assert.True(lockedRemaining > 0.0);
        // "死者"位置放受控的那只、"别的"位置放已死的那只,反过来再放一次:每一位都读到各自该读的怪物;预期剩余毫秒原样带过
        Assert.Equal(new DeathObs(true, true, 1, false, 0.0, 77.0), ObserveDeath(locked, dead, 77.0));
        Assert.Equal(new DeathObs(false, false, 0, true, lockedRemaining, 123.5), ObserveDeath(dead, locked, 123.5));
    }

    // ------------------------------------------------------------------ C032:技能同步包

    [Fact]
    public void TheSkillSyncPacketHasOneRowPerPickWithItsLevelAndItsOwnQuickCellInOrder()
    {
        var picks = new List<GunnerWireCheck.Pick>
        {
            new() { Label = "S33", SkillId = SyncSkillA, Level = 4, Ammo = false },
            new() { Label = "S05", SkillId = SyncSkillB, Level = 6, Ammo = true },
        };
        OnlineSkillSyncData sync = SkillSyncOf(picks);
        Assert.True(sync.HasData);
        Assert.Equal(new[] { (SyncSkillA, 4, 0), (SyncSkillB, 6, 1) }, sync.Learned.Select(r => (r.SkillId, r.Level, r.Slot)).ToArray());     // 一个要放的技能一行:学到的等级、快捷格号 = 下标
        Assert.Equal(new[] { SyncSkillA, SyncSkillB, 0, 0, 0, 0 }, sync.QuickCells.ToArray());                                                  // 快捷格按同一顺序放技能号,其余补空
        Assert.Equal((0, 0), (sync.Sp, sync.Sfp));                                                                                  // 没给技能点
        Assert.All(sync.ExtensionCells, cell => Assert.Equal(0, cell));                                                           // 扩展行全空
        Assert.Empty(SkillSyncOf(new List<GunnerWireCheck.Pick>()).Learned);                                                      // 没有要放的技能就没有行
    }

    // ------------------------------------------------------------------ C033:取样会话的圆形散布关掉

    [Fact]
    public void TheSampleSessionHasItsCircularScatterTurnedOffSoTheRandomSourceIsConstantZero()
    {
        RoomCombatTests.Arena arena = MonsterStatusKit.Arena(new[] { 600 });
        RoomCombatSession session = arena.Session;
        Assert.Null(session.ScatterRandom);                  // 前提:合成会话本来没换散布随机源
        ApplySampleScatter(session);
        Assert.NotNull(session.ScatterRandom);               // 取样会话换成了不散布的源
        Assert.Equal(0, session.ScatterRandom(100));        // 恒为 0:方位角与偏角都是 0,命中只由子弹与怪物的位置决定
        Assert.Equal(0, session.ScatterRandom(7));
    }

    [Fact]
    public void FinishingASampleSessionTurnsItsScatterOffAndHandsTheSameSessionBackWhileANullStaysNull()
    {
        RoomCombatTests.Arena arena = MonsterStatusKit.Arena(new[] { 600 });
        RoomCombatSession session = arena.Session;
        Assert.Null(session.ScatterRandom);                  // 前提:收尾之前没换散布随机源
        RoomCombatSession finished = FinishSampleSession(session);
        Assert.Same(session, finished);                      // 还是同一个会话(不是另造一个、也不是 null)
        Assert.NotNull(session.ScatterRandom);               // 造好之后的收尾把圆形散布关了
        Assert.Equal(0, session.ScatterRandom(100));
        Assert.Null(FinishSampleSession(null));              // 会话造不出(null):原样 null,不抛异常
    }
}
