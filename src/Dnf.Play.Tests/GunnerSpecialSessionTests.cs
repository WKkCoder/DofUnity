using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5c-1(单发特殊射击 S46、S49)在战斗会话里的行为:放技能的耗蓝、冷却与各种放不出的结果,特殊链在会话里的时间轴(挥击因子、终结弹尾量、换弹与否),
/// 终结弹的伤害换成技能伤害(只换这一发、只换两个伤害数)、枪声、命中,以及放完之后普通链与首批技能一字不变。
/// 世界是 <see cref="GunShotSpec.WithSpecialShots"/> 的合成数据(<see cref="SpecialShotData"/>):联网枪手(职业 2 与 5)穿第 0 把合成枪(方案 5、40、60、1000、1000),
/// 经服务端技能树学会 S46(格 0 = 键 A)与 S49(格 1 = 键 S);主角站在 (300, 100) 朝右,每一步 10 毫秒,开局两步空走。
/// <para>
/// 手算底稿(与 <see cref="GunnerSpecialChainTests"/> 同一份时间轴,步号 = 按下技能键那一步起算的 0 起步号):
/// 男性枪手方案 (连发 5、延迟 40、间隔 60、挥击 1000、收枪 1000),女性方案是 (5、30、45、1250、1000)(女性系数,M3a)。
/// S46 因子 = 1.0 + 列值 × 0.01 → 第 1、2、3 级 1.25 / 1.5 / 2.0:挥击 2 的 200 毫秒(第 2 帧起手)除以(方案挥击速度 × 因子),男性终结弹步第 15 / 13 / 9 步进入、4 步后放行(第 19 / 17 / 13 步)、
/// 换弹一步 220 毫秒(第 35 / 33 / 29 步进入)、第 57 / 55 / 51 步回站立;女性挥击速度 1.25:终结弹步 128 / 106.67 / 80 毫秒起,第 12 / 10 / 7 步进入,延迟 30 毫秒后放行(第 15 / 13 / 10 步),
/// 终结弹步 75 + 100 = 175 毫秒后进换弹(第 30 / 28 / 25 步),换弹 220 毫秒后回站立(第 52 / 50 / 47 步)。
/// S49 没有因子,尾量底数 150:男性终结弹步第 19 步进入、第 23 步放行,100 + 150 = 250 毫秒后回站立(第 44 步);女性挥击 160 毫秒后第 15 步进入、第 18 步放行,75 + 150 = 225 毫秒后回站立(第 38 步);都没有换弹步;
/// 普通链的终结弹放行后到打中同一个怪物(x = 560)用 32 步(M5a 的会话时间轴:放行第 103 步、命中第 135 步),特殊链照样。
/// </para>
/// </summary>
public class GunnerSpecialSessionTests
{
    private static int S46Id => SpecialShotData.S46Id;

    private static int S49Id => SpecialShotData.S49Id;

    private static SkillKeys KeyOf(string label) => label == "S46" ? SkillKeys.A : SkillKeys.S;

    private static HeroSkillSlot SlotOf(AttackRig rig, string label) => rig.S.Skills.SlotOfSkill(SpecialShotData.IdOf(label));

    /// <summary>两个技能都学:S46 进键 A、S49 进键 S,等级各按给的;开局空走两步。</summary>
    private static AttackRig NewRig(int job = 2, int level46 = 2, int level49 = 2, int[] monsterXs = null, GunShotSpec spec = null, int gun = 0)
    {
        AttackRig rig = AttackRig.Create(job, gun, monsterXs, spec: spec ?? GunShotSpec.WithSpecialShots,
            sync: SpecialShotData.Sync((S46Id, level46), (S49Id, level49)));
        rig.Idle(2);
        return rig;
    }

    /// <summary>一步之后的观测:链的步与是否在走、是否特殊链、动作、累计放出的子弹数、在飞的子弹数、命中数、魔法值、两个技能的冷却、朝向。</summary>
    private readonly record struct Obs(GroundShotStep Gs, bool Active, bool Special, HeroMotion Motion, long Fired, int Live, int Hits, int Mp, double Cd46, double Cd49, bool FacingLeft);

