using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5c-1 第三优先的 S47(挥击变速,研究线 N-8b)在战斗会话里的行为:放出来是一轮从挥击 1 起手的<b>普通链</b>,两次挥击(挥击 1、挥击 2)的动画速度 = 方案挥击速度千分 + 当前等级
/// [level info] 第 0 列的加项,连发间隔、终结弹、换弹速度不变;取消闸门保持开(登记为无条件取消);耗蓝与冷却是自己的(同普通技能);链结束即失效,下一轮普攻回到方案速度;不是限时增益。
/// 世界是 <see cref="GunShotSpec.WithSpecialShots"/> 的合成数据(<see cref="SpecialShotData"/>):联网枪手(职业 2 与 5)穿第 0 把合成枪,经服务端技能树学会 S47(格 0 = 键 A),
/// 个别测试再学 S46(格 1 = 键 S);S47 的 [level info] 每级 3 列,只有第 0 列(加项:250、500、1000)有人读;主角站在 (300, 100) 朝右,每一步 10 毫秒,开局两步空走。
/// <para>
/// 手算底稿(与 <see cref="GunnerBoostChainTests"/> 同一份时间轴,步号 = 按下技能键那一步起算的 0 起步号;攻击键一直按着,链续发):
/// 男性方案 (连发 5、延迟 40、间隔 60、挥击 1000、收枪 1000):挥击 1 = 200 毫秒 ÷ 速度,连发三发共 300 毫秒,挥击 2 = 500 毫秒 ÷ 速度,终结弹步 200 毫秒,换弹 220 毫秒。
/// 加项 250(速度 1.25):160 毫秒 → 第 15 步进连发;460 → 45 进挥击 2;860 → 85 进终结弹;1060 → 105 进换弹;1280 → 127 回站立。
/// 加项 500(1.5):133.33 → 13;433.33 → 43;766.67 → 76;966.67 → 96;1186.67 → 118。加项 1000(2.0):100 → 9;400 → 39;650 → 64;850 → 84;1070 → 106。
/// 女性方案 (5、30、45、1250、1000):连发三发各 75 毫秒共 225,终结弹步 75 + 100 = 175 毫秒。加项 250(速度 1.5):挥击 1 = 133.33 毫秒 → 第 13 步;进挥击 2 = 358.33 → 35;
/// 挥击 2 = 333.33,进终结弹 691.67 → 69;进换弹 866.67 → 86;回站立 1086.67 → 108。加项 1000(2.25):88.89 → 8;313.89 → 31;进终结弹 536.11 → 53;711.11 → 71;931.11 → 93。
/// 一般地:某事件的绝对时刻 T(毫秒)落在第 ⌈T ÷ 10⌉ − 1 步。
/// </para>
/// </summary>
public class GunnerSpecialBoostTests
{
    private static int S46Id => SpecialShotData.S46Id;

    private static int S47Id => SpecialShotData.S47Id;

    private static int S49Id => SpecialShotData.S49Id;

    private const int S47Cost = SpecialShotData.S47Mp;

    private const int S47CoolMs = SpecialShotData.S47CoolMs;

    private static readonly GroundShotStep[] ChainSteps =
    {
        GroundShotStep.Swing1, GroundShotStep.Burst, GroundShotStep.Swing2, GroundShotStep.Finisher, GroundShotStep.Reload,
    };

    /// <summary>只学 S47(进键 A),等级按给的;<paramref name="withS46"/> 为真时另学 S46(键 S,2 级);开局空走两步。</summary>
    private static AttackRig NewRig(int job = 2, int level47 = 2, bool withS46 = false, bool withThird = false, int gun = 0, int[] monsterXs = null)
    {
        OnlineSkillSyncData sync = withThird
            ? SpecialShotData.Sync((S47Id, level47), (S46Id, 2), (AttackSkillData.S33Id, 2))
            : withS46 ? SpecialShotData.Sync((S47Id, level47), (S46Id, 2)) : SpecialShotData.Sync((S47Id, level47));
        AttackRig rig = AttackRig.Create(job, gun, monsterXs, spec: GunShotSpec.WithSpecialShots, sync: sync);
        rig.Idle(2);
        return rig;
    }

