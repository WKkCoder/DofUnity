using Dnf.Game;
using static Dnf.Play.Tests.RoomCombatTests;

namespace Dnf.Play.Tests;

/// <summary>
/// 带上下文的 <see cref="RoomCombatSession.RollFormulaDamage(HeroStrikeInfo, MonsterActor, uint, GunnerShotContext, out bool)"/>(神枪手线 M4):
/// 增益与持有物给出的输入怎样折进攻击者面板与攻击信息、算完怎样还原、不带上下文的旧签名为什么逐位不变。
/// 迷你主角 10 级、面板物攻 50、魔攻 100,装备物攻 30、魔攻 20;防御方 60 级、零防御;公式常量里随机幅度的底与系数都是 0,结果与种子无关。
/// 期望值全是手算,算式写在每条断言旁边:一次不带加成的物理普攻 = (0 + 30) × (50 / 100 + 1) = 45,魔法 = (0 + 20) × (100 / 100 + 1) = 40,
/// 必暴击时再乘默认暴击倍率 1.5。
/// </summary>
public sealed class GunnerRollDamageTests
{
    private const float Never = -1000f;
    private const float Always = 10000f;
    private const int SkillA = 901;
    private const int SkillB = 902;

    private static DamageConstants Constants()
    {
        return new DamageConstants
        {
            PhysicalDamageRate = 100f,
            MagicalDamageRate = 100f,
            PhysicalReduceRate = 20f,
            MagicalReduceRate = 20f,
            CommonElementBase = 100f,
        };
    }

    private static HeroStrikeInfo Physical(float critical = Never)
    {
        return new HeroStrikeInfo(0, 0, false, source: new HitInput(0f, true, AttackKind.Physic, 0f, 0, critical));
    }

    private static HeroStrikeInfo Magical(float critical = Never)
    {
        return new HeroStrikeInfo(0, 0, false, source: new HitInput(0f, true, AttackKind.Magic, 0f, 0, critical));
    }

    private static Arena FormulaArena(int monsterCount = 1, int defenderLevel = 60, bool noDefensePanel = false, int monsterLevel = 1)
    {
        var panel = new HeroPanel(10, 50, 100, new EquipmentStats(30, 20));
        var spawns = new List<(int X, int Y)>();
        for (int i = 0; i < monsterCount; i++)
        {
            spawns.Add((340, 100));
        }
        var strikes = new[] { Physical(), Physical(), Physical() };
        return new Arena(spawns, strikes, hp: 1000, heroPanel: panel, damageConstants: Constants(), defense: noDefensePanel ? null : new DefenderPanel { Level = defenderLevel },
            monsterLevel: monsterLevel);
    }

    private static GunnerShotContext Shot(bool jump = false, int gunKind = GunKinds.Unknown, int skillId = 0, bool usesHolding = false, bool typeMatches = false)
    {
        return new GunnerShotContext(jump, gunKind, skillId, usesHolding, typeMatches);
    }

    private static HeroBuffEntry E(int stat, BuffValueMode mode, BuffCondition condition, double value)
    {
        return new HeroBuffEntry(stat, mode, condition, value);
    }

    /// <summary>挂一个带属性项的增益(主属性取第一项的属性号与数值)。</summary>
    private static void Add(HeroBuffs buffs, int skillId, BuffValueMode primaryMode, int[] whitelist, params HeroBuffEntry[] entries)
    {
        HeroBuff buff = buffs.Apply(skillId, (BuffStat)entries[0].StatType, entries[0].Value, 60000);
        buff.SetDetail(entries, whitelist ?? Array.Empty<int>(), primaryMode);
    }

    private static int Roll(RoomCombatSession s, HeroStrikeInfo strike, GunnerShotContext context, uint seed = 1u)
    {
        return s.RollFormulaDamage(strike, s.Monsters[0], seed, context, out _);
    }

    // ------------------------------------------------------------------ 没有增益的上下文 = 旧签名