    /// <summary>某一步新放出来的子弹:放出那一步的步号、子弹本身、放出那一刻的攻击信息与单发覆盖。</summary>
    private readonly record struct Bullet(int Step, HeroProjectile Shot, HeroStrikeInfo Strike, HeroStrikeInfo? Override);

    private sealed class Probe
    {
        public readonly AttackRig Rig;
        public readonly List<Obs> Log = new List<Obs>();
        public readonly List<Bullet> Bullets = new List<Bullet>();

        /// <summary>每一步放出来的枪声(<c>gs_fire_</c> 开头的标签):步号、标签、种类。</summary>
        public readonly List<(int Step, string Key, SoundCueKind Kind)> Fire = new List<(int, string, SoundCueKind)>();

        public Probe(AttackRig rig)
        {
            Rig = rig;
        }

        public void Step(SkillKeys cast = SkillKeys.None, bool press = false, bool held = false, int dirX = 0, int dirY = 0, bool jump = false)
        {
            RoomCombatSession s = Rig.S;
            long before = s.HeroShotsFired;
            Rig.Tick(cast, press, held, dirX, dirY, jump);
            int step = Log.Count;
            var cues = new List<SoundCue>();
            s.DrainSounds(cues);
            foreach (SoundCue c in cues)
            {
                if (c.Key != null && c.Key.StartsWith("gs_fire_", StringComparison.Ordinal))
                {
                    Fire.Add((step, c.Key, c.Kind));
                }
            }
            Assert.True(s.HeroShotsFired - before <= 1, "一步放出了不止一颗子弹");
            if (s.HeroShotsFired > before)
            {
                HeroProjectile shot = s.HeroShots[s.HeroShots.Count - 1];
                Bullets.Add(new Bullet(step, shot, shot.Strike, shot.StrikeOverride));
            }
            TownHero h = Rig.Hero;
            Log.Add(new Obs(h.GroundShotStep, h.GroundShotActive, h.GroundShotSpecialActive, h.Motion, s.HeroShotsFired, s.HeroShots.Count, s.Hits, Rig.Mp,
                CooldownOf(S46Id), CooldownOf(S49Id), h.FacingLeft));
        }

        private double CooldownOf(int skillId)
        {
            HeroSkillSlot slot = Rig.S.Skills.SlotOfSkill(skillId);
            return slot == null ? -1.0 : slot.CooldownLeftMs;
        }

        /// <summary>走 <paramref name="steps"/> 步;技能键、攻击键的按下边沿与方向键只在这一次调用的第一步给,攻击键按着(<paramref name="held"/>)每一步都给。</summary>
        public void Run(int steps, SkillKeys cast = SkillKeys.None, bool press = false, bool held = false, int dirX = 0)
        {
            for (int i = 0; i < steps; i++)
            {
                bool first = i == 0;
                Step(first ? cast : SkillKeys.None, first && press, held, first ? dirX : 0);
            }
        }
    }

    private static int First(List<Obs> log, Func<Obs, bool> match, int from = 0)
    {
        for (int i = from; i < log.Count; i++)
        {
            if (match(log[i]))
            {
                return i;
            }
        }
        return -1;
    }

    /// <summary>特殊链的四个时刻:进终结弹步、放行(累计子弹数变成 1)、进换弹步(没有为 -1)、回站立(链不再在走)的步号。</summary>
    private static (int Finisher, int Release, int Reload, int Stand) Timeline(List<Obs> log)
    {
        return (First(log, o => o.Gs == GroundShotStep.Finisher), First(log, o => o.Fired >= 1), First(log, o => o.Gs == GroundShotStep.Reload), First(log, o => !o.Active, 1));
    }

    // ------------------------------------------------------------------ 槽:规格、折好的伤害数、键、耗蓝、冷却

