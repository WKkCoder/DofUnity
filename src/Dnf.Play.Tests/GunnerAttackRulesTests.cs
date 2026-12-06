using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5a 的纯函数:动画变速系数(<see cref="SkillRateRules"/>、<see cref="SkillRateSource"/>)、从某一帧起算的状态结束时刻(<see cref="SkillBodyHitRules"/>)、
/// 占位项计数(<see cref="GunnerAttackRules.PlaceholderCount"/>)、射击链取消类别判断(<see cref="GunnerShotCancel"/>)。
/// 全部直接喂数、不碰主角与会话;期望是手算的字面数,每行写了算式。技能数据一律是虚构的(<see cref="GunnerBuffKit.Def"/>)。
/// </summary>
public class GunnerAttackRulesTests
{
    /// <summary>三个等级、三列的虚构 [level info]:第 1 列(变速列)是 20 / 25 / 30。</summary>
    private static SkillDef LevelDef()
    {
        return GunnerBuffKit.Def(900001, 3, null, null, null, null, new[] { new[] { 10, 20, 30 }, new[] { 11, 25, 31 }, new[] { 12, 30, 32 } });
    }

    private static SkillDef StaticDef(params int[] statics)
    {
        return GunnerBuffKit.Def(900002, 1, null, null, null, statics, new[] { new[] { 1, 1, 1 } });
    }

    // ------------------------------------------------------------------ FrameStartWallMs:前 N 动画毫秒按倍率折成墙钟(整数截断)

    public static readonly TheoryData<int, double, int> WallCases = new TheoryData<int, double, int>
    {
        { 150, 1.0, 150 },         // 倍率 1:原样
        { 150, 2.0, 75 },          // 150 × 100 ÷ 200
        { 150, 0.5, 300 },         // 150 × 100 ÷ 50
        { 150, 3.0, 50 },          // 15000 ÷ 300
        { 150, 1.25, 120 },        // 15000 ÷ 125
        { 150, 0.82, 182 },        // 15000 ÷ 82 = 182.9,截断成 182
        { 10, 3.0, 3 },            // 1000 ÷ 300 = 3.33 → 3(向零截断,不是四舍五入)
        { 7, 2.0, 3 },             // 700 ÷ 200 = 3.5 → 3(不进位)
        { 10, 0.3, 33 },           // 1000 ÷ 30 = 33.3 → 33
        { 0, 1.0, 0 },             // 前 0 毫秒:第 0 帧开头,任何倍率都是 0
        { 0, 0.5, 0 },
        { 1, 1.0, 1 },             // 最小的正值
        { 99, 1.0, 99 },
        { 150, 0.0, 150 },         // 倍率不为正按 1
        { 150, -1.0, 150 },
        { 150, double.NaN, 150 },  // NaN 不大于 0,也按 1
    };

    [Theory]
    [MemberData(nameof(WallCases))]
    public void FrameStartWallMsFoldsTheAnimationMillisecondsByTheRateAndTruncates(int animationMs, double rate, int expected)
    {
        Assert.Equal(expected, SkillBodyHitRules.FrameStartWallMs(animationMs, rate));
    }

    // ------------------------------------------------------------------ HoldUntilFromFrameMs:墙钟起点 + 恢复毫秒 × 1000 ÷ 收枪千分

