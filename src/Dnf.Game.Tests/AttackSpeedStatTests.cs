using Dnf.Data;
using Dnf.Game;
using Dnf.Game.Act;

namespace Dnf.Game.Tests;

/// <summary>
/// 神枪手线 M3a(A):攻速属性 S = max(1, (int)((float)I × F)) 的公式(float32、截断、加法口径,台账之外的规格见私有报告)。
/// 数值全是合成的(底数 733、840、997、999、1000、1100 一类随手写的数,与原版数据无关);期望值用独立的 float32 模拟手算过(Python struct 往返),
/// 其中 1000 × (1 + 7‰) 在 float32 下是 1007、用 double 算会是 1006 —— 专门拦"偷换成 double"的实现。
/// </summary>
public class AttackSpeedStatTests
{
    private static ScriptValue I(int value) => new ScriptValue(ScriptValueKind.Int, value, null);

    private static ScriptValue F(float value) => new ScriptValue(ScriptValueKind.Float, BitConverter.SingleToInt32Bits(value), null);

    private static StatAppendage Flat(int points, int type = StatChangeTypes.AttackSpeed) => new StatAppendage(null, new StatChange(type, false, points), 0);

    private static StatAppendage Percent(int percent, int type = StatChangeTypes.AttackSpeed) => new StatAppendage(null, new StatChange(type, true, percent), 0);

    // ------------------------------------------------------------------ S = max(1, (int)((float)I × F))

    [Theory]
    [InlineData(733, 0, 733)]          // F = 1.0:底数原样
    [InlineData(1000, 0, 1000)]
    [InlineData(733, 120, 820)]        // 733 × 1.12 = 820.96:截断得 820(四舍五入会是 821)
    [InlineData(1100, -205, 874)]      // 1100 × 0.795 = 874.5:截断得 874(四舍五入到偶数也是 874,所以另有下面一组;这一组钉住"向零")
    [InlineData(840, -205, 667)]       // 840 × 0.795 = 667.8:截断得 667(四舍五入会是 668)
    [InlineData(733, -75, 678)]        // 733 × 0.925 = 678.025
    [InlineData(640, 150, 736)]        // 640 × 1.15 = 736 整
    [InlineData(1000, 7, 1007)]        // float32:1.0f + 7 × 0.001f = 1.0069999695,× 1000 的乘积舍入到 1007.0(double 会得 1006)
    [InlineData(1000, 1, 1001)]        // float32:1.0010000467 × 1000 = 1001.00006(double 会得 1000)
    [InlineData(997, 3, 999)]          // 997 × 1.003 = 999.991:截断得 999
    [InlineData(999, 7, 1005)]         // 999 × 1.007 = 1005.993:截断得 1005
    [InlineData(1000, 116, 1116)]      // 装备合计也按 float32 折:116 × 0.001f = 0.11600000(float32),1.0f + 它 = 1.1160000563 → 1116.0(把 116 × 0.001 先按 double 算再折 float32 会得 1.1159999371 → 1115)
    [InlineData(1000, 195, 1195)]      // 同理:1.0f + 195 × 0.001f = 1.1950000525 → 1195.0(按 double 折会得 1.1949999332 → 1194)
    [InlineData(16777217, 1, 16793994)] // 底数先折成 float32 再乘:(float)16777217 = 16777216(最近偶数),× 1.0010000467 = 16793994.0;底数不折、按 double 乘会得 16793995.001 → 折回 float32 为 16793996
    public void ValueIsTheFloat32ProductTruncatedTowardZero(int baseValue, int equipmentPermille, int expected)
    {
        Assert.Equal(expected, AttackSpeedStat.Compute(baseValue, equipmentPermille, null));
    }

    [Theory]
    [InlineData(800, -2000, 1)]        // F = −1.0:乘积 −800,夹到下限 1
    [InlineData(800, -1000, 1)]        // F = 0:乘积 0,夹到 1
    [InlineData(5, -990, 1)]           // F = 0.01:5 × 0.01 = 0.05,截断得 0,夹到 1
    public void ValueNeverDropsBelowOne(int baseValue, int equipmentPermille, int expected)
    {
        Assert.Equal(expected, AttackSpeedStat.Compute(baseValue, equipmentPermille, null));
    }

    [Fact]
    public void ValueClampsAnAbsurdlyLargeProductInsteadOfOverflowing()
    {
        Assert.Equal(int.MaxValue, AttackSpeedStat.Value(int.MaxValue, 4.0f));
    }

    // ------------------------------------------------------------------ F:装备与附加物全部相加,不相乘

    [Fact]
    public void EquipmentAndAppendagesAreAddedIntoOneFactorNotMultiplied()
    {
        // 装备 +120‰、附加物 +50 点:F = 1 + 0.12 + 0.05 = 1.17,S = 733 × 1.17 = 857.61 → 857;相乘会是 1.12 × 1.05 = 1.176 → 862
        var apps = new[] { Flat(50) };
        Assert.Equal(857, AttackSpeedStat.Compute(733, 120, apps));
        Assert.Equal(769, AttackSpeedStat.Compute(733, 0, apps));              // 只有附加物:733 × 1.05 = 769.65 → 769(四舍五入会是 770)
        Assert.Equal(820, AttackSpeedStat.Compute(733, 120, null));            // 只有装备
    }

