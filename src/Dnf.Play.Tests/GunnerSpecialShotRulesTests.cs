using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5c-1 的纯规则:挥击因子公式、<see cref="GunnerSpecialShotSpec"/> 与 <see cref="SpecialShotPlan"/> 的构造校验(边界两侧各一例)、
/// <see cref="GroundShotPlan.FinisherEndMsFor"/> 的换算(整数除法、负底数、与普通尾量逐位相同)、未接线类别词的固定数值。全是合成数,不读数据。
/// </summary>
public class GunnerSpecialShotRulesTests
{
    // ------------------------------------------------------------------ 挥击因子 = 1.0 + 列值 × 0.01;不为正(含 NaN、无穷)按 1.0

    [Theory]
    [InlineData(0.0, 1.0)]
    [InlineData(25.0, 1.25)]
    [InlineData(50.0, 1.5)]
    [InlineData(100.0, 2.0)]
    [InlineData(300.0, 4.0)]
    [InlineData(-50.0, 0.5)]
    [InlineData(-100.0, 1.0)]               // 恰好为 0:不为正,按 1.0(不是 0)
    [InlineData(-100.0001, 1.0)]            // 刚过 0 的负侧
    [InlineData(-150.0, 1.0)]
    [InlineData(double.NaN, 1.0)]
    [InlineData(double.PositiveInfinity, 1.0)]
    [InlineData(double.NegativeInfinity, 1.0)]
    public void TheSwingFactorIsOnePlusTheColumnValueTimesOnePercentAndOtherwiseOne(double column, double expected)
    {
        Assert.Equal(expected, GunnerSpecialShotRules.SwingFactor(column));
    }

    [Fact]
    public void TheSwingFactorKeepsATinyPositiveResultJustAboveTheGuardAndOnlyTheGuardCatchesTheRest()
    {
        double justPositive = GunnerSpecialShotRules.SwingFactor(-99.9);                // 1 − 0.999 = 0.001:为正,原样返回
        Assert.InRange(justPositive, 0.0009, 0.0011);
        Assert.NotEqual(1.0, justPositive);
        Assert.Equal(1.0, GunnerSpecialShotRules.SwingFactor(-100.0));                  // 过了界(0)就是 1.0

        double huge = GunnerSpecialShotRules.SwingFactor(1e308);                        // 有限的大正数原样返回(不是 1.0)
        Assert.Equal(1.0 + 1e308 * 0.01, huge);
        Assert.False(double.IsInfinity(huge));
    }

    [Fact]
    public void TheSwingFactorGrowsWithTheColumnValue()
    {
        double previous = 0.0;
        foreach (double v in new[] { -90.0, -50.0, 0.0, 25.0, 50.0, 100.0, 400.0 })
        {
            double f = GunnerSpecialShotRules.SwingFactor(v);
            Assert.True(f > previous);
            previous = f;
        }
    }

    // ------------------------------------------------------------------ 规格的构造校验

    private static GunnerSpecialShotSpec Spec(int skillId = 1, int rate = 0, int fixedColumn = -1, int factor = -1, int baseIndex = -1, bool endsStanding = false, int alias = 0, GunnerSpecialUnwired[] unwired = null)
    {
        return new GunnerSpecialShotSpec(skillId, rate, fixedColumn, factor, baseIndex, endsStanding, alias, unwired);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(int.MaxValue, true)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(int.MinValue, false)]
    public void ASpecNeedsAPositiveSkillId(int skillId, bool ok)
    {
        if (ok)
        {
            Assert.Equal(skillId, Spec(skillId).SkillId);
        }
        else
        {
            Assert.Equal("skillId", Assert.Throws<ArgumentOutOfRangeException>(() => Spec(skillId)).ParamName);
        }
    }

