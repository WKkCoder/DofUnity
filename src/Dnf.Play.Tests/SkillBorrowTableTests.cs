using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5b-1 的借表机制(<see cref="SkillRecipe.TableSkillId"/>、<see cref="HeroSkillSlot.TableDef"/> 一族):一条配方可以登记"取等级列用另一条技能的 .skl 与学到的等级"
/// (原版里 S31 直放取 S30 的技能信息与等级,E-595、E-598)。本文件只测机制本身,用合成数据,不碰任何真实技能登记:
/// 借表者是合成角色的多段技能(<see cref="AvatarFixture.ChainSkill"/>,自己的 [level info] 四列:第 1 级 (150, 250, 30, 50)、第 2 级 (180, 300, 40, 60);耗蓝 20、冷却 3000),
/// 出借者是本文件追加进技能目录的合成技能 <see cref="Lender"/>(六列、三级,耗蓝 40、冷却 9000,每个数都编得与借表者的两两不同,读错表、读错等级一眼看得出)。
/// <para>
/// 出借者的 [level info](列:0 伤害百分比、1 发动速度增加率、2 眩晕几率、3 眩晕等级、4 眩晕持续、5 固定值):
/// 第 1 级 (810, 17, 311, 3, 3100, 820)、第 2 级 (830, 27, 322, 4, 3200, 840)、第 3 级 (850, 47, 333, 5, 3300, 860)。
/// 借表的配方取 0 列当伤害百分比、5 列当固定值、1 列当变速、2 到 4 列当眩晕三项;借表者自己的表只有 4 列,所以它自己的第 5 列与第 4 列读出来是 0(<c>SkillLevelTable.Get</c> 越界取 0)。
/// </para>
/// </summary>
public partial class SkillBorrowTableTests
{
    /// <summary>出借者的技能号(合成,与固定件里的技能号不撞)。</summary>
    private const int Lender = 9501;

    /// <summary>一个技能目录里查不到的技能号(借一个不存在的技能)。</summary>
    private const int Ghost = 9599;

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

    private static ScriptLine Active() => new ScriptLine("[type]", new[] { new ScriptValue(ScriptValueKind.String, 0, "[active]") });

