using Dnf.Game;
using Dnf.Game.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// 扩展技能栏的显示状态(<see cref="HudStates.IdleExtensionSlots"/>,I-5):六格技能号 + 技能簿 → 底栏要画的状态。
/// 技能号、等级都是合成的(<see cref="OnlineSkillWorld"/> 的枪手职业:主动 231..238、被动 241..244)。
/// </summary>
public class HudExtensionSlotsTests
{
    /// <summary>枪手的技能簿:231 学到 3 级、232 学到 7 级、234 学到 5 级;233 在目录里但没学。</summary>
    private static SkillBook GunnerBook(int level231 = 3)
    {
        var book = new SkillBook(SkillCatalog.Load(OnlineSkillWorld.Data(), OnlineSkillWorld.GunnerJob));
        book.Restore(new[]
        {
            new KeyValuePair<int, int>(231, level231), new KeyValuePair<int, int>(232, 7), new KeyValuePair<int, int>(234, 5),
        }, null, 0, 0);
        return book;
    }

    [Fact]
    public void CellsWithZeroOrAnUnknownIdGetNoStateWhileTheRestKeepTheirCellNumberOrderAndTheBooksLevel()
    {
        SkillBook book = GunnerBook();
        // 格 0:231;格 1:空;格 2:目录里没有的号;格 3:232;格 4:233(目录里有,没学会:等级 0);格 5:234
        List<HudSkillState> states = HudStates.IdleExtensionSlots(new[] { 231, 0, 999999, 232, 233, 234 }, book);

        Assert.Equal(new[] { 0, 3, 4, 5 }, states.Select(s => s.Slot).ToArray());
        Assert.Equal(new[] { 231, 232, 233, 234 }, states.Select(s => s.Def.Id).ToArray());
        Assert.Equal(new[] { 3, 7, 0, 5 }, states.Select(s => s.Level).ToArray());
        Assert.All(states, s =>
        {
            Assert.True(s.Usable);                       // 亮图标
            Assert.Equal(0.0, s.CooldownFraction);       // 没有冷却
            Assert.False(s.LabelGray);                   // 小字不变灰
        });
        Assert.Same(book.Catalog.Find(231), states[0].Def);
    }

    [Fact]
    public void TheLevelComesFromTheGivenBook()
    {
        int[] cells = { 231, 232, 0, 0, 0, 0 };
        Assert.Equal(new[] { 3, 7 }, HudStates.IdleExtensionSlots(cells, GunnerBook(3)).Select(s => s.Level).ToArray());
        Assert.Equal(new[] { 9, 7 }, HudStates.IdleExtensionSlots(cells, GunnerBook(9)).Select(s => s.Level).ToArray());

        // 同一个号在别的职业的目录里不存在:用那本簿子就认不出
        var slayer = new SkillBook(SkillCatalog.Load(OnlineSkillWorld.Data(), OnlineSkillWorld.SlayerJob));
        Assert.Empty(HudStates.IdleExtensionSlots(cells, slayer));
    }

    [Fact]
    public void ASkillIdZeroNeverGetsAStateEvenIfTheCatalogHappensToHaveASkillZero()
    {
        // 目录里有 0 号技能:格里的 0 仍然表示"空",不能把 0 号技能画进空格
        var fx = new Fixture();
        fx.List("skill/skilllist.lst", (0, "t.lst"))
            .List("skill/t.lst", (0, "t/s0.skl"), (7, "t/s7.skl"))
            .Tokens("skill/t/s0.skl", w => w.Tag("[type]").Str("[active]").Tag("[maximum level]").Int(10))
            .Tokens("skill/t/s7.skl", w => w.Tag("[type]").Str("[active]").Tag("[maximum level]").Int(10));
        var book = new SkillBook(SkillCatalog.Load(new GameData(fx.Build()), 0));
        Assert.NotNull(book.Catalog.Find(0));
        Assert.NotNull(book.Catalog.Find(7));

        List<HudSkillState> states = HudStates.IdleExtensionSlots(new[] { 0, 0, 7, 0, 0, 0 }, book);
        Assert.Equal(new[] { 2 }, states.Select(s => s.Slot).ToArray());
        Assert.Equal(7, states[0].Def.Id);
    }

    [Fact]
    public void NullInputsGiveAnEmptyListAndOnlyTheFirstSixCellsAreRead()
    {
        SkillBook book = GunnerBook();
        Assert.Empty(HudStates.IdleExtensionSlots(null, book));
        Assert.Empty(HudStates.IdleExtensionSlots(new[] { 231, 232 }, null));
        Assert.Empty(HudStates.IdleExtensionSlots(new int[0], book));

        // 不足六格照样读;多出来的第 7、8 个忽略(它们的号码是认得的)
        Assert.Equal(new[] { 0, 1 }, HudStates.IdleExtensionSlots(new[] { 231, 232 }, book).Select(s => s.Slot).ToArray());
        Assert.Equal(new[] { 5 }, HudStates.IdleExtensionSlots(new[] { 0, 0, 0, 0, 0, 234, 231, 232 }, book).Select(s => s.Slot).ToArray());
    }
}
