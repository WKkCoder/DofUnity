using Dnf.Game;
using Dnf.Render;
using static Dnf.Play.Tests.GunnerWireKit;
using Kit = Dnf.Play.Tests.MonsterStatusKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 MS-1-F2 R1(N-14 静态读码):<c>[level info]</c> 的几率列是千分数,槽里几率(百分数浮点)= 列值 × 0.1,掷骰成功的概率 = 列值 ÷ 1000;
/// 列值 10000 恰好折出必中的哨兵值 1000f。S33(身体命中的眩晕,<see cref="MonsterStatusRules.FromRecipe"/>)与 S05(弹药持有物的冰冻,<see cref="MonsterStatusRules.FromHolding"/>)
/// 共用同一个折叠函数 <see cref="MonsterStatusRules.Fold"/>,所以共用同一个换算。
/// <list type="number">
/// <item>纯函数:<see cref="MonsterStatusRules.ChanceFromColumn"/> 的手算表(位级)、与"除以 10f"的区分(1 到 10000 里恰有 1999 个整数两者差一位)、
/// 与 float 乘法逐位相同的等价证据(整数乘 24 位常量在 double 里精确)、必中边界。</item>
/// <item>折叠:S33 与 S05 的列值进槽后的几率;几率列不是正数仍不产生槽。</item>
/// <item>整条链路(会话、合成世界):列值 500 的槽对着一个中性的怪物(等级差为 0、状态抗性全为 0)掷骰,0.499999 中、0.500001 不中,每个槽每一击只抽一个数。</item>
/// </list>
/// 技能号、列值全是编的,与原版数据无关;所有断言的期望值都是手算的字面量(没有一处调用被测的换算函数来算期望)。
/// </summary>
public sealed class MonsterStatusChanceColumnTests : IDisposable
{
    private readonly Worlds _worlds = new Worlds();

    private static readonly ActiveStatusTable Tab = Kit.Table();

    public void Dispose()
    {
        _worlds.Dispose();
    }

    // ------------------------------------------------------------------ 纯函数:换算

    [Fact]
    public void TheScaleIsTheFloatNearestToOneTenthWhichIsNotExactlyOneTenth()
    {
        Assert.Equal(0x3DCCCCCD, BitConverter.SingleToInt32Bits(MonsterStatusRules.ChanceColumnScale));          // 0.1f 的位型
        Assert.Equal(0.1f, MonsterStatusRules.ChanceColumnScale);
        Assert.True((double)MonsterStatusRules.ChanceColumnScale > 0.1, "float 的 0.1 比真正的十分之一略大(0.100000001490116…),正是它让 ÷10 与 ×0.1f 在个别整数上差一位");
    }

    /// <summary>手算表(位级):列值 → 槽里几率的 float 位型。几率列 × 0.1f 在 double 里算、再落成 float;位型用独立的 float32 模拟算出。</summary>
    [Theory]
    [InlineData(0, 0x00000000)]
    [InlineData(1, 0x3DCCCCCD)]               // 0.1%(最小的正几率列)
    [InlineData(9, 0x3F666667)]               // 0.9000000357…:与 9 / 10f(0x3F666666)差一位
    [InlineData(13, 0x3FA66667)]              // 1.3000000715…:与 13 / 10f(0x3FA66666)差一位
    [InlineData(10, 0x3F800000)]              // 1%
    [InlineData(100, 0x41200000)]             // 10%
    [InlineData(500, 0x42480000)]             // 50%
    [InlineData(999, 0x42C7CCCD)]             // 99.9%(float 的 99.9)
    [InlineData(1000, 0x42C80000)]            // 100%:不是哨兵值(哨兵是 1000f)
    [InlineData(1001, 0x42C83333)]            // 100.1%:超过 100 的列值照乘
    [InlineData(2500, 0x437A0000)]            // 250
    [InlineData(9999, 0x4479F99A)]            // 999.9000244…:离哨兵值还差一点
    [InlineData(10000, 0x447A0000)]           // 1000f:必中的哨兵值
    [InlineData(10001, 0x447A0667)]           // 1000.1000366…:越过哨兵值
    [InlineData(20000, 0x44FA0000)]
    public void ChanceFromColumnMatchesTheHandComputedFloatBits(int column, int expectedBits)
    {
        Assert.Equal(expectedBits, BitConverter.SingleToInt32Bits(MonsterStatusRules.ChanceFromColumn(column)));
    }