    [Fact]
    public void WithoutNewEffectsTheContextOverloadIsBitIdenticalToTheOldOneForEveryStrikeSeedAndBuffState()
    {
        using Arena arena = FormulaArena();
        RoomCombatSession s = arena.Session;
        MonsterActor m = s.Monsters[0];
        HeroStrikeInfo[] strikes = { Physical(), Physical(Always), Magical(), Magical(Always) };
        GunnerShotContext[] contexts =
        {
            default,
            Shot(jump: false, gunKind: GunKinds.Revolver, skillId: SkillA),         // 条件都不成立的上下文(下面挂的增益都是"跳射限定")
            Shot(usesHolding: true, typeMatches: true),                              // 没有持有物:用不用都一样
        };
        var states = new List<Action<HeroBuffs>>
        {
            buffs => { },                                                                                         // 没有任何增益
            buffs => buffs.Apply(SkillA, BuffStat.MagicalAttack, 40, 60000),                                      // E-141 既有的魔法攻击力加和
            buffs => buffs.Apply(SkillA, BuffStat.JumpPower, 15, 60000),                                          // 与伤害无关的既有增益
            buffs => Add(buffs, SkillB, BuffValueMode.Percent, null,                                              // 跳射限定的百分比项:上下文里不是跳射
                E(BuffStatIds.PhysicalAttack, BuffValueMode.Percent, BuffCondition.JumpShotOnly, 100),
                E(BuffStatIds.PhysicalCriticalDamage, BuffValueMode.Sum, BuffCondition.JumpShotOnly, 50)),
            buffs => Add(buffs, SkillB, BuffValueMode.Percent, null,                                              // 没有消费者的属性项
                E(BuffStatIds.MaxHpPercent, BuffValueMode.Percent, BuffCondition.None, 100),
                E(BuffStatIds.GoodHit, BuffValueMode.Percent, BuffCondition.None, 100)),
        };
        foreach (Action<HeroBuffs> state in states)
        {
            s.Buffs.Clear();
            state(s.Buffs);
            foreach (HeroStrikeInfo strike in strikes)
            {
                foreach (GunnerShotContext context in contexts)
                {
                    for (uint seed = 1; seed <= 20; seed++)
                    {
                        int oldDamage = s.RollFormulaDamage(strike, m, seed, out bool oldCritical);
                        int newDamage = s.RollFormulaDamage(strike, m, seed, context, out bool newCritical);
                        Assert.Equal((oldDamage, oldCritical), (newDamage, newCritical));
                    }
                }
            }
        }
    }

    [Fact]
    public void TheOldSignatureNeverConsumesTheNewInputsEvenWhenTheyAreHung()
    {
        using Arena arena = FormulaArena();
        RoomCombatSession s = arena.Session;
        Add(s.Buffs, SkillA, BuffValueMode.Percent, null, E(BuffStatIds.PhysicalAttack, BuffValueMode.Percent, BuffCondition.None, 100));
        Add(s.Buffs, SkillB, BuffValueMode.Sum, null, E(BuffStatIds.PhysicalCriticalDamage, BuffValueMode.Sum, BuffCondition.None, 50));
        Assert.Equal(45, s.RollFormulaDamage(Physical(), s.Monsters[0], 1u, out _));              // 不带上下文的旧调用:新输入一个也不进
        Assert.Equal(67, s.RollFormulaDamage(Physical(Always), s.Monsters[0], 1u, out _));        // 45 × 1.5 = 67.5 向下取整
        Assert.Equal(60, Roll(s, Physical(), Shot()));                                            // 同一批增益,经带上下文的这个才吃到:100% → 攻击力 100 → 30 × 2
    }

    // ------------------------------------------------------------------ 手算的效果