    [Theory]
    [InlineData(2, "S46", 1, 210, 0)]
    [InlineData(2, "S46", 2, 230, 0)]
    [InlineData(2, "S46", 3, 250, 0)]
    [InlineData(2, "S49", 1, 310, 40)]
    [InlineData(2, "S49", 2, 330, 60)]
    [InlineData(2, "S49", 3, 350, 80)]
    [InlineData(5, "S46", 1, 210, 0)]
    [InlineData(5, "S46", 2, 230, 0)]
    [InlineData(5, "S46", 3, 250, 0)]
    [InlineData(5, "S49", 1, 310, 40)]
    [InlineData(5, "S49", 2, 330, 60)]
    [InlineData(5, "S49", 3, 350, 80)]
    public void TheSlotCarriesTheSpecAndTheDamageNumbersFoldedForTheLearnedLevel(int job, string label, int level, int percent, int fixedPart)
    {
        using AttackRig rig = NewRig(job, level, level);
        HeroSkillSlot slot = SlotOf(rig, label);
        Assert.NotNull(slot);
        Assert.Same(SkillRecipes.Default.FindShot(job, slot.SkillId), slot.Shot);
        Assert.Equal(level, slot.Level);
        Assert.Equal((percent, fixedPart), (slot.ShotRatePercent, slot.ShotFixed));
        Assert.Null(slot.Recipe);
        Assert.Null(slot.Buff);
        Assert.Null(slot.MpSourceSlot);
        Assert.Equal(GunnerShotCancelClass.Unconditional, slot.ShotCancel);
        Assert.True(HeroSkills.IsImplemented(job, slot.SkillId));
    }

    [Theory]
    [InlineData(2, "S46", SkillKeys.A, 13, 6000)]
    [InlineData(2, "S49", SkillKeys.S, 17, 7000)]
    [InlineData(5, "S46", SkillKeys.A, 13, 6000)]
    [InlineData(5, "S49", SkillKeys.S, 17, 7000)]
    public void TheSlotKeyCostAndCooldownComeFromTheSkillFile(int job, string label, SkillKeys key, int mp, int cooldownMs)
    {
        using AttackRig rig = NewRig(job);
        HeroSkillSlot slot = SlotOf(rig, label);
        Assert.Equal((key, mp, cooldownMs), (slot.Key, slot.ConsumeMp, slot.CooldownMs));
        Assert.Equal(mp, slot.EffectiveConsumeMp);
    }

    // ------------------------------------------------------------------ 时间轴

    [Theory]
    [InlineData(2, 1, 15, 19, 35, 57)]
    [InlineData(2, 2, 13, 17, 33, 55)]
    [InlineData(2, 3, 9, 13, 29, 51)]
    [InlineData(5, 1, 12, 15, 30, 52)]
    [InlineData(5, 2, 10, 13, 28, 50)]
    [InlineData(5, 3, 7, 10, 25, 47)]
    public void S46RunsTheSpecialChainAtTheSwingFactorOfItsLevel(int job, int level, int finisher, int release, int reload, int stand)
    {
        using AttackRig rig = NewRig(job, level);
        var p = new Probe(rig);
        p.Run(90, SkillKeys.A);

        Assert.Equal((finisher, release, reload, stand), Timeline(p.Log));
        Assert.Equal(GroundShotStep.Swing2, p.Log[0].Gs);                                       // 起手那一步就在挥击 2(跳过挥击 1 与连发)
        Assert.Equal(GroundShotStep.Swing2, p.Log[finisher - 1].Gs);
        Assert.Equal(GroundShotStep.Finisher, p.Log[reload - 1].Gs);
        Assert.Equal(GroundShotStep.Reload, p.Log[stand - 1].Gs);
        Assert.All(p.Log.Take(stand), o => Assert.True(o.Active && o.Special && o.Motion == HeroMotion.Attack));
        Assert.All(p.Log.Skip(stand), o => Assert.False(o.Active || o.Special));
        Assert.DoesNotContain(p.Log, o => o.Gs == GroundShotStep.Swing1 || o.Gs == GroundShotStep.Burst);
        Assert.All(p.Log.Skip(release), o => Assert.Equal(1L, o.Fired));                       // 整条链只放一颗子弹
        Assert.Equal(1L, rig.S.HeroShotsFired);
    }