    [Theory]
    [InlineData("rateColumn", -2, false)]
    [InlineData("rateColumn", -1, true)]
    [InlineData("rateColumn", 0, true)]
    [InlineData("fixedColumn", -2, false)]
    [InlineData("fixedColumn", -1, true)]
    [InlineData("fixedColumn", 0, true)]
    [InlineData("swingFactorColumn", -2, false)]
    [InlineData("swingFactorColumn", -1, true)]
    [InlineData("swingFactorColumn", 0, true)]
    [InlineData("finisherBaseStaticIndex", -2, false)]
    [InlineData("finisherBaseStaticIndex", -1, true)]
    [InlineData("finisherBaseStaticIndex", 0, true)]
    public void EveryColumnAndIndexMayBeMinusOneOrMoreButNotLess(string parameter, int value, bool ok)
    {
        GunnerSpecialShotSpec Build()
        {
            return parameter switch
            {
                "rateColumn" => Spec(rate: value),
                "fixedColumn" => Spec(fixedColumn: value),
                "swingFactorColumn" => Spec(factor: value),
                _ => Spec(baseIndex: value),
            };
        }
        if (ok)
        {
            Assert.NotNull(Build());
        }
        else
        {
            Assert.Equal(parameter, Assert.Throws<ArgumentOutOfRangeException>(Build).ParamName);
        }
    }

    [Theory]
    [InlineData(9, 0, true)]             // 不是别名
    [InlineData(9, 1, true)]             // 别名别的技能
    [InlineData(9, 8, true)]             // 紧邻自己的下面一个
    [InlineData(9, 10, true)]            // 紧邻自己的上面一个
    [InlineData(9, 9, false)]            // 别名自己
    [InlineData(9, -1, false)]
    [InlineData(1, -1, false)]
    public void AnAliasMustNotBeNegativeOrTheSkillItself(int skillId, int alias, bool ok)
    {
        if (ok)
        {
            GunnerSpecialShotSpec s = Spec(skillId, alias: alias);
            Assert.Equal(alias, s.AliasOfSkillId);
            Assert.Equal(alias != 0, s.IsAlias);
        }
        else
        {
            Assert.Equal("aliasOfSkillId", Assert.Throws<ArgumentOutOfRangeException>(() => Spec(skillId, alias: alias)).ParamName);
        }
    }

    [Fact]
    public void TheUnwiredListMayBeNullOrEmptyAndNeverContainsNone()
    {
        Assert.Empty(Spec(unwired: null).Unwired);
        Assert.Empty(Spec(unwired: new GunnerSpecialUnwired[0]).Unwired);
        Assert.Equal(new[] { GunnerSpecialUnwired.SlotMarker, GunnerSpecialUnwired.ScreenFlash }, Spec(unwired: new[] { GunnerSpecialUnwired.SlotMarker, GunnerSpecialUnwired.ScreenFlash }).Unwired.ToArray());

        Assert.Equal("unwired", Assert.Throws<ArgumentException>(() => Spec(unwired: new[] { GunnerSpecialUnwired.None })).ParamName);
        Assert.Equal("unwired", Assert.Throws<ArgumentException>(() => Spec(unwired: new[] { GunnerSpecialUnwired.StartSound, GunnerSpecialUnwired.None })).ParamName);
        Assert.Equal("unwired", Assert.Throws<ArgumentException>(() => Spec(unwired: new[] { GunnerSpecialUnwired.None, GunnerSpecialUnwired.StartSound })).ParamName);
    }

    [Fact]
    public void TheSpecKeepsItsOwnCopyOfTheUnwiredList()
    {
        var items = new[] { GunnerSpecialUnwired.StartSound, GunnerSpecialUnwired.SlotMarker };
        GunnerSpecialShotSpec s = Spec(unwired: items);
        items[0] = GunnerSpecialUnwired.ScreenFlash;
        Assert.Equal(new[] { GunnerSpecialUnwired.StartSound, GunnerSpecialUnwired.SlotMarker }, s.Unwired.ToArray());
    }

