using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5c-1:单发特殊射击(非挥击变速类)放出时的起手方案——挥击因子、终结弹尾量底数、收尾方式与技能号怎么从槽与规格里取。
/// 直接驱动 <c>HeroSkills.SpecialPlanOf</c> 的合成数据(技能号、列、静态数据全是编的小数,不开主角):
/// 因子 = <see cref="GunnerSpecialShotRules.SwingFactor"/>(被别名的槽或自己的 [level info] 因子列在该槽当前等级的值);尾量底数 = 自己的 [static data] 那一项(负数按 0);
/// 技能数据里另放一段 [pvp] ... [/pvp](数故意取大数),产品代码只该读普通口径。规格里的列号是通用约定(0 也是合法列号),注册表里只用到其中几种,所以这里补齐各种取值。
/// </summary>
public class GunnerSpecialPlanTests
{
    private const int OwnId = 9501;
    private const int SourceId = 9502;

    private static ScriptLine Ints(string tag, params int[] values)
    {
        var list = new ScriptValue[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            list[i] = new ScriptValue(ScriptValueKind.Int, values[i], null);
        }
        return new ScriptLine(tag, list);
    }

    private static ScriptLine Tag(string tag) => new ScriptLine(tag, Array.Empty<ScriptValue>());

    private static ScriptLine Str(string tag, string text) => new ScriptLine(tag, new[] { new ScriptValue(ScriptValueKind.String, 0, text) });

    /// <summary>主动技能:[static data] 与 3 列的 [level info](第 1~3 级各一行),后面再带一段决斗场口径([static data] 与 [level info] 各一份,数故意取大)。</summary>
    private static SkillDef Def(int id, int[] staticData, int[] levelRows)
    {
        var info = new int[levelRows.Length + 1];
        info[0] = 3;
        Array.Copy(levelRows, 0, info, 1, levelRows.Length);
        return new SkillDef(id, "synthetic/q" + id + ".skl", new[]
        {
            Str("[type]", "[active]"),
            Ints("[static data]", staticData),
            Ints("[level info]", info),
            Tag("[pvp]"),
            Ints("[static data]", 9931, 9932, 9933),
            Ints("[level info]", 3, 9941, 9942, 9943, 9944, 9945, 9946, 9947, 9948, 9949),
            Tag("[/pvp]"),
        });
    }

    /// <summary>自己的数据:[static data] (150, 260, 370);第 1~3 级的 3 列:(50, 7, 0)、(60, 9, 0)、(70, 11, 0)。</summary>
    private static SkillDef OwnDef() => Def(OwnId, new[] { 150, 260, 370 }, new[] { 50, 7, 0, 60, 9, 0, 70, 11, 0 });

    /// <summary>被别名的槽的数据:[static data] (111, 222, 333);第 1~3 级的 3 列:(20, 5, 0)、(30, 6, 0)、(40, 8, 0)。</summary>
    private static SkillDef SourceDef() => Def(SourceId, new[] { 111, 222, 333 }, new[] { 20, 5, 0, 30, 6, 0, 40, 8, 0 });

    private static GunnerSpecialShotSpec Spec(int factorColumn, int baseIndex, bool endsStanding = false, int alias = 0)
    {
        return new GunnerSpecialShotSpec(OwnId, GunnerSpecialShotSpec.NoColumn, GunnerSpecialShotSpec.NoColumn, factorColumn, baseIndex, endsStanding, aliasOfSkillId: alias);
    }

    private static HeroSkillSlot Slot(int level, GunnerSpecialShotSpec spec, SkillDef def = null, HeroSkillSlot source = null)
    {
        var slot = new HeroSkillSlot(SkillKeys.A, OwnId, level, def ?? OwnDef());
        slot.Shot = spec;
        slot.MpSourceSlot = source;
        return slot;
    }

    [Theory]
    [InlineData(0, 1, 1.5)]
    [InlineData(0, 2, 1.6)]
    [InlineData(0, 3, 1.7)]
    [InlineData(1, 1, 1.07)]
    [InlineData(1, 2, 1.09)]
    [InlineData(1, 3, 1.11)]
    [InlineData(2, 1, 1.0)]       // 值为 0:不加
    [InlineData(2, 3, 1.0)]
    public void TheFactorIsOnePlusTheSlotsCurrentLevelColumnValueTimesOnePercent(int column, int level, double expected)
    {
        SpecialShotPlan plan = HeroSkills.SpecialPlanOf(Slot(level, Spec(column, GunnerSpecialShotSpec.NoColumn)));
        Assert.Equal(expected, plan.SwingFactor, 9);
    }