    [Theory]
    [InlineData(2, 1, 19, 23, 44)]
    [InlineData(2, 2, 19, 23, 44)]
    [InlineData(2, 3, 19, 23, 44)]
    [InlineData(5, 1, 15, 18, 38)]
    [InlineData(5, 2, 15, 18, 38)]
    [InlineData(5, 3, 15, 18, 38)]
    public void S49RunsTheSpecialChainWithTheBaseTailAndWithoutAReloadStepWhateverTheLevel(int job, int level, int finisher, int release, int stand)
    {
        using AttackRig rig = NewRig(job, 2, level);
        var p = new Probe(rig);
        p.Run(90, SkillKeys.S);

        Assert.Equal((finisher, release, -1, stand), Timeline(p.Log));
        Assert.Equal(GroundShotStep.Swing2, p.Log[0].Gs);
        Assert.Equal(GroundShotStep.Finisher, p.Log[stand - 1].Gs);                              // 终结弹步一直到站立前一步
        Assert.All(p.Log.Take(stand), o => Assert.True(o.Active && o.Special && o.Motion == HeroMotion.Attack));
        Assert.DoesNotContain(p.Log, o => o.Gs == GroundShotStep.Reload || o.Gs == GroundShotStep.Swing1 || o.Gs == GroundShotStep.Burst);
        Assert.Equal(1L, rig.S.HeroShotsFired);
    }

    [Theory]
    [InlineData("S46")]
    [InlineData("S49")]
    public void ASpecialShotSpawnsNoSkillObjectAndStartsNoTimedBuff(string label)
    {
        using AttackRig rig = NewRig(2, monsterXs: new[] { 560 });
        var p = new Probe(rig);
        p.Run(120, KeyOf(label));
        Assert.Equal(0, rig.S.HeroObjectsSpawned);
        Assert.Empty(rig.S.HeroObjects);
        Assert.Equal(0, rig.S.Buffs.Count);
    }

    // ------------------------------------------------------------------ 耗蓝与冷却

    [Theory]
    [InlineData(2, "S46", 13, 6000)]
    [InlineData(2, "S49", 17, 7000)]
    [InlineData(5, "S46", 13, 6000)]
    [InlineData(5, "S49", 17, 7000)]
    public void CastingSpendsTheMpExactlyOnceAndStartsTheFullCooldownOfThatSkillOnly(int job, string label, int mp, int cooldownMs)
    {
        using AttackRig rig = NewRig(job);
        HeroSkillSlot slot = SlotOf(rig, label);
        HeroSkillSlot other = SlotOf(rig, label == "S46" ? "S49" : "S46");
        rig.Tick(KeyOf(label));
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.True(rig.Hero.GroundShotSpecialActive);
        Assert.Equal(AttackSkillData.HeroMp - mp, rig.Mp);
        Assert.Equal((double)cooldownMs, slot.CooldownLeftMs);
        Assert.Equal(0.0, other.CooldownLeftMs);
        rig.Idle(60);
        Assert.Equal(AttackSkillData.HeroMp - mp, rig.Mp);                                      // 整条链走完也不再扣
        Assert.Equal(cooldownMs - 600.0, slot.CooldownLeftMs);
        Assert.Equal(0.0, other.CooldownLeftMs);
    }

    [Theory]
    [InlineData("S46", 6000, 13)]
    [InlineData("S49", 7000, 17)]
    public void TheCooldownEndsExactlyAfterTheCooldownTime(string label, int cooldownMs, int mp)
    {
        using AttackRig rig = NewRig();
        SkillKeys key = KeyOf(label);
        rig.Tick(key);
        rig.Idle(cooldownMs / 10 - 2);
        Assert.False(rig.Hero.GroundShotActive);                                                // 链早就走完了,拦着的只有冷却
        rig.Tick(key);                                                                          // 倒数第二步:开头还剩 10 毫秒
        Assert.Equal(SkillCastResult.Cooldown, rig.S.Skills.LastCastResult);
        Assert.Equal(AttackSkillData.HeroMp - mp, rig.Mp);
        Assert.False(rig.Hero.GroundShotActive);
        rig.Tick(key);                                                                          // 开头倒到 0
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(AttackSkillData.HeroMp - 2 * mp, rig.Mp);
        Assert.True(rig.Hero.GroundShotSpecialActive);
    }

