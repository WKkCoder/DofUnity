using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5b-1 借表机制与"被动威力倍率"的口径(任务书 B.3:被动威力倍率的折算沿用建槽口径【推】):借表的槽取伤害列用出借者的表与出借者学到的等级,
/// 但被动威力倍率仍按<b>借表者自己的技能号</b>登记的链接来算(建槽时 <c>SkillPassivePowerRate.Accumulate</c> 问的是自己的 <c>def.Id</c>,不是出借者的号),
/// 算出来的倍率乘在取到的列值上。用合成数据:借表者 <see cref="AvatarFixture.ChainSkill"/>(配方里带一条指向被动 <see cref="Passive"/> 的显式链接),
/// 出借者 <see cref="Lender"/>(三级,每级六列,第 0 列百分比 810 / 830 / 850、第 5 列固定值 820 / 840 / 860),被动 [static data] 第 0 项 80(倍率 1 + 80 × 0.01 = 1.8)。
/// </summary>
public class SkillBorrowPassivePowerTests
{
    private const int Lender = 9501;
    private const int Passive = 902;

    private static readonly int[][] LenderRows =
    {
        new[] { 810, 17, 311, 3, 3100, 820 },
        new[] { 830, 27, 322, 4, 3200, 840 },
        new[] { 850, 47, 333, 5, 3300, 860 },
    };

    private static ScriptLine Ints(string tag, params int[] values)
    {
        var list = new ScriptValue[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            list[i] = new ScriptValue(ScriptValueKind.Int, values[i], null);
        }
        return new ScriptLine(tag, list);
    }

    private static ScriptLine Type(string text) => new ScriptLine("[type]", new[] { new ScriptValue(ScriptValueKind.String, 0, text) });

    private static SkillDef LenderDef()
    {
        var levelInfo = new List<int> { 6 };
        foreach (int[] row in LenderRows)
        {
            levelInfo.AddRange(row);
        }
        return new SkillDef(Lender, "skill/test/lender" + Lender + ".skl", new[]
        {
            Type("[active]"), Ints("[maximum level]", 10), Ints("[consume MP]", 40, 40), Ints("[cool time]", 9000, 9000), Ints("[level info]", levelInfo.ToArray()),
        });
    }

    private static SkillDef PassiveDef()
    {
        return new SkillDef(Passive, "skill/test/passive" + Passive + ".skl", new[]
        {
            Type("[passive]"), Ints("[executable states]", 0), Ints("[static data]", 80),
        });
    }

    /// <summary>借表者的配方:单段、伤害百分比取 0 列、固定值取 5 列;<paramref name="withLink"/> 为真时带一条指向被动的显式威力链接(登记在借表者自己的号上)。</summary>
    private static SkillRecipe Borrower(bool withLink)
    {
        return new SkillRecipe(AvatarFixture.ChainSkill,
                new[] { new SkillStageSpec(motionIndex: 2, attackInfoIndex: 1, damageRateColumn: 0, damageFixedColumn: 5, effectIndex: -1, effectFrame: 0, slides: false) },
                slideSpeedIndex: -1, slideAccelIndex: -1, forwardSpeedIndex: -1, forwardAccelIndex: -1, chainFromFrame: int.MaxValue, slideFollowsHeldDirection: false,
                passivePowerLinks: withLink ? new[] { new SkillPassivePowerLink(Passive, 0) } : null)
            .WithTableSkill(Lender);
    }

    private static HeroSkills Load(GameData data, SkillRecipe recipe, int ownLevel, int lenderLevel, int passiveLevel)
    {
        CharacterDef chr = data.GetCharacter(0);
        var defs = SkillCatalog.Load(data, 0).Skills.ToList();
        defs.Add(LenderDef());
        defs.Add(PassiveDef());
        var book = new SkillBook(new SkillCatalog(0, defs));
        book.SetGiven(SkillGrants.Read(chr.Tags.Lines, 0));
        var levels = book.Learned.ToList();
        levels.Add(new KeyValuePair<int, int>(AvatarFixture.ChainSkill, ownLevel));
        levels.Add(new KeyValuePair<int, int>(Lender, lenderLevel));
        if (passiveLevel > 0)
        {
            levels.Add(new KeyValuePair<int, int>(Passive, passiveLevel));
        }
        book.Restore(levels, new[] { new KeyValuePair<int, int>(0, AvatarFixture.ChainSkill) }, 0, 0);
        return HeroSkills.Create(data, chr, 0, book, new SkillRecipes(new[] { recipe }));
    }

    private static HeroStrikeInfo StrikeOf(bool withLink, int ownLevel, int lenderLevel, int passiveLevel)
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        HeroSkills skills = Load(new GameData(new PvfScriptSource(assets.Pvf)), Borrower(withLink), ownLevel, lenderLevel, passiveLevel);
        return skills.SlotOf(SkillKeys.A).StrikeAt(0).Value;
    }

    [Theory]
    // 借表者等级, 出借者等级, 被动等级, 百分比, 固定值
    [InlineData(1, 1, 0, 810, 820)]        // 没学被动:倍率 1,出借者的列原样
    [InlineData(1, 2, 0, 830, 840)]
    [InlineData(1, 1, 1, 1458, 1476)]      // 学了被动:出借者的列 × 1.8(810 × 1.8、820 × 1.8)
    [InlineData(1, 2, 1, 1494, 1512)]      // 830 × 1.8、840 × 1.8
    [InlineData(2, 3, 1, 1530, 1548)]      // 850 × 1.8、860 × 1.8;借表者自己的等级(2)不进来
    public void ThePassiveBonusOfTheBorrowersOwnLinkScalesTheColumnsTakenFromTheLender(int ownLevel, int lenderLevel, int passiveLevel, int percent, int fixedPart)
    {
        HeroStrikeInfo strike = StrikeOf(withLink: true, ownLevel, lenderLevel, passiveLevel);
        Assert.Equal(percent, strike.SkillRatePercent);
        Assert.Equal(fixedPart, strike.SkillFixed);
    }

    [Theory]
    [InlineData(1, 2, 1)]
    [InlineData(2, 3, 1)]
    public void WithoutALinkOnTheBorrowersOwnIdTheLearnedPassiveDoesNotTouchTheBorrowedColumns(int ownLevel, int lenderLevel, int passiveLevel)
    {
        // 被动学到了,但借表者的配方里没有登记指向它的链接(链接按借表者自己的号登记,出借者的号上有没有链接与这里无关):倍率仍是 1
        HeroStrikeInfo strike = StrikeOf(withLink: false, ownLevel, lenderLevel, passiveLevel);
        Assert.Equal(LenderRows[lenderLevel - 1][0], strike.SkillRatePercent);
        Assert.Equal(LenderRows[lenderLevel - 1][5], strike.SkillFixed);
    }
}
