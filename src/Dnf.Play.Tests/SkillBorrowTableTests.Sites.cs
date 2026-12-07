using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 借表机制的"每一处取数点"(接力二补,与 <see cref="SkillBorrowTableTests"/> 同一个类的另一半,共用它的合成数据与助手):
/// 主文件的借表配方只有一段、自带攻击信息、没有逐段倍率,覆盖不到 <c>HeroSkills.MakeSlot</c> 里其余几处取数——
/// 逐段倍率(<see cref="SkillBodyHitSpec.Scales"/> 读 [static data] 的哪一份)、不带攻击信息只带伤害列的段、关键帧标志事件换的命中、蓄力跳跃重武装窗口的命中、放出对象的命中,
/// 以及 <see cref="HeroSkillSlot.TableMissing"/> 的两个子条件("读不到定义"与"没学会")各自单独成立的情形。
/// <para>
/// 数据(同主文件,每个数都与借表者自己的不同,读错表、读错等级一眼看得出):出借者 [level info] 第 1 级 (810, 17, 311, 3, 3100, 820)、第 3 级 (850, 47, 333, 5, 3300, 860);
/// 借表者自己的 [level info] 只有 4 列,第 1 级 (150, 250, 30, 50),第 5 列读出来是 0;借表者自己的 [static data] 第 0 个数是 200(合成技能脚本),
/// 本文件的出借者另带 [static data] (50, 40)。借表的配方取 0 列当伤害百分比、5 列当固定值,出借者学到 3 级、借表者 1 级。
/// </para>
/// </summary>
public partial class SkillBorrowTableTests
{
    /// <summary>出借者带 [static data] 的变体(其余同 <see cref="LenderDef"/>)。</summary>
    private static SkillDef LenderDefWithStatic(params int[] statics)
    {
        var levelInfo = new List<int> { 6 };
        foreach (int[] row in LenderRows)
        {
            levelInfo.AddRange(row);
        }
        return new SkillDef(Lender, "skill/test/lender" + Lender + ".skl", new[]
        {
            Active(),
            Ints("[maximum level]", 10),
            Ints("[consume MP]", 40, 40),
            Ints("[cool time]", 9000, 9000),
            Ints("[static data]", statics),
            Ints("[level info]", levelInfo.ToArray()),
        });
    }

    private static SkillStageSpec StageOf(int attackInfoIndex, SkillFlagEvent[] events = null)
    {
        return new SkillStageSpec(motionIndex: 2, attackInfoIndex: attackInfoIndex, damageRateColumn: 0, damageFixedColumn: 5, effectIndex: -1, effectFrame: 0,
            flagEvents: events, slides: false);
    }

    private static SkillRecipe ShapedBorrower(int tableSkillId, SkillStageSpec[] stages, SkillBodyHitSpec body = null, IEnumerable<SkillObjectSpec> objects = null,
        SkillHopSpec hop = null)
    {
        SkillRecipe recipe = new SkillRecipe(AvatarFixture.ChainSkill, stages, slideSpeedIndex: -1, slideAccelIndex: -1, forwardSpeedIndex: -1, forwardAccelIndex: -1,
            chainFromFrame: int.MaxValue, slideFollowsHeldDirection: false, objects: objects, hop: hop, bodyHit: body);
        return tableSkillId == 0 ? recipe : recipe.WithTableSkill(tableSkillId);
    }

