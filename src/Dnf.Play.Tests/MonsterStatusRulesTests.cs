using Dnf.Game;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 MS-1:把"已落表的 [level info] 列"折成怪物侧状态槽的纯函数(<see cref="MonsterStatusRules"/>)。
/// 规则(全部是手算):(1) 六个类别词(冰冻、眩晕各自的几率、等级、持续)算"已接线";(2) 每个状态族要求三个类别词各恰一项、且都是 [level info] 的列,
/// 缺哪项、多哪项、静态位都不产生槽;(3) 几率列不是正数不产生槽;等级与持续为负按 0;(4) 几率列是千分数、×0.1 进槽(百分数浮点:列值 35 进槽 3.5,列值 10000 进槽 1000 = 必中的哨兵值),
/// 等级与持续原样进槽(毫秒)——MS-1-F2 R1 之前几率列按百分数原样进槽,换算的专门测试在 <see cref="MonsterStatusChanceColumnTests"/>;
/// (5) 冰冻族在前、眩晕族在后;(6) 从配方取值按当前等级的行、从持有物取值用施放时记下的列表。技能号、列值全是编的。
/// </summary>
public class MonsterStatusRulesTests
{
    private static UnwiredColumn C(UnwiredCategory category, int index, bool isStatic = false) => new UnwiredColumn(isStatic, index, category);

    // ------------------------------------------------------------------ 已接线的类别词(钉成字面集合)

    [Fact]
    public void ExactlyTheSixFreezeAndStunCategoriesAreWired()
    {
        var wired = new HashSet<UnwiredCategory>
        {
            UnwiredCategory.FreezeLevel, UnwiredCategory.FreezeChance, UnwiredCategory.FreezeDuration,
            UnwiredCategory.StunLevel, UnwiredCategory.StunChance, UnwiredCategory.StunDuration,
        };
        Assert.Equal(6, wired.Count);                                                 // 字面集合本身的大小:改表要有意识地同步改这里
        foreach (UnwiredCategory category in Enum.GetValues<UnwiredCategory>())
        {
            Assert.Equal(wired.Contains(category), MonsterStatusRules.IsWired(category));
        }
    }

    // ------------------------------------------------------------------ 折叠:取数、顺序、边界

    [Fact]
    public void AFreezeTripleBecomesOneFreezeEntryTakingEachFieldFromItsOwnCategoryWhateverTheListOrder()
    {
        // 列表顺序故意与"几率、等级、持续"不同:持续在前(列 4)、几率居中(列 2)、等级在后(列 1);值 800、35、6 各不相同,取错一项就对不上
        var columns = new[] { C(UnwiredCategory.FreezeDuration, 4), C(UnwiredCategory.FreezeChance, 2), C(UnwiredCategory.FreezeLevel, 1) };
        ActiveStatusEntry entry = Assert.Single(MonsterStatusRules.Fold(columns, new[] { 800, 35, 6 }));
        Assert.Equal(ActiveStatusKind.Freeze, entry.Kind);
        Assert.Equal(3.5f, entry.Probability);                                        // 几率取"几率"类别那一项的值(列值 35 是千分数:3.5%)
        Assert.Equal(6, entry.Level);                                                 // 等级取"等级"类别那一项的值
        Assert.Equal(800, entry.Duration);                                            // 持续取"持续"类别那一项的值
    }

    [Fact]
    public void AStunTripleBecomesOneStunEntryTakingEachFieldFromItsOwnCategory()
    {
        var columns = new[] { C(UnwiredCategory.StunChance, 2), C(UnwiredCategory.StunLevel, 3), C(UnwiredCategory.StunDuration, 4) };
        ActiveStatusEntry entry = Assert.Single(MonsterStatusRules.Fold(columns, new[] { 12, 7, 450 }));
        Assert.Equal(ActiveStatusKind.Stun, entry.Kind);
        Assert.Equal(1.2f, entry.Probability);                                        // 列值 12 → 1.2%
        Assert.Equal(7, entry.Level);
        Assert.Equal(450, entry.Duration);
    }