    [Fact]
    public void ThePhysicalAttackBuffsReachTheDamageAsTheAttackTotalAndTheMagicalSideIsLeftAlone()
    {
        using Arena arena = FormulaArena();
        RoomCombatSession s = arena.Session;
        Assert.Equal((45, 40), (Roll(s, Physical(), default), Roll(s, Magical(), default)));

        // 加和 +40:面板 50 + 40 = 90,(0 + 30) × (90 / 100 + 1) = 57
        s.Buffs.Apply(SkillA, (BuffStat)BuffStatIds.PhysicalAttack, 40, 60000);
        Assert.Equal((57, 40), (Roll(s, Physical(), default), Roll(s, Magical(), default)));

        // 再加百分比 100%(无条件):先加和、后乘倍率:(50 + 40) × 2.0 = 180,30 × (180 / 100 + 1) = 84(要是倍率只乘面板、加和后加,会是 50 × 2 + 40 = 140 → 72)
        Add(s.Buffs, SkillB, BuffValueMode.Percent, null, E(BuffStatIds.PhysicalAttack, BuffValueMode.Percent, BuffCondition.None, 100));
        Assert.Equal((84, 40), (Roll(s, Physical(), default), Roll(s, Magical(), default)));
    }

    [Fact]
    public void TheMagicalAttackBuffsReachTheDamageTheSameWayAndTheESeriesSumStillMatches()
    {
        using Arena arena = FormulaArena();
        RoomCombatSession s = arena.Session;
        // E-141 的魔法攻击力加和 +40:魔攻 140,20 × (140 / 100 + 1) = 48(旧签名与新签名一致)
        s.Buffs.Apply(SkillA, BuffStat.MagicalAttack, 40, 60000);
        Assert.Equal(48, s.RollFormulaDamage(Magical(), s.Monsters[0], 1u, out _));
        Assert.Equal(48, Roll(s, Magical(), default));
        Assert.Equal(45, Roll(s, Physical(), default));

        // 再加魔法百分比 50%:(100 + 40) × 1.5 = 210,20 × (210 / 100 + 1) = 62
        Add(s.Buffs, SkillB, BuffValueMode.Percent, null, E(BuffStatIds.MagicalAttack, BuffValueMode.Percent, BuffCondition.None, 50));
        Assert.Equal(62, Roll(s, Magical(), default));
        Assert.Equal(45, Roll(s, Physical(), default));
    }

    [Fact]
    public void AdditionalPercentEntriesMultiplyTheBaseTermAndTheOtherSideIsLeftAlone()
    {
        using Arena arena = FormulaArena();
        RoomCombatSession s = arena.Session;
        Add(s.Buffs, SkillA, BuffValueMode.Percent, null,
            E(BuffStatIds.PhysicalAttackPercent, BuffValueMode.Percent, BuffCondition.None, 100),
            E(BuffStatIds.MagicalAttackPercent, BuffValueMode.Percent, BuffCondition.None, 50));
        // 物理:30 × (100 × 0.01 + 1) × (50 / 100 + 1) = 30 × 2 × 1.5 = 90;魔法:20 × 1.5 × 2 = 60
        Assert.Equal((90, 60), (Roll(s, Physical(), default), Roll(s, Magical(), default)));
    }

    [Fact]
    public void TheCriticalAddOnlyRaisesCriticalHits()
    {
        using Arena arena = FormulaArena();
        RoomCombatSession s = arena.Session;
        Add(s.Buffs, SkillA, BuffValueMode.Sum, null, E(BuffStatIds.PhysicalCriticalDamage, BuffValueMode.Sum, BuffCondition.None, 50));
        // 暴击倍率 = 1.0 × 默认倍率 1.5 + 0.5 = 2.0:45 × 2 = 90;不暴击的一击不变
        int crit = s.RollFormulaDamage(Physical(Always), s.Monsters[0], 1u, default, out bool critical);
        Assert.Equal((90, true), (crit, critical));
        int plain = s.RollFormulaDamage(Physical(Never), s.Monsters[0], 1u, default, out critical);
        Assert.Equal((45, false), (plain, critical));
        Assert.Equal(67, s.RollFormulaDamage(Physical(Always), s.Monsters[0], 1u, out _));     // 旧签名不吃
    }