    [Theory]
    [InlineData("S46", 14, true)]
    [InlineData("S46", 13, true)]
    [InlineData("S46", 12, false)]
    [InlineData("S46", 0, false)]
    [InlineData("S49", 18, true)]
    [InlineData("S49", 17, true)]
    [InlineData("S49", 16, false)]
    [InlineData("S49", 0, false)]
    public void TheMpGateIsExactlyTheCost(string label, int mp, bool casts)
    {
        using AttackRig rig = NewRig();
        int cost = label == "S46" ? 13 : 17;
        Assert.True(rig.S.Vitals.TrySpendMp(AttackSkillData.HeroMp - mp));
        rig.Tick(KeyOf(label));
        Assert.Equal(casts ? SkillCastResult.Cast : SkillCastResult.NoMp, rig.S.Skills.LastCastResult);
        Assert.Equal(casts ? mp - cost : mp, rig.Mp);
        Assert.Equal(casts, rig.Hero.GroundShotSpecialActive);
        Assert.Equal(casts ? (label == "S46" ? 6000.0 : 7000.0) : 0.0, SlotOf(rig, label).CooldownLeftMs);
    }

    [Fact]
    public void TheTwoSkillsHaveIndependentCooldownsAndMp()
    {
        using AttackRig rig = NewRig();
        rig.Tick(SkillKeys.A);                                                                  // S46
        rig.Idle(60);                                                                           // 链走完
        rig.Tick(SkillKeys.S);                                                                  // S49 照放得出
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(AttackSkillData.HeroMp - 13 - 17, rig.Mp);
        Assert.Equal(7000.0, SlotOf(rig, "S49").CooldownLeftMs);
        Assert.Equal(6000.0 - 610, SlotOf(rig, "S46").CooldownLeftMs);
    }

    // ------------------------------------------------------------------ 放不出的情形:忙(不扣蓝、不进冷却)与没绑定

    [Theory]
    [InlineData("airborne", "S46")]
    [InlineData("airborne", "S49")]
    [InlineData("hurt", "S46")]
    [InlineData("hurt", "S49")]
    [InlineData("down", "S46")]
    [InlineData("down", "S49")]
    [InlineData("otherSkill", "S46")]
    [InlineData("otherSkill", "S49")]
    [InlineData("noGun", "S46")]
    [InlineData("noGun", "S49")]
    [InlineData("noPlan", "S46")]
    [InlineData("noPlan", "S49")]
    public void ABusyHeroRefusesTheCastWithoutSpendingMpOrStartingTheCooldown(string scenario, string label)
    {
        // 第三个技能 S33(键 D)只给"在别的技能里"这一情形用
        using AttackRig rig = scenario == "otherSkill"
            ? AttackRig.Create(2, 0, spec: GunShotSpec.WithSpecialShots, sync: SpecialShotData.Sync((S46Id, 2), (S49Id, 2), (AttackSkillData.S33Id, 2)))
            : NewRig(gun: scenario == "noGun" ? -1 : 0);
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
        rig.Tick(KeyOf(label));
        Assert.Equal(SkillCastResult.Busy, rig.S.Skills.LastCastResult);
        Assert.Equal(mp, rig.Mp);
        Assert.Equal(0.0, SlotOf(rig, label).CooldownLeftMs);
        Assert.False(rig.Hero.GroundShotSpecialActive);
        rig.Idle(80);
        Assert.False(rig.Hero.GroundShotSpecialActive);
        Assert.Equal(0L, rig.S.HeroShotsFired);
        Assert.Equal(mp, rig.Mp);
        Assert.Equal(0.0, SlotOf(rig, label).CooldownLeftMs);
    }

    [Fact]
    public void ARefusedCastCanBeRepeatedLaterAndThenWorksNormally()
    {
        using AttackRig rig = NewRig();
        rig.Hero.BeginDown();
        rig.Tick(SkillKeys.A);
        Assert.Equal(SkillCastResult.Busy, rig.S.Skills.LastCastResult);
        rig.Hero.EndDown();
        rig.Idle(5);
        rig.Tick(SkillKeys.A);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(AttackSkillData.HeroMp - 13, rig.Mp);
        Assert.True(rig.Hero.GroundShotSpecialActive);
    }