    [Theory]
    [InlineData(-1, -1, false)]
    [InlineData(0, -1, true)]
    [InlineData(-1, 0, true)]
    [InlineData(0, 0, true)]
    [InlineData(3, 2, true)]
    [InlineData(3, -1, true)]               // 只有伤害率列、且列号不是 0:只给一边的规格,列号大于 0 也算有伤害列(不是"列号 == 0 才算")
    [InlineData(-1, 3, true)]               // 只有固定伤害列、列号大于 0:同上,另一侧
    public void TheSpecHasDamageWhenEitherDamageColumnIsGiven(int rate, int fixedColumn, bool hasDamage)
    {
        Assert.Equal(hasDamage, Spec(rate: rate, fixedColumn: fixedColumn).HasDamage);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(7, true)]
    public void TheSpecHasAFinisherBaseWhenTheStaticIndexIsGiven(int index, bool has)
    {
        Assert.Equal(has, Spec(baseIndex: index).HasFinisherBase);
    }

    [Fact]
    public void TheSpecPassesEveryFieldThrough()
    {
        GunnerSpecialShotSpec s = Spec(41, 3, 4, 5, 6, true, 7, new[] { GunnerSpecialUnwired.EffectObjects });
        Assert.Equal((41, 3, 4, 5, 6, true, 7), (s.SkillId, s.RateColumn, s.FixedColumn, s.SwingFactorColumn, s.FinisherBaseStaticIndex, s.EndsStanding, s.AliasOfSkillId));
        Assert.Equal(new[] { GunnerSpecialUnwired.EffectObjects }, s.Unwired.ToArray());
        GunnerSpecialShotSpec t = Spec(41, 3, 4, 5, 6, false, 0);
        Assert.False(t.EndsStanding);
        Assert.False(t.IsAlias);
    }

    [Fact]
    public void TheUnwiredCategoriesHaveFixedNumbers()
    {
        Assert.Equal(0, (int)GunnerSpecialUnwired.None);
        Assert.Equal(1, (int)GunnerSpecialUnwired.ScreenFlash);
        Assert.Equal(2, (int)GunnerSpecialUnwired.EffectObjects);
        Assert.Equal(3, (int)GunnerSpecialUnwired.StartSound);
        Assert.Equal(4, (int)GunnerSpecialUnwired.VariantSound);
        Assert.Equal(5, (int)GunnerSpecialUnwired.SlotMarker);
        Assert.Equal(6, Enum.GetValues<GunnerSpecialUnwired>().Length);
    }

    // ------------------------------------------------------------------ 终结弹步的 tEnd:tB + 底数 × 1000 ÷ 换弹速度千分

    [Theory]
    [InlineData(1000, 100, 200)]             // tB = 100,尾量 = 100 × 1000 ÷ 1000 = 100
    [InlineData(1000, 150, 250)]
    [InlineData(1000, 0, 100)]
    [InlineData(1000, -1, 100)]              // 负底数按 0
    [InlineData(1000, -100000, 100)]
    [InlineData(3000, 100, 133)]             // 100000 ÷ 3000 = 33.3 → 33(向零取整)
    [InlineData(3000, 150, 150)]
    [InlineData(3000, 7, 102)]               // 2.33 → 2
    [InlineData(3000, 10, 103)]              // 3.33 → 3
    [InlineData(3000, 20, 106)]              // 6.67 → 6
    [InlineData(2000, 150, 175)]
    [InlineData(1, 100, 100100)]
    [InlineData(1, int.MaxValue, 2147483647100)]    // 不溢出:按 long 算
    [InlineData(1, int.MinValue, 100)]
    public void TheFinisherEndForABaseIsTheReadyTimePlusTheBaseTimesAThousandOverTheReloadPermille(int reloadPermille, int baseValue, long expected)
    {
        var plan = new GroundShotPlan(5, 40, 60, 1000, reloadPermille);
        Assert.Equal(100L, plan.ReadyMs);
        Assert.Equal(expected, plan.FinisherEndMsFor(baseValue));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(999)]
    [InlineData(1000)]
    [InlineData(1001)]
    [InlineData(3000)]
    [InlineData(65535)]
    public void ABaseOfOneHundredGivesExactlyTheOrdinaryFinisherEndForAnyReloadSpeed(int reloadPermille)
    {
        var plan = new GroundShotPlan(5, 40, 60, 1000, reloadPermille);
        Assert.Equal(plan.FinisherEndMs, plan.FinisherEndMsFor(GroundShotPlan.FinisherTailBaseMs / 1000));
        Assert.Equal(plan.FinisherEndMs, plan.FinisherEndMsFor(100));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(40, 60, 100)]
    [InlineData(10, 5, 15)]
    [InlineData(200, 0, 200)]
    public void TheReadyTimeThatTheFinisherEndAddsToIsTheDelayPlusTheGap(int delay, int gap, long ready)
    {
        var plan = new GroundShotPlan(5, delay, gap, 1000, 1000);
        Assert.Equal(ready, plan.ReadyMs);
        Assert.Equal(ready + 150, plan.FinisherEndMsFor(150));
        Assert.Equal(ready + 100, plan.FinisherEndMs);                                   // 普通尾量(换弹速度 1.0)100 毫秒
    }