    [Fact]
    public void ConditionsDecideWhichBuffsReachTheDamage()
    {
        using Arena arena = FormulaArena();
        RoomCombatSession s = arena.Session;
        Add(s.Buffs, SkillA, BuffValueMode.Percent, null, E(BuffStatIds.PhysicalAttack, BuffValueMode.Percent, BuffCondition.JumpShotOnly, 100));
        Add(s.Buffs, SkillB, BuffValueMode.Percent, new[] { SkillA }, E(BuffStatIds.PhysicalAttackPercent, BuffValueMode.Percent, BuffCondition.SkillWhitelist, 100));
        Assert.Equal(45, Roll(s, Physical(), Shot(jump: false, skillId: 0)));                         // 两个条件都不成立
        Assert.Equal(60, Roll(s, Physical(), Shot(jump: true, skillId: 0)));                          // 只有跳射:攻击力 100,30 × 2
        Assert.Equal(90, Roll(s, Physical(), Shot(jump: false, skillId: SkillA)));                    // 只有白名单:30 × 2 × 1.5
        Assert.Equal(120, Roll(s, Physical(), Shot(jump: true, skillId: SkillA)));                    // 两个都成立:30 × 2 × (100 / 100 + 1)
        Assert.Equal(45, Roll(s, Physical(), Shot(jump: false, skillId: SkillB)));                    // 不在名单里
    }

    [Fact]
    public void TheHoldingColumnsReachTheDamageThroughThePercentAndTheConditionalRate()
    {
        using Arena arena = FormulaArena();
        RoomCombatSession s = arena.Session;
        // 一级:列 0(弹药)= 6,列 1(物理百分点)= 100,列 2(条件率)= 30
        var spec = new GunnerHoldingSpec("X1", 0, 0, 1, AdditionalPercentKind.Physical, 2, ConditionalRateTarget.Monster, true, 951, 0);
        SkillDef def = GunnerBuffKit.Def(SkillA, 1, new[] { 100 }, new[] { 1 }, new[] { 100 }, new[] { 0 }, new[] { new[] { 6, 100, 30 } });
        s.Buffs.LoadHolding(GunnerHolding.Create(spec, SkillA, 1, def, 0, null));

        Assert.Equal(45, Roll(s, Physical(), Shot(usesHolding: false, typeMatches: true)));             // 这一发没扣持有物的弹药:不算
        Assert.Equal(90, Roll(s, Physical(), Shot(usesHolding: true, typeMatches: false)));             // 物理百分点 100:30 × 2 × 1.5;类型不符:条件率不落
        // 类型符合:条件率 100 + 30 = 130,怪物没有任何护甲类别时"怪物"那一开关为真:90 × 1.3 = 117
        Assert.Equal(117, Roll(s, Physical(), Shot(usesHolding: true, typeMatches: true)));
        // 条件率与攻击种类无关(它是攻击信息里的三个率,不分物理魔法):魔法一击没有物理百分点,但同样乘 1.3:40 × 1.3 = 52
        Assert.Equal(52, Roll(s, Magical(), Shot(usesHolding: true, typeMatches: true)));
        Assert.Equal(40, Roll(s, Magical(), Shot(usesHolding: true, typeMatches: false)));
    }

    // ------------------------------------------------------------------ 还原

    [Fact]
    public void TheAttackerPanelIsRestoredAfterEveryCallAndTheFoldedValuesAreOnlyVisibleInsideIt()
    {
        using Arena arena = FormulaArena();
        RoomCombatSession s = arena.Session;
        var effects = new ShotBuffEffects(40, 30, 2.0f, 1.5f, 25f, 12f, 0.5f, 0f, 0f, 0f);

        AttackerPanel seen = null;
        (int, int, float, float, float) inside = default;
        int returned = s.RollWithPanelOverride(effects, panel =>
        {
            seen = panel;
            inside = (panel.PhysicalAttack, panel.MagicalAttack, panel.PhysicalPercent, panel.MagicalPercent, panel.CriticalAdd);
            return 7;
        });
        Assert.Equal(7, returned);
        // 里面:物攻 int((50 + 40) × 2.0) = 180、魔攻 int((100 + 30) × 1.5) = 195;百分点 0 + 25、0 + 12;暴击加成 0 + 0.5
        Assert.Equal((180, 195, 25f, 12f, 0.5f), inside);
        // 外面:原样
        Assert.Equal((50, 100, 0f, 0f, 0f), (seen.PhysicalAttack, seen.MagicalAttack, seen.PhysicalPercent, seen.MagicalPercent, seen.CriticalAdd));
    }