    [Fact]
    public void TheNamedDecimalCasesReadAsTheTextbookPercentages()
    {
        Assert.Equal(0f, MonsterStatusRules.ChanceFromColumn(0));
        Assert.Equal(50f, MonsterStatusRules.ChanceFromColumn(500));                  // 500 → 50.0f 恰好
        Assert.Equal(99.9f, MonsterStatusRules.ChanceFromColumn(999));                // 999 → 99.9f 逐位相同
        Assert.Equal(10f, MonsterStatusRules.ChanceFromColumn(100));
        Assert.Equal(1000f, MonsterStatusRules.ChanceFromColumn(10000));              // 10000 → 1000f 恰好
        Assert.Equal(ActiveStatusFormulas.CertainProbability, MonsterStatusRules.ChanceFromColumn(10000));        // 就是必中的哨兵值,不是"碰巧相等"
        Assert.True(MonsterStatusRules.ChanceFromColumn(10001) > ActiveStatusFormulas.CertainProbability);
    }

    [Fact]
    public void OnlyTheColumnOfTenThousandReachesTheCertainSentinelAndNothingBelowItDoes()
    {
        // 哨兵值 1000f 只有列值 10000 能折出来:1 到 9999 全部严格小于它(否则一个普通几率会被当成必中、跳过等级差修正与抗性)
        for (int column = 1; column < 10000; column++)
        {
            Assert.True(MonsterStatusRules.ChanceFromColumn(column) < ActiveStatusFormulas.CertainProbability, "列值 " + column);
        }
        Assert.Equal(1000f, MonsterStatusRules.ChanceFromColumn(10000));
    }

    [Fact]
    public void TheConversionIsStrictlyIncreasingOverTheWholeDataRange()
    {
        float previous = MonsterStatusRules.ChanceFromColumn(0);
        for (int column = 1; column <= 10000; column++)
        {
            float now = MonsterStatusRules.ChanceFromColumn(column);
            Assert.True(now > previous, "列值 " + column + " 的几率应大于列值 " + (column - 1) + " 的");
            previous = now;
        }
    }

    [Fact]
    public void ExactlyThoseColumnsFromOneToOneThousandReadAsAPercentageInTheClosedRangeZeroToOneHundred()
    {
        // 几率列是千分数:1 到 1000 折成 (0, 100] 的百分数,1001 起超过 100(体检判据 Health 以此为界)
        int inRange = 0;
        for (int column = 1; column <= 10000; column++)
        {
            float p = MonsterStatusRules.ChanceFromColumn(column);
            bool inPercent = p > 0f && p <= 100f;
            Assert.Equal(column <= 1000, inPercent);
            if (inPercent)
            {
                inRange++;
            }
        }
        Assert.Equal(1000, inRange);
    }

    [Fact]
    public void DividingByTenFDiffersFromTheConversionInExactlyNineteenHundredAndNinetyNineIntegersAndTheFirstOnesAreKnown()
    {
        // 区分判据:产品的换算与 column / 10f 在 1 到 10000 里恰有 1999 个整数上差一位(位级),所以"换成除法"这类改动会被逮住
        var differing = new List<int>();
        for (int column = 1; column <= 10000; column++)
        {
            float division = column / 10f;
            if (BitConverter.SingleToInt32Bits(MonsterStatusRules.ChanceFromColumn(column)) != BitConverter.SingleToInt32Bits(division))
            {
                differing.Add(column);
            }
        }
        Assert.Equal(1999, differing.Count);
        Assert.Equal(new[] { 9, 13, 18, 21, 26, 31, 36, 42, 47, 52, 57, 62 }, differing.Take(12).ToArray());          // 手算(独立 float32 模拟)的前十二个
        Assert.Equal(new[] { 9976, 9981, 9986, 9991, 9996 }, differing.Skip(differing.Count - 5).ToArray());
    }

    [Fact]
    public void ADoublePrecisionTenthInsteadOfTheFloatConstantAlsoDiffersInTheSameNumberOfIntegers()
    {
        // 另一种常见的"差不多":用 double 的 0.1(真正的十分之一的近似)再落成 float,与产品的换算也在 1999 个整数上差一位——乘的必须是 float 常量
        int differing = 0;
        for (int column = 1; column <= 10000; column++)
        {
            float viaDoubleTenth = (float)(column * 0.1);
            if (BitConverter.SingleToInt32Bits(MonsterStatusRules.ChanceFromColumn(column)) != BitConverter.SingleToInt32Bits(viaDoubleTenth))
            {
                differing++;
            }
        }
        Assert.Equal(1999, differing);
    }