    public static readonly TheoryData<int, double, int, int, long> HoldCases = new TheoryData<int, double, int, int, long>
    {
        { 150, 1.0, 100, 1000, 250 },          // 150 + 100 × 1000 ÷ 1000
        { 150, 1.0, 100, 500, 350 },           // 收枪慢一倍:150 + 100000 ÷ 500 = 150 + 200
        { 150, 1.0, 100, 2000, 200 },          // 收枪快一倍:150 + 50
        { 150, 1.0, 100, 820, 271 },           // 100000 ÷ 820 = 121.95 → 121(整数除法),150 + 121
        { 150, 1.0, 100, 1, 100150 },          // 千分取最小正值:150 + 100000
        { 150, 1.0, 100, 3000, 183 },          // 100000 ÷ 3000 = 33.3 → 33
        { 150, 1.0, 0, 1000, 150 },            // 恢复毫秒 0:只有起点
        { 150, 1.0, -5, 1000, 150 },           // 负数当 0
        { 150, 1.0, int.MinValue, 1000, 150 }, // 极小负数也当 0(不在取反时溢出)
        { 150, 1.0, 1, 1000, 151 },            // 恢复 1 毫秒:1000 ÷ 1000 = 1
        { 150, 1.0, 1, 2000, 150 },            // 1000 ÷ 2000 = 0(整数除法)
        { 150, 1.0, 100, 0, 250 },             // 千分 0 按中性 1000
        { 150, 1.0, 100, -3, 250 },            // 千分负数也按 1000
        { 0, 1.0, 100, 1000, 100 },            // 从第 0 帧开头起算:起点 0
        { 150, 0.5, 100, 1000, 400 },          // 起点 300 + 100
        { 150, 0.82, 100, 820, 303 },          // 起点 182 + 121
        { 150, 0.0, 100, 1000, 250 },          // 倍率不为正按 1
        { 150, 1.0, int.MaxValue, 1, 2147483647L * 1000L + 150 },   // 被除数用 64 位:2147483647 × 1000 不溢出
        { 150, 1.0, int.MaxValue, 1000, 2147483647L + 150 },
    };

    [Theory]
    [MemberData(nameof(HoldCases))]
    public void HoldUntilFromFrameMsIsTheWallStartPlusTheRecoveryScaledByTheReloadPermille(int frameStartAnimMs, double rate, int value, int reloadPermille, long expected)
    {
        Assert.Equal(expected, SkillBodyHitRules.HoldUntilFromFrameMs(frameStartAnimMs, rate, value, reloadPermille));
    }

    [Fact]
    public void TheRecoveryIsScaledByTheReloadPermilleNotTheSwingAndTheStartByTheRateNotThePermille()
    {
        // 起点只受倍率影响、恢复只受收枪千分影响:换其中一个另一个不动。
        long baseline = SkillBodyHitRules.HoldUntilFromFrameMs(200, 1.0, 100, 1000);              // 200 + 100
        Assert.Equal(300, baseline);
        Assert.Equal(100 + 100, SkillBodyHitRules.HoldUntilFromFrameMs(200, 2.0, 100, 1000));      // 起点 200 → 100,恢复不动
        Assert.Equal(200 + 200, SkillBodyHitRules.HoldUntilFromFrameMs(200, 1.0, 100, 500));       // 恢复 100 → 200,起点不动
    }

    [Fact]
    public void FromFrameStartHoldsCannotBeComputedFromTheAnimationDurationAlone()
    {
        Assert.Throws<ArgumentException>(() => SkillBodyHitRules.HoldUntilMs(SkillHoldKind.FromFrameStart, 300, 100));
    }

    // ------------------------------------------------------------------ 变速系数

    [Theory]
    [InlineData(0, 1.0)]       // 列值 0:不变速
    [InlineData(25, 1.25)]
    [InlineData(100, 2.0)]
    [InlineData(1, 1.01)]
    [InlineData(-50, 0.5)]     // 负值也照算(1 − 0.5)
    public void TheLevelColumnRateIsOnePlusTheColumnValueTimesOneHundredth(int column, double expected)
    {
        Assert.Equal(expected, SkillRateRules.LevelColumnRate(column), 12);
    }

    [Fact]
    public void TheLevelColumnStepAndTheNeutralPermilleAreTheEngineConstants()
    {
        Assert.Equal(0.01, SkillRateRules.LevelColumnStep, 15);
        Assert.Equal(1000, SkillRateRules.NeutralPermille);
    }

    [Theory]
    [InlineData(1000, 1.0, 1.0)]       // 中性:1000 ÷ 1000 ÷ 1
    [InlineData(820, 0.82, 1.0)]       // 快枪:有效倍率已经是 0.82,主角倍率也是 0.82,系数 1(不乘两遍)
    [InlineData(500, 1.0, 0.5)]
    [InlineData(2000, 1.0, 2.0)]
    [InlineData(1000, 0.5, 2.0)]       // 主角倍率 0.5、千分中性:系数 2 把有效倍率补回 1
    [InlineData(500, 0.5, 1.0)]
    [InlineData(0, 1.0, 1.0)]          // 千分不为正按 1000
    [InlineData(-1, 2.0, 0.5)]         // 千分取中性 1000,再除以主角倍率 2
    [InlineData(1000, 0.0, 1.0)]       // 主角倍率不为正按 1
    [InlineData(1000, -1.0, 1.0)]
    [InlineData(820, 0.0, 0.82)]
    [InlineData(1, 1.0, 0.001)]        // 千分 1 是最小的正值:就是 1,不按"没有"当成 1000(1 ÷ 1000 ÷ 1)
    [InlineData(1, 2.0, 0.0005)]       // 1 ÷ 1000 ÷ 2
    [InlineData(2, 1.0, 0.002)]
    public void TheSwingRateScaleDividesThePermilleOutOfTheHeroRateSoItIsNotCountedTwice(int swingPermille, double heroRate, double expected)
    {
        Assert.Equal(expected, SkillRateRules.SwingRateScale(swingPermille, heroRate), 12);
    }