    [Fact]
    public void TheAttackerPanelIsRestoredEvenWhenTheRollThrows()
    {
        using Arena arena = FormulaArena();
        RoomCombatSession s = arena.Session;
        var effects = new ShotBuffEffects(40, 30, 2.0f, 1.5f, 25f, 12f, 0.5f, 0f, 0f, 0f);

        AttackerPanel seen = null;
        (int, int, float, float, float) inside = default;
        Assert.Throws<InvalidOperationException>(() => s.RollWithPanelOverride(effects, panel =>
        {
            seen = panel;
            inside = (panel.PhysicalAttack, panel.MagicalAttack, panel.PhysicalPercent, panel.MagicalPercent, panel.CriticalAdd);
            throw new InvalidOperationException("算到一半出错");
        }));
        Assert.Equal((180, 195, 25f, 12f, 0.5f), inside);
        Assert.Equal((50, 100, 0f, 0f, 0f), (seen.PhysicalAttack, seen.MagicalAttack, seen.PhysicalPercent, seen.MagicalPercent, seen.CriticalAdd));
        Assert.Equal(45, s.RollFormulaDamage(Physical(), s.Monsters[0], 1u, out _));                  // 还原之后接着算一击,与没出过事一样
    }

    [Fact]
    public void RepeatedCallsDoNotAccumulateAndTheMonsterIsNeitherHurtNorRemembered()
    {
        using Arena arena = FormulaArena();
        RoomCombatSession s = arena.Session;
        MonsterActor m = s.Monsters[0];
        Add(s.Buffs, SkillA, BuffValueMode.Percent, null, E(BuffStatIds.PhysicalAttack, BuffValueMode.Percent, BuffCondition.None, 100));
        for (uint seed = 1; seed <= 6; seed++)
        {
            Assert.Equal(60, s.RollFormulaDamage(Physical(), m, seed, default, out _));
        }
        s.Buffs.Clear();
        Assert.Equal(45, s.RollFormulaDamage(Physical(), m, 1u, default, out _));
        Assert.Equal((1000, 0), (m.Hp, m.LastAttackerId));
    }

    // ------------------------------------------------------------------ 参数检查(与旧签名一致)

    [Fact]
    public void TheContextOverloadChecksItsArgumentsLikeTheOldOne()
    {
        using Arena arena = FormulaArena();
        Assert.Throws<ArgumentNullException>(() => arena.Session.RollFormulaDamage(Physical(), null, 1u, default, out _));
        using var placeholder = new Arena(new[] { (340, 100) });
        Assert.Throws<InvalidOperationException>(() => placeholder.Session.RollFormulaDamage(Physical(), placeholder.Session.Monsters[0], 1u, default, out _));
    }


    // ------------------------------------------------------------------ 变异阶段补:面板自带的百分点与暴击加成同效果相加、人类率与要塞率各落各的

    /// <summary>拿到会话里真正的攻击者面板对象(覆盖的回调拿到的就是它;不带任何效果,什么也不改),用来给面板预先填上自带的百分点与暴击加成。</summary>
    private static AttackerPanel LivePanel(RoomCombatSession s)
    {
        AttackerPanel live = null;
        s.RollWithPanelOverride(new ShotBuffEffects(0, 0, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f), panel =>
        {
            live = panel;
            return 0;
        });
        Assert.NotNull(live);
        return live;
    }