    [Fact]
    public void TheConversionEqualsTheFloatProductOfTheColumnAndTheConstantForEveryColumnSoThatSpellingIsTheSameFunction()
    {
        // 等价证据:整数(绝对值不超过 2^24,float 能精确表示)乘一个 24 位的 float 常量,乘积在 double 里是精确的,只落一次 float——
        // 所以"把换算写成 float 乘法 column * 0.1f"不是另一种读法而是同一个函数(这一条是变异里"等价变异体"的证据)
        for (int column = -20000; column <= 20000; column++)
        {
            float floatProduct = column * 0.1f;
            Assert.Equal(BitConverter.SingleToInt32Bits(floatProduct), BitConverter.SingleToInt32Bits(MonsterStatusRules.ChanceFromColumn(column)));
        }
    }

    // ------------------------------------------------------------------ 折叠:S33 与 S05 共用

    private static UnwiredColumn C(UnwiredCategory category, int index) => new UnwiredColumn(false, index, category);

    [Theory]
    [InlineData(UnwiredCategory.FreezeChance, UnwiredCategory.FreezeLevel, UnwiredCategory.FreezeDuration, ActiveStatusKind.Freeze)]
    [InlineData(UnwiredCategory.StunChance, UnwiredCategory.StunLevel, UnwiredCategory.StunDuration, ActiveStatusKind.Stun)]
    public void FoldReadsTheChanceColumnInThousandthsForBothFamilies(UnwiredCategory chance, UnwiredCategory level, UnwiredCategory duration, ActiveStatusKind kind)
    {
        var columns = new[] { C(chance, 0), C(level, 1), C(duration, 2) };
        foreach ((int column, float percent) in new[] { (1, 0.1f), (500, 50f), (1000, 100f), (10000, ActiveStatusFormulas.CertainProbability) })
        {
            ActiveStatusEntry entry = Assert.Single(MonsterStatusRules.Fold(columns, new[] { column, 4, 600 }));
            Assert.Equal(kind, entry.Kind);
            Assert.Equal(percent, entry.Probability);
            Assert.Equal((4, 600), (entry.Level, entry.Duration));                    // 等级与持续不受影响
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-10000)]
    public void AChanceColumnThatIsNotPositiveStillMakesNoSlotWhateverTheScale(int column)
    {
        // 丢槽按"原始列值 ≤ 0"判,不按换算之后的值判(换算之后 0 与负数照样不是正数,但这里钉的是判的位置在换算之前)
        var columns = new[] { C(UnwiredCategory.StunChance, 0), C(UnwiredCategory.StunLevel, 1), C(UnwiredCategory.StunDuration, 2) };
        Assert.Empty(MonsterStatusRules.Fold(columns, new[] { column, 4, 600 }));
    }

    [Fact]
    public void TheRecipeAndTheHoldingSharedTheSameScaleWithTheSameRawColumn()
    {
        // 同一个原始列值 500 从两条来源进来(S33 的配方、S05 的持有物)折出同一个槽里几率
        const int skill = 900010;
        SkillRecipe recipe = new SkillRecipe(skill, new[] { new SkillStageSpec(1, 0, 0, 1, -1, 0) }, -1, -1, -1, -1, 1, false)
            .WithUnwired(new[] { C(UnwiredCategory.StunChance, 1), C(UnwiredCategory.StunLevel, 2), C(UnwiredCategory.StunDuration, 3) });
        SkillDef def = GunnerBuffKit.Def(skill, 1, null, null, null, new[] { 11 }, new[] { new[] { 0, 500, 3, 700, 0, 0 } });
        ActiveStatusEntry fromRecipe = Assert.Single(MonsterStatusRules.FromRecipe(recipe, def, 1));
        ActiveStatusEntry fromHolding = Assert.Single(MonsterStatusRules.FromHolding(Kit.FreezingHolding(500, 3, 700)));
        Assert.Equal((50f, 3, 700), (fromRecipe.Probability, fromRecipe.Level, fromRecipe.Duration));
        Assert.Equal((50f, 3, 700), (fromHolding.Probability, fromHolding.Level, fromHolding.Duration));
    }

    // ------------------------------------------------------------------ 整条链路:S05 持有物的冰冻

    private HeroProjectileTemplate Bullets() => WithStrike(_worlds.AirTemplate(MaleJob, 0), Physical());

    private static HeroShotOrigin Origin(GunnerHolding holding = null) => new HeroShotOrigin(false, 0, 0, holding);

    private static RoomCombatTests.Arena Gunner()
    {
        RoomCombatTests.Arena arena = Arena(MaleJob, 1);
        arena.Session.UseStatuses(Tab);
        return arena;
    }