    [Theory]
    [InlineData(820, 0.82)]
    [InlineData(500, 1.0)]
    [InlineData(2000, 0.5)]
    [InlineData(1000, 1.0)]
    [InlineData(1250, 1.25)]
    public void TheEffectiveRateAfterTheHeroRateIsMultipliedBackIsExactlyThePermilleOverOneThousand(int swingPermille, double heroRate)
    {
        double effective = heroRate * SkillRateRules.SwingRateScale(swingPermille, heroRate);
        Assert.Equal(swingPermille / 1000.0, effective, 12);
    }

    [Fact]
    public void RateScaleOfReadsTheSourceKindAndNothingElse()
    {
        SkillDef def = LevelDef();
        // 来源 None 与 null:恒为 1,无论技能数据与枪方案是什么
        Assert.Equal(1.0, SkillRateRules.RateScaleOf(SkillRateSource.None, def, 2, 700, 0.7), 12);
        Assert.Equal(1.0, SkillRateRules.RateScaleOf(null, def, 2, 700, 0.7), 12);
        // 等级列:1 + 第 1 列 × 0.01,枪方案与主角倍率不参与
        Assert.Equal(1.20, SkillRateRules.RateScaleOf(SkillRateSource.FromLevelColumn(1), def, 1, 700, 0.7), 12);
        Assert.Equal(1.25, SkillRateRules.RateScaleOf(SkillRateSource.FromLevelColumn(1), def, 2, 700, 0.7), 12);
        Assert.Equal(1.30, SkillRateRules.RateScaleOf(SkillRateSource.FromLevelColumn(1), def, 3, 700, 0.7), 12);
        // 换一列取另一列:第 0 列等级 2 是 11 → 1.11;第 2 列是 31 → 1.31
        Assert.Equal(1.11, SkillRateRules.RateScaleOf(SkillRateSource.FromLevelColumn(0), def, 2, 700, 0.7), 12);
        Assert.Equal(1.31, SkillRateRules.RateScaleOf(SkillRateSource.FromLevelColumn(2), def, 2, 700, 0.7), 12);
        // 挥击千分:(千分 ÷ 1000) ÷ 主角倍率,技能数据不参与
        Assert.Equal(1.0, SkillRateRules.RateScaleOf(SkillRateSource.FromSwingPermille(), def, 2, 820, 0.82), 12);
        Assert.Equal(0.5, SkillRateRules.RateScaleOf(SkillRateSource.FromSwingPermille(), def, 2, 500, 1.0), 12);
        Assert.Equal(0.5, SkillRateRules.RateScaleOf(SkillRateSource.FromSwingPermille(), null, 2, 500, 1.0), 12);
    }

    [Fact]
    public void ALevelColumnSourceWithoutASkillDefinitionDoesNotChangeTheRateAndDoesNotThrow()
    {
        Assert.Equal(1.0, SkillRateRules.RateScaleOf(SkillRateSource.FromLevelColumn(1), null, 2, 700, 0.7), 12);
    }

    [Fact]
    public void ALevelColumnPastTheTableReadsZeroSoTheRateIsOne()
    {
        // 表只有 3 列:第 9 列读不到(0),系数 1.0——读不到就不变速
        Assert.Equal(1.0, SkillRateRules.RateScaleOf(SkillRateSource.FromLevelColumn(9), LevelDef(), 2, 700, 0.7), 12);
    }