    [Fact]
    public void ThePanelsOwnPercentPointsAndCriticalAddStackWithTheEffectsInsideTheOverrideAndComeBackAfter()
    {
        using Arena arena = FormulaArena();
        RoomCombatSession s = arena.Session;
        AttackerPanel live = LivePanel(s);
        live.PhysicalPercent = 10f;                                                                  // 面板自己带的(以后装备与成长会填;这里把"相加而不是顶替"钉住)
        live.MagicalPercent = 4f;
        live.CriticalAdd = 0.25f;
        var effects = new ShotBuffEffects(40, 30, 2.0f, 1.5f, 25f, 12f, 0.5f, 0f, 0f, 0f);

        (int, int, float, float, float) inside = default;
        s.RollWithPanelOverride(effects, panel =>
        {
            inside = (panel.PhysicalAttack, panel.MagicalAttack, panel.PhysicalPercent, panel.MagicalPercent, panel.CriticalAdd);
            return 0;
        });
        // 里面:物攻 int((50 + 40) × 2.0) = 180、魔攻 int((100 + 30) × 1.5) = 195;百分点 10 + 25、4 + 12;暴击加成 0.25 + 0.5
        Assert.Equal((180, 195, 35f, 16f, 0.75f), inside);
        // 外面:原样(面板自带的值还在)
        Assert.Equal((50, 100, 10f, 4f, 0.25f), (live.PhysicalAttack, live.MagicalAttack, live.PhysicalPercent, live.MagicalPercent, live.CriticalAdd));
    }

    [Fact]
    public void ThePanelsOwnPercentPointsAndCriticalAddAddUpWithTheBuffsInTheDamage()
    {
        using Arena arena = FormulaArena();
        RoomCombatSession s = arena.Session;
        MonsterActor m = s.Monsters[0];
        AttackerPanel live = LivePanel(s);
        live.PhysicalPercent = 100f;
        live.MagicalPercent = 50f;
        live.CriticalAdd = 0.5f;

        // 只有面板自带的:物理 30 × (100 × 0.01 + 1) × (50 / 100 + 1) = 90;魔法 20 × (50 × 0.01 + 1) × (100 / 100 + 1) = 60;暴击再乘 1.5 + 0.5 = 2.0:90 × 2 = 180
        Assert.Equal((90, 60), (s.RollFormulaDamage(Physical(), m, 1u, default, out _), s.RollFormulaDamage(Magical(), m, 1u, default, out _)));
        Assert.Equal(180, s.RollFormulaDamage(Physical(Always), m, 1u, default, out _));

        // 挂上增益:附加物理百分点 100、附加魔法百分点 50、暴击加成 50(× 0.01 = 0.5),三项都与面板自带的相加
        Add(s.Buffs, SkillA, BuffValueMode.Percent, null,
            E(BuffStatIds.PhysicalAttackPercent, BuffValueMode.Percent, BuffCondition.None, 100),
            E(BuffStatIds.MagicalAttackPercent, BuffValueMode.Percent, BuffCondition.None, 50));
        Add(s.Buffs, SkillB, BuffValueMode.Sum, null, E(BuffStatIds.PhysicalCriticalDamage, BuffValueMode.Sum, BuffCondition.None, 50));
        // 物理百分点 100 + 100 = 200:30 × (200 × 0.01 + 1) × 1.5 = 135;魔法 50 + 50 = 100:20 × (100 × 0.01 + 1) × 2 = 80;
        // 暴击倍率 1.5 + 0.5 + 0.5 = 2.5:135 × 2.5 = 337.5 向下取整 337
        Assert.Equal((135, 80), (Roll(s, Physical(), default), Roll(s, Magical(), default)));
        Assert.Equal(337, Roll(s, Physical(Always), default));
        // 算完面板还原成自带的值:不带上下文的旧签名再算一次,仍是只有面板自带的数
        Assert.Equal((90, 60, 180), (s.RollFormulaDamage(Physical(), m, 1u, out _), s.RollFormulaDamage(Magical(), m, 1u, out _), s.RollFormulaDamage(Physical(Always), m, 1u, out _)));
    }

