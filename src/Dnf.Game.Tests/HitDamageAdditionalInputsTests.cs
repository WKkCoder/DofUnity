using Dnf.Game;

namespace Dnf.Game.Tests;

/// <summary>
/// 攻击者面板的三个新输入(神枪手线 M4)与条件伤害率的加法:<see cref="AttackerPanel.PhysicalPercent"/>、<see cref="AttackerPanel.MagicalPercent"/>、
/// <see cref="AttackerPanel.CriticalAdd"/> 怎样被 <see cref="HitDamage.Fill"/> 写进伤害结构、怎样进公式,<see cref="HitInput.WithConditionalRateAdd"/> 怎样加。
/// 关键性质是"零输入逐位不变":三个新输入取缺省(0)时,一个固定种子的差分扫描(<see cref="HitDamageSweep"/>)算出的指纹必须与 M4 之前的基线检出算出的同一个。
/// 其余全是合成数据、手算期望(算式写在注释里):攻击者物攻 50、魔攻 100、装备物攻 30、装备魔攻 20、等级 10;防御者零防御;
/// 公式常量里随机幅度的底与系数都是 0,所以结果与种子无关;一次不带加成的物理攻击 = (0 + 30) × (50 / 100 + 1) = 45,魔法 = (0 + 20) × (100 / 100 + 1) = 40。
/// </summary>
public sealed class HitDamageAdditionalInputsTests
{
    private const float Never = -1000f;
    private const float Always = 10000f;

    /// <summary>M4 之前的基线检出(M4 的起点提交)上,<see cref="HitDamageSweep.Run"/> 算出的指纹。</summary>
    private const ulong BaselineFingerprint = 0xFDE2F07CE338BCBDUL;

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

    private static AttackerPanel Attacker(float physicalPercent = 0f, float magicalPercent = 0f, float criticalAdd = 0f)
    {
        return new AttackerPanel
        {
            Level = 10,
            PhysicalAttack = 50,
            MagicalAttack = 100,
            PhysicalBonusBase = 30,
            MagicalBonusBase = 20,
            PhysicalPercent = physicalPercent,
            MagicalPercent = magicalPercent,
            CriticalAdd = criticalAdd,
        };
    }

    private static DefenderPanel Defender(params int[] categories)
    {
        return new DefenderPanel { Level = 5, CategoryIds = categories };
    }

    private static HitInput Strike(AttackKind kind = AttackKind.Physic, float damagePercent = 0f, float critical = Never, int absolute = 0)
    {
        return new HitInput(0f, true, kind, damagePercent, absolute, critical);
    }

    private static int Roll(HitInput input, AttackerPanel attacker, DefenderPanel defender = null, uint seed = 1u)
    {
        return HitDamage.Roll(input, attacker, defender ?? Defender(), false, Constants(), seed, out _);
    }

    // ------------------------------------------------------------------ 零输入逐位不变

    [Fact]
    public void WithTheNewInputsAtTheirDefaultsTheSweepFingerprintEqualsTheBaselinesOne()
    {
        // 抽 6 万个组合(攻击信息、两个面板、两套公式常量、种子、额外命中)逐个算,把结果折成指纹;基线检出上同一份扫描源码算出的指纹钉在这里
        Assert.Equal(BaselineFingerprint, HitDamageSweep.Run());
    }

    [Fact]
    public void TheSweepActuallyCoversManyDifferentOutcomes()
    {
        // 防止"扫描退化成几个常数"让上面那条白过:结果要有足够多的不同值、暴击与非暴击都有、不全是被压到 1 的
        var distinct = new HashSet<int>();
        int crits = 0;
        int floors = 0;
        HitDamageSweep.Run((damage, critical) =>
        {
            distinct.Add(damage);
            crits += critical ? 1 : 0;
            floors += damage == 1 ? 1 : 0;
        });
        Assert.True(distinct.Count > 1000);
        Assert.InRange(crits, HitDamageSweep.Samples / 10, HitDamageSweep.Samples * 9 / 10);
        Assert.InRange(floors, 1, HitDamageSweep.Samples / 4);
    }

    [Fact]
    public void ThePanelDefaultsAreZeroAndFillWritesThemThroughUnchanged()
    {
        var plain = new AttackerPanel();
        Assert.Equal((0f, 0f, 0f), (plain.PhysicalPercent, plain.MagicalPercent, plain.CriticalAdd));
        DamageVariables zero = HitDamage.Fill(Strike(), Attacker(), Defender(), false, 1u);
        Assert.Equal((0f, 0f, 0f), (zero.PhysicalPercent, zero.MagicalPercent, zero.CriticalAdd));
    }