    [Fact]
    public void TheLevelColumnRateReadsTheNormalModeTableAndNeverTheDuelTable()
    {
        // 普通表第 1 列 20 → 1.20;决斗场的表第 1 列 60 → 读成 1.60 就是读错了表(决斗表只在 [pvp] … [/pvp] 里)
        SkillDef def = GunnerBuffKit.Def(900003, 1, null, null, null, null, new[] { new[] { 10, 20, 30 } }, duelLevelRows: new[] { new[] { 10, 60, 30 } });
        Assert.Equal(1.20, SkillRateRules.RateScaleOf(SkillRateSource.FromLevelColumn(1), def, 1, 700, 0.7), 12);
    }

    // ------------------------------------------------------------------ SkillRateSource 的构造

    [Fact]
    public void TheRateSourceFactoriesCarryTheirKindAndColumn()
    {
        Assert.Equal(SkillRateKind.None, SkillRateSource.None.Kind);
        Assert.Equal(-1, SkillRateSource.None.Column);
        Assert.Equal(SkillRateKind.SwingPermille, SkillRateSource.FromSwingPermille().Kind);
        Assert.Equal(-1, SkillRateSource.FromSwingPermille().Column);
        Assert.Equal(SkillRateKind.LevelColumn, SkillRateSource.FromLevelColumn(0).Kind);
        Assert.Equal(0, SkillRateSource.FromLevelColumn(0).Column);        // 第 0 列合法(边界)
        Assert.Equal(3, SkillRateSource.FromLevelColumn(3).Column);
    }