    [Theory]
    //          列 B 的落点                          防御方的护甲类别(−1 = 没有)                          条件率 100 + 30 落下:90 × 1.3 = 117;不落:90
    [InlineData(ConditionalRateTarget.Human, ConditionalDamageRateFlags.HumanArmorCategoryId, 117)]
    [InlineData(ConditionalRateTarget.Human, ConditionalDamageRateFlags.FortArmorCategoryId, 90)]
    [InlineData(ConditionalRateTarget.Human, -1, 90)]
    [InlineData(ConditionalRateTarget.Fort, ConditionalDamageRateFlags.FortArmorCategoryId, 117)]
    [InlineData(ConditionalRateTarget.Fort, ConditionalDamageRateFlags.HumanArmorCategoryId, 90)]
    [InlineData(ConditionalRateTarget.Fort, -1, 90)]
    [InlineData(ConditionalRateTarget.Monster, -1, 117)]
    [InlineData(ConditionalRateTarget.Monster, ConditionalDamageRateFlags.HumanArmorCategoryId, 90)]
    [InlineData(ConditionalRateTarget.Monster, ConditionalDamageRateFlags.FortArmorCategoryId, 90)]
    public void TheColumnBRateLandsOnlyOnADefenderWhoseArmorCategoryMatchesItsTarget(ConditionalRateTarget target, int category, int expected)
    {
        using Arena arena = FormulaArena();
        RoomCombatSession s = arena.Session;
        if (category >= 0)
        {
            s.Monsters[0].AddActCategory(category);
        }
        // 一级:列 0(弹药)= 6,列 1(物理百分点)= 100,列 2(条件率)= 30;不要求类型符合,所以上下文不用给 typeMatches
        var spec = new GunnerHoldingSpec("X1", 0, 0, 1, AdditionalPercentKind.Physical, 2, target, false, 951, 0);
        SkillDef def = GunnerBuffKit.Def(SkillA, 1, new[] { 100 }, new[] { 1 }, new[] { 100 }, new[] { 0 }, new[] { new[] { 6, 100, 30 } });
        s.Buffs.LoadHolding(GunnerHolding.Create(spec, SkillA, 1, def, 0, null));
        Assert.Equal(expected, Roll(s, Physical(), Shot(usesHolding: true)));
    }


    // ------------------------------------------------------------------ 变异扫描补:额外命中、类别集同步、没有防御面板

    [Fact]
    public void TheExtraHitBonusOfALowLevelDefenderFollowsItsLastAttackerAndMatchesTheOldOverload()
    {
        // 额外命中(× 1.1):防御方等级低于 50,且上一个打它的不是主角。其余测试都用 60 级的防御方,这条规则在那里看不到
        using Arena arena = FormulaArena(defenderLevel: 10);
        RoomCombatSession s = arena.Session;
        MonsterActor m = s.Monsters[0];
        int hero = RoomCombatSession.HeroAttackerId;
        var viaContext = new Dictionary<int, int>();
        foreach (int last in new[] { 0, hero, hero + 1 })
        {
            m.LastAttackerId = last;
            viaContext[last] = Roll(s, Physical(), Shot());
            Assert.Equal(s.RollFormulaDamage(Physical(), m, 1u, out _), viaContext[last]);             // 没有增益:与旧签名逐位相同(这条规则旧签名里本来就有)
        }
        Assert.Equal(45, viaContext[hero]);                                                          // 上一个就是主角:没有加成,手算 45
        Assert.True(viaContext[0] > 45);                                                             // 还没人打过:算额外命中
        Assert.Equal(viaContext[0], viaContext[hero + 1]);                                           // 上一个是别人:同样算
    }

