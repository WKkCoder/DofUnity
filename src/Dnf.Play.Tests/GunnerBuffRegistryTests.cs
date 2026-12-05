using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4(增益九条)的登记表:枪手系两个职业各登记五条限时增益(匿名号 S21 到 S25,状态 0x11)与四条弹药制增益(S04 S05 S06 S10,状态 0x0d)。
/// 这里钉住登记的形状(列号、显示倍率、取值方式、生效条件、未接线项的个数与类别词、持有物规格的列号与模式序号),测试里只用匿名号,不出现真实的 (职业, 技能号);
/// 取到的技能号只用来互相比较,不写死。
/// </summary>
public sealed class GunnerBuffRegistryTests
{
    private static readonly int[] Gunners = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };
    private static readonly string[] BuffLabels = { "S21", "S22", "S23", "S24", "S25" };
    private static readonly string[] ThrowLabels = { "S04", "S05", "S06", "S10" };

    private static BuffRecipe BuffOf(int job, string label)
    {
        return SkillRecipes.Default.AllJobBuffs.Single(e => e.Job == job && e.Recipe.Label == label).Recipe;
    }

    private static ThrowRecipe ThrowOf(int job, string label)
    {
        return SkillRecipes.Default.AllJobThrows.Single(e => e.Job == job && e.Recipe.Label == label).Recipe;
    }

    private static int[] IdsOf(int job)
    {
        return BuffLabels.Select(l => BuffOf(job, l).SkillId).Concat(ThrowLabels.Select(l => ThrowOf(job, l).SkillId)).ToArray();
    }

    // ------------------------------------------------------------------ 表的形状

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void EachGunnerJobRegistersTheSameNineLabeledEntries(int job)
    {
        Assert.Equal(BuffLabels, SkillRecipes.Default.AllJobBuffs.Where(e => e.Job == job && e.Recipe.Label.Length > 0).Select(e => e.Recipe.Label).OrderBy(l => l).ToArray());
        Assert.Equal(ThrowLabels.OrderBy(l => l), SkillRecipes.Default.AllJobThrows.Where(e => e.Job == job && e.Recipe.Label.Length > 0).Select(e => e.Recipe.Label).OrderBy(l => l));
        Assert.Equal(9, IdsOf(job).Length);

        // 登记表里带匿名号的条目只属于这两个职业,别的职业一条也没有
        Assert.All(SkillRecipes.Default.AllJobBuffs.Where(e => e.Recipe.Label.Length > 0), e => Assert.Contains(e.Job, Gunners));
        Assert.All(SkillRecipes.Default.AllJobThrows.Where(e => e.Recipe.Label.Length > 0), e => Assert.Contains(e.Job, Gunners));
    }

    [Fact]
    public void TheTwoGunnerJobsShareTheSameSkillNumbersAndTheNineNumbersAreDistinct()
    {
        foreach (string label in BuffLabels)
        {
            Assert.Equal(BuffOf(Gunners[0], label).SkillId, BuffOf(Gunners[1], label).SkillId);
        }
        foreach (string label in ThrowLabels)
        {
            Assert.Equal(ThrowOf(Gunners[0], label).SkillId, ThrowOf(Gunners[1], label).SkillId);
        }
        int[] ids = IdsOf(Gunners[0]);
        Assert.Equal(9, ids.Distinct().Count());
        Assert.All(ids, id => Assert.True(id > 0));
    }

    [Fact]
    public void TheNineNumbersDoNotCollideWithTheSharedBaseSkillsAndResolveToTheirOwnRecipes()
    {
        var shared = new HashSet<int>(SkillRecipes.Default.AllBuffs.Select(b => b.SkillId)) { SkillIds.BackStep, SkillIds.QuickStand };
        Assert.Equal(5, shared.Count);
        foreach (int job in Gunners)
        {
            foreach (string label in BuffLabels)
            {
                BuffRecipe recipe = BuffOf(job, label);
                Assert.DoesNotContain(recipe.SkillId, shared);
                Assert.Same(recipe, SkillRecipes.Default.FindBuff(job, recipe.SkillId));       // 共享基类表先查,查不到才轮到本职业的登记
                Assert.Null(SkillRecipes.Default.FindThrow(job, recipe.SkillId));
            }
            foreach (string label in ThrowLabels)
            {
                ThrowRecipe recipe = ThrowOf(job, label);
                Assert.DoesNotContain(recipe.SkillId, shared);
                Assert.Same(recipe, SkillRecipes.Default.FindThrow(job, recipe.SkillId));
                Assert.Null(SkillRecipes.Default.FindBuff(job, recipe.SkillId));
            }
        }
    }

    [Fact]
    public void TheNineAreCastableForTheGunnerJobsOnlyAndTheirSlotsAreNoLongerGrayed()
    {
        foreach (int job in Gunners)
        {
            var skills = new HeroSkills(new HeroSkillSlot[0], null, job);
            foreach (int id in IdsOf(job))
            {
                Assert.True(HeroSkills.IsImplemented(job, id));
                Assert.True(skills.IsSlotImplemented(new HeroSkillSlot(SkillKeys.A, id, 1, null)));       // 灰格规则:登记了就不灰
            }
        }
        // 没有任何登记的职业(这些号在别的职业上本来没有放法)还是灰的
        foreach (int blank in new[] { 3, 6, 8, 10 })
        {
            var skills = new HeroSkills(new HeroSkillSlot[0], null, blank);
            foreach (int id in IdsOf(Gunners[0]))
            {
                Assert.False(HeroSkills.IsImplemented(blank, id));
                Assert.False(skills.IsSlotImplemented(new HeroSkillSlot(SkillKeys.A, id, 1, null)));
            }
        }
        // 首职业与其它登记过 2a 条目的职业不会因此多出放法:枪手系的登记只在枪手系两个职业的作用域里,别的职业就算查到同号的东西也不是这一份
        foreach (int other in new[] { EquipRules.SwordmanJob, 1, 7, 9 })
        {
            foreach (string label in BuffLabels)
            {
                Assert.NotSame(BuffOf(Gunners[0], label), SkillRecipes.Default.FindBuff(other, BuffOf(Gunners[0], label).SkillId));
            }
            foreach (string label in ThrowLabels)
            {
                Assert.NotSame(ThrowOf(Gunners[0], label), SkillRecipes.Default.FindThrow(other, ThrowOf(Gunners[0], label).SkillId));
            }
        }
    }

    [Fact]
    public void EveryRegistrationCarriesAUniqueMachineReadableLabel()
    {
        var labels = SkillRecipes.Default.AllJobBuffs.Select(e => e.Recipe.Label).Concat(SkillRecipes.Default.AllJobThrows.Select(e => e.Recipe.Label))
            .Where(l => l.Length > 0).ToList();
        Assert.Equal(18, labels.Count);                                             // 九条 × 两个职业
        Assert.Equal(9, labels.Distinct().Count());
        Assert.All(labels, l => Assert.Matches("^S[0-9]{2}$", l));
        // 阶段 2a 的老条目没有匿名号(各 8 条增益、2 条投掷),也不带持有物规格
        Assert.Equal(8, SkillRecipes.Default.AllJobBuffs.Count(e => e.Recipe.Label.Length == 0));
        Assert.Equal(2, SkillRecipes.Default.AllJobThrows.Count(e => e.Recipe.Label.Length == 0));
        Assert.All(SkillRecipes.Default.AllJobThrows.Where(e => e.Recipe.Label.Length == 0), e => Assert.Null(e.Recipe.Holding));
    }

    // ------------------------------------------------------------------ 五条限时增益(状态 0x11)

    private static void AssertEntry(BuffStatEntry e, int stat, int staticIndex, int column, double scale, BuffValueMode mode, BuffCondition condition, UnwiredCategory category)
    {
        Assert.Equal((stat, staticIndex, column, scale, mode, condition, category), (e.StatType, e.AmountStaticIndex, e.AmountColumn, e.AmountScale, e.Mode, e.Condition, e.Category));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void TheFiveTimedBuffsReadTheirColumnsFromTheRegisteredPositions(int job)
    {
        GunnerBuffRules.AttackUpStats(GunnerBuffRules.ChosenAttackUp, out int physical, out int magical);

        // S21:攻击力 %(列 1)只在跳跃射击生效,列 2 到 6 是五个枪种的跳跃射击发射数上限(只落表)
        BuffRecipe s21 = BuffOf(job, "S21");
        Assert.Equal((BuffStat)physical, s21.Stat);
        Assert.Equal((0, -1, 1, 1.0, BuffValueMode.Percent, BuffCondition.JumpShotOnly), (s21.DurationColumn, s21.AmountStaticIndex, s21.AmountColumn, s21.AmountScale, s21.PrimaryMode, s21.PrimaryCondition));
        Assert.Equal(6, s21.ExtraStats.Count);
        AssertEntry(s21.ExtraStats[0], magical, -1, 1, 1.0, BuffValueMode.Percent, BuffCondition.JumpShotOnly, UnwiredCategory.None);
        int[] caps = { BuffStatIds.InternalShotCapRevolver, BuffStatIds.InternalShotCapAuto, BuffStatIds.InternalShotCapMusket, BuffStatIds.InternalShotCapHandCannon, BuffStatIds.InternalShotCapBowgun };
        for (int i = 0; i < 5; i++)
        {
            AssertEntry(s21.ExtraStats[i + 1], caps[i], -1, 2 + i, 1.0, BuffValueMode.Sum, BuffCondition.JumpShotOnly, UnwiredCategory.ShotCap);
        }
        Assert.Empty(s21.SkillWhitelist);

        // S22:只有持续时间;没有取数来源,没有额外属性
        BuffRecipe s22 = BuffOf(job, "S22");
        Assert.Equal((0, -1, -1), (s22.DurationColumn, s22.AmountStaticIndex, s22.AmountColumn));
        Assert.Empty(s22.ExtraStats);
        Assert.Empty(s22.AllStatEntries());

        // S23:友方机器人的生命上限 %(列 1)、力量(列 2)、智力(列 3)、移动速度 %(列 4,显示倍率 0.1)——都只落表,无条件
        BuffRecipe s23 = BuffOf(job, "S23");
        Assert.Equal((BuffStat)BuffStatIds.MaxHpPercent, s23.Stat);
        Assert.Equal((0, -1, 1, 1.0, BuffValueMode.Percent, BuffCondition.None, UnwiredCategory.RobotMaxHp),
            (s23.DurationColumn, s23.AmountStaticIndex, s23.AmountColumn, s23.AmountScale, s23.PrimaryMode, s23.PrimaryCondition, s23.PrimaryCategory));
        Assert.Equal(3, s23.ExtraStats.Count);
        AssertEntry(s23.ExtraStats[0], BuffStatIds.InternalRobotStrength, -1, 2, 1.0, BuffValueMode.Sum, BuffCondition.None, UnwiredCategory.RobotStrength);
        AssertEntry(s23.ExtraStats[1], BuffStatIds.InternalRobotIntelligence, -1, 3, 1.0, BuffValueMode.Sum, BuffCondition.None, UnwiredCategory.RobotIntelligence);
        AssertEntry(s23.ExtraStats[2], BuffStatIds.MoveSpeedPercent, -1, 4, 0.1, BuffValueMode.Percent, BuffCondition.None, UnwiredCategory.RobotMoveSpeed);

        // S24:物理暴击伤害(列 1,类型 50,模式钉成加和),只在手持左轮时生效
        BuffRecipe s24 = BuffOf(job, "S24");
        Assert.Equal((BuffStat)BuffStatIds.PhysicalCriticalDamage, s24.Stat);
        Assert.Equal((0, -1, 1, 1.0, BuffValueMode.Sum, BuffCondition.RevolverOnly), (s24.DurationColumn, s24.AmountStaticIndex, s24.AmountColumn, s24.AmountScale, s24.PrimaryMode, s24.PrimaryCondition));
        Assert.Empty(s24.ExtraStats);

        // S25:命中率 %(列 1,显示倍率 0.1,疑似属性号 33,只落表)加攻击力 %(列 2,技能白名单条件,名单现在是空表)
        BuffRecipe s25 = BuffOf(job, "S25");
        Assert.Equal((BuffStat)BuffStatIds.GoodHit, s25.Stat);
        Assert.Equal((0, -1, 1, 0.1, BuffValueMode.Percent, BuffCondition.None, UnwiredCategory.HitRate),
            (s25.DurationColumn, s25.AmountStaticIndex, s25.AmountColumn, s25.AmountScale, s25.PrimaryMode, s25.PrimaryCondition, s25.PrimaryCategory));
        Assert.Equal(2, s25.ExtraStats.Count);
        AssertEntry(s25.ExtraStats[0], physical, -1, 2, 1.0, BuffValueMode.Percent, BuffCondition.SkillWhitelist, UnwiredCategory.None);
        AssertEntry(s25.ExtraStats[1], magical, -1, 2, 1.0, BuffValueMode.Percent, BuffCondition.SkillWhitelist, UnwiredCategory.None);
        Assert.Empty(s25.SkillWhitelist);                                          // 空名单 = 永不生效,内容由 M5 填
    }

    [Fact]
    public void ThePlaceholderColumnsAreCountedPerSkillAndEveryOneCarriesACategoryWord()
    {
        int Placeholders(BuffRecipe r) => r.AllStatEntries().Count(e => !GunnerBuffRules.IsConsumed(e.StatType, e.Mode)) + r.UnwiredColumns.Count;
        foreach (int job in Gunners)
        {
            Assert.Equal(0, Placeholders(BuffOf(job, "S21")));       // 五个枪种的跳跃射击发射数上限(M4X 起有消费者,不再是占位)
            Assert.Equal(1, Placeholders(BuffOf(job, "S22")));       // 浮空力那一列(只记"第 1 列、浮空力",不取数)
            Assert.Equal(4, Placeholders(BuffOf(job, "S23")));       // 机器人的生命上限、力量、智力、移动速度
            Assert.Equal(0, Placeholders(BuffOf(job, "S24")));
            Assert.Equal(1, Placeholders(BuffOf(job, "S25")));       // 命中率
            Assert.Equal(6, BuffLabels.Sum(l => Placeholders(BuffOf(job, l))));

            foreach (string label in BuffLabels)
            {
                BuffRecipe recipe = BuffOf(job, label);
                Assert.All(recipe.AllStatEntries().Where(e => !GunnerBuffRules.IsConsumed(e.StatType, e.Mode)), e => Assert.NotEqual(UnwiredCategory.None, e.Category));
                Assert.All(recipe.UnwiredColumns, c => Assert.NotEqual(UnwiredCategory.None, c.Category));
            }
        }
    }

    [Fact]
    public void TheFloatPowerBuffNeverWritesItsColumnOneMultiplier()
    {
        foreach (int job in Gunners)
        {
            BuffRecipe s22 = BuffOf(job, "S22");
            UnwiredColumn only = Assert.Single(s22.UnwiredColumns);
            Assert.Equal((false, 1, UnwiredCategory.FloatPower), (only.IsStatic, only.Index, only.Category));
            // 配方里没有任何数值来源指向第 1 列,也没有任何倍率
            Assert.DoesNotContain(s22.AllStatEntries(), e => e.AmountColumn == 1);
            Assert.Equal(-1, s22.AmountColumn);
            Assert.Equal(-1, s22.AmountStaticIndex);
        }
    }

    [Fact]
    public void BothCandidatesForTheAttackUpLandingPointAreWiredThroughOneSwitch()
    {
        GunnerBuffRules.AttackUpStats(GunnerBuffRules.AttackUpMapping.MultiplierCell, out int p1, out int m1);
        GunnerBuffRules.AttackUpStats(GunnerBuffRules.AttackUpMapping.PercentSumCell, out int p2, out int m2);
        Assert.Equal((0, 1), (p1, m1));
        Assert.Equal((6, 7), (p2, m2));
        Assert.Equal(GunnerBuffRules.AttackUpMapping.MultiplierCell, GunnerBuffRules.ChosenAttackUp);

        // 两种候选在客户端的消费语义:0 与 1 两种模式都有,6 与 7 只认百分比
        Assert.True(GunnerBuffRules.IsConsumed(0, BuffValueMode.Sum));
        Assert.True(GunnerBuffRules.IsConsumed(1, BuffValueMode.Percent));
        Assert.False(GunnerBuffRules.IsConsumed(6, BuffValueMode.Sum));
        Assert.True(GunnerBuffRules.IsConsumed(6, BuffValueMode.Percent));
        Assert.False(GunnerBuffRules.IsConsumed(7, BuffValueMode.Sum));
        Assert.True(GunnerBuffRules.IsConsumed(7, BuffValueMode.Percent));
        Assert.True(GunnerBuffRules.IsConsumed(50, BuffValueMode.Sum));
        Assert.False(GunnerBuffRules.IsConsumed(50, BuffValueMode.Percent));
        Assert.False(GunnerBuffRules.IsConsumed(13, BuffValueMode.Percent));
        Assert.False(GunnerBuffRules.IsConsumed(33, BuffValueMode.Percent));

        // 登记里的攻击力 % 项跟着这一处开关走:S21 的主属性与额外属性、S25 的两条额外属性
        foreach (int job in Gunners)
        {
            Assert.Equal(p1, (int)BuffOf(job, "S21").Stat);
            Assert.Equal(m1, BuffOf(job, "S21").ExtraStats[0].StatType);
            Assert.Equal(p1, BuffOf(job, "S25").ExtraStats[0].StatType);
            Assert.Equal(m1, BuffOf(job, "S25").ExtraStats[1].StatType);
        }
    }

    [Fact]
    public void TheNewStatIdsAreEngineConstantsAndTheInternalOnesStayAboveTheServerRange()
    {
        Assert.Equal((6, 7, 11, 13, 50), (BuffStatIds.PhysicalAttackPercent, BuffStatIds.MagicalAttackPercent, BuffStatIds.MoveSpeedPercent, BuffStatIds.MaxHpPercent, BuffStatIds.PhysicalCriticalDamage));
        Assert.Equal((200, 201, 202), (BuffStatIds.InternalRobotStrength, BuffStatIds.InternalRobotIntelligence, BuffStatIds.InternalFloatPower));
        Assert.Equal(new[] { 210, 211, 212, 213, 214 },
            new[] { BuffStatIds.InternalShotCapRevolver, BuffStatIds.InternalShotCapAuto, BuffStatIds.InternalShotCapMusket, BuffStatIds.InternalShotCapHandCannon, BuffStatIds.InternalShotCapBowgun });
        // 内部号不与服务端枚举号(0 到 76)、已有的内部号(100、101)撞车,彼此也不撞
        int[] internals = { 200, 201, 202, 210, 211, 212, 213, 214 };
        Assert.Equal(internals.Length, internals.Distinct().Count());
        Assert.All(internals, id => Assert.True(id > 101));
        // 枪种号:0 左轮、1 自动、2 火枪、3 手炮、4 弩;没给枪种是 −1
        Assert.Equal((0, 1, 2, 3, 4, -1), (GunKinds.Revolver, GunKinds.Auto, GunKinds.Musket, GunKinds.HandCannon, GunKinds.Bowgun, GunKinds.Unknown));
    }

    // ------------------------------------------------------------------ 四条弹药制增益(状态 0x0d)的规格

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void TheFourAmmoSkillsRegisterTheTwoPhasePoseAndTheHoldingSpec(int job)
    {
        // 共同点:阶段 0 的时长取施法时间、阶段 1 取 [static data] 第 0 位、姿态选择号 1、没有伤害物体、没有固定传 0 的 70 毫秒兜底
        foreach (string label in ThrowLabels)
        {
            ThrowRecipe t = ThrowOf(job, label);
            Assert.Equal(label, t.Holding.Label);
            Assert.Equal((true, -1, 0, -1, 1, false), (t.ChargeFromCastTime, t.ChargeStaticIndex, t.ShootStaticIndex, t.ArmorStaticIndex, t.PoseSelector, t.UsesZeroChargeFallback));
            Assert.Empty(t.Objects);
            Assert.False(t.AlwaysArmorInCharge);
            Assert.Equal(0, t.Holding.AmmoColumn);
        }

        // 模式序号 S04 → 0、S05 → 1、S06 → 3、S10 → 4(序号 2 空着,未读到谁用)
        Assert.Equal((0, 1, 3, 4), (ThrowOf(job, "S04").Holding.ModeIndex, ThrowOf(job, "S05").Holding.ModeIndex, ThrowOf(job, "S06").Holding.ModeIndex, ThrowOf(job, "S10").Holding.ModeIndex));

        // 列 A / 列 B:S04、S06、S10 是 1 / 2,S05 是 3 / 5;被动加成列:S10 取第 1 列,别的取第 0 列
        Assert.Equal((1, 2, AdditionalPercentKind.Magical, 0), (ThrowOf(job, "S04").Holding.ColumnA, ThrowOf(job, "S04").Holding.ColumnB, ThrowOf(job, "S04").Holding.KindA, ThrowOf(job, "S04").Holding.PassiveColumn));
        Assert.Equal((3, 5, AdditionalPercentKind.Magical, 0), (ThrowOf(job, "S05").Holding.ColumnA, ThrowOf(job, "S05").Holding.ColumnB, ThrowOf(job, "S05").Holding.KindA, ThrowOf(job, "S05").Holding.PassiveColumn));
        Assert.Equal((1, 2, AdditionalPercentKind.Magical, 0), (ThrowOf(job, "S06").Holding.ColumnA, ThrowOf(job, "S06").Holding.ColumnB, ThrowOf(job, "S06").Holding.KindA, ThrowOf(job, "S06").Holding.PassiveColumn));
        Assert.Equal((1, 2, AdditionalPercentKind.Physical, 1), (ThrowOf(job, "S10").Holding.ColumnA, ThrowOf(job, "S10").Holding.ColumnB, ThrowOf(job, "S10").Holding.KindA, ThrowOf(job, "S10").Holding.PassiveColumn));

        // 列 B 落进哪几个条件伤害率(登记数据里的一个枚举字段,【推】):魔法三条落怪物率且要调用方给类型符合,S10 落要塞率
        foreach (string label in new[] { "S04", "S05", "S06" })
        {
            Assert.Equal((ConditionalRateTarget.Monster, true), (ThrowOf(job, label).Holding.TargetB, ThrowOf(job, label).Holding.TargetBNeedsTypeMatch));
        }
        Assert.Equal((ConditionalRateTarget.Fort, false), (ThrowOf(job, "S10").Holding.TargetB, ThrowOf(job, "S10").Holding.TargetBNeedsTypeMatch));

        // 被动技能是同一个,四条共用
        Assert.Single(ThrowLabels.Select(l => ThrowOf(job, l).Holding.PassiveSkillId).Distinct());
        Assert.DoesNotContain(ThrowOf(job, "S04").Holding.PassiveSkillId, IdsOf(job));
    }

    [Fact]
    public void TheAmmoSkillsPutTheirUnwiredColumnsInTheRightPlaces()
    {
        foreach (int job in Gunners)
        {
            // S04:[static data] 第 2、3 位(爆炸次数上限、第二次爆炸攻击比率)只落表
            UnwiredColumn[] s04 = ThrowOf(job, "S04").Holding.Unwired.ToArray();
            Assert.Equal(new[] { (true, 2, UnwiredCategory.ExplosionCap), (true, 3, UnwiredCategory.SecondExplosionRate) }, s04.Select(c => (c.IsStatic, c.Index, c.Category)).ToArray());
            Assert.Empty(ThrowOf(job, "S04").Holding.List);

            // S05:另压入列表的三列(冰冻等级、几率、持续时间),按这个顺序是 [level info] 的列 1、2、4
            UnwiredColumn[] s05 = ThrowOf(job, "S05").Holding.List.ToArray();
            Assert.Equal(new[] { (false, 1, UnwiredCategory.FreezeLevel), (false, 2, UnwiredCategory.FreezeChance), (false, 4, UnwiredCategory.FreezeDuration) },
                s05.Select(c => (c.IsStatic, c.Index, c.Category)).ToArray());
            Assert.Empty(ThrowOf(job, "S05").Holding.Unwired);

            Assert.Empty(ThrowOf(job, "S06").Holding.List);
            Assert.Empty(ThrowOf(job, "S06").Holding.Unwired);
            Assert.Empty(ThrowOf(job, "S10").Holding.List);
            Assert.Empty(ThrowOf(job, "S10").Holding.Unwired);
        }
    }


    // ------------------------------------------------------------------ 变异阶段补:S22 的占位属性号、小构造器的参数校验

    [Fact]
    public void TheFloatPowerBuffTakesTheInternalFloatPowerPlaceholderAsItsPrimaryStatAndNoOtherBuffDoes()
    {
        foreach (int job in Gunners)
        {
            Assert.Equal((BuffStat)BuffStatIds.InternalFloatPower, BuffOf(job, "S22").Stat);
            foreach (string other in new[] { "S21", "S23", "S24", "S25" })
            {
                Assert.NotEqual((BuffStat)BuffStatIds.InternalFloatPower, BuffOf(job, other).Stat);
            }
        }
    }

    [Fact]
    public void TheLabelBuilderRejectsNullButTakesAnEmptyString()
    {
        BuffRecipe recipe = SkillRecipes.GunnerBuffS24(901);
        Assert.Throws<ArgumentNullException>(() => recipe.WithLabel(null));
        Assert.Equal("", recipe.WithLabel("").Label);
        Assert.Equal("X9", recipe.WithLabel("X9").Label);
    }

    [Fact]
    public void TheWhitelistAndUnwiredBuildersRejectNullNamingTheParameterAndTakeEmptyLists()
    {
        BuffRecipe recipe = SkillRecipes.GunnerBuffS24(901);
        Assert.Equal("skillIds", Assert.Throws<ArgumentNullException>(() => recipe.WithWhitelist(null)).ParamName);
        Assert.Equal("items", Assert.Throws<ArgumentNullException>(() => recipe.WithUnwired(null)).ParamName);
        Assert.Empty(recipe.WithWhitelist().SkillWhitelist);
        Assert.Empty(recipe.WithUnwired().UnwiredColumns);
    }

    [Fact]
    public void AnUnwiredColumnRejectsEveryNegativeIndexAndAcceptsZero()
    {
        foreach (bool isStatic in new[] { false, true })
        {
            UnwiredColumn zero = new UnwiredColumn(isStatic, 0, UnwiredCategory.FloatPower);
            Assert.Equal((isStatic, 0, UnwiredCategory.FloatPower), (zero.IsStatic, zero.Index, zero.Category));
            Assert.Throws<ArgumentOutOfRangeException>(() => new UnwiredColumn(isStatic, -1, UnwiredCategory.FloatPower));
            Assert.Throws<ArgumentOutOfRangeException>(() => new UnwiredColumn(isStatic, -2, UnwiredCategory.FloatPower));
        }
    }


    // ------------------------------------------------------------------ 变异扫描补:主属性项的取数来源边界

    [Fact]
    public void ThePrimaryEntryNeedsAnAmountSourceAndColumnZeroAndStaticSlotZeroBothCountAsOne()
    {
        // 主属性有取数来源(静态位下标或列号,下标 0 与列 0 也算)才排进属性项表;两个来源都是 −1(只有持续时间)的,表里没有主属性那一项,额外属性照排
        var extra = new BuffStatEntry(BuffStatIds.PhysicalCriticalDamage, 2, -1);
        var column0 = new BuffRecipe(901, BuffStat.MagicalAttack, 1, -1, 0);
        var static0 = new BuffRecipe(901, BuffStat.MagicalAttack, 1, 0, -1);
        var both = new BuffRecipe(901, BuffStat.MagicalAttack, 1, 3, 4);
        var neither = new BuffRecipe(901, BuffStat.MagicalAttack, 1, -1, -1);
        int stat = (int)BuffStat.MagicalAttack;

        Assert.Equal((stat, -1, 0), column0.AllStatEntries().Select(e => (e.StatType, e.AmountStaticIndex, e.AmountColumn)).Single());
        Assert.Equal((stat, 0, -1), static0.AllStatEntries().Select(e => (e.StatType, e.AmountStaticIndex, e.AmountColumn)).Single());
        Assert.Equal((stat, 3, 4), both.AllStatEntries().Select(e => (e.StatType, e.AmountStaticIndex, e.AmountColumn)).Single());
        Assert.Empty(neither.AllStatEntries());

        // 主属性在前、额外属性在后;主属性没有来源时只剩额外属性
        Assert.Equal(new[] { stat, BuffStatIds.PhysicalCriticalDamage }, column0.WithExtraStats(extra).AllStatEntries().Select(e => e.StatType).ToArray());
        Assert.Equal(new[] { BuffStatIds.PhysicalCriticalDamage }, neither.WithExtraStats(extra).AllStatEntries().Select(e => e.StatType).ToArray());
    }


    // ------------------------------------------------------------------ 变异验收补(TY16):白名单要复制一份,不能与调用方共用同一个数组

    [Fact]
    public void TheWhitelistBuilderCopiesTheCallersArrayAndNeverTouchesTheRecipeItWasCalledOn()
    {
        BuffRecipe plain = SkillRecipes.GunnerBuffS24(901);
        BuffRecipe original = plain.WithWhitelist(905, 906);                  // 调用之前的那个配方:已经带着一份名单
        int[] ids = { 907, 908, 909 };
        BuffRecipe derived = original.WithWhitelist(ids);
        Assert.NotSame(original, derived);
        Assert.Equal(new[] { 907, 908, 909 }, derived.SkillWhitelist.ToArray());

        // 调用之后再去改调用方手里的数组:新配方里的名单不能跟着变(名单要复制,不能与调用方共用同一个数组)
        ids[0] = 991;
        ids[2] = 993;
        Assert.Equal(new[] { 907, 908, 909 }, derived.SkillWhitelist.ToArray());

        // 原配方(调用 WithWhitelist 之前的那个对象)的名单没被动过,更不是新名单;再往前的那个没有名单的配方也没被动过
        Assert.Equal(new[] { 905, 906 }, original.SkillWhitelist.ToArray());
        Assert.Empty(plain.SkillWhitelist);
    }
}