    /// <summary>
    /// 列值 → 掷骰值 → 是否挂上:一个列值取阈值上下各一点(阈值 = 列值 ÷ 1000),手算。
    /// 怪物与状态同为 1 级、合成表的等级差比率全 0,所以几率不被修正;怪物的状态抗性全为 0(R2 起抗性按 几率 × (100 − 抗性) ÷ 100 折,抗性为 0 时不改几率)。
    /// </summary>
    public static IEnumerable<object[]> ThresholdRows()
    {
        yield return new object[] { 500, 0.499999, true };        // 50%:阈值 0.5
        yield return new object[] { 500, 0.5, false };            // 恰等于阈值:严格小于才中
        yield return new object[] { 500, 0.500001, false };
        yield return new object[] { 1, 0.000999, true };          // 0.1%:阈值 0.001
        yield return new object[] { 1, 0.001001, false };
        yield return new object[] { 10, 0.009999, true };         // 1%:阈值 0.01
        yield return new object[] { 10, 0.010001, false };
        yield return new object[] { 250, 0.249999, true };        // 25%
        yield return new object[] { 250, 0.250001, false };
        yield return new object[] { 999, 0.998999, true };        // 99.9%:阈值 0.999
        yield return new object[] { 999, 0.999001, false };
        yield return new object[] { 1000, 0.999999, true };       // 100%(不是哨兵值):最大的掷骰值也中
        yield return new object[] { 10000, 0.999999, true };      // 列值 10000 = 必中的哨兵值
        yield return new object[] { 50, 0.1, false };             // 旧读法(百分数)里 50 是 50%、0.1 会中;千分数里是 5%、不中
        yield return new object[] { 50, 0.049999, true };
    }

    [Theory]
    [MemberData(nameof(ThresholdRows))]
    public void TheFreezeChanceColumnOfTheHoldingIsInThousandthsOnTheWholePathAndEachBulletDrawsOnce(int column, double roll, bool frozen)
    {
        using var arena = Gunner();
        GunnerHolding holding = Kit.FreezingHolding(column, 1, 800);
        arena.Session.Buffs.LoadHolding(holding);
        var counter = new ScriptedRandom(roll);
        arena.Session.MonsterStatusRandom = counter;
        Fire(arena, Bullet(Bullets(), Origin(holding)));
        Assert.Equal(1, counter.Draws);                                                // 一颗子弹、一个槽:一个随机数
        Assert.Equal(1, arena.Session.MonsterStatusRolls);
        Assert.Equal(frozen, arena.Session.Monsters[0].ControlLocked);
    }

    // ------------------------------------------------------------------ 整条链路:S33 身体命中的眩晕

    private static AttackRig Rig(int chance, int level, int duration)
    {
        AttackRig rig = AttackRig.Create(2, 0, new[] { 350 }, spec: GunShotSpec.WithAttackSkillsStun(chance, level, duration));
        rig.S.UseStatuses(Tab);
        return rig;
    }

    private static void CastToFirstHit(AttackRig rig)
    {
        rig.Tick(SkillKeys.S);
        for (int i = 0; i < 200 && rig.S.Hits == 0; i++)
        {
            rig.Tick();
        }
        Assert.True(rig.S.Hits > 0, "前提:技能命中了怪物");
    }

    [Theory]
    [MemberData(nameof(ThresholdRows))]
    public void TheStunChanceColumnOfTheSkillRowIsInThousandthsOnTheWholePathAndTheHitDrawsOnce(int column, double roll, bool stunned)
    {
        using AttackRig rig = Rig(column, 1, 500);
        var counter = new ScriptedRandom(roll);
        rig.S.MonsterStatusRandom = counter;
        CastToFirstHit(rig);
        Assert.Equal(1, counter.Draws);
        Assert.Equal(1, rig.S.MonsterStatusRolls);
        Assert.Equal(stunned, rig.S.Monsters[0].ControlLocked);
    }

    [Fact]
    public void TheSlotCarriesThePercentageNotTheColumn()
    {
        using AttackRig rig = Rig(350, 4, 500);
        HeroStrikeInfo? strike = rig.Slot33.StrikeAt(0);
        Assert.True(strike.HasValue);
        ActiveStatusEntry entry = Assert.Single(strike.Value.MonsterStatuses);
        Assert.Equal(35f, entry.Probability);                                          // 列值 350 → 槽里 35%
    }

    [Fact]
    public void ABulletWithoutAPayloadStillDrawsNothing()
    {
        // 没有载荷的命中(普通子弹、没带持有物的子弹)不抽随机数:换算只作用在折叠出来的槽上
        using var arena = Gunner();
        var counter = new ScriptedRandom(0.0);
        arena.Session.MonsterStatusRandom = counter;
        Fire(arena, Bullet(Bullets(), Origin()));
        Assert.Equal((0, 0), (counter.Draws, arena.Session.MonsterStatusRolls));
        Assert.Null(arena.Session.Monsters[0].Status);
    }
}
