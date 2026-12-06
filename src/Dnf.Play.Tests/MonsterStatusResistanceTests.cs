using Dnf.Data;
using Dnf.Game;
using Dnf.Game.Tests;
using Dnf.Render;
using Dnf.Render.Tests;
using Dnf.Script;
using static Dnf.Play.Tests.MonsterStatusKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 MS-1-F2 R2(N-14 静态读码):怪物对异常状态的抗性是数据驱动的(.mob 的 <c>[&lt;种类&gt; resistance]</c>,百分数:100 免疫、大于 100 更强、小于 0 易感),
/// 没有"首领是否抵抗"的布尔门;掷骰里 <c>几率' = 几率 × (100 − 抗性) / 100</c> 放在等级差修正之后、掷骰之前,必中哨兵(1000)不折。
/// 落点:Game 层 <see cref="ActiveStatusFormulas.ResistedChance"/> 与 <see cref="ActiveStatusSet.Apply"/> 的可选参数;Play 层 <see cref="MonsterStatusRules.ResistanceIndex"/>、
/// <see cref="MonsterActor.SetStatusResistance"/>、<see cref="MonsterActor.ApplyStatus"/>、<see cref="RoomMonsterBuilder.Build"/>。
/// <list type="number">
/// <item>纯函数:种类 → 抗性下标的 19 项字面表(逐项钉死,并与 <see cref="MonsterDef.StatusResistanceTags"/> 的顺序互相印证)、<see cref="ActiveStatusFormulas.ResistedChance"/> 的手算表。</item>
/// <item><see cref="ActiveStatusSet.Apply"/>:不传抗性(或传 0)与改动之前逐位相同(主角一侧的调用不变);抗性折在等级差修正之后(用带绝对比率项的合成表,
/// 先乘抗性再修正会得到另一个阈值);必中不折;百分之百(100f)不是必中、会被抗性折。</item>
/// <item>怪物一侧:<see cref="MonsterActor.SetStatusResistance"/> 的边界;种类只吃自己那一项(冰冻只看下标 1、眩晕只看下标 3,整张种类 × 下标的网格);首领与普通怪物同等对待;
/// 等级不大于 0 的槽仍不生效。</item>
/// <item>造怪:<see cref="RoomMonsterBuilder.Build"/> 把怪物数值里的 17 项抗性(随等级插值、加基础表那一列)原样装给怪物。</item>
/// </list>
/// 状态表、几率、等级与 .mob 数据全是合成的;所有断言的期望值都是手算的字面量(没有一处调用被测的映射或公式来算期望)。
/// </summary>
public sealed class MonsterStatusResistanceTests
{
    private static readonly ActiveStatusTable Tab = Table();