    [Fact]
    public void ASkillThatWasNotLearnedHasNoSlotAndItsKeyDoesNothing()
    {
        // 只学 S49(进格 0 = 键 A):S46 没有槽;键 S(格 1)没有绑定
        using AttackRig rig = AttackRig.Create(2, 0, spec: GunShotSpec.WithSpecialShots, sync: SpecialShotData.Sync((S49Id, 2)));
        rig.Idle(2);
        Assert.Null(rig.S.Skills.SlotOfSkill(S46Id));
        rig.Tick(SkillKeys.S);
        Assert.Equal(SkillCastResult.NotBound, rig.S.Skills.LastCastResult);
        Assert.False(rig.Hero.GroundShotActive);
        Assert.Equal(AttackSkillData.HeroMp, rig.Mp);
        rig.Tick(SkillKeys.A);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(AttackSkillData.HeroMp - 17, rig.Mp);
    }

    [Fact]
    public void WithNothingLearnedNeitherKeyDoesAnything()
    {
        using AttackRig rig = AttackRig.Create(2, 0, spec: GunShotSpec.WithSpecialShots, learn: false);
        rig.Idle(2);
        Assert.Null(rig.S.Skills.SlotOfSkill(S46Id));
        Assert.Null(rig.S.Skills.SlotOfSkill(S49Id));
        rig.Tick(SkillKeys.A | SkillKeys.S);
        Assert.Equal(SkillCastResult.NotBound, rig.S.Skills.LastCastResult);
        Assert.False(rig.Hero.GroundShotActive);
        Assert.Equal(AttackSkillData.HeroMp, rig.Mp);
    }

    // ------------------------------------------------------------------ 终结弹:伤害数、枪声、命中

    [Theory]
    [InlineData(2, "S46", 1, 210, 0)]
    [InlineData(2, "S46", 2, 230, 0)]
    [InlineData(2, "S46", 3, 250, 0)]
    [InlineData(2, "S49", 1, 310, 40)]
    [InlineData(2, "S49", 2, 330, 60)]
    [InlineData(2, "S49", 3, 350, 80)]
    [InlineData(5, "S46", 1, 210, 0)]
    [InlineData(5, "S46", 2, 230, 0)]
    [InlineData(5, "S46", 3, 250, 0)]
    [InlineData(5, "S49", 1, 310, 40)]
    [InlineData(5, "S49", 2, 330, 60)]
    [InlineData(5, "S49", 3, 350, 80)]
    public void TheFinisherBulletCarriesTheSkillDamageAndTheRestOfItsAttackInfoStaysTheTemplates(int job, string label, int level, int percent, int fixedPart)
    {
        using AttackRig rig = NewRig(job, level, level);
        var p = new Probe(rig);
        p.Run(70, KeyOf(label));

        Bullet b = Assert.Single(p.Bullets);
        Assert.True(b.Override.HasValue);
        Assert.Equal((percent, fixedPart, true), (b.Strike.SkillRatePercent, b.Strike.SkillFixed, b.Strike.IsSkillDamage));
        Assert.Equal(b.Override.Value, b.Strike);
        HeroStrikeInfo template = b.Shot.Template.Strike;
        Assert.False(template.IsSkillDamage);                                                   // 模板自己不是技能伤害:换的确实是这一发
        Assert.Equal(template, b.Strike.WithSkillDamage(template.SkillRatePercent, template.SkillFixed));      // 除两个伤害数之外与模板逐字段相同
    }

    [Theory]
    [InlineData("S46", 17)]
    [InlineData("S49", 23)]
    public void TheSpecialChainFiresOneBulletWithTheFinisherSoundAtTheRelease(string label, int release)
    {
        using AttackRig rig = NewRig(2);
        var p = new Probe(rig);
        p.Run(70, KeyOf(label));
        Assert.Equal(new[] { (release, GunShots.FireSoundB(0), SoundCueKind.Effect) }, p.Fire.ToArray());
        Assert.Equal(release, Assert.Single(p.Bullets).Step);
    }

    [Theory]
    [InlineData("S46", 17)]
    [InlineData("S49", 23)]
    public void TheBulletHitsTheMonsterAheadOnceAfterTheSameFlightTimeAsTheNormalFinisher(string label, int release)
    {
        using AttackRig rig = NewRig(2, monsterXs: new[] { 560 });
        var p = new Probe(rig);
        p.Run(120, KeyOf(label));
        Assert.Equal(release + 32, First(p.Log, o => o.Hits > 0));
        Assert.Equal(1, rig.S.Hits);
        Assert.Equal(1, rig.S.HeroShotHits);
        Assert.True(rig.DamageTaken() > 0);
    }