    [Fact]
    public void ASpecWithoutAFactorColumnHasFactorOneWhateverTheData()
    {
        foreach (int level in new[] { 1, 2, 3 })
        {
            SpecialShotPlan plan = HeroSkills.SpecialPlanOf(Slot(level, Spec(GunnerSpecialShotSpec.NoColumn, GunnerSpecialShotSpec.NoColumn)));
            Assert.Equal(1.0, plan.SwingFactor);
        }
    }

    [Fact]
    public void AnAliasTakesTheFactorFromItsSourceSlotsDataAndLevelNotItsOwn()
    {
        HeroSkillSlot source = new HeroSkillSlot(SkillKeys.S, SourceId, 3, SourceDef());          // 被别名的槽:3 级,第 0 列 40
        HeroSkillSlot alias = Slot(2, Spec(0, GunnerSpecialShotSpec.NoColumn, alias: SourceId), source: source);   // 自己:2 级、自己的数据第 0 列 60
        Assert.Equal(1.4, HeroSkills.SpecialPlanOf(alias).SwingFactor, 9);
        // 自己的数据在自己的等级是 1.6、在对方的等级是 1.7,对方的数据在自己的等级是 1.3:都不是答案
        HeroSkillSlot alias3 = Slot(3, Spec(1, GunnerSpecialShotSpec.NoColumn, alias: SourceId), source: new HeroSkillSlot(SkillKeys.S, SourceId, 1, SourceDef()));
        Assert.Equal(1.05, HeroSkills.SpecialPlanOf(alias3).SwingFactor, 9);                     // 对方的数据、对方的 1 级、第 1 列 5
    }

    [Fact]
    public void ASlotWithoutSkillDataHasFactorOneAndNoFinisherBaseValueButZero()
    {
        // 自己没有技能数据:因子 1.0,有底数下标时底数按 0(不是没有)
        var slot = new HeroSkillSlot(SkillKeys.A, OwnId, 2, null);
        slot.Shot = Spec(0, 0);
        SpecialShotPlan plan = HeroSkills.SpecialPlanOf(slot);
        Assert.Equal(1.0, plan.SwingFactor);
        Assert.Equal((int?)0, plan.FinisherBase);
        // 被别名的槽没有技能数据:因子 1.0(自己有数据也不用)
        var emptySource = new HeroSkillSlot(SkillKeys.S, SourceId, 2, null);
        HeroSkillSlot alias = Slot(2, Spec(0, 0, alias: SourceId), source: emptySource);
        Assert.Equal(1.0, HeroSkills.SpecialPlanOf(alias).SwingFactor);
        Assert.Equal((int?)150, HeroSkills.SpecialPlanOf(alias).FinisherBase);
    }

    [Theory]
    [InlineData(0, 150)]
    [InlineData(1, 260)]
    [InlineData(2, 370)]
    public void TheFinisherBaseIsTheSlotsOwnStaticDataItemAtTheSpecIndex(int index, int expected)
    {
        Assert.Equal((int?)expected, HeroSkills.SpecialPlanOf(Slot(2, Spec(GunnerSpecialShotSpec.NoColumn, index))).FinisherBase);
        // 是别名也一样:取自己的 [static data],不是被别名槽的
        HeroSkillSlot alias = Slot(2, Spec(GunnerSpecialShotSpec.NoColumn, index, alias: SourceId), source: new HeroSkillSlot(SkillKeys.S, SourceId, 2, SourceDef()));
        Assert.Equal((int?)expected, HeroSkills.SpecialPlanOf(alias).FinisherBase);
    }

    [Fact]
    public void ASpecWithoutABaseIndexHasNoFinisherBase()
    {
        Assert.Null(HeroSkills.SpecialPlanOf(Slot(2, Spec(0, GunnerSpecialShotSpec.NoColumn))).FinisherBase);
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(-1, 0)]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(40, 40)]
    public void ANegativeFinisherBaseIsClampedToZero(int staticItem, int expected)
    {
        SkillDef def = Def(OwnId, new[] { staticItem, 7, 8 }, new[] { 50, 7, 0, 60, 9, 0, 70, 11, 0 });
        Assert.Equal((int?)expected, HeroSkills.SpecialPlanOf(Slot(1, Spec(GunnerSpecialShotSpec.NoColumn, 0), def)).FinisherBase);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheEndingStyleComesFromTheSpecAndTheSkillIdFromTheSlot(bool endsStanding)
    {
        HeroSkillSlot alias = Slot(2, Spec(0, 0, endsStanding, alias: SourceId), source: new HeroSkillSlot(SkillKeys.S, SourceId, 2, SourceDef()));
        SpecialShotPlan plan = HeroSkills.SpecialPlanOf(alias);
        Assert.Equal(endsStanding, plan.EndsStanding);
        Assert.Equal(OwnId, plan.SkillId);                  // 别名也是自己的技能号(放行快照与取消闸门认的是它)
    }
}