    private static HeroSkillSlot Slot47(AttackRig rig) => rig.S.Skills.SlotOfSkill(S47Id);

    private static HeroSkillSlot Slot46(AttackRig rig) => rig.S.Skills.SlotOfSkill(S46Id);

    /// <summary>一步之后的观测:链的步与是否在走、是否特殊链、计数器、累计放出的子弹数、魔法值、S47 的冷却。</summary>
    private readonly record struct Obs(GroundShotStep Gs, bool Active, bool Special, int Count, long Fired, int Mp, double Cd47);

    private static Obs Observe(AttackRig rig)
    {
        TownHero h = rig.Hero;
        return new Obs(h.GroundShotStep, h.GroundShotActive, h.GroundShotSpecialActive, h.GroundShotCount, rig.S.HeroShotsFired, rig.Mp, Slot47(rig).CooldownLeftMs);
    }

    /// <summary>第 0 步按下 <paramref name="cast"/>(键 A = S47),共走 <paramref name="steps"/> 步,攻击键一直按着;返回每步的观测。</summary>
    private static List<Obs> Run(AttackRig rig, int steps, SkillKeys cast = SkillKeys.A, bool held = true)
    {
        var log = new List<Obs>();
        for (int i = 0; i < steps; i++)
        {
            rig.Tick(i == 0 ? cast : SkillKeys.None, false, held);
            log.Add(Observe(rig));
        }
        return log;
    }

    private static int FirstIn(List<Obs> log, GroundShotStep step, int from = 0)
    {
        for (int i = from; i < log.Count; i++)
        {
            if (log[i].Gs == step)
            {
                return i;
            }
        }
        return -1;
    }