    [Theory]
    [InlineData("S46")]
    [InlineData("S49")]
    public void ADeeperLevelDealsMoreDamage(string label)
    {
        var damage = new int[3];
        for (int level = 1; level <= 3; level++)
        {
            using AttackRig rig = NewRig(2, level, level, new[] { 560 });
            new Probe(rig).Run(120, KeyOf(label));
            damage[level - 1] = rig.DamageTaken();
        }
        Assert.True(damage[0] > 0);
        Assert.True(damage[1] > damage[0]);
        Assert.True(damage[2] > damage[1]);
    }

    [Fact]
    public void APressedDirectionKeyTurnsTheHeroAndTheBulletFliesThatWay()
    {
        using AttackRig left = NewRig(2, monsterXs: new[] { 40 });
        var pl = new Probe(left);
        pl.Run(90, SkillKeys.A, dirX: -1);
        Assert.All(pl.Log, o => Assert.True(o.FacingLeft));
        Assert.True(pl.Bullets.Single().Shot.FacingLeft);
        Assert.Equal(1, left.S.Hits);

        using AttackRig right = NewRig(2, monsterXs: new[] { 40 });                             // 朝右放:背后的怪物挨不到
        var pr = new Probe(right);
        pr.Run(90, SkillKeys.A);
        Assert.All(pr.Log, o => Assert.False(o.FacingLeft));
        Assert.Equal(0, right.S.Hits);
    }

    [Fact]
    public void AnAttackPressInTheSameStepAsTheCastChangesNothing()
    {
        using AttackRig plain = NewRig(2, monsterXs: new[] { 560 });
        var a = new Probe(plain);
        a.Run(160, SkillKeys.A);
        using AttackRig pressed = NewRig(2, monsterXs: new[] { 560 });
        var b = new Probe(pressed);
        b.Run(160, SkillKeys.A, press: true);
        Assert.Equal(a.Log, b.Log);
        Assert.Equal(1L, pressed.S.HeroShotsFired);
    }

    // ------------------------------------------------------------------ 放完之后:普通链与首批技能不受影响

    [Fact]
    public void WithTheAttackKeyHeldTheNextNormalChainStartsAfterTheSpecialOneAndItsBulletsAreOrdinary()
    {
        // S46 二级:特殊链第 55 步回站立,攻击键一直按着:下一步(第 56 步)普通链起手,放行在起手后第 23、33、43、103 步
        using AttackRig rig = NewRig(2, monsterXs: new[] { 560 });
        var p = new Probe(rig);
        p.Run(170, SkillKeys.A, held: true);

        Assert.Equal(new[] { 17, 79, 89, 99, 159 }, p.Bullets.Select(b => b.Step).ToArray());
        Assert.True(p.Bullets[0].Override.HasValue);
        Assert.Equal((230, 0), (p.Bullets[0].Strike.SkillRatePercent, p.Bullets[0].Strike.SkillFixed));
        foreach (Bullet b in p.Bullets.Skip(1))
        {
            Assert.False(b.Override.HasValue);
            Assert.Equal(b.Shot.Template.Strike, b.Strike);
            Assert.False(b.Strike.IsSkillDamage);
        }
    }

    [Fact]
    public void ANormalChainBeforeTheSpecialOneKeepsItsBulletsOrdinaryToo()
    {
        // 普通链先打出第一发(第 23 步放行),第 30 步按技能键 A:特殊链取代它(普通链第二发本该第 33 步放行,不再放),特殊链的终结弹第 30 + 17 = 47 步放行、是技能伤害;
        // 之后(攻击键一直按着)普通链再起手,新放的子弹都是普通的
        using AttackRig rig = NewRig(2, monsterXs: new[] { 560 });
        var p = new Probe(rig);
        p.Run(30, press: true, held: true);
        Assert.Equal(new[] { 23 }, p.Bullets.Select(b => b.Step).ToArray());
        p.Run(90, SkillKeys.A, held: true);
        Assert.Equal(SkillCastResult.Cast, rig.S.Skills.LastCastResult);
        Assert.Equal(new[] { 23, 47 }, p.Bullets.Take(2).Select(b => b.Step).ToArray());
        Assert.False(p.Bullets[0].Override.HasValue);
        Assert.True(p.Bullets[1].Override.HasValue);
        Assert.Equal((230, 0), (p.Bullets[1].Strike.SkillRatePercent, p.Bullets[1].Strike.SkillFixed));
        Assert.True(p.Bullets.Count >= 3);
        Assert.All(p.Bullets.Skip(2), b => Assert.False(b.Override.HasValue));
    }