    [Fact]
    public void TheFreezeFamilyComesBeforeTheStunFamilyWhateverTheListOrderAndUnrelatedItemsAreIgnored()
    {
        var columns = new[]
        {
            C(UnwiredCategory.StunDuration, 7), C(UnwiredCategory.KnockbackRatio, 9), C(UnwiredCategory.FreezeChance, 2), C(UnwiredCategory.StunChance, 5),
            C(UnwiredCategory.FreezeLevel, 1), C(UnwiredCategory.StunLevel, 6), C(UnwiredCategory.FreezeDuration, 3),
        };
        ActiveStatusEntry[] entries = MonsterStatusRules.Fold(columns, new[] { 450, 999, 40, 20, 5, 7, 800 });
        Assert.Equal(2, entries.Length);
        Assert.Equal((ActiveStatusKind.Freeze, 4f, 5, 800), (entries[0].Kind, entries[0].Probability, entries[0].Level, entries[0].Duration));       // 列值 40 → 4%
        Assert.Equal((ActiveStatusKind.Stun, 2f, 7, 450), (entries[1].Kind, entries[1].Probability, entries[1].Level, entries[1].Duration));         // 列值 20 → 2%
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-1000)]
    public void AChanceThatIsNotPositiveMakesNoEntryForThatFamilyOnly(int chance)
    {
        var columns = new[]
        {
            C(UnwiredCategory.FreezeChance, 2), C(UnwiredCategory.FreezeLevel, 1), C(UnwiredCategory.FreezeDuration, 4),
            C(UnwiredCategory.StunChance, 5), C(UnwiredCategory.StunLevel, 6), C(UnwiredCategory.StunDuration, 7),
        };
        ActiveStatusEntry only = Assert.Single(MonsterStatusRules.Fold(columns, new[] { chance, 1, 400, 30, 2, 500 }));
        Assert.Equal(ActiveStatusKind.Stun, only.Kind);                               // 冰冻的几率不是正数:冰冻没有槽,眩晕不受影响
        Assert.Equal(3f, only.Probability);                                           // 眩晕的列值 30 → 3%
    }

    [Fact]
    public void AChanceColumnOfOneIsTheSmallestThatMakesAnEntryAndReadsAsATenthOfAPercent()
    {
        var columns = new[] { C(UnwiredCategory.StunChance, 0), C(UnwiredCategory.StunLevel, 1), C(UnwiredCategory.StunDuration, 2) };
        ActiveStatusEntry entry = Assert.Single(MonsterStatusRules.Fold(columns, new[] { 1, 0, 0 }));
        Assert.Equal(0.1f, entry.Probability);                                        // 列值 1 → 0.1%(千分之一的几率)
    }

    [Theory]
    [InlineData(-5, -7, 0, 0)]
    [InlineData(0, 0, 0, 0)]
    [InlineData(3, 1, 3, 1)]
    public void ANegativeLevelOrDurationIsReadAsZeroAndNonNegativeValuesPassThrough(int level, int duration, int expectedLevel, int expectedDuration)
    {
        var columns = new[] { C(UnwiredCategory.StunChance, 0), C(UnwiredCategory.StunLevel, 1), C(UnwiredCategory.StunDuration, 2) };
        ActiveStatusEntry entry = Assert.Single(MonsterStatusRules.Fold(columns, new[] { 50, level, duration }));
        Assert.Equal((expectedLevel, expectedDuration), (entry.Level, entry.Duration));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void AFamilyMissingAnyOfItsThreeCategoriesMakesNoEntry(int missing)
    {
        var all = new[] { C(UnwiredCategory.StunChance, 0), C(UnwiredCategory.StunLevel, 1), C(UnwiredCategory.StunDuration, 2) };
        UnwiredColumn[] columns = all.Where((_, i) => i != missing).ToArray();
        int[] values = columns.Select(_ => 50).ToArray();
        Assert.Empty(MonsterStatusRules.Fold(columns, values));
    }

    [Theory]
    [InlineData(UnwiredCategory.StunChance)]
    [InlineData(UnwiredCategory.StunLevel)]
    [InlineData(UnwiredCategory.StunDuration)]
    public void ADuplicatedCategoryMakesNoEntryBecauseTheFieldWouldBeAmbiguous(UnwiredCategory duplicated)
    {
        var columns = new List<UnwiredColumn> { C(UnwiredCategory.StunChance, 0), C(UnwiredCategory.StunLevel, 1), C(UnwiredCategory.StunDuration, 2), C(duplicated, 3) };
        Assert.Empty(MonsterStatusRules.Fold(columns, new[] { 50, 1, 400, 60 }));
    }

    [Theory]
    [InlineData(UnwiredCategory.StunChance)]
    [InlineData(UnwiredCategory.StunLevel)]
    [InlineData(UnwiredCategory.StunDuration)]
    public void AStaticSlotInsteadOfALevelInfoColumnMakesNoEntry(UnwiredCategory staticOne)
    {
        UnwiredColumn Make(UnwiredCategory category, int index) => C(category, index, isStatic: category == staticOne);
        var columns = new[] { Make(UnwiredCategory.StunChance, 0), Make(UnwiredCategory.StunLevel, 1), Make(UnwiredCategory.StunDuration, 2) };
        Assert.Empty(MonsterStatusRules.Fold(columns, new[] { 50, 1, 400 }));
    }

    [Fact]
    public void NoColumnsAndOnlyUnrelatedColumnsMakeNoEntry()
    {
        Assert.Empty(MonsterStatusRules.Fold(Array.Empty<UnwiredColumn>(), Array.Empty<int>()));
        Assert.Empty(MonsterStatusRules.Fold(new[] { C(UnwiredCategory.KnockbackRatio, 0), C(UnwiredCategory.StiffnessRatio, 1) }, new[] { 100, 100 }));
    }

    [Fact]
    public void TheValuesMustMatchTheColumnsOneToOneAndNullsAreRejected()
    {
        var columns = new[] { C(UnwiredCategory.StunChance, 0), C(UnwiredCategory.StunLevel, 1), C(UnwiredCategory.StunDuration, 2) };
        Assert.Throws<ArgumentException>(() => MonsterStatusRules.Fold(columns, new[] { 50, 1 }));                 // 少一个值
        Assert.Throws<ArgumentException>(() => MonsterStatusRules.Fold(columns, new[] { 50, 1, 400, 9 }));         // 多一个值
        Assert.Throws<ArgumentNullException>(() => MonsterStatusRules.Fold(null, Array.Empty<int>()));
        Assert.Throws<ArgumentNullException>(() => MonsterStatusRules.Fold(columns, null));
    }

    [Fact]
    public void FoldingTwiceGivesEqualButIndependentEntries()
    {
        var columns = new[] { C(UnwiredCategory.StunChance, 0), C(UnwiredCategory.StunLevel, 1), C(UnwiredCategory.StunDuration, 2) };
        ActiveStatusEntry[] a = MonsterStatusRules.Fold(columns, new[] { 50, 1, 400 });
        ActiveStatusEntry[] b = MonsterStatusRules.Fold(columns, new[] { 50, 1, 400 });
        Assert.NotSame(a, b);
        Assert.Equal((a[0].Kind, a[0].Probability, a[0].Level, a[0].Duration), (b[0].Kind, b[0].Probability, b[0].Level, b[0].Duration));
    }

    // ------------------------------------------------------------------ 从配方(S33 一类)取值

    private const int SyntheticSkill = 900010;

    private static SkillRecipe Recipe(params UnwiredColumn[] unwired)
    {
        SkillRecipe plain = new SkillRecipe(SyntheticSkill, new[] { new SkillStageSpec(1, 0, 0, 1, -1, 0) }, -1, -1, -1, -1, 1, false);
        return unwired.Length == 0 ? plain : plain.WithUnwired(unwired);
    }

    /// <summary>三级技能,每级 6 列:第 0 列固定、第 1 到 3 列(几率、等级、持续)随等级变、第 4 列无关、第 5 列留作静态位对照。第 L 级第 c 列的值 = 100 × L + c。</summary>
    private static SkillDef Def()
    {
        var rows = new int[3][];
        for (int level = 1; level <= 3; level++)
        {
            rows[level - 1] = Enumerable.Range(0, 6).Select(c => 100 * level + c).ToArray();
        }
        return GunnerBuffKit.Def(SyntheticSkill, 3, null, null, null, new[] { 11, 22, 33 }, rows);
    }

    [Theory]
    [InlineData(1, 10.1f, 102, 103)]          // 第 L 级第 1 列的值 = 100 × L + 1(101、201、301),×0.1 进槽
    [InlineData(2, 20.1f, 202, 203)]
    [InlineData(3, 30.1f, 302, 303)]
    public void ARecipePayloadReadsTheColumnsOfTheCurrentLevelRow(int level, float expectedPercent, int stunLevel, int duration)
    {
        SkillRecipe recipe = Recipe(C(UnwiredCategory.StunChance, 1), C(UnwiredCategory.StunLevel, 2), C(UnwiredCategory.StunDuration, 3));
        ActiveStatusEntry entry = Assert.Single(MonsterStatusRules.FromRecipe(recipe, Def(), level));
        Assert.Equal(ActiveStatusKind.Stun, entry.Kind);
        Assert.Equal(expectedPercent, entry.Probability);
        Assert.Equal(stunLevel, entry.Level);
        Assert.Equal(duration, entry.Duration);
    }

    [Fact]
    public void ARecipePayloadFollowsTheRegisteredColumnNumbersNotTheirPosition()
    {
        // 几率登记在列 3、等级在列 1、持续在列 2:取数要照登记的列号,不是照"第几个登记项"
        SkillRecipe recipe = Recipe(C(UnwiredCategory.StunChance, 3), C(UnwiredCategory.StunLevel, 1), C(UnwiredCategory.StunDuration, 2));
        ActiveStatusEntry entry = Assert.Single(MonsterStatusRules.FromRecipe(recipe, Def(), 2));
        Assert.Equal(20.3, entry.Probability, 4);                                      // 几率列 3 的值是 203 → 20.3%(float 的 20.3 差一位,按四位小数比)
        Assert.Equal((201, 202), (entry.Level, entry.Duration));
    }

    [Fact]
    public void ARecipeWithNoRegisteredItemsOrWithoutDataOrWithNothingToFoldHasNoPayload()
    {
        Assert.Empty(MonsterStatusRules.FromRecipe(Recipe(), Def(), 1));                                                                       // 没登记项
        SkillRecipe stun = Recipe(C(UnwiredCategory.StunChance, 1), C(UnwiredCategory.StunLevel, 2), C(UnwiredCategory.StunDuration, 3));
        Assert.Empty(MonsterStatusRules.FromRecipe(stun, null, 1));                                                                            // 技能数据读不到
        Assert.Empty(MonsterStatusRules.FromRecipe(null, Def(), 1));                                                                           // 没有配方
        Assert.Empty(MonsterStatusRules.FromRecipe(Recipe(C(UnwiredCategory.KnockbackRatio, 4)), Def(), 1));                                   // 登记项里没有受控状态
    }

    [Fact]
    public void AStaticRegisteredItemReadsAsZeroSoItsFamilyMakesNoEntry()
    {
        SkillRecipe recipe = Recipe(C(UnwiredCategory.StunChance, 1, isStatic: true), C(UnwiredCategory.StunLevel, 2), C(UnwiredCategory.StunDuration, 3));
        Assert.Empty(MonsterStatusRules.FromRecipe(recipe, Def(), 1));
    }

    // ------------------------------------------------------------------ 从持有物(S05 一类)取值

    private static GunnerHolding Holding(int level, params UnwiredColumn[] list)
    {
        var spec = new GunnerHoldingSpec("X1", 0, 0, 1, AdditionalPercentKind.Physical, 2, ConditionalRateTarget.None, false, 951, 0, list);
        return GunnerHolding.Create(spec, SyntheticSkill, level, Def(), 0, null);
    }

    [Theory]
    [InlineData(1, 10.4, 101, 105)]           // 第 L 级第 4 列的值 = 100 × L + 4(104、304),×0.1 进槽
    [InlineData(3, 30.4, 301, 305)]
    public void AHoldingPayloadUsesTheListRecordedWhenItWasCastEachFieldFromItsOwnCategory(int level, double expectedPercent, int freezeLevel, int duration)
    {
        // 登记顺序 等级(列 1)、几率(列 4)、持续(列 5);施放时按当时的技能等级把三列的值记进持有物
        GunnerHolding holding = Holding(level, C(UnwiredCategory.FreezeLevel, 1), C(UnwiredCategory.FreezeChance, 4), C(UnwiredCategory.FreezeDuration, 5));
        ActiveStatusEntry entry = Assert.Single(MonsterStatusRules.FromHolding(holding));
        Assert.Equal(ActiveStatusKind.Freeze, entry.Kind);
        Assert.Equal(expectedPercent, entry.Probability, 4);                           // float 的 10.4 与乘法差一位,按四位小数比;精确读法另有位级测试
        Assert.Equal(freezeLevel, entry.Level);
        Assert.Equal(duration, entry.Duration);
    }

    [Fact]
    public void AHoldingWithoutAListOrAbsentHasNoPayload()
    {
        Assert.Empty(MonsterStatusRules.FromHolding(Holding(1)));
        Assert.Empty(MonsterStatusRules.FromHolding(null));
    }
}