    private static HeroSkillSlot SlotOf(SkillRecipe recipe, int ownLevel, int lenderLevel)
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        return Load(new GameData(new PvfScriptSource(assets.Pvf)), recipe, ownLevel, lenderLevel, lenderDef: LenderDefWithStatic(50, 40)).SlotOf(SkillKeys.A);
    }

    private static SkillBodyHitSpec ScaleOnStageZero() => new SkillBodyHitSpec(scales: new[] { new SkillStageScale(0, 0) });

    // ------------------------------------------------------------------ 逐段倍率:读被借技能的 [static data]

    [Theory]
    [InlineData(1)]       // 自带攻击信息的段
    [InlineData(-1)]      // 不带攻击信息、只带伤害列的段(空中攻击强化一类的写法)
    public void AStageScaleOfABorrowingRecipeReadsTheLendersStaticDataAndScalesTheLendersColumn(int attackInfoIndex)
    {
        // 出借者 3 级 0 列 850、[static data][0] = 50 → 850 × 0.5 = 425;借表者自己的 [static data][0] 是 200,读错了会得到 850 × 2 = 1700;不乘倍率就是 850
        HeroStrikeInfo strike = SlotOf(ShapedBorrower(Lender, new[] { StageOf(attackInfoIndex) }, ScaleOnStageZero()), ownLevel: 1, lenderLevel: 3).StrikeAt(0).Value;
        Assert.Equal(425, strike.SkillRatePercent);
        Assert.Equal(860, strike.SkillFixed);                               // 固定值不吃倍率,仍是出借者 3 级的 5 列
    }

    [Theory]
    [InlineData(1, 300)]      // 对照:不借表的配方读自己的 [static data][0] = 200:自己的 0 列 150 × 2 = 300
    [InlineData(-1, 300)]
    public void ARecipeWithoutATableSkillScalesItsOwnColumnWithItsOwnStaticData(int attackInfoIndex, int percent)
    {
        HeroStrikeInfo strike = SlotOf(ShapedBorrower(0, new[] { StageOf(attackInfoIndex) }, ScaleOnStageZero()), ownLevel: 1, lenderLevel: 3).StrikeAt(0).Value;
        Assert.Equal(percent, strike.SkillRatePercent);
        Assert.Equal(0, strike.SkillFixed);                                 // 自己只有 4 列:第 5 列读 0
    }

    // ------------------------------------------------------------------ 不带攻击信息、只带伤害列的段:两列都取被借技能的

    [Theory]
    [InlineData(1, 810, 820)]
    [InlineData(3, 850, 860)]
    public void AStageWithoutItsOwnStrikeStillReadsBothDamageColumnsFromTheLenderAtTheLendersLevel(int lenderLevel, int percent, int fixedPart)
    {
        HeroStrikeInfo strike = SlotOf(ShapedBorrower(Lender, new[] { StageOf(-1) }), ownLevel: 2, lenderLevel: lenderLevel).StrikeAt(0).Value;
        Assert.Equal(percent, strike.SkillRatePercent);                     // 自己 2 级的 0 列是 180,5 列没有(0):读自己的表会得到 (180, 0)
        Assert.Equal(fixedPart, strike.SkillFixed);
    }

    [Fact]
    public void AStageWithoutItsOwnStrikeOfANonBorrowingRecipeReadsItsOwnTable()
    {
        HeroStrikeInfo strike = SlotOf(ShapedBorrower(0, new[] { StageOf(-1) }), ownLevel: 2, lenderLevel: 3).StrikeAt(0).Value;
        Assert.Equal((180, 0), (strike.SkillRatePercent, strike.SkillFixed));
    }

    // ------------------------------------------------------------------ 关键帧标志事件换的命中

    [Fact]
    public void AKeyFrameEventOfABorrowingRecipeTakesItsDamageColumnsFromTheLender()
    {
        var events = new[] { new SkillFlagEvent(flag: 1, attackInfoIndex: 1, damageRateColumn: 0, damageFixedColumn: 5) };
        HeroSkillSlot slot = SlotOf(ShapedBorrower(Lender, new[] { StageOf(1, events) }), ownLevel: 1, lenderLevel: 3);
        HeroStrikeInfo changed = slot.FlagStrikes[0][0].Value;
        Assert.Equal((850, 860), (changed.SkillRatePercent, changed.SkillFixed));      // 出借者 3 级的 0 列与 5 列(自己 1 级是 150 与 0)
        HeroStrikeInfo plain = slot.StrikeAt(0).Value;
        Assert.Equal((850, 860), (plain.SkillRatePercent, plain.SkillFixed));          // 这一段原来的命中同一份表
    }

    [Fact]
    public void AKeyFrameEventOfARecipeWithoutATableSkillTakesItsOwnColumns()
    {
        var events = new[] { new SkillFlagEvent(flag: 1, attackInfoIndex: 1, damageRateColumn: 0, damageFixedColumn: 5) };
        HeroStrikeInfo changed = SlotOf(ShapedBorrower(0, new[] { StageOf(1, events) }), ownLevel: 1, lenderLevel: 3).FlagStrikes[0][0].Value;
        Assert.Equal((150, 0), (changed.SkillRatePercent, changed.SkillFixed));
    }

    // ------------------------------------------------------------------ 蓄力跳跃的重武装窗口

    private static SkillHopSpec Hop() => new SkillHopSpec(holdMinIndex: 0, holdMaxIndex: 1, distanceMinIndex: 0, distanceMaxIndex: 1, heightMinIndex: 0, heightMaxIndex: 1,
        speedMinIndex: 0, speedMaxIndex: 1, hitsMinIndex: 0, hitsMaxIndex: 1, riseFrame: 1, landFrame: 2, hitStartFrame: 1, hitEndFrame: 2, repeatAttackInfoIndex: 1);

    [Fact]
    public void TheRearmWindowOfABorrowingHopRecipeUsesTheLendersColumnsOfTheJumpStage()
    {
        var stages = new[] { StageOf(-1), StageOf(1) };                      // 第 0 段是蓄力姿势(没有命中),第 1 段是跳跃(带两个伤害列)
        HeroStrikeInfo repeat = SlotOf(ShapedBorrower(Lender, stages, hop: Hop()), ownLevel: 1, lenderLevel: 3).HopRepeatStrike.Value;
        Assert.Equal((850, 860), (repeat.SkillRatePercent, repeat.SkillFixed));
        HeroStrikeInfo own = SlotOf(ShapedBorrower(0, stages, hop: Hop()), ownLevel: 1, lenderLevel: 3).HopRepeatStrike.Value;
        Assert.Equal((150, 0), (own.SkillRatePercent, own.SkillFixed));      // 对照:不借表读自己的
    }

    // ------------------------------------------------------------------ 放出的对象

    [Fact]
    public void TheObjectsOfABorrowingRecipeReadTheirDamageColumnsFromTheLender()
    {
        // 对象号取目录里没有的号(读不到 .obj:攻击信息退回缺省,只看伤害列)
        var objects = new[] { new SkillObjectSpec(objectId: 987654, stage: 0, frame: 0, damageRateColumn: 0, damageFixedColumn: 5) };
        HeroStrikeInfo borrowed = SlotOf(ShapedBorrower(Lender, new[] { StageOf(1) }, objects: objects), ownLevel: 1, lenderLevel: 3).ObjectStrikes[0];
        Assert.Equal((850, 860), (borrowed.SkillRatePercent, borrowed.SkillFixed));
        HeroStrikeInfo own = SlotOf(ShapedBorrower(0, new[] { StageOf(1) }, objects: objects), ownLevel: 1, lenderLevel: 3).ObjectStrikes[0];
        Assert.Equal((150, 0), (own.SkillRatePercent, own.SkillFixed));
    }

    // ------------------------------------------------------------------ TableMissing 的两个子条件各自单独成立

    [Theory]
    // 有定义, 等级, 缺不缺
    [InlineData(false, 0, true)]
    [InlineData(false, 1, true)]          // 读不到定义,即使(手工摆的)等级为正:放不出
    [InlineData(false, 3, true)]
    [InlineData(false, -2, true)]
    [InlineData(true, 0, true)]           // 有定义、没学会
    [InlineData(true, -1, true)]
    [InlineData(true, 1, false)]          // 有定义、学到 1 级:借得到
    [InlineData(true, 3, false)]
    public void ABorrowedSlotIsMissingWhenEitherTheDefinitionIsUnreadableOrTheLevelIsNotPositive(bool hasDefinition, int level, bool missing)
    {
        var table = new HeroSkills(new[] { HandMade(Lender, hasDefinition ? LenderDef() : null, level) }, null, 2);
        HeroSkillSlot slot = table.SlotOf(SkillKeys.A);
        Assert.Equal(missing, slot.TableMissing);
        // 缺就报"没绑定"(排在冷却与魔法值之前);不缺则往下走到魔法值检查(魔法值 0 < 自己的耗蓝 20)
        Assert.Equal(missing ? SkillCastResult.NotBound : SkillCastResult.NoMp, table.Cast(slot, null, Vitals(0)));
    }

    [Fact]
    public void ASlotWhoseRecipeBorrowsNothingIsNeverMissingWhateverTheTableFieldsHold()
    {
        var table = new HeroSkills(new[] { HandMade(0, null, 0) }, null, 2);
        Assert.False(table.SlotOf(SkillKeys.A).TableMissing);                // 不借表:谈不上缺,即使表字段是空的
    }
}