    [Fact]
    public void TheDefenseCategoriesAreBroughtUpToDateBeforeTheRollLikeTheOldOverload()
    {
        using Arena arena = FormulaArena();
        RoomCombatSession s = arena.Session;
        MonsterActor m = s.Monsters[0];
        m.AddActCategory(ConditionalDamageRateFlags.HumanArmorCategoryId);
        m.Defense.CategoryIds = Array.Empty<int>();                                                  // 面板上的类别集落后于怪物当前的类别集
        Roll(s, Physical(), Shot());
        Assert.Equal(new[] { ConditionalDamageRateFlags.HumanArmorCategoryId }, m.Defense.CategoryIds);

        // 一级:列 0(弹药)= 6,列 1(物理百分点)= 100,列 2(条件率)= 30,条件率落给"人类护甲类别"的防御方:有类别 90 × 1.3 = 117,没有 90
        var spec = new GunnerHoldingSpec("X1", 0, 0, 1, AdditionalPercentKind.Physical, 2, ConditionalRateTarget.Human, false, 951, 0);
        SkillDef def = GunnerBuffKit.Def(SkillA, 1, new[] { 100 }, new[] { 1 }, new[] { 100 }, new[] { 0 }, new[] { new[] { 6, 100, 30 } });
        s.Buffs.LoadHolding(GunnerHolding.Create(spec, SkillA, 1, def, 0, null));
        m.Defense.CategoryIds = Array.Empty<int>();
        Assert.Equal(117, Roll(s, Physical(), Shot(usesHolding: true)));                             // 落后的面板被先补上,所以条件率落得下
        m.RemoveActCategory(ConditionalDamageRateFlags.HumanArmorCategoryId);
        m.Defense.CategoryIds = new[] { ConditionalDamageRateFlags.HumanArmorCategoryId };           // 反过来:面板上多出来的类别也要被抹掉
        Assert.Equal(90, Roll(s, Physical(), Shot(usesHolding: true)));
    }

    [Fact]
    public void AMonsterWithoutADefensePanelIsRolledAsZeroDefenseAtItsOwnLevelAndWithItsOwnArmorCategories()
    {
        int hero = RoomCombatSession.HeroAttackerId;
        using (Arena low = FormulaArena(noDefensePanel: true))                                       // 怪物 1 级
        {
            RoomCombatSession s = low.Session;
            MonsterActor m = s.Monsters[0];
            Assert.Null(m.Defense);
            m.LastAttackerId = 0;
            int first = Roll(s, Physical(), Shot());
            Assert.Equal(s.RollFormulaDamage(Physical(), m, 1u, out _), first);                      // 与旧签名逐位相同
            Assert.True(first > 45);                                                                 // 1 级的怪物:第一次挨打算额外命中
            m.LastAttackerId = hero;
            Assert.Equal(45, Roll(s, Physical(), Shot()));                                           // 零防御:手算 45

            // 防御方的类别集取怪物当前的:人类护甲类别在,列 B 的人类率就落得下(同上一条的手算:117 与 90)
            var spec = new GunnerHoldingSpec("X1", 0, 0, 1, AdditionalPercentKind.Physical, 2, ConditionalRateTarget.Human, false, 951, 0);
            SkillDef def = GunnerBuffKit.Def(SkillA, 1, new[] { 100 }, new[] { 1 }, new[] { 100 }, new[] { 0 }, new[] { new[] { 6, 100, 30 } });
            s.Buffs.LoadHolding(GunnerHolding.Create(spec, SkillA, 1, def, 0, null));
            Assert.Equal(90, Roll(s, Physical(), Shot(usesHolding: true)));
            m.AddActCategory(ConditionalDamageRateFlags.HumanArmorCategoryId);
            Assert.Equal(117, Roll(s, Physical(), Shot(usesHolding: true)));
        }
        using (Arena high = FormulaArena(noDefensePanel: true, monsterLevel: 60))                    // 怪物 60 级:没有额外命中
        {
            high.Session.Monsters[0].LastAttackerId = 0;
            Assert.Equal(45, Roll(high.Session, Physical(), Shot()));
        }
    }
}