    [Fact]
    public void FillCopiesTheThreeInputsIntoTheStructWithoutTouchingThePanel()
    {
        AttackerPanel attacker = Attacker(12.5f, -7f, 0.75f);
        DamageVariables p = HitDamage.Fill(Strike(), attacker, Defender(), false, 1u);
        Assert.Equal((12.5f, -7f, 0.75f), (p.PhysicalPercent, p.MagicalPercent, p.CriticalAdd));
        Assert.Equal((12.5f, -7f, 0.75f), (attacker.PhysicalPercent, attacker.MagicalPercent, attacker.CriticalAdd));
        Assert.Equal((50f, 100f), (p.PhysicalAttack, p.MagicalAttack));        // 其余输入照旧
    }

    // ------------------------------------------------------------------ 附加攻击力百分比

    [Fact]
    public void AdditionalPhysicalPercentMultipliesTheBaseTermOnlyOnPhysicalHits()
    {
        // 物理 100%:30 × (100 × 0.01 + 1) × (50 / 100 + 1) = 30 × 2 × 1.5 = 90;魔法一击不受影响(仍是 40)
        AttackerPanel attacker = Attacker(physicalPercent: 100f);
        Assert.Equal(90, Roll(Strike(AttackKind.Physic), attacker));
        Assert.Equal(40, Roll(Strike(AttackKind.Magic), attacker));
        // 魔法 50%:20 × 1.5 × (100 / 100 + 1) = 60;物理一击不受影响(仍是 45)
        AttackerPanel magical = Attacker(magicalPercent: 50f);
        Assert.Equal(60, Roll(Strike(AttackKind.Magic), magical));
        Assert.Equal(45, Roll(Strike(AttackKind.Physic), magical));
    }

    [Fact]
    public void ANegativePercentLowersTheBaseTermAndTheResultTruncatesTowardZero()
    {
        // −50%:30 × 0.5 × 1.5 = 22.5 → 22
        Assert.Equal(22, Roll(Strike(), Attacker(physicalPercent: -50f)));
    }

    [Fact]
    public void ThePercentMultipliesWithTheAttackInfosOwnBonusInsteadOfAddingToIt()
    {
        // [damage bonus] 100 与附加物理 100% 连乘:30 × 2 × 2 × 1.5 = 180(相加会是 30 × 3 × 1.5 = 135)
        Assert.Equal(180, Roll(Strike(damagePercent: 100f), Attacker(physicalPercent: 100f)));
        Assert.Equal(90, Roll(Strike(damagePercent: 100f), Attacker()));
    }

    [Fact]
    public void ThePercentAlsoScalesTheFlatBonusTerm()
    {
        // 固定值加成 10:没有百分比时 45 + 10 = 55;附加物理 100%:基础项 90,固定加成也乘 (100 × 0.01 + 1) = 20,合计 110
        Assert.Equal(55, Roll(Strike(absolute: 10), Attacker()));
        Assert.Equal(110, Roll(Strike(absolute: 10), Attacker(physicalPercent: 100f)));
    }

    [Fact]
    public void TheIgnoreDefenseKindHasNoPercentTermAndIsNotMovedByEitherPercent()
    {
        HitInput input = new HitInput(100f, false, AttackKind.IgnoreDefense, 0f, 0, Never);
        for (uint seed = 1; seed <= 5; seed++)
        {
            Assert.Equal(Roll(input, Attacker(), null, seed), Roll(input, Attacker(physicalPercent: 100f, magicalPercent: 100f), null, seed));
        }
    }

    // ------------------------------------------------------------------ 暴击伤害加成

    [Fact]
    public void TheCriticalAddRaisesTheCriticalMultiplierAndNothingElse()
    {
        // 暴击倍率 = 1.0 × 默认倍率 1.5 + 加成:加成 0 → 45 × 1.5 = 67.5 → 67;0.25 → 45 × 1.75 = 78.75 → 78;0.5 → 45 × 2.0 = 90
        Assert.Equal(67, Roll(Strike(critical: Always), Attacker()));
        Assert.Equal(78, Roll(Strike(critical: Always), Attacker(criticalAdd: 0.25f)));
        Assert.Equal(90, Roll(Strike(critical: Always), Attacker(criticalAdd: 0.5f)));
        // 不暴击的一击不受影响
        Assert.Equal(45, Roll(Strike(critical: Never), Attacker(criticalAdd: 0.5f)));
        // 魔法暴击同样用这个加成:40 × 1.5 = 60;加成 0.5 → 40 × 2.0 = 80
        Assert.Equal(60, Roll(Strike(AttackKind.Magic, critical: Always), Attacker()));
        Assert.Equal(80, Roll(Strike(AttackKind.Magic, critical: Always), Attacker(criticalAdd: 0.5f)));
    }