    [Fact]
    public void TheSpecialCatalogChangesNothingForTheNormalChainAndTheFirstBatchSkills()
    {
        static string Run(GunShotSpec spec)
        {
            using AttackRig rig = AttackRig.Create(2, 0, new[] { 350, 560 }, spec: spec, learnBuff: true, learnS30: true);
            var log = new List<string>();
            for (int i = 0; i < 400; i++)
            {
                SkillKeys cast = i == 0 ? SkillKeys.S : i == 41 ? SkillKeys.A : i == 80 ? SkillKeys.D : i == 140 ? SkillKeys.F : SkillKeys.None;
                bool chain = i >= 200;
                rig.Tick(cast, press: i == 200, held: chain);
                log.Add(rig.Signature() + "|" + rig.Hero.GroundShotStep + "|" + rig.S.HeroShotsFired + "|" + rig.S.HeroShots.Count + "|" + rig.Mp);
            }
            Assert.Null(rig.S.Skills.SlotOfSkill(S46Id));                                     // 没学的两个特殊射击没有槽
            Assert.Null(rig.S.Skills.SlotOfSkill(S49Id));
            return string.Join("\n", log);
        }

        string baseline = Run(GunShotSpec.WithAttackSkills);
        string withCatalog = Run(GunShotSpec.WithSpecialShots);
        Assert.Equal(baseline, withCatalog);
    }

    // ------------------------------------------------------------------ 只落表的数据位不影响任何行为

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    public void ChangingTheColumnsNobodyReadsChangesNothingThatHappensStepByStep(int factor)
    {
        static (string Log, int[] Probes) Run(GunShotSpec spec)
        {
            using AttackRig rig = NewRig(2, 3, 3, new[] { 340, 560 }, spec);
            var p = new Probe(rig);
            for (int i = 0; i < 220; i++)
            {
                p.Step(i == 0 ? SkillKeys.A : i == 70 ? SkillKeys.S : SkillKeys.None);
            }
            string log = string.Join("\n", p.Log.Select((o, i) => i + ":" + o)) + "\n" + p.Bullets.Count + "|" + rig.Signature();
            HeroSkillSlot s46 = rig.S.Skills.SlotOfSkill(S46Id);
            HeroSkillSlot s49 = rig.S.Skills.SlotOfSkill(S49Id);
            int[] probes =
            {
                s46.Def.GetLevel(3, 2, false), s46.Def.GetLevel(3, 3, false),
                s49.Def.GetLevel(3, 0, false), s49.Def.GetLevel(3, 1, false), s49.Def.GetLevel(3, 4, false), s49.Def.GetStatic(1, false), s49.Def.GetStatic(2, false),
                GunnerSpecialRules.PlaceholderCount(s46.Shot), GunnerSpecialRules.PlaceholderCount(s49.Shot),
            };
            return (log, probes);
        }

        (string baseline, _) = Run(GunShotSpec.WithSpecialShots);
        (string changed, int[] probes) = Run(GunShotSpec.WithSpecialShotsUnwired(factor));
        Assert.Equal(baseline, changed);
        // 世界确实变了:没人读的列乘了倍数(S46 第 2、3 列;S49 第 0、1、4 列与 [static data] 第 1、2 项),它们都算占位(规格上的未接线清单:S46 五项、S49 三项)
        Assert.Equal(new[] { 7 * factor, 8 * factor, 1 * factor, 2 * factor, 9 * factor, 3 * factor, 4 * factor, 5, 3 }, probes);
    }
}