    private static int FirstStand(List<Obs> log, int from = 1)
    {
        for (int i = from; i < log.Count; i++)
        {
            if (!log[i].Active)
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary>链的五个时刻:进连发、进挥击 2、进终结弹、进换弹、回站立的步号(第一轮)。</summary>
    private static (int Burst, int Swing2, int Finisher, int Reload, int Stand) Timeline(List<Obs> log)
    {
        return (FirstIn(log, GroundShotStep.Burst), FirstIn(log, GroundShotStep.Swing2), FirstIn(log, GroundShotStep.Finisher), FirstIn(log, GroundShotStep.Reload), FirstStand(log));
    }

    /// <summary>起一轮普通链(第 0 步按下并一直按着攻击键),走到链进入 <paramref name="step"/> 那一步为止;返回时下一步就是放技能的那一步。</summary>
    private static void IntoChainStep(AttackRig rig, GroundShotStep step)
    {
        rig.Tick(press: true, held: true);
        int guard = 0;
        while (rig.Hero.GroundShotStep != step)
        {
            Assert.True(++guard < 400, "链没有走到 " + step);
            rig.Tick(held: true);
        }
    }

    // ------------------------------------------------------------------ 槽

    [Theory]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    [InlineData(2, 3)]
    [InlineData(5, 1)]
    [InlineData(5, 2)]
    [InlineData(5, 3)]
    public void TheSlotOfS47IsABoostWithNoDamageNoAliasAndItsOwnMpAndCooldown(int job, int level)
    {
        using AttackRig rig = NewRig(job, level);
        HeroSkillSlot slot = Slot47(rig);
        Assert.NotNull(slot);
        Assert.Same(SkillRecipes.Default.FindShot(job, S47Id), slot.Shot);
        Assert.True(slot.Shot.IsChainBoost);
        Assert.Equal(GunnerSpecialRules.S47SwingAddColumn, slot.Shot.SwingAddColumn);
        Assert.False(slot.Shot.HasDamage);
        Assert.False(slot.Shot.IsAlias);
        Assert.Equal(level, slot.Level);
        Assert.Equal((0, 0), (slot.ShotRatePercent, slot.ShotFixed));
        Assert.Null(slot.MpSourceSlot);
        Assert.Null(slot.Recipe);
        Assert.Null(slot.Buff);
        Assert.Equal(GunnerShotCancelClass.Unconditional, slot.ShotCancel);
        Assert.Equal(SkillKeys.A, slot.Key);
        Assert.Equal((S47Cost, S47Cost, S47CoolMs), (slot.ConsumeMp, slot.EffectiveConsumeMp, slot.CooldownMs));
        Assert.True(HeroSkills.IsImplemented(job, S47Id));
        Assert.True(rig.S.Skills.IsSlotImplemented(slot));
    }

    // ------------------------------------------------------------------ 时间轴:只有两次挥击变速

    [Theory]
    [InlineData(2, 1, 15, 45, 85, 105, 127)]
    [InlineData(2, 2, 13, 43, 76, 96, 118)]
    [InlineData(2, 3, 9, 39, 64, 84, 106)]
    [InlineData(2, 20, 9, 39, 64, 84, 106)]          // 学到 20 级:数据只有 3 行,超出的等级取最后一行
    [InlineData(5, 1, 13, 35, 69, 86, 108)]
    [InlineData(5, 3, 8, 31, 53, 71, 93)]
    public void S47RunsAnOrdinaryChainWithBothSwingsAtThePlanSpeedPlusTheAddOfItsLevel(int job, int level, int burst, int swing2, int finisher, int reload, int stand)
    {
        using AttackRig rig = NewRig(job, level);
        List<Obs> log = Run(rig, 200);

        Assert.Equal((burst, swing2, finisher, reload, stand), Timeline(log));
        Assert.Equal(GroundShotStep.Swing1, log[0].Gs);                                 // 从挥击 1 起手(普攻起手一样,不跳步)
        Assert.Equal(GroundShotStep.Swing1, log[burst - 1].Gs);
        Assert.Equal(GroundShotStep.Burst, log[swing2 - 1].Gs);
        Assert.Equal(GroundShotStep.Swing2, log[finisher - 1].Gs);
        Assert.Equal(GroundShotStep.Finisher, log[reload - 1].Gs);
        Assert.Equal(GroundShotStep.Reload, log[stand - 1].Gs);
        Assert.All(log.Take(stand), o => Assert.True(o.Active && !o.Special));          // 整条链是普通链
        Assert.Equal(4L, log[stand].Fired);                                             // 三发连发 + 一发终结弹
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void TheBurstTheFinisherAndTheReloadKeepTheirOrdinaryLengthsWhateverTheLevel(int level)
    {
        using AttackRig rig = NewRig(2, level);
        (int burst, int swing2, int finisher, int reload, int stand) = Timeline(Run(rig, 200));

        Assert.Equal(30, swing2 - burst);                                               // 连发三发 300 毫秒
        Assert.Equal(20, reload - finisher);                                            // 终结弹步 200 毫秒
        Assert.Equal(22, stand - reload);                                               // 换弹 220 毫秒
        Assert.True(finisher > swing2 && swing2 > burst);
    }

    [Theory]
    [InlineData(5, 1)]
    [InlineData(5, 3)]
    public void TheFemaleChainKeepsItsOwnBurstFinisherAndReloadLengths(int job, int level)
    {
        using AttackRig rig = NewRig(job, level);
        (int burst, int swing2, int finisher, int reload, int stand) = Timeline(Run(rig, 200));

        Assert.InRange(swing2 - burst, 22, 23);                                         // 连发三发各 75 毫秒共 225
        Assert.InRange(reload - finisher, 17, 18);                                      // 终结弹步 75 + 100 = 175 毫秒
        Assert.Equal(22, stand - reload);                                               // 换弹 220 毫秒
    }

    /// <summary>攻击信息的逐字段描述(公开属性按名排列,伤害输入也展开;攻击信息里的伤害输入是引用对象,不能直接比相等)。</summary>
    private static string Describe(object value)
    {
        return string.Join(";", value.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0).OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => p.Name + "=" + (p.Name == "Input" ? "{" + Describe(p.GetValue(value)) + "}" : p.GetValue(value))));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void TheBulletsOfTheBoostedChainAreOrdinaryBulletsWithNoSkillDamage(int job)
    {
        var boosted = new List<(HeroStrikeInfo Strike, HeroStrikeInfo? Override)>();
        using (AttackRig rig = NewRig(job, 3))
        {
            for (int i = 0; i < 200 && boosted.Count < 4; i++)
            {
                long before = rig.S.HeroShotsFired;
                rig.Tick(i == 0 ? SkillKeys.A : SkillKeys.None, false, true);
                if (rig.S.HeroShotsFired > before)
                {
                    HeroProjectile shot = rig.S.HeroShots[rig.S.HeroShots.Count - 1];
                    boosted.Add((shot.Strike, shot.StrikeOverride));
                }
            }
        }
        var normal = new List<(HeroStrikeInfo Strike, HeroStrikeInfo? Override)>();
        using (AttackRig rig = NewRig(job, 3))
        {
            for (int i = 0; i < 300 && normal.Count < 4; i++)
            {
                long before = rig.S.HeroShotsFired;
                rig.Tick(press: i == 0, held: true);
                if (rig.S.HeroShotsFired > before)
                {
                    HeroProjectile shot = rig.S.HeroShots[rig.S.HeroShots.Count - 1];
                    normal.Add((shot.Strike, shot.StrikeOverride));
                }
            }
        }

        Assert.Equal(4, boosted.Count);
        Assert.Equal(4, normal.Count);
        Assert.All(boosted, b => Assert.False(b.Override.HasValue));                    // 没有任何一发换伤害
        Assert.All(boosted, b => Assert.False(b.Strike.IsSkillDamage));
        Assert.Equal(normal.Select(n => Describe(n.Strike)), boosted.Select(b => Describe(b.Strike)));     // 每一发的攻击信息与普通链同序号的那一发一样
    }

    // ------------------------------------------------------------------ 链结束即失效:下一轮普攻回到方案速度

    [Theory]
    [InlineData(2, 1)]
    [InlineData(2, 3)]
    [InlineData(5, 3)]
    public void WhenTheBoostedChainEndsTheNextOrdinaryChainRunsAtThePlanSpeedAgain(int job, int level)
    {
        using AttackRig rig = NewRig(job, level);
        List<Obs> log = Run(rig, 330);
        int stand = FirstStand(log);
        Assert.True(stand > 0);

        // 键一直按着,站立后的第 1 步起新一轮普通链(基线:挥击 1 = 200 ÷ 方案速度毫秒);男性 200 毫秒 → 19 步后进连发,连发 30 步,挥击 2 50 步
        // 女性方案挥击速度 1.25:挥击 1 = 160 毫秒 → 第 15 步进连发(从新一轮的第一步算:站立后第 1 步 = 第 0 步)
        int burst = FirstIn(log, GroundShotStep.Burst, stand);
        int swing2 = FirstIn(log, GroundShotStep.Swing2, burst);
        int finisher = FirstIn(log, GroundShotStep.Finisher, swing2);
        if (job == 2)
        {
            Assert.Equal(20, burst - stand);
            Assert.Equal(30, swing2 - burst);
            Assert.Equal(50, finisher - swing2);
        }
        else
        {
            Assert.Equal(16, burst - stand);
            Assert.InRange(swing2 - burst, 22, 23);
            Assert.Equal(40, finisher - swing2);                                         // 500 ÷ 1.25 = 400 毫秒
        }
        Assert.False(log[burst].Special);
    }

    [Fact]
    public void AfterTheBoostedChainTheNextPressOfTheAttackKeyStartsAnOrdinaryChainAtThePlanSpeed()
    {
        // S47 链走完后(冷却还在),按普攻起一轮普通链:方案速度(男性挥击 1 = 200 毫秒,第 19 步进连发)
        using AttackRig rig = NewRig(2, 3);
        Run(rig, 120, held: false);
        Assert.False(rig.Hero.GroundShotActive);
        Assert.True(Slot47(rig).CooldownLeftMs > 0.0);

        var log = new List<Obs>();
        for (int i = 0; i < 40; i++)
        {
            rig.Tick(press: i == 0, held: true);
            log.Add(Observe(rig));
        }
        Assert.Equal(19, FirstIn(log, GroundShotStep.Burst));
    }

    [Theory]
    [InlineData(9)]
    [InlineData(1)]
    public void ADataColumnThatTheSkillFileDoesNotHaveMeansAnAddOfZeroAndTheChainRunsAtThePlanSpeed(int column)
    {
        // 加项列越界(表只有 3 列)读成 0;列 1 是没人读的填充(7 千分):速度 1.007,挥击 1 = 198.6 毫秒,仍是第 19 步进连发(与 250 的第 15 步不同)
        using AttackRig rig = NewRig(2, 3);
        HeroSkillSlot slot = Slot47(rig);
        slot.Shot = new GunnerSpecialShotSpec(S47Id, -1, -1, -1, -1, false, 0, slot.Shot.Unwired.ToArray(), column);

        List<Obs> log = Run(rig, 200);

        Assert.Equal(19, FirstIn(log, GroundShotStep.Burst));
        Assert.Equal(49, FirstIn(log, GroundShotStep.Swing2));
        Assert.Equal(99, FirstIn(log, GroundShotStep.Finisher));
    }

    // ------------------------------------------------------------------ 耗蓝与冷却:自己的

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void CastingS47SpendsItsOwnMpOnceAndStartsItsOwnCooldown(int job)
    {
        using AttackRig rig = NewRig(job);
        HeroSkillSlot s47 = Slot47(rig);
        rig.Tick(SkillKeys.A);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.True(rig.Hero.GroundShotActive);
        Assert.False(rig.Hero.GroundShotSpecialActive);
        Assert.Equal(AttackSkillData.HeroMp - S47Cost, rig.Mp);
        Assert.Equal((double)S47CoolMs, s47.CooldownLeftMs);
        rig.Idle(60);
        Assert.Equal(AttackSkillData.HeroMp - S47Cost, rig.Mp);                          // 整条链走完也不再扣
        Assert.Equal(S47CoolMs - 600.0, s47.CooldownLeftMs);
    }

    [Fact]
    public void TheCooldownOfS47EndsExactlyAfterItsOwnCooldownTime()
    {
        using AttackRig rig = NewRig();
        rig.Tick(SkillKeys.A);
        rig.Idle(S47CoolMs / 10 - 2);
        Assert.False(rig.Hero.GroundShotActive);                                         // 链早就走完了,拦着的只有冷却
        rig.Tick(SkillKeys.A);                                                           // 倒数第二步:开头还剩 10 毫秒
        Assert.Equal(SkillCastResult.Cooldown, rig.S.Skills.LastCastResult);
        Assert.Equal(AttackSkillData.HeroMp - S47Cost, rig.Mp);
        Assert.False(rig.Hero.GroundShotActive);
        rig.Tick(SkillKeys.A);                                                           // 开头倒到 0
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(AttackSkillData.HeroMp - 2 * S47Cost, rig.Mp);
        Assert.True(rig.Hero.GroundShotActive);
    }

    [Theory]
    [InlineData(12, true)]
    [InlineData(11, true)]
    [InlineData(10, false)]
    [InlineData(1, false)]
    [InlineData(0, false)]
    public void TheMpGateOfS47IsExactlyItsOwnCost(int mp, bool casts)
    {
        using AttackRig rig = NewRig();
        Assert.True(rig.S.Vitals.TrySpendMp(AttackSkillData.HeroMp - mp));
        rig.Tick(SkillKeys.A);
        Assert.Equal(casts ? SkillCastResult.Cast : SkillCastResult.NoMp, rig.S.Skills.LastCastResult);
        Assert.Equal(casts ? mp - S47Cost : mp, rig.Mp);
        Assert.Equal(casts, rig.Hero.GroundShotActive);
        Assert.Equal(casts ? (double)S47CoolMs : 0.0, Slot47(rig).CooldownLeftMs);       // 放不出就不启动冷却
    }

    [Theory]
    [InlineData(14, true)]
    [InlineData(11, true)]
    [InlineData(10, false)]
    [InlineData(0, false)]
    public void TheHudGraysTheSlotOfS47ByItsOwnCost(int mp, bool usable)
    {
        using AttackRig rig = NewRig();
        Assert.True(rig.S.Vitals.TrySpendMp(AttackSkillData.HeroMp - mp));
        HudSkillState s47 = rig.S.SkillSlotStates().Single(s => s.Slot == 0);
        Assert.Equal(usable, s47.Usable);
        Assert.Equal(!usable, s47.LabelGray);
    }

    // ------------------------------------------------------------------ 起手的状态与放不出的情形

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void S47WorksFromStandingFromWalkingAndFromADash(int job)
    {
        using (AttackRig rig = NewRig(job))
        {
            rig.Tick(SkillKeys.A);
            Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
            Assert.Equal(GroundShotStep.Swing1, rig.Hero.GroundShotStep);
        }
        using (AttackRig rig = NewRig(job))
        {
            for (int i = 0; i < 4; i++)
            {
                rig.Tick(dirX: 1);
            }
            Assert.Equal(HeroMotion.Move, rig.Hero.Motion);
            rig.Tick(SkillKeys.A);
            Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
            Assert.Equal(GroundShotStep.Swing1, rig.Hero.GroundShotStep);
            Assert.Equal(AttackSkillData.HeroMp - S47Cost, rig.Mp);
        }
        using (AttackRig rig = NewRig(job))
        {
            rig.S.Update(50, 1, 0, false, false, SkillKeys.None);                        // 与主角层的状态测试同一个冲刺手势:50 毫秒一步,按—松—按
            rig.S.Update(50, 0, 0, false, false, SkillKeys.None);
            rig.S.Update(50, 1, 0, false, false, SkillKeys.None);
            Assert.Equal(HeroMotion.Dash, rig.Hero.Motion);
            rig.Tick(SkillKeys.A);
            Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
            Assert.Equal((GroundShotStep.Swing1, false), (rig.Hero.GroundShotStep, rig.Hero.GroundShotSpecialActive));
        }
    }

    [Theory]
    [InlineData("airborne")]
    [InlineData("hurt")]
    [InlineData("down")]
    [InlineData("otherSkill")]
    [InlineData("noGun")]
    [InlineData("noPlan")]
    public void ABusyHeroRefusesS47WithoutSpendingMpOrStartingTheCooldown(string scenario)
    {
        using AttackRig rig = scenario == "noGun" ? AttackRig.Create(2, -1, spec: GunShotSpec.WithSpecialShots, sync: SpecialShotData.Sync((S47Id, 2)))
            : NewRig(withThird: scenario == "otherSkill");
        rig.Idle(2);
        switch (scenario)
        {
            case "airborne":
                rig.Tick(jump: true);
                rig.Idle(1);
                Assert.True(rig.Hero.IsAirborne);
                break;
            case "hurt":
                rig.Hero.BeginHurt(100, 0, 100, false);
                Assert.True(rig.Hero.IsHurt);
                break;
            case "down":
                rig.Hero.BeginDown();
                Assert.True(rig.Hero.IsDown);
                break;
            case "otherSkill":
                rig.Tick(SkillKeys.D);
                Assert.Equal(HeroMotion.Skill, rig.Hero.Motion);
                break;
            case "noPlan":
                rig.S.UseHeroShots(null);
                break;
        }
        int mp = rig.Mp;
        rig.Tick(SkillKeys.A);
        Assert.Equal(SkillCastResult.Busy, rig.S.Skills.LastCastResult);
        Assert.Equal(mp, rig.Mp);
        Assert.Equal(0.0, Slot47(rig).CooldownLeftMs);
        Assert.False(rig.Hero.GroundShotActive);
        rig.Idle(80);
        Assert.Equal(0L, rig.S.HeroShotsFired);
        Assert.Equal(mp, rig.Mp);
    }

    // ------------------------------------------------------------------ 取消:无条件类,普通链的每一步都能放

    public static IEnumerable<object[]> NormalChainCases()
    {
        foreach (int job in new[] { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob })
        {
            foreach (GroundShotStep step in ChainSteps)
            {
                foreach (int extra in new[] { 0, 3 })
                {
                    yield return new object[] { job, step, extra };
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(NormalChainCases))]
    public void InTheOrdinaryChainS47CancelsAtEveryStepAndStartsAFreshBoostedChainFromSwingOne(int job, GroundShotStep step, int extra)
    {
        using AttackRig rig = NewRig(job, 3);
        IntoChainStep(rig, step);
        for (int i = 0; i < extra; i++)
        {
            rig.Tick(held: true);
        }
        int mp = rig.Mp;

        rig.Tick(cast: SkillKeys.A, held: true);

        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(mp - S47Cost, rig.Mp);
        Assert.Equal((double)S47CoolMs, Slot47(rig).CooldownLeftMs);
        Assert.True(rig.Hero.GroundShotActive);
        Assert.False(rig.Hero.GroundShotSpecialActive);                                   // 放出来的仍是普通链
        Assert.Equal(GroundShotStep.Swing1, rig.Hero.GroundShotStep);                      // 从挥击 1 重新起手(计数器与第一步一样)
        Assert.Equal(1, rig.Hero.GroundShotCount);
        Assert.NotEqual(HeroMotion.Skill, rig.Hero.Motion);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void ACancelledChainRestartsTheBoostedTimelineFromTheCancelStep(int job)
    {
        // 普通链第 0 步起手(攻击键按着),第 30 步(连发里)按 S47:新一轮从第 30 步起,加项 1000(男性):第 9 步进连发 = 第 39 步
        using AttackRig rig = NewRig(job, 3);
        rig.Tick(press: true, held: true);
        for (int i = 1; i < 30; i++)
        {
            rig.Tick(held: true);
        }
        Assert.Equal(GroundShotStep.Burst, rig.Hero.GroundShotStep);

        var log = new List<Obs>();
        for (int i = 0; i < 120; i++)
        {
            rig.Tick(i == 0 ? SkillKeys.A : SkillKeys.None, false, true);
            log.Add(Observe(rig));
        }
        Assert.Equal(GroundShotStep.Swing1, log[0].Gs);
        int burst = FirstIn(log, GroundShotStep.Burst);
        Assert.Equal(job == 2 ? 9 : 8, burst);                                            // 男性 100 毫秒 → 9;女性 1250 + 1000 → 88.89 毫秒 → 8
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void InsideTheBoostedChainAnotherUnconditionalSkillStillCancelsOutOfIt(int job)
    {
        using AttackRig rig = NewRig(job, 3, withS46: true);
        Run(rig, 20);
        Assert.True(rig.Hero.GroundShotActive);
        Assert.False(rig.Hero.GroundShotSpecialActive);
        int mp = rig.Mp;

        rig.Tick(cast: SkillKeys.S, held: true);

        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.True(rig.Hero.GroundShotSpecialActive);                                    // S46 的特殊链接过去
        Assert.Equal(GroundShotStep.Swing2, rig.Hero.GroundShotStep);
        Assert.Equal(mp - SpecialShotData.S46Mp, rig.Mp);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(25)]
    [InlineData(45)]
    public void TheKeyOfS47InsideItsOwnChainIsCooldownAndTheChainCarriesOnUntouched(int offset)
    {
        List<Obs> calm;
        using (AttackRig rig = NewRig(2, 3))
        {
            calm = Run(rig, 80);
        }
        using (AttackRig rig = NewRig(2, 3))
        {
            rig.Tick(SkillKeys.A, false, true);
            for (int i = 1; i < offset; i++)
            {
                rig.Tick(held: true);
            }
            int mp = rig.Mp;
            rig.Tick(SkillKeys.A, false, true);
            Assert.Equal(SkillCastResult.Cooldown, rig.S.Skills.LastCastResult);          // 冷却在忙之前:被拦的是冷却
            Assert.Equal(mp, rig.Mp);
            Assert.True(rig.Hero.GroundShotActive);
            Assert.False(rig.Hero.GroundShotSpecialActive);
            for (int i = offset + 1; i < 80; i++)
            {
                rig.Tick(held: true);
            }
            Assert.Equal(calm[79].Gs, rig.Hero.GroundShotStep);                           // 链与什么都没按时走到同一处
            Assert.Equal(calm[79].Fired, rig.S.HeroShotsFired);
        }
    }

    [Theory]
    [InlineData(5)]
    [InlineData(25)]
    [InlineData(45)]
    public void InsideTheSpecialChainOfAnotherSkillTheKeyOfS47IsBusy(int offset)
    {
        using AttackRig rig = NewRig(2, 3, withS46: true);
        rig.Tick(SkillKeys.S);
        for (int i = 1; i < offset; i++)
        {
            rig.Tick();
        }
        Assert.True(rig.Hero.GroundShotSpecialActive);
        int mp = rig.Mp;

        rig.Tick(SkillKeys.A);

        Assert.Equal(SkillCastResult.Busy, rig.S.Skills.LastCastResult);                  // 特殊链里什么技能都放不出:过了冷却与魔法两关,被忙拦下
        Assert.Equal(mp, rig.Mp);
        Assert.Equal(0.0, Slot47(rig).CooldownLeftMs);
        Assert.True(rig.Hero.GroundShotSpecialActive);
    }

    // ------------------------------------------------------------------ 不是限时增益

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void S47IsNotATimedBuffAndLeavesNothingBehind(int job)
    {
        Assert.Null(SkillRecipes.Default.FindBuff(job, S47Id));
        Assert.DoesNotContain(SkillRecipes.Default.AllJobBuffs, e => e.Recipe.SkillId == S47Id);
        Assert.DoesNotContain(SkillRecipes.Default.AllJobRecipes, e => e.Recipe.SkillId == S47Id);

        using AttackRig rig = NewRig(job, 3);
        Run(rig, 200);
        Assert.Equal(0, rig.S.Buffs.Count);
        Assert.False(rig.S.Buffs.Has(S47Id));
        Assert.Equal(0, rig.S.HeroObjectsSpawned);
    }

    [Fact]
    public void S47DoesNotNeedAnyOtherSkillLearnedAndBeingLearnedAlongsideChangesNothing()
    {
        List<Obs> alone;
        using (AttackRig rig = NewRig(2, 3))
        {
            alone = Run(rig, 150);
        }
        using (AttackRig rig = NewRig(2, 3, withS46: true))
        {
            Assert.NotNull(Slot46(rig));
            List<Obs> together = Run(rig, 150);
            Assert.Equal(alone.Select(o => (o.Gs, o.Active, o.Special, o.Count, o.Fired)), together.Select(o => (o.Gs, o.Active, o.Special, o.Count, o.Fired)));
        }
    }

    [Fact]
    public void TheOtherSpecialShotsAreUnchangedByTheBoostBeingRegistered()
    {
        // S46 在同一个世界里的特殊链时间轴不变(因子 1.5:终结弹步第 13 步、4 步后放行、换弹第 33 步、回站立第 55 步)
        using AttackRig rig = AttackRig.Create(2, 0, spec: GunShotSpec.WithSpecialShots, sync: SpecialShotData.Sync((S46Id, 2), (S47Id, 3), (S49Id, 2)));
        rig.Idle(2);
        var log = new List<Obs>();
        for (int i = 0; i < 90; i++)
        {
            rig.Tick(i == 0 ? SkillKeys.A : SkillKeys.None);
            TownHero h = rig.Hero;
            log.Add(new Obs(h.GroundShotStep, h.GroundShotActive, h.GroundShotSpecialActive, h.GroundShotCount, rig.S.HeroShotsFired, rig.Mp, 0.0));
        }
        Assert.Equal(13, FirstIn(log, GroundShotStep.Finisher));
        Assert.Equal(33, FirstIn(log, GroundShotStep.Reload));
        Assert.Equal(55, FirstStand(log));
        Assert.All(log.Take(55), o => Assert.True(o.Special));
    }
}