    [Fact]
    public void TheCriticalFlagDoesNotDependOnTheCriticalAdd()
    {
        for (uint seed = 1; seed <= 20; seed++)
        {
            HitDamage.Roll(Strike(critical: 3f), Attacker(), Defender(), false, Constants(), seed, out bool plain);
            HitDamage.Roll(Strike(critical: 3f), Attacker(criticalAdd: 0.5f), Defender(), false, Constants(), seed, out bool raised);
            Assert.Equal(plain, raised);                                // 加成只改倍率,不改暴不暴
        }
    }

    // ------------------------------------------------------------------ 条件伤害率的加法

    [Fact]
    public void AddingNothingToTheConditionalRatesReturnsTheSameObject()
    {
        HitInput input = Strike();
        Assert.Same(input, input.WithConditionalRateAdd(0f, 0f, 0f));
    }

    [Fact]
    public void TheConditionalRateAddOnlyChangesTheThreeRates()
    {
        var input = new HitInput(12.5f, true, AttackKind.Magic, -15f, 7, 4f, true, 4 | 8, 50f, 60f, 70f);
        HitInput added = input.WithConditionalRateAdd(10f, 20f, 30f);
        Assert.Equal((60f, 80f, 100f), (added.HumanRate, added.FortRate, added.MonsterRate));
        Assert.Equal((12.5f, true, AttackKind.Magic, -15f, 7), (added.Base, added.UseBonusBase, added.Kind, added.DamagePercent, added.AbsoluteDamage));
        Assert.Equal((4f, true, input.ElementMask), (added.CriticalHit, added.IgnoreDefense, added.ElementMask));
        Assert.Equal((50f, 60f, 70f), (input.HumanRate, input.FortRate, input.MonsterRate));          // 原对象不变
        HitInput onlyHuman = input.WithConditionalRateAdd(40f, 0f, 0f);
        Assert.Equal((90f, 60f, 70f), (onlyHuman.HumanRate, onlyHuman.FortRate, onlyHuman.MonsterRate));
        HitInput negative = input.WithConditionalRateAdd(-20f, 0f, 0f);
        Assert.Equal(30f, negative.HumanRate);                                                         // 负数也照加
    }

    [Fact]
    public void TheAddedRateOnlyActsWhenTheDefendersCategorySwitchIsOn()
    {
        // 三个开关由防御者的护甲类别定:无护甲类别 → 只有"怪物"开;人类甲 → 只有"人类"开;要塞甲 → 只有"要塞"开;神圣甲 → 三个都不开
        HitInput human = Strike().WithConditionalRateAdd(30f, 0f, 0f);
        HitInput fort = Strike().WithConditionalRateAdd(0f, 30f, 0f);
        HitInput monster = Strike().WithConditionalRateAdd(0f, 0f, 30f);
        // 率 100 + 30 = 130:45 × 1.3 = 58.5 → 58;开关没开的率不生效,保持 45
        Assert.Equal((45, 45, 58), (Roll(human, Attacker(), Defender()), Roll(fort, Attacker(), Defender()), Roll(monster, Attacker(), Defender())));
        Assert.Equal((58, 45, 45), (Roll(human, Attacker(), Defender(0x14)), Roll(fort, Attacker(), Defender(0x14)), Roll(monster, Attacker(), Defender(0x14))));
        Assert.Equal((45, 58, 45), (Roll(human, Attacker(), Defender(0x15)), Roll(fort, Attacker(), Defender(0x15)), Roll(monster, Attacker(), Defender(0x15))));
        Assert.Equal((45, 45, 45), (Roll(human, Attacker(), Defender(0x16)), Roll(fort, Attacker(), Defender(0x16)), Roll(monster, Attacker(), Defender(0x16))));
    }

    [Fact]
    public void TheAdditionsComposeWithEachOther()
    {
        // 附加物理 100% + 暴击加成 0.5 + 怪物率 +30,必暴击:基础 90,暴击倍率 2.0 → 180,再乘 1.3 → 234
        HitInput input = Strike(critical: Always).WithConditionalRateAdd(0f, 0f, 30f);
        Assert.Equal(234, Roll(input, Attacker(physicalPercent: 100f, criticalAdd: 0.5f)));
    }
}