    [Fact]
    public void APercentAppendageAddsHundredthsAndAPointAppendageAddsThousandths()
    {
        // [%] 10 → + 0.1;点数 100 → + 0.1:同一个 F,同一个 S;733 × 1.1 = 806.3 → 806
        Assert.Equal(806, AttackSpeedStat.Compute(733, 0, new[] { Percent(10) }));
        Assert.Equal(806, AttackSpeedStat.Compute(733, 0, new[] { Flat(100) }));
        // 比例与点数、装备一起加:1 + 0.12 + 0.1 + 0.03 = 1.25,733 × 1.25 = 916.25 → 916
        Assert.Equal(916, AttackSpeedStat.Compute(733, 120, new[] { Percent(10), Flat(30) }));
    }

    [Fact]
    public void SeveralAppendagesAddUpAndNegativeOnesSubtract()
    {
        // 1 + 0.1 − 0.05 = 1.05(浮点:1.0999999 + −0.05 = 1.0499999):733 × 1.0499999 = 769.6499 → 769
        Assert.Equal(769, AttackSpeedStat.Compute(733, 0, new[] { Percent(10), Flat(-50) }));
    }

    [Fact]
    public void OnlyTheAttackSpeedTypeCounts()
    {
        var others = new[] { Flat(500, StatChangeTypes.MoveSpeed), Percent(50, StatChangeTypes.CastSpeed), Flat(900, StatChangeTypes.PhysicalAttack) };
        Assert.Equal(733, AttackSpeedStat.Compute(733, 0, others));
        Assert.Equal(769, AttackSpeedStat.Compute(733, 0, new[] { others[0], Flat(50), others[1] }));
    }

    [Fact]
    public void FactorIsOnePlusTheEquipmentThousandthsPlusEachAppendageDelta()
    {
        Assert.Equal(1.0f, AttackSpeedStat.Factor(0, null));
        Assert.Equal(1.0f + 120 * 0.001f, AttackSpeedStat.Factor(120, new StatAppendage[0]));
        Assert.Equal(1.25f, AttackSpeedStat.Factor(120, new[] { Percent(10), Flat(30) }));
        Assert.Equal(-1.0f, AttackSpeedStat.Factor(-2000, null));      // 不夹下限(客户端有下限格,值没读到,登记为推断)
    }

    // ------------------------------------------------------------------ 速度类与时间类倍率

    [Theory]
    [InlineData(1000, 1.0, 1.0)]
    [InlineData(800, 0.8, 1.25)]
    [InlineData(500, 0.5, 2.0)]
    [InlineData(1250, 1.25, 0.8)]
    public void SpeedRateIsSOverAThousandAndTimeRateIsAThousandOverS(int s, double speed, double time)
    {
        Assert.Equal(speed, AttackSpeedStat.SpeedRate(s), 12);
        Assert.Equal(time, AttackSpeedStat.TimeRate(s), 12);
    }

    [Fact]
    public void TimeRateOfANonPositiveSTreatsItAsOne()
    {
        Assert.Equal(1000.0, AttackSpeedStat.TimeRate(0), 12);
        Assert.Equal(1000.0, AttackSpeedStat.TimeRate(-5), 12);
    }

    // ------------------------------------------------------------------ 底数:.chr 的 [attack speed]

    [Theory]
    [InlineData(733.0, 733)]
    [InlineData(733.9, 733)]           // 浮点 × 10.0 取整(7339)再 ÷ 10:截断
    [InlineData(1000.0, 1000)]
    [InlineData(0.0, 0)]
    [InlineData(-5.0, 0)]
    [InlineData(0.5, 0)]               // 5 ÷ 10 = 0:读不出
    [InlineData(204.99999, 204)]       // 每一步都是 float32:(float)204.99999 = 204.99998,× 10.0f = 2049.9998(float32)→ 2049 → 204(先按 double 乘 10 再折 float32 会得 2050 → 205)
    public void BaseFromChrScalesByTenTruncatesAndDividesByTen(double chrValue, int expected)
    {
        Assert.Equal(expected, AttackSpeedStat.BaseFromChr(chrValue));
    }

    [Fact]
    public void BaseFromChrOfNothingIsZero()
    {
        Assert.Equal(0, AttackSpeedStat.BaseFromChr(null));
    }

    [Fact]
    public void ACharacterDefinitionReadsTheFirstAttackSpeedWhetherIntegerOrFloat()
    {
        var integer = new CharacterDef(0, "character/test/int.chr", new[]
        {
            new ScriptLine("[attack speed]", new[] { I(733) }),
            new ScriptLine("[attack speed]", new[] { I(999) }),          // 后面同名的不算
        });
        Assert.Equal(733, integer.AttackSpeedBase);

        var floaty = new CharacterDef(0, "character/test/float.chr", new[] { new ScriptLine("[attack speed]", new[] { F(840.9f) }) });
        Assert.Equal(840, floaty.AttackSpeedBase);

        var none = new CharacterDef(0, "character/test/none.chr", new[] { new ScriptLine("[job]", new[] { new ScriptValue(ScriptValueKind.String, 0, "[mini]") }) });
        Assert.Equal(0, none.AttackSpeedBase);
    }
}
