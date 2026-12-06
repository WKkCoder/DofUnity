using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5c-1 "挥击变速"(S47,研究线 N-8b)的纯规则:<see cref="GroundShotPlan.SwingPermilleWith"/> 的浮点相加与夹取(边界两侧各一例)、
/// <see cref="GunnerSpecialShotSpec"/> 的挥击变速列(<c>swingAddColumn</c>)的构造校验与它和别的字段互斥的规矩。全是合成数,不读数据。
/// </summary>
public class GunnerBoostRulesTests
{
    // ------------------------------------------------------------------ 挥击速度千分 + 加项:先在浮点里相加、再向零截断,至少 1,至多 20 亿

    [Theory]
    [InlineData(1000, 0, 1000)]
    [InlineData(1000, 1000, 2000)]
    [InlineData(1000, 300, 1300)]
    [InlineData(1000, -300, 700)]
    [InlineData(1500, 250, 1750)]
    [InlineData(2000, 500, 2500)]
    [InlineData(2000, -500, 1500)]
    [InlineData(3000, -2000, 1000)]
    [InlineData(1, 0, 1)]
    [InlineData(1, 1, 2)]
    [InlineData(1, 1998, 1999)]
    public void TheResultIsThePlanSwingPermillePlusTheAdd(int planSwing, int add, int expected)
    {
        Assert.Equal(expected, new GroundShotPlan(5, 40, 60, planSwing, 1000).SwingPermilleWith(add));
    }

    [Theory]
    [InlineData(1000, -999, 1)]                  // 刚好 1:原样
    [InlineData(1000, -998, 2)]
    [InlineData(1000, -1000, 1)]                 // 和为 0:不为正,夹到 1(不是 0,也不是负数)
    [InlineData(1000, -1001, 1)]                 // 和为 −1
    [InlineData(1000, -5000, 1)]
    [InlineData(1000, int.MinValue, 1)]
    [InlineData(1, -1, 1)]                       // 和为 0
    [InlineData(1, -2, 1)]                       // 和为 −1
    [InlineData(1, int.MinValue, 1)]
    public void ASumBelowOneIsRaisedToOne(int planSwing, int add, int expected)
    {
        Assert.Equal(expected, new GroundShotPlan(5, 40, 60, planSwing, 1000).SwingPermilleWith(add));
    }

    [Theory]
    [InlineData(128, 1999999744, 1999999872)]        // 和比上限小一个单精度间距(128):原样(这一带的单精度整数都是 128 的倍数)
    [InlineData(128, 1999999872, 2000000000)]        // 和恰为 20 亿(单精度能精确表示):原样,也是上限
    [InlineData(128, 2000000000, 2000000000)]        // 和 2000000128(单精度也装得下)超过上限:取上限
    [InlineData(1000, 1999999000, 2000000000)]       // 和舍入到 20 亿
    [InlineData(1000, 2000000000, 2000000000)]       // 和 2000001000(舍入后 2000001024)超过上限:取上限
    [InlineData(1000, int.MaxValue, 2000000000)]
    [InlineData(int.MaxValue, int.MaxValue, 2000000000)]
    [InlineData(int.MaxValue, 0, 2000000000)]        // 方案速度本身就超过上限:同样取上限(现实里到不了)
    [InlineData(int.MaxValue, int.MinValue, 1)]      // 和约为 −1:夹到 1
    public void ASumAboveTheCapIsCutToTwoBillion(int planSwing, int add, int expected)
    {
        Assert.Equal(expected, new GroundShotPlan(5, 40, 60, planSwing, 1000).SwingPermilleWith(add));
        Assert.Equal(2000000000, GroundShotPlan.MaxBoostedSwingPermille);
    }

    [Theory]
    [InlineData(16777216, 1, 16777216)]              // 2 的 24 次方加 1:单精度装不下,舍入回 16777216(整数相加会是 16777217)
    [InlineData(16777216, 2, 16777218)]              // 加 2 刚好装得下
    [InlineData(16777216, 3, 16777220)]              // 16777219 舍入到偶数 16777220
    [InlineData(16777217, 0, 16777216)]              // 方案速度本身先转单精度:16777217 → 16777216
    [InlineData(16777215, 0, 16777215)]              // 2 的 24 次方以内的整数精确
    [InlineData(16777215, 1, 16777216)]
    public void TheAdditionIsDoneInSinglePrecisionFloatingPointLikeTheOriginal(int planSwing, int add, int expected)
    {
        Assert.Equal(expected, new GroundShotPlan(5, 40, 60, planSwing, 1000).SwingPermilleWith(add));
    }

    [Fact]
    public void AnAddOfZeroKeepsTheOrdinaryChainSwingSpeedExactlyForEveryRealisticPlan()
    {
        for (int permille = 1; permille <= 20000; permille++)
        {
            var plan = new GroundShotPlan(5, 40, 60, permille, 1000);
            Assert.Equal(permille, plan.SwingPermilleWith(0));
            Assert.Equal(plan.SwingSpeed, plan.SwingPermilleWith(0) / 1000.0);
        }
    }