    /// <summary>手写的种类 → 抗性下标表(枚举值 0 到 18 各一项):种类 0 到 11 同号,加速 12、祝福 13、元素 14 没有抗性项,混乱 15 → 14、束缚 16 → 15、防具破坏 17 → 16,"没有" 18 → 无。</summary>
    private static readonly int[] ExpectedIndex = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, -1, -1, -1, 14, 15, 16, -1 };

    private static MonsterActor Monster(RoomCombatTests.Arena arena) => arena.Session.Monsters[0];

    private static int[] Only(int index, int percent, int fill = 0)
    {
        var all = new int[MonsterDifficultyTable.StatusCount];
        Array.Fill(all, fill);
        all[index] = percent;
        return all;
    }

    // ------------------------------------------------------------------ 纯函数:种类 → 抗性下标

    [Fact]
    public void TheKindToResistanceIndexTableIsThePinnedNineteenEntryLiteral()
    {
        var actual = new int[19];
        for (int kind = 0; kind < 19; kind++)
        {
            actual[kind] = MonsterStatusRules.ResistanceIndex((ActiveStatusKind)kind);
        }
        Assert.Equal(ExpectedIndex, actual);                                               // 整张表一次对齐:少一项、错一项都会露出来
        Assert.Equal(19, ExpectedIndex.Length);
    }

    [Theory]
    [InlineData(19)]
    [InlineData(20)]
    [InlineData(100)]
    [InlineData(255)]
    public void KindsBeyondTheEnumHaveNoResistanceIndex(int value)
    {
        Assert.Equal(-1, MonsterStatusRules.ResistanceIndex((ActiveStatusKind)value));    // 枚举之外的值落到"没有抗性项",不抛、不当成 0 到 11
    }

    [Theory]
    [InlineData(ActiveStatusKind.Slow, "[slow resistance]")]
    [InlineData(ActiveStatusKind.Freeze, "[freeze resistance]")]
    [InlineData(ActiveStatusKind.Poison, "[poison resistance]")]
    [InlineData(ActiveStatusKind.Stun, "[stun resistance]")]
    [InlineData(ActiveStatusKind.Curse, "[curse resistance]")]
    [InlineData(ActiveStatusKind.Blind, "[blind resistance]")]
    [InlineData(ActiveStatusKind.Lightning, "[lightning resistance]")]
    [InlineData(ActiveStatusKind.Stone, "[stone resistance]")]
    [InlineData(ActiveStatusKind.Sleep, "[sleep resistance]")]
    [InlineData(ActiveStatusKind.Burn, "[burn resistance]")]
    [InlineData(ActiveStatusKind.WeaponBreak, "[weapon break resistance]")]
    [InlineData(ActiveStatusKind.Bleeding, "[bleeding resistance]")]
    [InlineData(ActiveStatusKind.Confuse, "[confuse resistance]")]
    [InlineData(ActiveStatusKind.Hold, "[hold resistance]")]
    [InlineData(ActiveStatusKind.ArmorBreak, "[armor break resistance]")]
    public void EachKindsIndexPointsAtTheResistanceTagOfTheSameName(ActiveStatusKind kind, string tag)
    {
        // 与 .mob 的标签顺序互相印证:这个种类的下标取到的标签就是同名的抗性标签(下标 12、13 是穿刺、硬直,没有对应的状态种类,混乱、束缚、防具破坏要跳过它们)
        Assert.Equal(tag, MonsterDef.StatusResistanceTags[MonsterStatusRules.ResistanceIndex(kind)]);
    }

    [Theory]
    [InlineData(ActiveStatusKind.Haste)]
    [InlineData(ActiveStatusKind.Bless)]
    [InlineData(ActiveStatusKind.Element)]
    [InlineData(ActiveStatusKind.None)]
    public void KindsWithoutAResistanceItemMapToMinusOne(ActiveStatusKind kind)
    {
        Assert.Equal(-1, MonsterStatusRules.ResistanceIndex(kind));
    }

    [Fact]
    public void TheMonsterHasSeventeenResistanceItemsAndTheTagTableAgrees()
    {
        Assert.Equal(17, MonsterDifficultyTable.StatusCount);
        Assert.Equal(17, MonsterDef.StatusResistanceTags.Length);
        Assert.Equal("[piercing resistance]", MonsterDef.StatusResistanceTags[12]);       // 下标 12、13 与状态种类无关
        Assert.Equal("[stuck resistance]", MonsterDef.StatusResistanceTags[13]);
    }

    // ------------------------------------------------------------------ 纯函数:ResistedChance

    /// <summary>手算表:几率取 1、0.5、0.25(二进制精确),抗性取 0、25、50、75、100、−50、−100、150(100 − 抗性 再 ÷ 100 都是二进制精确的),所以结果逐位相等。</summary>
    [Theory]
    [InlineData(1.0, 0f, 1.0)]                // 没有抗性:原样
    [InlineData(1.0, 50f, 0.5)]               // 一半
    [InlineData(1.0, 100f, 0.0)]              // 免疫:恒不中
    [InlineData(0.5, 0f, 0.5)]
    [InlineData(0.5, 25f, 0.375)]
    [InlineData(0.5, 50f, 0.25)]
    [InlineData(0.5, 75f, 0.125)]
    [InlineData(0.5, 100f, 0.0)]
    [InlineData(0.5, -50f, 0.75)]             // 抗性为负(易感):几率变大
    [InlineData(0.5, -100f, 1.0)]
    [InlineData(1.0, -50f, 1.5)]              // 折出来可以超过 1:掷骰恒中
    [InlineData(0.5, 150f, 0.0)]              // 抗性大于 100:原始值为负,夹到 0
    [InlineData(1.0, 200f, 0.0)]
    [InlineData(0.25, 50f, 0.125)]
    [InlineData(0.0, 50f, 0.0)]               // 几率 0:仍是 0
    [InlineData(0.0, -50f, 0.0)]
    public void ResistedChanceIsChanceTimesOneHundredMinusResistanceOverOneHundredFlooredAtZero(double chance, float resistance, double expected)
    {
        Assert.Equal(expected, ActiveStatusFormulas.ResistedChance(chance, resistance));
    }

    [Fact]
    public void ResistedChanceKeepsFractionalResistanceAndNeverReturnsANegativeZeroOrANegative()
    {
        Assert.Equal(0.4 * 0.9, ActiveStatusFormulas.ResistedChance(0.4, 10f), 12);       // 10 的抗性:× 0.9(0.4 不是二进制精确数,只比到 12 位)
        Assert.Equal(0.3 * 0.995, ActiveStatusFormulas.ResistedChance(0.3, 0.5f), 12);   // 抗性可以是小数
        Assert.True(ActiveStatusFormulas.ResistedChance(0.5, 100f) >= 0.0);
        Assert.False(double.IsNegative(ActiveStatusFormulas.ResistedChance(0.5, 100f)));  // 100 的抗性折出 +0,不是 −0
        Assert.Equal(0.0, ActiveStatusFormulas.ResistedChance(0.7, 1000f));
    }

    // ------------------------------------------------------------------ ActiveStatusSet.Apply:不传抗性与改动之前逐位相同

    /// <summary>两张表:一张等级差比率与绝对比率都是 0(合成表缺省),一张三个比率都不为 0(几率、持续、绝对量都会被等级差改)。</summary>
    private static readonly ActiveStatusTable[] Tables = { Table(), Table(levelRateForProb: 100f, levelRateForPower: 50f, levelAbsoluteRate: 20f) };

    [Fact]
    public void PassingNoResistanceOrZeroIsBitIdenticalToTheThreeArgumentCallOnTheHeroSide()
    {
        var kinds = new[] { ActiveStatusKind.Freeze, ActiveStatusKind.Stun, ActiveStatusKind.Slow, ActiveStatusKind.Poison, ActiveStatusKind.Bleeding, ActiveStatusKind.Haste, ActiveStatusKind.Confuse };
        var chances = new[] { 0f, 7.5f, 50f, 100f, ActiveStatusFormulas.CertainProbability, -30f };
        var levels = new[] { 0, 1, 5 };
        var victims = new[] { 0, 1, 3, 9 };
        var durations = new[] { 0, 300 };
        var rolls = new[] { 0.0, 0.1, 0.3, 0.5, 0.75, 0.999999 };
        int compared = 0;
        foreach (ActiveStatusTable table in Tables)
        {
            foreach (ActiveStatusKind kind in kinds)
            {
                foreach (float chance in chances)
                {
                    foreach (int level in levels)
                    {
                        foreach (int victim in victims)
                        {
                            foreach (int duration in durations)
                            {
                                foreach (double roll in rolls)
                                {
                                    ActiveStatusEntry entry = ActiveStatusEntry.Create(kind, chance, level, duration, 40, 10);
                                    var omitted = new ActiveStatusSet(table);
                                    var zero = new ActiveStatusSet(table);
                                    ActiveStatusApply a = omitted.Apply(entry, victim, roll);
                                    ActiveStatusApply b = zero.Apply(entry, victim, roll, 0f);
                                    string where = kind + " 几率 " + chance + " 等级 " + level + " 受害者 " + victim + " 持续 " + duration + " 掷骰 " + roll;
                                    Assert.True(a == b, "结果不同:" + where);
                                    Assert.True(omitted.Count == zero.Count && omitted.AppliedCount == zero.AppliedCount && omitted.MissedCount == zero.MissedCount, "计数不同:" + where);
                                    for (int i = 0; i < omitted.Count; i++)
                                    {
                                        ActiveStatusInstance x = omitted.Active[i], y = zero.Active[i];
                                        Assert.True(x.Kind == y.Kind && x.Level == y.Level && x.DurationMs == y.DurationMs && x.IntervalMs == y.IntervalMs && x.TickCount == y.TickCount
                                            && x.TickDamage == y.TickDamage && x.Extra.SequenceEqual(y.Extra), "实例不同:" + where);
                                    }
                                    compared++;
                                }
                            }
                        }
                    }
                }
            }
        }
        Assert.Equal(2 * 7 * 6 * 3 * 4 * 2 * 6, compared);                                   // 网格没有被悄悄缩小
    }

    [Fact]
    public void ACertainSlotAndAHundredPercentSlotAreDifferentUnderResistance()
    {
        // 必中(1000)不折:抗性 100、150、−50 都照样中,掷出多大都中
        foreach (float resistance in new[] { 100f, 150f, 50f, -50f, 1000f })
        {
            var set = new ActiveStatusSet(Tab);
            Assert.Equal(ActiveStatusApply.Applied, set.Apply(Entry(ActiveStatusKind.Stun), 1, 0.999999, resistance));
        }
        // 100f 只是 100 个百分点、不是哨兵:抗性 50 → 一半(0.4 中、0.6 不中);抗性 100 → 恒不中(连 0.0 也不中);抗性 −50 → 超过 1,恒中
        Assert.Equal(ActiveStatusApply.Applied, new ActiveStatusSet(Tab).Apply(Entry(ActiveStatusKind.Stun, 100f), 1, 0.4, 50f));
        Assert.Equal(ActiveStatusApply.Missed, new ActiveStatusSet(Tab).Apply(Entry(ActiveStatusKind.Stun, 100f), 1, 0.6, 50f));
        Assert.Equal(ActiveStatusApply.Missed, new ActiveStatusSet(Tab).Apply(Entry(ActiveStatusKind.Stun, 100f), 1, 0.0, 100f));
        Assert.Equal(ActiveStatusApply.Applied, new ActiveStatusSet(Tab).Apply(Entry(ActiveStatusKind.Stun, 100f), 1, 0.999999, -50f));
        // 对照:不给抗性时 100f 恒中
        Assert.Equal(ActiveStatusApply.Applied, new ActiveStatusSet(Tab).Apply(Entry(ActiveStatusKind.Stun, 100f), 1, 0.999999));
    }

    [Theory]
    [InlineData(0.499999, 0f, ActiveStatusApply.Applied)]     // 对照:没有抗性时阈值是 50%,0.499999 中
    [InlineData(0.249999, 50f, ActiveStatusApply.Applied)]    // 50% × (100 − 50) / 100 = 25%:0.25 以下中
    [InlineData(0.24, 50f, ActiveStatusApply.Applied)]
    [InlineData(0.26, 50f, ActiveStatusApply.Missed)]
    [InlineData(0.499999, 50f, ActiveStatusApply.Missed)]     // 同一个掷骰,抗性 50 把阈值压到 0.25,不中
    [InlineData(0.0, 100f, ActiveStatusApply.Missed)]         // 抗性 100:连 0.0 也不中(阈值 0,要严格小于)
    [InlineData(0.0, 150f, ActiveStatusApply.Missed)]         // 抗性大于 100:折到 0,同样不中
    [InlineData(0.74, -50f, ActiveStatusApply.Applied)]       // 50% × 1.5 = 75%
    [InlineData(0.76, -50f, ActiveStatusApply.Missed)]
    [InlineData(0.999999, -100f, ActiveStatusApply.Applied)]  // 50% × 2 = 100%
    [InlineData(0.494, 1f, ActiveStatusApply.Applied)]        // 抗性 1(最小的正整数抗性)也折:50% × 0.99 = 49.5%,0.494 中
    [InlineData(0.499, 1f, ActiveStatusApply.Missed)]         // 同一个掷骰没有抗性时中(阈值 50%),抗性 1 就不中:折算的闸不是只对"别的"抗性值开
    [InlineData(0.504, -1f, ActiveStatusApply.Applied)]       // 抗性 −1(最小的负整数抗性)也折:50% × 1.01 = 50.5%,0.504 中(没有抗性时 0.504 不中)
    [InlineData(0.506, -1f, ActiveStatusApply.Missed)]
    public void TheResistanceMovesTheThresholdOfANonCertainSlot(double roll, float resistance, ActiveStatusApply expected)
    {
        Assert.Equal(expected, new ActiveStatusSet(Tab).Apply(Entry(ActiveStatusKind.Stun, 50f), 1, roll, resistance));
    }

    [Fact]
    public void AResistedMissCountsAsAMissAndLeavesNothingOnTheVictim()
    {
        var set = new ActiveStatusSet(Tab);
        Assert.Equal(ActiveStatusApply.Missed, set.Apply(Entry(ActiveStatusKind.Stun, 50f), 1, 0.1, 100f));
        Assert.Equal((0, 0, 1), (set.Count, set.AppliedCount, set.MissedCount));            // 没挂上、掷了没中记一次
    }

    // ------------------------------------------------------------------ 抗性折在等级差修正之后

    /// <summary>
    /// 合成表:几率的等级差比率 100(→ 1.0)、绝对比率 1000(→ 10.0)。状态等级 5、受害者(怪物)等级 1、几率 50:
    /// 等级差修正 = (1 + 4 × 1.0 × 0.01) × 50 + 4 × 10 = 52 + 40 = 92(%);再乘抗性 50 → 46%。
    /// 若把抗性先乘进几率(25),修正成 (1.04) × 25 + 40 = 66%——阈值不同,0.5 这个掷骰两种顺序的结果相反。
    /// </summary>
    private static readonly ActiveStatusTable AbsoluteTable = Table(levelRateForProb: 100f, levelAbsoluteRate: 1000f);

    [Theory]
    [InlineData(0.40, 50f, ActiveStatusApply.Applied)]       // 46% 以下:中
    [InlineData(0.45, 50f, ActiveStatusApply.Applied)]
    [InlineData(0.47, 50f, ActiveStatusApply.Missed)]        // 46% 以上:不中
    [InlineData(0.50, 50f, ActiveStatusApply.Missed)]        // 先乘抗性再修正会得 66%,0.5 就中了——这里必须不中
    [InlineData(0.50, 0f, ActiveStatusApply.Applied)]        // 对照:没有抗性时阈值是 92%,0.5 中
    [InlineData(0.91, 0f, ActiveStatusApply.Applied)]
    [InlineData(0.93, 0f, ActiveStatusApply.Missed)]
    [InlineData(0.0, 100f, ActiveStatusApply.Missed)]        // 抗性 100:修正之后乘 0,恒不中
    [InlineData(0.999999, -50f, ActiveStatusApply.Applied)]  // 抗性 −50:92% × 1.5 = 138%,恒中
    public void TheResistanceIsAppliedAfterTheLevelDifferenceCorrection(double roll, float resistance, ActiveStatusApply expected)
    {
        ActiveStatusEntry entry = Entry(ActiveStatusKind.Stun, 50f, level: 5);
        Assert.Equal(expected, new ActiveStatusSet(AbsoluteTable).Apply(entry, 1, roll, resistance));
    }

    [Fact]
    public void ACertainSlotSkipsBothTheLevelDifferenceAndTheResistance()
    {
        ActiveStatusEntry certain = Entry(ActiveStatusKind.Stun, level: 5);                  // 必中:不做等级差、不折抗性
        foreach (float resistance in new[] { 0f, 50f, 100f, -50f })
        {
            Assert.Equal(ActiveStatusApply.Applied, new ActiveStatusSet(AbsoluteTable).Apply(certain, 1, 0.999999, resistance));
        }
    }

    // ------------------------------------------------------------------ 怪物一侧:SetStatusResistance 的边界

    [Fact]
    public void ANewMonsterHasNoStatusResistanceAtAnyIndex()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        for (int i = -3; i < 25; i++)
        {
            Assert.Equal(0, m.StatusResistance(i));                                          // 没装过:全 0;越界也是 0
        }
    }

    [Fact]
    public void SetStatusResistanceKeepsSeventeenItemsAndTreatsMissingOnesAsZeroAndIgnoresExtras()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);

        var full = new int[17];
        for (int i = 0; i < full.Length; i++)
        {
            full[i] = 10 + i;
        }
        m.SetStatusResistance(full);
        for (int i = 0; i < 17; i++)
        {
            Assert.Equal(10 + i, m.StatusResistance(i));                                     // 17 项原样
        }
        Assert.Equal(0, m.StatusResistance(-1));                                             // 下标越界:0
        Assert.Equal(0, m.StatusResistance(17));
        Assert.Equal(0, m.StatusResistance(1000));

        m.SetStatusResistance(new[] { 70, 80 });                                             // 不足 17 项:缺的按 0,前面的原样
        Assert.Equal((70, 80, 0, 0), (m.StatusResistance(0), m.StatusResistance(1), m.StatusResistance(2), m.StatusResistance(16)));

        var extra = new int[20];
        Array.Fill(extra, 33);
        m.SetStatusResistance(extra);                                                        // 多于 17 项:多的忽略
        Assert.Equal(33, m.StatusResistance(16));
        Assert.Equal(0, m.StatusResistance(17));
        Assert.Equal(0, m.StatusResistance(19));
    }

    [Fact]
    public void SetStatusResistanceWithAOneItemListKeepsThatItemAtIndexZeroAndZeroesTheRest()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        m.SetStatusResistance(new[] { 55 });                                                 // 只有一项:不是空表,第 0 项照装,缺的 16 项按 0
        Assert.Equal(55, m.StatusResistance(0));
        Assert.All(Enumerable.Range(1, 16), i => Assert.Equal(0, m.StatusResistance(i)));
        m.SetStatusResistance(new[] { -40 });                                                // 一项且为负(易感):同样原样装下
        Assert.Equal(-40, m.StatusResistance(0));
        Assert.All(Enumerable.Range(1, 16), i => Assert.Equal(0, m.StatusResistance(i)));
        m.SetStatusResistance(Only(5, 80, fill: 30));                                        // 先装满一张,再装一项的表:旧的 17 项被整张换掉
        m.SetStatusResistance(new[] { 12 });
        Assert.Equal(12, m.StatusResistance(0));
        Assert.Equal(0, m.StatusResistance(5));
    }

    [Fact]
    public void SetStatusResistanceWithNullOrEmptyClearsEverythingToZero()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        m.SetStatusResistance(Only(1, 100, fill: 60));
        Assert.Equal(100, m.StatusResistance(1));
        m.SetStatusResistance(null);
        Assert.All(Enumerable.Range(0, 17), i => Assert.Equal(0, m.StatusResistance(i)));    // null:全 0
        m.SetStatusResistance(Only(3, 90, fill: 40));
        Assert.Equal(90, m.StatusResistance(3));
        m.SetStatusResistance(Array.Empty<int>());
        Assert.All(Enumerable.Range(0, 17), i => Assert.Equal(0, m.StatusResistance(i)));    // 空表:全 0
    }

    [Fact]
    public void SetStatusResistanceCopiesTheListSoLaterEditsDoNotReachTheMonster()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        int[] source = Only(1, 50);
        m.SetStatusResistance(source);
        source[1] = 0;                                                                       // 改传进去的表
        source[3] = 100;
        Assert.Equal(50, m.StatusResistance(1));                                             // 怪物那份不变
        Assert.Equal(0, m.StatusResistance(3));
        m.SetStatusResistance(source.ToList());                                              // IReadOnlyList 的另一种实现(List)同样读得进
        Assert.Equal(0, m.StatusResistance(1));
        Assert.Equal(100, m.StatusResistance(3));
    }

    // ------------------------------------------------------------------ 怪物一侧:种类只吃自己那一项

    [Fact]
    public void FreezeOnlyReadsIndexOneAndStunOnlyReadsIndexThree()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        // 冰冻抗性 100、别的全 0:冰冻(50%,掷 0.0 本该中)不中,眩晕照中
        m.SetStatusResistance(Only(1, 100));
        Assert.Equal(ActiveStatusApply.Missed, m.ApplyStatus(Entry(ActiveStatusKind.Freeze, 50f), Tab, 0.0));
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Stun, 50f), Tab, 0.0));
        m.ClearStatus();
        // 眩晕抗性 100、别的全 0:反过来
        m.SetStatusResistance(Only(3, 100));
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Freeze, 50f), Tab, 0.0));
        Assert.Equal(ActiveStatusApply.Missed, m.ApplyStatus(Entry(ActiveStatusKind.Stun, 50f), Tab, 0.0));
        m.ClearStatus();
        // 除了冰冻那一项全是 100:冰冻照中、眩晕不中
        m.SetStatusResistance(Only(1, 0, fill: 100));
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Freeze, 50f), Tab, 0.0));
        Assert.Equal(ActiveStatusApply.Missed, m.ApplyStatus(Entry(ActiveStatusKind.Stun, 50f), Tab, 0.0));
    }

    [Fact]
    public void EveryKindOnlyReadsItsOwnResistanceItemAcrossTheWholeKindByIndexGrid()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        int cells = 0;
        for (int kind = 0; kind < 19; kind++)
        {
            if (kind == (int)ActiveStatusKind.Element || kind == (int)ActiveStatusKind.None)
            {
                continue;                                                                    // 元素与"没有"对怪物本来就 Ignored,另测
            }
            for (int index = 0; index < 17; index++)
            {
                m.ClearStatus();
                m.SetStatusResistance(Only(index, 100));                                    // 只有第 index 项是 100
                // 几率 50%、掷 0.0:没有抗性时一定中;只有"这个种类自己的那一项"是 100 时才不中
                ActiveStatusApply result = m.ApplyStatus(Entry((ActiveStatusKind)kind, 50f), Tab, 0.0);
                ActiveStatusApply expected = ExpectedIndex[kind] == index ? ActiveStatusApply.Missed : ActiveStatusApply.Applied;
                Assert.True(result == expected, "种类 " + (ActiveStatusKind)kind + "(枚举 " + kind + ")读下标 " + index + " 的抗性:期望 " + expected + ",实际 " + result);
                cells++;
            }
        }
        Assert.Equal(17 * 17, cells);                                                        // 17 个有意义的种类 × 17 项抗性,没有格子被跳过
    }

    [Theory]
    [InlineData(ActiveStatusKind.Haste)]
    [InlineData(ActiveStatusKind.Bless)]
    public void KindsWithoutAResistanceItemIgnoreEveryResistance(ActiveStatusKind kind)
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        m.SetStatusResistance(Only(0, 100, fill: 100));                                      // 17 项全是 100(全免疫)
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(kind, 50f), Tab, 0.0));  // 没有抗性项的种类不受影响
    }

    [Theory]
    [InlineData(ActiveStatusKind.Haste, 0.499, ActiveStatusApply.Applied)]   // 没有抗性项的种类抗性读 0、不折:阈值就是槽里的 50%,比它小一点中
    [InlineData(ActiveStatusKind.Haste, 0.501, ActiveStatusApply.Missed)]    // 比它大一点不中(读成 −1 的抗性会把阈值抬到 50.5%、这个掷骰就中了)
    [InlineData(ActiveStatusKind.Bless, 0.499, ActiveStatusApply.Applied)]   // 读成 1 的抗性会把阈值压到 49.5%、0.499 就不中了
    [InlineData(ActiveStatusKind.Bless, 0.501, ActiveStatusApply.Missed)]
    public void AKindWithoutAResistanceItemIsRolledAgainstItsPlainChanceWhateverTheResistanceTableSays(ActiveStatusKind kind, double roll, ActiveStatusApply expected)
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        m.SetStatusResistance(Only(0, 1, fill: 1));                                          // 17 项全是 1:误读到任何一项都会把阈值挪到 49.5%
        Assert.Equal(expected, m.ApplyStatus(Entry(kind, 50f), Tab, roll));
    }

    [Fact]
    public void ACertainSlotLandsOnAMonsterWithFullResistanceAndOnAnyKind()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        m.SetStatusResistance(Only(0, 100, fill: 100));
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Freeze), Tab, 0.999999));   // 必中不折:免疫的怪物也吃
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Stun), Tab, 0.999999));
        Assert.True(m.ControlLocked);
    }

    [Fact]
    public void NegativeResistanceMakesAMonsterEasierToControl()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        m.SetStatusResistance(Only(3, -100));                                                // 眩晕易感:50% × 2 = 100%
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Stun, 50f), Tab, 0.999999));
        m.ClearStatus();
        m.SetStatusResistance(Only(3, -50));                                                 // 50% × 1.5 = 75%
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Stun, 50f), Tab, 0.74));
        m.ClearStatus();
        Assert.Equal(ActiveStatusApply.Missed, m.ApplyStatus(Entry(ActiveStatusKind.Stun, 50f), Tab, 0.76));
    }

    [Fact]
    public void ThePartialResistanceOfAMonsterShiftsTheThresholdProportionally()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        m.SetStatusResistance(Only(1, 80));                                                  // 冰冻抗性 80:几率 × 0.2
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Freeze, 50f), Tab, 0.09));    // 50% × 0.2 = 10%
        m.ClearStatus();
        Assert.Equal(ActiveStatusApply.Missed, m.ApplyStatus(Entry(ActiveStatusKind.Freeze, 50f), Tab, 0.11));
    }

    [Fact]
    public void TheResistanceStaysAfterClearStatusAndAfterTheStatusSetExists()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        m.SetStatusResistance(Only(3, 100));
        Assert.Equal(ActiveStatusApply.Missed, m.ApplyStatus(Entry(ActiveStatusKind.Stun, 50f), Tab, 0.0));
        Assert.NotNull(m.Status);                                                            // 掷了没中,集合已建
        m.ClearStatus();
        Assert.Equal(ActiveStatusApply.Missed, m.ApplyStatus(Entry(ActiveStatusKind.Stun, 50f), Tab, 0.0));    // 清状态不清抗性
        m.SetStatusResistance(null);                                                         // 抗性是怪物自己的属性,集合建好之后再改也立刻生效
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Stun, 50f), Tab, 0.0));
    }

    [Fact]
    public void TheMonstersLevelDifferenceIsAppliedBeforeItsResistanceOnTheMonsterSideToo()
    {
        // 与纯函数那一组同一个手算(阈值 46%),这次走怪物:怪物 1 级、槽状态等级 5
        using var arena = Arena(new[] { 700 }, table: AbsoluteTable);
        MonsterActor m = Monster(arena);
        m.SetStatusResistance(Only(3, 50));
        ActiveStatusEntry entry = Entry(ActiveStatusKind.Stun, 50f, level: 5);
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(entry, AbsoluteTable, 0.45));
        m.ClearStatus();
        Assert.Equal(ActiveStatusApply.Missed, m.ApplyStatus(entry, AbsoluteTable, 0.50));   // 先乘抗性再修正的话这一下会中
    }

    // ------------------------------------------------------------------ 首领

    [Fact]
    public void ABossWithNoResistanceDataIsControlledExactlyLikeAnOrdinaryMonster()
    {
        // 没有"首领是否抵抗"的开关:抗性数据相同(全 0)时首领与普通怪物逐项相同——结果、受控时长、种类
        foreach (ActiveStatusKind kind in new[] { ActiveStatusKind.Freeze, ActiveStatusKind.Stun })
        {
            foreach (double roll in new[] { 0.0, 0.3, 0.499999, 0.5, 0.9 })
            {
                using var ordinary = Arena(new[] { 700 });
                using var boss = Arena(new[] { 700 }, boss: true);
                Assert.True(Monster(boss).IsBoss);
                Assert.False(Monster(ordinary).IsBoss);
                ActiveStatusApply a = Monster(ordinary).ApplyStatus(Entry(kind, 50f, duration: 300), Tab, roll);
                ActiveStatusApply b = Monster(boss).ApplyStatus(Entry(kind, 50f, duration: 300), Tab, roll);
                Assert.True(a == b, "首领与普通怪物结果不同:" + kind + " 掷骰 " + roll);
                Assert.Equal(Monster(ordinary).ControlRemainingMs, Monster(boss).ControlRemainingMs);
                Assert.Equal(Monster(ordinary).ControlKind, Monster(boss).ControlKind);
            }
        }
    }

    [Fact]
    public void ABossResistsExactlyAsMuchAsItsOwnResistanceDataSays()
    {
        using var arena = Arena(new[] { 700 }, boss: true);
        MonsterActor boss = Monster(arena);
        Assert.True(boss.IsBoss);
        boss.SetStatusResistance(Only(3, 100));                                              // 数据驱动:首领的眩晕抗性写 100 才免疫
        Assert.Equal(ActiveStatusApply.Missed, boss.ApplyStatus(Entry(ActiveStatusKind.Stun, 50f), Tab, 0.0));
        Assert.Equal(ActiveStatusApply.Applied, boss.ApplyStatus(Entry(ActiveStatusKind.Freeze, 50f), Tab, 0.0));    // 冰冻那一项是 0:照中
        Assert.Equal(ActiveStatusApply.Applied, boss.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 300), Tab, 0.999999));   // 必中仍中
        Assert.True(boss.ControlLocked);
    }

    [Fact]
    public void ABossIsControlledByACertainSlotWithTheDefaultDuration()
    {
        using var arena = Arena(new[] { 700 }, boss: true);
        MonsterActor boss = Monster(arena);
        // 状态槽没写持续(0):按表里的默认并按怪物折半(1 级眩晕 3000 → 1500),首领与普通怪物同一规则(没有 Boss 门)
        Assert.Equal(ActiveStatusApply.Applied, boss.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 0), Tab, 0.0));
        Assert.Equal(1500.0, boss.ControlRemainingMs);
    }

    // ------------------------------------------------------------------ 其他规则不被抗性改动

    [Fact]
    public void ALevelZeroSlotIsStillIgnoredWithoutCreatingASetWhateverTheResistance()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        m.SetStatusResistance(Only(3, -100));                                                // 再易感也一样:等级 0 的槽先被拒掉
        Assert.Equal(ActiveStatusApply.Ignored, m.ApplyStatus(Entry(ActiveStatusKind.Stun, level: 0), Tab, 0.0));
        Assert.Null(m.Status);
    }

    [Fact]
    public void ElementAndNoneKindsStayIgnoredEvenWithNegativeResistanceEverywhere()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        m.SetStatusResistance(Only(0, -100, fill: -100));
        Assert.Equal(ActiveStatusApply.Ignored, m.ApplyStatus(Entry(ActiveStatusKind.Element, 50f), Tab, 0.0));
        Assert.Equal(ActiveStatusApply.Ignored, m.ApplyStatus(Entry(ActiveStatusKind.None, 50f), Tab, 0.0));
    }

    [Fact]
    public void AControlledMonsterKeepsTheRemainingTimeWhenAResistedSlotMissesAfterwards()
    {
        using var arena = Arena(new[] { 700 });
        MonsterActor m = Monster(arena);
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Stun, duration: 500), Tab, 0.0));
        m.SetStatusResistance(Only(3, 100));                                                 // 之后抗性变成 100:新的槽不中,已经挂上的不受影响
        Assert.Equal(ActiveStatusApply.Missed, m.ApplyStatus(Entry(ActiveStatusKind.Stun, 50f, duration: 900), Tab, 0.0));
        Assert.True(m.ControlLocked);
        Assert.Equal(500.0, m.ControlRemainingMs);
    }

    // ------------------------------------------------------------------ 造怪:RoomMonsterBuilder.Build 装抗性

    private sealed class MiniScriptSource : IScriptSource
    {
        private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);

        public void Put(string path, byte[] bytes) => _files[path] = bytes;

        public bool TryRead(string path, out byte[] data) => _files.TryGetValue(path, out data);
    }

    /// <summary>
    /// 合成的怪物数据:.mob 里 [level] 1 到 11,抗性按等级线性插值(冰冻 20 → 40、眩晕 100 → 0、混乱 10 → 10、防具破坏 7 → 7,别的没写);
    /// 基础表(普通表、首领表)各一行、等级 6,第 24 列(给 16 项抗性加的数)分别是 <paramref name="commonAdd"/> 与 <paramref name="bossAdd"/>,第 13 列(硬直抗性的十分之一)是 0。
    /// </summary>
    private static GameData BuilderData(int mobCode, int commonAdd, int bossAdd)
    {
        var pool = new List<string>();
        var list = new TokenStreamBuilder(pool).Int(mobCode).Str("blob/category.mob");
        var mob = new TokenStreamBuilder(pool)
            .Tag("[waiting motion]").Str("Animation_Blob/Stay.ani")
            .Tag("[move motion]").Str("Animation_Blob/Move.ani")
            .Tag("[damage motion 1]").Str("Animation_Blob/Damage1.ani")
            .Tag("[damage motion 2]").Str("Animation_Blob/Damage2.ani")
            .Tag("[down motion]").Str("Animation_Blob/Down.ani")
            .Tag("[attack motion]").Str("Animation_Blob/Attack1.ani")
            .Tag("[level]").Ints(1, 11)
            .Tag("[freeze resistance]").Ints(20, 40)
            .Tag("[stun resistance]").Ints(100, 0)
            .Tag("[confuse resistance]").Ints(10, 10)
            .Tag("[armor break resistance]").Ints(7, 7);
        TokenStreamBuilder RowFile(int add)
        {
            var t = new TokenStreamBuilder(pool);
            t.Int(6);                                                                         // 第 1 列:这一行的等级
            for (int column = 2; column <= MonsterBaseRow.Columns; column++)
            {
                t.Int(column == MonsterBaseRow.Columns ? add : 0);
            }
            return t;
        }
        var src = new MiniScriptSource();
        src.Put("monster/monster.lst", list.Bytes());
        src.Put("monster/blob/category.mob", mob.Bytes());
        src.Put("monster/commonmonsterbaseparameter.tbl", RowFile(commonAdd).Bytes());
        src.Put("monster/bossmonsterbaseparameter.tbl", RowFile(bossAdd).Bytes());
        src.Put("stringtable.bin", mob.StringTableBytes());
        return new GameData(src);
    }

    /// <summary>
    /// 手算:怪物 6 级(覆盖等级),[level] 1 到 11 → cur = 5、total = 10。冰冻 20 + (40 − 20) × 5 / 10 = 30;眩晕 100 + (0 − 100) × 5 / 10 = 50;混乱 10;防具破坏 7;
    /// 其余没写的是 0。基础表那一列(<c>add</c>)加到除下标 13(硬直)以外的 16 项上。
    /// </summary>
    private static int[] ExpectedResistances(int add)
    {
        var expected = new int[17];
        for (int i = 0; i < 17; i++)
        {
            expected[i] = i == 13 ? 0 : add;
        }
        expected[1] += 30;
        expected[3] += 50;
        expected[14] += 10;
        expected[16] += 7;
        return expected;
    }

    private static MonsterActor Built(DnfAssets assets, RoomCombatTests.Arena arena, GameData data, bool boss)
    {
        var builder = new RoomMonsterBuilder(assets, data, MonsterCatalog.Read(assets), arena.Hero, 1120, 1, 0, null, null);
        var spawn = new RoomMonsterSpawn(AvatarFixture.CategorySeedMobCode, 0, 0, 100, 50, 0, 1, 0, "[fixed]", boss ? "[boss]" : "[normal]");
        MonsterActor m = builder.Build(1, spawn, 6);
        Assert.NotNull(m);
        Assert.Equal(boss, m.IsBoss);
        Assert.Equal(6, m.Level);
        return m;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(-3)]
    public void TheBuilderInstallsAllSeventeenResistancesOfTheComputedStatsOnTheMonster(int add)
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        using var arena = new RoomCombatTests.Arena(Array.Empty<(int, int)>());
        MonsterActor m = Built(assets, arena, BuilderData(AvatarFixture.CategorySeedMobCode, add, 9), boss: false);
        int[] expected = ExpectedResistances(add);
        var actual = new int[17];
        for (int i = 0; i < 17; i++)
        {
            actual[i] = m.StatusResistance(i);
        }
        Assert.Equal(expected, actual);                                                      // 17 项逐项对齐(下标不错位、不漏项、不多加)
        Assert.Equal(0, m.StatusResistance(17));
    }

    [Fact]
    public void ABossIsBuiltWithTheResistancesOfTheBossBaseTableAndNothingElseSpecial()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        using var arena = new RoomCombatTests.Arena(Array.Empty<(int, int)>());
        GameData data = BuilderData(AvatarFixture.CategorySeedMobCode, 5, 9);
        MonsterActor ordinary = Built(assets, arena, data, boss: false);
        MonsterActor boss = Built(assets, arena, data, boss: true);
        Assert.Equal(35, ordinary.StatusResistance(1));                                      // 普通表那一列 5:30 + 5
        Assert.Equal(39, boss.StatusResistance(1));                                          // 首领表那一列 9:30 + 9——只是数据里的数不同
        Assert.Equal(59, boss.StatusResistance(3));
        Assert.Equal(0, boss.StatusResistance(13));
        var actual = new int[17];
        for (int i = 0; i < 17; i++)
        {
            actual[i] = boss.StatusResistance(i);
        }
        Assert.Equal(ExpectedResistances(9), actual);
    }

    [Fact]
    public void ABuiltMonstersResistancesDecideItsStatusesThroughTheWholeApplyPath()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        using var arena = new RoomCombatTests.Arena(Array.Empty<(int, int)>());
        // 基础表那一列给 50:眩晕 50 + 50 = 100(免疫),冰冻 30 + 50 = 80,其余种类 50
        MonsterActor m = Built(assets, arena, BuilderData(AvatarFixture.CategorySeedMobCode, 50, 9), boss: false);
        Assert.Equal(100, m.StatusResistance(3));
        Assert.Equal(80, m.StatusResistance(1));
        Assert.Equal(ActiveStatusApply.Missed, m.ApplyStatus(Entry(ActiveStatusKind.Stun, 100f, duration: 300), Tab, 0.0));        // 免疫:连 0.0 也不中
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Freeze, 100f, duration: 300), Tab, 0.19));  // 100% × 0.2 = 20%
        m.ClearStatus();
        Assert.Equal(ActiveStatusApply.Missed, m.ApplyStatus(Entry(ActiveStatusKind.Freeze, 100f, duration: 300), Tab, 0.21));
    }

    [Fact]
    public void AMonsterBuiltFromDataWithoutResistanceTagsHasNoResistanceAndMatchesTheOldBehavior()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        using var arena = new RoomCombatTests.Arena(Array.Empty<(int, int)>());
        // 对照:数据里没有任何抗性标签、基础表那一列也是 0 → 17 项全 0,与"没有抗性接线"时一样
        var pool = new List<string>();
        var list = new TokenStreamBuilder(pool).Int(AvatarFixture.CategorySeedMobCode).Str("blob/category.mob");
        var mob = new TokenStreamBuilder(pool).Tag("[waiting motion]").Str("Animation_Blob/Stay.ani");
        var src = new MiniScriptSource();
        src.Put("monster/monster.lst", list.Bytes());
        src.Put("monster/blob/category.mob", mob.Bytes());
        src.Put("stringtable.bin", mob.StringTableBytes());
        var builder = new RoomMonsterBuilder(assets, new GameData(src), MonsterCatalog.Read(assets), arena.Hero, 1120, 1, 0, null, null);
        MonsterActor m = builder.Build(1, new RoomMonsterSpawn(AvatarFixture.CategorySeedMobCode, 0, 0, 100, 50, 0, 1, 0, "[fixed]", "[normal]"));
        Assert.NotNull(m);
        Assert.All(Enumerable.Range(0, 17), i => Assert.Equal(0, m.StatusResistance(i)));
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(Entry(ActiveStatusKind.Stun, 50f, duration: 300), Tab, 0.499999));
    }
}