    private static SkillDef LenderDef()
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
            Ints("[level info]", levelInfo.ToArray()),
        });
    }

    /// <summary>
    /// 借表者的配方:单段,动作 2(四帧各 100 毫秒,共 400)、攻击信息 1;伤害百分比取 0 列、固定值取 5 列;动画变速取第 1 列;眩晕三项取 2、3、4 列。
    /// <paramref name="tableSkillId"/> 为 0 就是不借表(对照组:读自己的表)。
    /// </summary>
    private static SkillRecipe Borrower(int tableSkillId)
    {
        SkillRecipe recipe = new SkillRecipe(AvatarFixture.ChainSkill,
                new[] { new SkillStageSpec(motionIndex: 2, attackInfoIndex: 1, damageRateColumn: 0, damageFixedColumn: 5, effectIndex: -1, effectFrame: 0, slides: false) },
                slideSpeedIndex: -1, slideAccelIndex: -1, forwardSpeedIndex: -1, forwardAccelIndex: -1, chainFromFrame: int.MaxValue, slideFollowsHeldDirection: false)
            .WithRateSource(SkillRateSource.FromLevelColumn(1))
            .WithUnwired(
                new UnwiredColumn(false, 2, UnwiredCategory.StunChance),
                new UnwiredColumn(false, 3, UnwiredCategory.StunLevel),
                new UnwiredColumn(false, 4, UnwiredCategory.StunDuration));
        return tableSkillId == 0 ? recipe : recipe.WithTableSkill(tableSkillId);
    }

    /// <summary>
    /// 在合成数据上建技能表:借表者放在快捷格 0(键 A)、学到 <paramref name="ownLevel"/> 级;出借者学到 <paramref name="lenderLevel"/> 级(0 或负数 = 没学);
    /// <paramref name="lenderInCatalog"/> 为假时技能目录里不放出借者的定义(它的号借不到任何 .skl)。<paramref name="lenderDef"/> 给了就用它当出借者的定义(带 [static data] 的变体见 SkillBorrowTableTests.Sites.cs)。
    /// </summary>
    private static HeroSkills Load(GameData data, SkillRecipe recipe, int ownLevel, int lenderLevel, bool lenderInCatalog = true, SkillDef lenderDef = null)
    {
        CharacterDef chr = data.GetCharacter(0);
        var defs = SkillCatalog.Load(data, 0).Skills.ToList();
        if (lenderInCatalog)
        {
            defs.Add(lenderDef ?? LenderDef());
        }
        var book = new SkillBook(new SkillCatalog(0, defs));
        book.SetGiven(SkillGrants.Read(chr.Tags.Lines, 0));
        var levels = book.Learned.ToList();
        levels.Add(new KeyValuePair<int, int>(AvatarFixture.ChainSkill, ownLevel));
        if (lenderLevel > 0)
        {
            levels.Add(new KeyValuePair<int, int>(Lender, lenderLevel));
        }
        book.Restore(levels, new[] { new KeyValuePair<int, int>(0, AvatarFixture.ChainSkill) }, 0, 0);
        return HeroSkills.Create(data, chr, 0, book, new SkillRecipes(new[] { recipe }));
    }

    private static TownHero NewHero(DnfAssets assets)
    {
        AvatarClass cls = AvatarClass.FromChr(assets, AvatarFixture.ChrPath, AvatarFixture.JobTag);
        AvatarOutfit outfit = AvatarOutfit.CreateDefault(assets, cls, AvatarFixture.EquipRoot, AvatarFixture.WeaponEqu);
        return TownHero.Create(assets, AvatarFixture.ActionChrPath, outfit, new List<WorldRect>(), 100, 50, false, TownHero.DungeonRestTag);
    }

    private static HeroVitals Vitals(int mp) => new HeroVitals(1, 100, mp, 0, 0, 0);

    /// <summary>从起手那一步算起,到主角离开技能状态一共走了几个 10 毫秒步(走到 <paramref name="cap"/> 还没离开就让测试失败)。</summary>
    private static int StepsUntilTheSkillEnds(TownHero hero, int cap = 200)
    {
        int steps = 0;
        while (hero.Motion == HeroMotion.Skill)
        {
            Assert.True(steps < cap, "走了 " + cap + " 步技能还没结束");
            hero.Update(10, 0, 0);
            steps++;
        }
        return steps;
    }

    // ------------------------------------------------------------------ 对照组:不借表,读自己的表(与以前逐位一致)

    [Theory]
    // 借表者等级, 百分比, 固定值, 眩晕几率, 眩晕等级, 眩晕持续
    [InlineData(1, 150, 0, 30, 50, 0)]
    [InlineData(2, 180, 0, 40, 60, 0)]
    public void ARecipeWithoutATableSkillReadsItsOwnTableAtItsOwnLevelAsBefore(int level, int percent, int fixedPart, int stunChance, int stunLevel, int stunDuration)
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        HeroSkills skills = Load(new GameData(new PvfScriptSource(assets.Pvf)), Borrower(0), level, lenderLevel: 3);
        HeroSkillSlot slot = skills.SlotOf(SkillKeys.A);

        Assert.Equal(0, slot.Recipe.TableSkillId);                          // 缺省不借表
        Assert.Null(slot.TableDef);                                         // 不借表的槽不记被借技能
        Assert.Equal(0, slot.TableLevel);
        Assert.False(slot.TableMissing);                                    // 不借表就谈不上"缺"
        Assert.Same(slot.Def, slot.ColumnDef);                              // 取列用的就是自己的定义……
        Assert.Equal(level, slot.ColumnLevel);                              // ……与自己学到的等级
        HeroStrikeInfo strike = slot.StrikeAt(0).Value;
        Assert.Equal(percent, strike.SkillRatePercent);                     // 自己的 0 列:150 / 180
        Assert.Equal(fixedPart, strike.SkillFixed);                         // 自己的表只有 4 列,第 5 列越界读 0
        ActiveStatusEntry stun = Assert.Single(strike.MonsterStatuses);      // 眩晕几率为正才产生槽:自己的 2 列 30 / 40(列值是千分数,槽里是百分数 3% / 4%:MS-1-F2)
        Assert.Equal(MonsterStatusRules.ChanceFromColumn(stunChance), stun.Probability);
        Assert.Equal(stunLevel, stun.Level);                                // 自己的 3 列 50 / 60
        Assert.Equal(stunDuration, stun.Duration);                          // 自己没有第 4 列:0
    }

    [Fact]
    public void ARecipeWithoutATableSkillRunsItsAnimationAtItsOwnRateColumn()
    {
        // 自己的第 1 列 250 → r = 3.5,四百毫秒的动画 ⌈400 ÷ 3.5⌉ = 115 毫秒 → 11.5 步取 12(借表的同形配方在下面一个测试里是 28 到 35 步,差一个数量级)
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        HeroSkills skills = Load(new GameData(new PvfScriptSource(assets.Pvf)), Borrower(0), ownLevel: 1, lenderLevel: 3);
        TownHero hero = NewHero(assets);
        Assert.Equal(SkillCastResult.Cast, skills.Cast(skills.SlotOf(SkillKeys.A), hero));
        Assert.Equal(12, StepsUntilTheSkillEnds(hero));
    }

    // ------------------------------------------------------------------ 借表:所有等级列取被借技能的表与被借技能的等级

    [Theory]
    // 借表者等级, 出借者等级, 百分比, 固定值, 眩晕几率, 眩晕等级, 眩晕持续, 离开技能的步数(r = 1 + 列 1 × 0.01)
    [InlineData(1, 1, 810, 820, 311, 3, 3100, 35)]    // r = 1.17:⌈400 ÷ 1.17⌉ = 342 毫秒 → 34.2 步取 35
    [InlineData(1, 2, 830, 840, 322, 4, 3200, 32)]    // r = 1.27:⌈314.96⌉ = 315 → 31.5 取 32
    [InlineData(1, 3, 850, 860, 333, 5, 3300, 28)]    // r = 1.47:⌈272.1⌉ = 273 → 27.3 取 28
    [InlineData(2, 1, 810, 820, 311, 3, 3100, 35)]    // 借表者升到 2 级,出借者还是 1 级:数字一个都不变(借的是出借者的等级)
    [InlineData(2, 3, 850, 860, 333, 5, 3300, 28)]    // 两边等级不同(2 与 3):取的是 3 级那一行,不是 2 级那一行
    public void ABorrowingRecipeReadsTheLendersTableAtTheLendersLevelForEveryLevelColumn(int ownLevel, int lenderLevel, int percent, int fixedPart, int stunChance, int stunLevel, int stunDuration, int endSteps)
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        HeroSkills skills = Load(new GameData(new PvfScriptSource(assets.Pvf)), Borrower(Lender), ownLevel, lenderLevel);
        HeroSkillSlot slot = skills.SlotOf(SkillKeys.A);

        Assert.Equal(Lender, slot.Recipe.TableSkillId);
        Assert.Equal(AvatarFixture.ChainSkill, slot.SkillId);               // 槽还是借表者自己的
        Assert.Equal(ownLevel, slot.Level);                                 // 自己的等级不被改
        Assert.NotNull(slot.TableDef);
        Assert.Equal(Lender, slot.TableDef.Id);                             // 被借技能的定义
        Assert.Equal(lenderLevel, slot.TableLevel);                         // 被借技能学到的等级
        Assert.Same(slot.TableDef, slot.ColumnDef);
        Assert.Equal(lenderLevel, slot.ColumnLevel);
        Assert.False(slot.TableMissing);

        HeroStrikeInfo strike = slot.StrikeAt(0).Value;
        Assert.Equal(percent, strike.SkillRatePercent);                     // 出借者的 0 列(不是自己的 150 / 180,也不是出借者表按自己等级取的行)
        Assert.Equal(fixedPart, strike.SkillFixed);                         // 出借者的 5 列(自己的表没有这一列,读错了会得到 0)
        ActiveStatusEntry stun = Assert.Single(strike.MonsterStatuses);      // 眩晕三项取出借者的 2、3、4 列(自己的 4 列表里那三列是 30 / 50 / 空);几率列是千分数,槽里折成百分数(MS-1-F2)
        Assert.Equal(MonsterStatusRules.ChanceFromColumn(stunChance), stun.Probability);
        Assert.Equal(stunLevel, stun.Level);
        Assert.Equal(stunDuration, stun.Duration);

        TownHero hero = NewHero(assets);
        Assert.Equal(SkillCastResult.Cast, skills.Cast(slot, hero));
        Assert.Equal(endSteps, StepsUntilTheSkillEnds(hero));               // 变速取出借者的第 1 列(自己的是 250 / 300,会在 12 / 10 步就结束)
    }

    [Fact]
    public void TheCostAndTheCooldownStayTheBorrowersOwnAndAreSpentOnceAtTheBorrowersOwnSlot()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        HeroSkills skills = Load(new GameData(new PvfScriptSource(assets.Pvf)), Borrower(Lender), ownLevel: 1, lenderLevel: 2);
        HeroSkillSlot slot = skills.SlotOf(SkillKeys.A);
        Assert.Equal(20, slot.ConsumeMp);                                   // 借表者自己的耗蓝 20(出借者的是 40)
        Assert.Equal(3000.0, slot.CooldownMs);                              // 自己的冷却 3000(出借者的是 9000)
        Assert.Equal(20, slot.EffectiveConsumeMp);

        HeroVitals vitals = Vitals(100);
        Assert.Equal(SkillCastResult.Cast, skills.Cast(slot, NewHero(assets), vitals));
        Assert.Equal(80, vitals.Mp);                                        // 只扣一次、扣的是自己的 20
        Assert.Equal(3000.0, slot.CooldownLeftMs);                          // 冷却启动的是自己的 3000
    }

    [Fact]
    public void TheBorrowedTableIsReadFromTheBookOfTheLenderNotFromTheQuickBar()
    {
        // 出借者没放进快捷栏(本测试里快捷栏只有借表者),只要学到了就能借:借的是技能簿里的等级,不要求出借者在快捷栏里有槽
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        HeroSkills skills = Load(new GameData(new PvfScriptSource(assets.Pvf)), Borrower(Lender), ownLevel: 1, lenderLevel: 3);
        Assert.Null(skills.SlotOfSkill(Lender));                            // 出借者没有槽
        Assert.Equal(850, skills.SlotOf(SkillKeys.A).StrikeAt(0).Value.SkillRatePercent);
    }

    // ------------------------------------------------------------------ 被借的技能没学会 / 读不到 → 放不出(不耗蓝、不进冷却)

    [Fact]
    public void WhenTheLenderIsNotLearnedTheBorrowerCannotBeCastAndSpendsNothing()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        HeroSkills skills = Load(new GameData(new PvfScriptSource(assets.Pvf)), Borrower(Lender), ownLevel: 1, lenderLevel: 0);
        HeroSkillSlot slot = skills.SlotOf(SkillKeys.A);
        Assert.Equal(0, slot.TableLevel);                                   // 簿里没有它的等级
        Assert.NotNull(slot.TableDef);                                      // 定义读得到,只是没学
        Assert.True(slot.TableMissing);

        HeroVitals vitals = Vitals(100);
        TownHero hero = NewHero(assets);
        Assert.Equal(SkillCastResult.NotBound, skills.Cast(slot, hero, vitals));
        Assert.NotEqual(HeroMotion.Skill, hero.Motion);                     // 没进技能动作
        Assert.Equal(100, vitals.Mp);                                       // 不耗蓝
        Assert.Equal(0.0, slot.CooldownLeftMs);                             // 不进冷却
    }

    [Fact]
    public void WhenTheLendersDefinitionCannotBeReadTheBorrowerCannotBeCastEither()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        HeroSkills skills = Load(new GameData(new PvfScriptSource(assets.Pvf)), Borrower(Ghost), ownLevel: 1, lenderLevel: 0);
        HeroSkillSlot slot = skills.SlotOf(SkillKeys.A);
        Assert.Null(slot.TableDef);                                         // 借的技能号目录里没有
        Assert.True(slot.TableMissing);
        HeroVitals vitals = Vitals(100);
        TownHero hero = NewHero(assets);
        Assert.Equal(SkillCastResult.NotBound, skills.Cast(slot, hero, vitals));
        Assert.NotEqual(HeroMotion.Skill, hero.Motion);
        Assert.Equal(100, vitals.Mp);
        Assert.Equal(0.0, slot.CooldownLeftMs);
    }

    [Fact]
    public void ALenderAtLevelOneIsEnoughAndALenderWhoseDefinitionIsMissingFromTheCatalogIsNot()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        var data = new GameData(new PvfScriptSource(assets.Pvf));
        HeroSkillSlot learned = Load(data, Borrower(Lender), ownLevel: 1, lenderLevel: 1).SlotOf(SkillKeys.A);
        Assert.False(learned.TableMissing);                                 // 1 级就够(分界在"大于 0")
        HeroSkillSlot noDef = Load(data, Borrower(Lender), ownLevel: 1, lenderLevel: 1, lenderInCatalog: false).SlotOf(SkillKeys.A);
        Assert.Null(noDef.TableDef);                                        // 目录里没有出借者:定义读不到,即使簿里有等级
        Assert.True(noDef.TableMissing);
    }

    // ------------------------------------------------------------------ 检查顺序:没实现 → (别名)→ 借表缺失 → 冷却 → 魔法值 → 忙

    private static HeroSkillSlot HandMade(int tableSkillId, SkillDef tableDef, int tableLevel)
    {
        var own = new SkillDef(AvatarFixture.ChainSkill, "skill/test/own.skl", new[] { Active(), Ints("[consume MP]", 20, 20), Ints("[cool time]", 3000, 3000) });
        return new HeroSkillSlot(SkillKeys.A, own.Id, 1, own)
        {
            Recipe = Borrower(tableSkillId),
            TableDef = tableDef,
            TableLevel = tableLevel,
        };
    }

    [Fact]
    public void AMissingLenderBlocksBeforeTheCooldownAndBeforeTheMpCheck()
    {
        var table = new HeroSkills(new[] { HandMade(Lender, null, 0) }, null, 2);
        HeroSkillSlot slot = table.SlotOf(SkillKeys.A);
        slot.CooldownLeftMs = 1500;                                         // 冷却中……
        Assert.Equal(SkillCastResult.NotBound, table.Cast(slot, null, Vitals(0)));   // ……魔法值也是 0,仍然报"没绑定"而不是冷却、不是魔法不足
        Assert.Equal(1500.0, slot.CooldownLeftMs);                          // 冷却原样
        slot.CooldownLeftMs = 0;
        Assert.Equal(SkillCastResult.NotBound, table.Cast(slot, null, Vitals(0)));
    }

    [Fact]
    public void ALenderWithoutALevelBlocksEvenWhenItsDefinitionIsPresent()
    {
        var table = new HeroSkills(new[] { HandMade(Lender, LenderDef(), 0) }, null, 2);
        Assert.True(table.SlotOf(SkillKeys.A).TableMissing);
        Assert.Equal(SkillCastResult.NotBound, table.Cast(table.SlotOf(SkillKeys.A), null, Vitals(100)));
        var negative = new HeroSkills(new[] { HandMade(Lender, LenderDef(), -1) }, null, 2);
        Assert.Equal(SkillCastResult.NotBound, negative.Cast(negative.SlotOf(SkillKeys.A), null, Vitals(100)));     // 负等级同样算没学会
    }

    [Fact]
    public void WithTheLenderPresentTheCooldownAndTheMpCheckStillApplyInTheirOwnOrder()
    {
        var table = new HeroSkills(new[] { HandMade(Lender, LenderDef(), 1) }, null, 2);
        HeroSkillSlot slot = table.SlotOf(SkillKeys.A);
        Assert.False(slot.TableMissing);
        slot.CooldownLeftMs = 1500;
        Assert.Equal(SkillCastResult.Cooldown, table.Cast(slot, null, Vitals(0)));   // 借得到表:冷却先于魔法值
        slot.CooldownLeftMs = 0;
        Assert.Equal(SkillCastResult.NoMp, table.Cast(slot, null, Vitals(19)));      // 自己的耗蓝 20,差一点不够(出借者的 40 不起作用)
    }

    [Fact]
    public void ASlotWithoutAnyWayToCastItIsStillNotImplementedBeforeAnyTableCheck()
    {
        // 槽上没有配方、别的放法也没有:没实现排在借表检查之前(借表只存在于配方上,没有配方也就不会"借表缺失")
        var def = new SkillDef(9777, "skill/test/orphan.skl", new[] { Active() });
        var bare = new HeroSkillSlot(SkillKeys.A, 9777, 1, def);
        var table = new HeroSkills(new[] { bare }, null, 2);
        Assert.Equal(SkillCastResult.NotImplemented, table.Cast(bare, null));
        Assert.False(bare.TableMissing);
    }

    // ------------------------------------------------------------------ 配方 API:借表号的合法范围与"复制不改原件"

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ATableSkillIdMustBePositive(int bad)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Borrower(0).WithTableSkill(bad));
    }

    [Fact]
    public void ARecipeCannotBorrowItsOwnTableButCanBorrowAnyOtherPositiveId()
    {
        Assert.Throws<ArgumentException>(() => Borrower(0).WithTableSkill(AvatarFixture.ChainSkill));
        Assert.Equal(1, Borrower(0).WithTableSkill(1).TableSkillId);        // 最小的合法号
        Assert.Equal(Lender + 1, Borrower(Lender).WithTableSkill(Lender + 1).TableSkillId);      // 已经借过表的配方可以改借别的
    }

    [Fact]
    public void WithTableSkillCopiesTheRecipeAndKeepsEverythingElse()
    {
        SkillRecipe plain = Borrower(0);
        SkillRecipe borrowing = plain.WithTableSkill(Lender);
        Assert.NotSame(plain, borrowing);
        Assert.Equal(0, plain.TableSkillId);                                // 原件不变
        Assert.Equal(Lender, borrowing.TableSkillId);
        Assert.Equal(plain.SkillId, borrowing.SkillId);
        Assert.Same(plain.Stages, borrowing.Stages);                        // 其余字段原样带过去(浅拷贝同一份段表)
        Assert.Same(plain.RateSource, borrowing.RateSource);
        Assert.Same(plain.UnwiredColumns, borrowing.UnwiredColumns);
    }
}