    [Fact]
    public void TheResultNeverDependsOnTheReloadSpeedOrTheOtherPlanFields()
    {
        var a = new GroundShotPlan(5, 40, 60, 1200, 1000);
        var b = new GroundShotPlan(9, 7, 300, 1200, 3500);
        foreach (int add in new[] { -2000, -1200, -700, 0, 1, 450, 70000 })
        {
            Assert.Equal(a.SwingPermilleWith(add), b.SwingPermilleWith(add));
        }
    }

    // ------------------------------------------------------------------ 规格:挥击变速列

    private static GunnerSpecialShotSpec Spec(int rate = -1, int fixedColumn = -1, int factor = -1, int baseIndex = -1, bool endsStanding = false, int alias = 0, int swingAdd = -1,
        GunnerSpecialUnwired[] unwired = null)
    {
        return new GunnerSpecialShotSpec(9, rate, fixedColumn, factor, baseIndex, endsStanding, alias, unwired, swingAdd);
    }

    [Theory]
    [InlineData(-2, false)]
    [InlineData(-1, true)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(40, true)]
    [InlineData(int.MinValue, false)]
    public void TheSwingAddColumnMayBeMinusOneOrMoreButNotLess(int column, bool ok)
    {
        if (ok)
        {
            Assert.Equal(column, Spec(swingAdd: column).SwingAddColumn);
        }
        else
        {
            Assert.Equal("swingAddColumn", Assert.Throws<ArgumentOutOfRangeException>(() => Spec(swingAdd: column)).ParamName);
        }
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(7, true)]
    public void ASpecIsAChainBoostWhenTheSwingAddColumnIsGiven(int column, bool boost)
    {
        Assert.Equal(boost, Spec(swingAdd: column).IsChainBoost);
    }

    [Fact]
    public void ASpecWithoutASwingAddColumnIsNotABoostByDefault()
    {
        var s = new GunnerSpecialShotSpec(9, 0, -1, -1, -1, false);
        Assert.Equal((-1, false), (s.SwingAddColumn, s.IsChainBoost));
        var t = new GunnerSpecialShotSpec(9, 0, 1, 2, 3, true, 4, new[] { GunnerSpecialUnwired.StartSound });
        Assert.Equal((-1, false), (t.SwingAddColumn, t.IsChainBoost));
    }

    /// <summary>挥击变速类不得再带的每一项:单独带上其中一项就被拒(参数名 swingAddColumn);同样的一项在非挥击变速的规格里照常收。</summary>
    [Theory]
    [InlineData("rate")]
    [InlineData("fixed")]
    [InlineData("factor")]
    [InlineData("base")]
    [InlineData("endsStanding")]
    [InlineData("alias")]
    public void ABoostMayNotAlsoCarryADamageColumnAFactorABaseAnAliasOrAStandingEnding(string field)
    {
        GunnerSpecialShotSpec Build(int swingAdd)
        {
            return field switch
            {
                "rate" => Spec(rate: 0, swingAdd: swingAdd),
                "fixed" => Spec(fixedColumn: 0, swingAdd: swingAdd),
                "factor" => Spec(factor: 0, swingAdd: swingAdd),
                "base" => Spec(baseIndex: 0, swingAdd: swingAdd),
                "endsStanding" => Spec(endsStanding: true, swingAdd: swingAdd),
                _ => Spec(alias: 4, swingAdd: swingAdd),
            };
        }

        Assert.NotNull(Build(-1));                                                    // 不是挥击变速:这一项照常
        Assert.Equal("swingAddColumn", Assert.Throws<ArgumentException>(() => Build(0)).ParamName);
        Assert.Equal("swingAddColumn", Assert.Throws<ArgumentException>(() => Build(3)).ParamName);
    }

    [Fact]
    public void ABoostWithNothingElseIsAccepted()
    {
        GunnerSpecialShotSpec s = Spec(swingAdd: 0, unwired: new[] { GunnerSpecialUnwired.EffectObjects, GunnerSpecialUnwired.StartSound });
        Assert.Equal((9, 0, true, false, false, false, false), (s.SkillId, s.SwingAddColumn, s.IsChainBoost, s.HasDamage, s.HasFinisherBase, s.IsAlias, s.EndsStanding));
        Assert.Equal(new[] { GunnerSpecialUnwired.EffectObjects, GunnerSpecialUnwired.StartSound }, s.Unwired.ToArray());
        Assert.Equal((-1, -1, -1, -1), (s.RateColumn, s.FixedColumn, s.SwingFactorColumn, s.FinisherBaseStaticIndex));
    }

    [Fact]
    public void ABoostStillRejectsANoneInTheUnwiredList()
    {
        Assert.Equal("unwired", Assert.Throws<ArgumentException>(() => Spec(swingAdd: 0, unwired: new[] { GunnerSpecialUnwired.None })).ParamName);
    }
}