    [Fact]
    public void ANegativeLevelColumnIsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SkillRateSource.FromLevelColumn(-1));
    }

    [Fact]
    public void TheKindValuesAreFixed()
    {
        Assert.Equal(0, (int)SkillRateKind.None);
        Assert.Equal(1, (int)SkillRateKind.LevelColumn);
        Assert.Equal(2, (int)SkillRateKind.SwingPermille);
    }

    // ------------------------------------------------------------------ 配方上的两个新属性:缺省与复制

    [Fact]
    public void ARecipeWithoutTheNewSettingsHasNoRateSourceAndNoUnwiredItems()
    {
        SkillRecipe plain = new SkillRecipe(900010, new[] { new SkillStageSpec(1, 0, 0, 1, -1, 0) }, -1, -1, -1, -1, 1, false);
        Assert.Same(SkillRateSource.None, plain.RateSource);
        Assert.Empty(plain.UnwiredColumns);
    }

    [Fact]
    public void WithRateSourceAndWithUnwiredReturnCopiesAndLeaveTheOriginalAlone()
    {
        SkillRecipe plain = new SkillRecipe(900010, new[] { new SkillStageSpec(1, 0, 0, 1, -1, 0) }, -1, -1, -1, -1, 1, false);
        SkillRecipe rated = plain.WithRateSource(SkillRateSource.FromLevelColumn(2));
        SkillRecipe listed = rated.WithUnwired(new UnwiredColumn(true, 4, UnwiredCategory.StunChance));

        Assert.NotSame(plain, rated);
        Assert.NotSame(rated, listed);
        Assert.Same(SkillRateSource.None, plain.RateSource);                 // 原件不动
        Assert.Empty(plain.UnwiredColumns);
        Assert.Equal(SkillRateKind.LevelColumn, rated.RateSource.Kind);
        Assert.Empty(rated.UnwiredColumns);                                  // 复制出来的第一份没有被后一次写入波及
        Assert.Equal(SkillRateKind.LevelColumn, listed.RateSource.Kind);     // 后一次复制带着前一次写的变速来源
        UnwiredColumn only = Assert.Single(listed.UnwiredColumns);
        Assert.True(only.IsStatic);
        Assert.Equal(4, only.Index);
        Assert.Equal(UnwiredCategory.StunChance, only.Category);
        Assert.Equal(900010, listed.SkillId);
    }

    [Fact]
    public void TheNewSettingsRejectNull()
    {
        SkillRecipe plain = new SkillRecipe(900010, new[] { new SkillStageSpec(1, 0, 0, 1, -1, 0) }, -1, -1, -1, -1, 1, false);
        Assert.Throws<ArgumentNullException>(() => plain.WithRateSource(null));
        Assert.Throws<ArgumentNullException>(() => plain.WithUnwired(null));
    }

    // ------------------------------------------------------------------ 占位项计数

    private static SkillRecipe WithItems(params UnwiredColumn[] items)
    {
        return new SkillRecipe(900011, new[] { new SkillStageSpec(1, 0, 0, 1, -1, 0) }, -1, -1, -1, -1, 1, false).WithUnwired(items);
    }

    private static readonly UnwiredColumn[] Four =
    {
        new UnwiredColumn(false, 1, UnwiredCategory.StiffnessRatio),
        new UnwiredColumn(true, 1, UnwiredCategory.ObjectParam),
        new UnwiredColumn(true, 2, UnwiredCategory.ObjectParam),
        new UnwiredColumn(true, 3, UnwiredCategory.ObjectHitCap),
    };

    [Theory]
    [InlineData(1, 3)]       // 次数上限 1:与"每个目标只打一次"等价,不算占位
    [InlineData(0, 3)]       // 0 与负数同理(不大于 1)
    [InlineData(-4, 3)]
    [InlineData(2, 4)]       // 2:项目没做多次命中,算占位
    [InlineData(7, 4)]
    public void TheHitCapItemCountsAsAPlaceholderOnlyWhenItsValueIsAboveOne(int cap, int expected)
    {
        SkillDef def = StaticDef(5, 6, 7, cap);
        Assert.Equal(expected, GunnerAttackRules.PlaceholderCount(WithItems(Four), def));
    }

    [Theory]
    [InlineData(1, 5, 3)]    // 普通表次数上限 1(不算占位)、决斗场的表 5:读普通表得 3 项;读成决斗表会变成 4
    [InlineData(5, 1, 4)]    // 普通表 5(算占位)、决斗场的表 1:读普通表得 4 项;读成决斗表会变成 3
    public void TheHitCapItemReadsTheNormalModeStaticTableAndNeverTheDuelTable(int normalCap, int duelCap, int expected)
    {
        SkillDef def = GunnerBuffKit.Def(900004, 1, null, null, null, new[] { 5, 6, 7, normalCap }, new[] { new[] { 1, 1, 1 } }, duelStatics: new[] { 5, 6, 7, duelCap });
        Assert.Equal(expected, GunnerAttackRules.PlaceholderCount(WithItems(Four), def));
    }

    [Fact]
    public void WithoutASkillDefinitionEveryItemCountsAsAPlaceholder()
    {
        Assert.Equal(4, GunnerAttackRules.PlaceholderCount(WithItems(Four), null));
    }

    [Fact]
    public void ANullRecipeHasNoPlaceholdersAndAnEmptyListNeither()
    {
        Assert.Equal(0, GunnerAttackRules.PlaceholderCount(null, StaticDef(1)));
        Assert.Equal(0, GunnerAttackRules.PlaceholderCount(WithItems(), StaticDef(1)));
    }

    [Fact]
    public void OnlyAStaticHitCapItemIsLookedUpAndEveryOtherCategoryAlwaysCounts()
    {
        SkillDef def = StaticDef(0, 0, 0, 1);       // 次数上限位 = 1,但下面这些不是"静态位的次数上限"
        Assert.Equal(1, GunnerAttackRules.PlaceholderCount(WithItems(new UnwiredColumn(false, 3, UnwiredCategory.ObjectHitCap)), def));   // 列位不是静态位:算占位
        Assert.Equal(1, GunnerAttackRules.PlaceholderCount(WithItems(new UnwiredColumn(true, 3, UnwiredCategory.ObjectParam)), def));     // 同下标但不是次数上限:算占位
        Assert.Equal(0, GunnerAttackRules.PlaceholderCount(WithItems(new UnwiredColumn(true, 3, UnwiredCategory.ObjectHitCap)), def));    // 静态位的次数上限 ≤ 1:不算
    }

    [Fact]
    public void TwoHitCapItemsAreJudgedIndependently()
    {
        SkillDef def = StaticDef(1, 9, 0, 0);      // 位 0 = 1(等价),位 1 = 9(占位)
        var items = new[]
        {
            new UnwiredColumn(true, 0, UnwiredCategory.ObjectHitCap),
            new UnwiredColumn(true, 1, UnwiredCategory.ObjectHitCap),
        };
        Assert.Equal(1, GunnerAttackRules.PlaceholderCount(WithItems(items), def));
    }

    [Fact]
    public void AnUnwiredItemRejectsANegativeIndexButTakesZero()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new UnwiredColumn(true, -1, UnwiredCategory.ObjectParam));
        Assert.Equal(0, new UnwiredColumn(false, 0, UnwiredCategory.StunChance).Index);
    }

    // ------------------------------------------------------------------ 取消类别

    [Theory]
    [InlineData(GunnerShotCancelClass.None, false)]
    [InlineData(GunnerShotCancelClass.Unconditional, true)]
    [InlineData(GunnerShotCancelClass.ConditionalOnObject, false)]
    [InlineData(GunnerShotCancelClass.ClassChange, false)]
    [InlineData(GunnerShotCancelClass.AuxiliaryCommand, false)]
    [InlineData(GunnerShotCancelClass.Dedicated, false)]
    public void OnlyTheUnconditionalClassIsLetThroughTheShotChain(GunnerShotCancelClass cancel, bool allowed)
    {
        Assert.Equal(allowed, GunnerShotCancel.Allows(cancel));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    [InlineData(99)]
    [InlineData(int.MaxValue)]
    public void UndefinedClassValuesAreNeverLetThrough(int raw)
    {
        Assert.False(GunnerShotCancel.Allows((GunnerShotCancelClass)raw));
    }

    [Fact]
    public void TheCancelClassNumbersAreFixed()
    {
        Assert.Equal(0, (int)GunnerShotCancelClass.None);
        Assert.Equal(1, (int)GunnerShotCancelClass.Unconditional);
        Assert.Equal(2, (int)GunnerShotCancelClass.ConditionalOnObject);
        Assert.Equal(3, (int)GunnerShotCancelClass.ClassChange);
        Assert.Equal(4, (int)GunnerShotCancelClass.AuxiliaryCommand);
        Assert.Equal(5, (int)GunnerShotCancelClass.Dedicated);
    }

    // ------------------------------------------------------------------ 引擎常量与男女高度

    [Fact]
    public void TheStateCodeConstantsAreTheOnesTheReverseEngineeringNoteFixed()
    {
        // 这些都是枪手系状态码里的立即数(动作下标、帧号、列号、像素),不是 PVF 里的玩法数值;钉住是为了改动时必须有意识地改这一处与它的依据。
        Assert.Equal(35, GunnerAttackRules.S58MotionIndex);
        Assert.Equal(3, GunnerAttackRules.S58ObjectFrame);
        Assert.Equal(65, GunnerAttackRules.S58ForwardX);
        Assert.Equal(0, GunnerAttackRules.S58RecoveryStaticIndex);
        Assert.Equal(3, GunnerAttackRules.S58HitCapStaticIndex);
        Assert.Equal(0, GunnerAttackRules.S58DamageRateColumn);
        Assert.Equal(14, GunnerAttackRules.S33MotionIndex);
        Assert.Equal(3, GunnerAttackRules.S33AttackInfoIndex);
        Assert.Equal(6, GunnerAttackRules.S33DamageRateColumn);
        Assert.Equal(0, GunnerAttackRules.S33DamageFixedColumn);
        Assert.Equal(1, GunnerAttackRules.S33RateColumn);
        Assert.Equal(11, GunnerAttackRules.S30MotionIndex);
        Assert.Equal(1, GunnerAttackRules.S30AttackInfoIndex);
        Assert.Equal(0, GunnerAttackRules.S30DamageRateColumn);
        Assert.Equal(3, GunnerAttackRules.S30DamageFixedColumn);
        Assert.Equal(1, GunnerAttackRules.S30RateColumn);
        Assert.Equal(2, GunnerAttackRules.S30ReservedColumn);
    }

    [Fact]
    public void TheObjectHeightFollowsTheGenderAndTheTwoValuesDiffer()
    {
        Assert.Equal(115, GunnerAttackRules.S58Height(false));
        Assert.Equal(94, GunnerAttackRules.S58Height(true));
        Assert.Equal(GunnerAttackRules.S58HeightMale, GunnerAttackRules.S58Height(false));
        Assert.Equal(GunnerAttackRules.S58HeightFemale, GunnerAttackRules.S58Height(true));
        Assert.NotEqual(GunnerAttackRules.S58Height(false), GunnerAttackRules.S58Height(true));
    }
}