    // ------------------------------------------------------------------ 特殊射击方案

    [Theory]
    [InlineData(1, true)]
    [InlineData(77, true)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    public void APlanNeedsAPositiveSkillId(int skillId, bool ok)
    {
        if (ok)
        {
            Assert.Equal(skillId, new SpecialShotPlan(skillId, 1.0, null, false).SkillId);
        }
        else
        {
            Assert.Equal("skillId", Assert.Throws<ArgumentOutOfRangeException>(() => new SpecialShotPlan(skillId, 1.0, null, false)).ParamName);
        }
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(0, true)]
    [InlineData(150, true)]
    [InlineData(-1, false)]
    [InlineData(int.MinValue, false)]
    public void APlansFinisherBaseMustNotBeNegative(int? baseValue, bool ok)
    {
        if (ok)
        {
            Assert.Equal(baseValue, new SpecialShotPlan(5, 1.0, baseValue, false).FinisherBase);
        }
        else
        {
            Assert.Equal("finisherBase", Assert.Throws<ArgumentOutOfRangeException>(() => new SpecialShotPlan(5, 1.0, baseValue, false)).ParamName);
        }
    }

    [Theory]
    [InlineData(1.0, 1.0)]
    [InlineData(0.5, 0.5)]
    [InlineData(1.25, 1.25)]
    [InlineData(3.5, 3.5)]
    [InlineData(1e-300, 1e-300)]             // 正的有限数原样
    [InlineData(0.0, 1.0)]
    [InlineData(-1.0, 1.0)]
    [InlineData(-1e-300, 1.0)]
    [InlineData(double.NaN, 1.0)]
    [InlineData(double.PositiveInfinity, 1.0)]
    [InlineData(double.NegativeInfinity, 1.0)]
    public void APlanKeepsAPositiveFiniteSwingFactorAndOtherwiseUsesOne(double factor, double expected)
    {
        Assert.Equal(expected, new SpecialShotPlan(5, factor, null, false).SwingFactor);
    }

    [Fact]
    public void APlanPassesItsFlagsThroughAndTheStartFrameIsTwo()
    {
        var a = new SpecialShotPlan(5, 1.5, 150, true);
        Assert.Equal((5, 1.5, 150, true), (a.SkillId, a.SwingFactor, a.FinisherBase, a.EndsStanding));
        var b = new SpecialShotPlan(6, 2.0, null, false);
        Assert.Equal((6, 2.0, false), (b.SkillId, b.SwingFactor, b.EndsStanding));
        Assert.Null(b.FinisherBase);
        Assert.Equal(2, SpecialShotPlan.StartFrame);
    }
}
