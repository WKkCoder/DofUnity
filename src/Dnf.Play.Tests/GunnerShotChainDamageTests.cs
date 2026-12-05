using Dnf.Game;
using Dnf.Render;
using static Dnf.Play.Tests.GunnerWireKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4W 端到端:真射击链(空中序列、地面链)放出的子弹,经放行点的出身、命中结算的上下文折算,伤害里到底有没有增益九条。
/// 世界:<see cref="GunShotSpec.WithFormulaBullets"/>——一颗标准枪 0 的子弹打一只新怪物 = 100 × (1 + 枪的伤害加成) × 1.1(额外命中) = 121 点(<see cref="FormulaBulletDamage"/>);
/// 附加攻击力 p 个百分点 → 乘 (1 + p / 100) 向零取整(+100 → 242、+50 → 181、+150 → 302.5 → 302、+200 → 363)。
/// 站位:地面链的怪物放在 x = 420(挥击框 [320, 380] 之外,不被近战混进来),空中序列的放在 x = 360;每颗子弹各打一只怪物(一发就死),所以每一次命中的伤害都是"新怪物"的数。
/// 期望的步号与顺序来自 <see cref="GroundShotSessionTests"/> 手算过的链时间线(男:第 23、33、43 步放三发普通弹,第 103 步放终结弹,命中晚九步);这里只对命中伤害的先后序列下断言。
/// 近战挥击与被动对象的接线在 <see cref="GunnerHitWiringTests"/>(竞技场,挥击伤害有正的底数)里测:夹具世界里的近战挥击没有武器伤害,底数是下限 1 点,倍率看不出。
/// </summary>
public sealed class GunnerShotChainDamageTests : IDisposable
{
    private readonly Worlds _worlds = new Worlds();

    public void Dispose()
    {
        _worlds.Dispose();
    }

    private static readonly int[] EightAt420 = { 420, 420, 420, 420, 420, 420, 420, 420 };

    private static readonly int[] FourAt360 = { 360, 360, 360, 360 };

    /// <summary>站着按住攻击键走 <paramref name="steps"/> 步,按先后返回每一步新增的伤害(只记大于 0 的)。</summary>
    private static List<long> GroundDamages(RoomCombatSession s, int steps)
    {
        var spy = new GunnerAimKit.Spy(s);                              // 要装上才有"开火后回调"(这里用不上数据,只是与别的台子同形)
        var list = new List<long>();
        long last = s.TotalDamage;
        for (int i = 0; i < steps; i++)
        {
            spy.Step = i;
            s.SkillsHeld = SkillKeys.Attack;
            s.Update(10, 0, 0, i == 0, false);
            if (s.TotalDamage != last)
            {
                list.Add(s.TotalDamage - last);
                last = s.TotalDamage;
            }
        }
        return list;
    }

    /// <summary>起跳、按住攻击键走 70 步(落地以前),按先后返回每一步新增的伤害(只记大于 0 的)。</summary>
    private static List<long> AirDamages(RoomCombatSession s)
    {
        var rig = new GunnerAimKit.JumpRig(s);
        var list = new List<long>();
        long last = s.TotalDamage;
        for (int i = 0; i < 70; i++)
        {
            rig.Run(1);
            if (s.TotalDamage != last)
            {
                list.Add(s.TotalDamage - last);
                last = s.TotalDamage;
            }
        }
        return list;
    }

    public static IEnumerable<object[]> Jobs()
    {
        yield return new object[] { MaleJob };
        yield return new object[] { FemaleJob };
    }

    // ------------------------------------------------------------------ 持有物:扣了弹的子弹才吃,没扣的不吃

    [Theory]
    [MemberData(nameof(Jobs))]
    public void GroundBulletsTakeTheHoldingBonusExactlyForTheRoundsTheyConsumedAndNotAfterTheLastRound(int job)
    {
        RoomCombatSession s = _worlds.Session(job, 0, EightAt420);
        GunnerHolding holding = Holding(ammo: 2, columnA: 100);
        s.Buffs.LoadHolding(holding);

        List<long> damages = GroundDamages(s, 110);

        // 前两发各扣一发(弹药 2 → 0,淡出窗口起):列 A +100 个百分点 = 121 × 2;第三发起的子弹没有弹可扣,哪怕还在淡出窗口里也不带持有物:121
        Assert.Equal(new long[] { 2 * FormulaBulletDamage, 2 * FormulaBulletDamage, FormulaBulletDamage, FormulaBulletDamage }, damages.Take(4).ToArray());
        Assert.Equal(2, s.HoldingShotsConsumed);
        Assert.Equal(2, s.HoldingShotHits);                             // 持有物真的参与了的命中只有前两下
    }

    [Theory]
    [MemberData(nameof(Jobs))]
    public void AirBulletsTakeTheHoldingBonusExactlyForTheRoundsTheyConsumed(int job)
    {
        RoomCombatSession s = _worlds.Session(job, 0, FourAt360);
        GunnerHolding holding = Holding(ammo: 1, columnA: 100);
        s.Buffs.LoadHolding(holding);

        List<long> damages = AirDamages(s);

        Assert.True(damages.Count >= 2, "前提:至少两发命中");
        Assert.Equal(new long[] { 2 * FormulaBulletDamage, FormulaBulletDamage }, damages.Take(2).ToArray());   // 第一发扣掉唯一的一发:× 2;之后的没弹了:121
        Assert.All(damages.Skip(1), d => Assert.Equal(FormulaBulletDamage, d));
        Assert.Equal(1, s.HoldingShotsConsumed);
        Assert.Equal(1, s.HoldingShotHits);
    }

    [Theory]
    [MemberData(nameof(Jobs))]
    public void TheColumnBBonusReachesOrdinaryMonstersShotByTheRealChain(int job)
    {
        RoomCombatSession s = _worlds.Session(job, 0, EightAt420);
        s.Buffs.LoadHolding(Holding(ammo: 1, columnA: 0, columnB: 100));       // 只有列 B:对"怪物类" +100%(要求类型符合,普通怪物符合)

        List<long> damages = GroundDamages(s, 80);

        Assert.True(damages.Count >= 2, "前提:至少两发命中");
        Assert.Equal(new long[] { 2 * FormulaBulletDamage, FormulaBulletDamage }, damages.Take(2).ToArray());
    }

    [Theory]
    [MemberData(nameof(Jobs))]
    public void AGunnerWithoutAnyBuffShootsExactlyTheBaselineDamageOnBothChains(int job)
    {
        List<long> ground = GroundDamages(_worlds.Session(job, 0, EightAt420), 110);
        List<long> air = AirDamages(_worlds.Session(job, 0, FourAt360));

        Assert.True(ground.Count >= 4 && air.Count >= 2, "前提:两条链都有命中");
        Assert.All(ground, d => Assert.Equal(FormulaBulletDamage, d));  // 没有任何增益:每一发新怪物 121(= 旧路径同一击的数,接线不改数)
        Assert.All(air, d => Assert.Equal(FormulaBulletDamage, d));
    }

    // ------------------------------------------------------------------ 限时增益:条件按子弹出身

    public static IEnumerable<object[]> ChainConditions()
    {
        // 职业、条件、白名单、穿的枪(标准枪下标 = 枪种)、空中首发是否被放大、地面首发是否被放大
        // (男性的第 2 把枪空中子弹飞得太高、打不到摆在 360 的怪物,所以表里空中用得上的枪只有 0、1、3、4)
        yield return new object[] { MaleJob, BuffCondition.None, null, 0, true, true };                       // 无条件:两条链都吃
        yield return new object[] { MaleJob, BuffCondition.None, null, 3, true, true };
        yield return new object[] { MaleJob, BuffCondition.JumpShotOnly, null, 0, true, false };              // 只限跳射:空中吃、地面不吃
        yield return new object[] { MaleJob, BuffCondition.JumpShotOnly, null, 4, true, false };
        yield return new object[] { MaleJob, BuffCondition.RevolverOnly, null, GunKinds.Revolver, true, true };     // 只限左轮系:穿的是左轮,两条链都吃(与跳射与否无关)
        yield return new object[] { MaleJob, BuffCondition.RevolverOnly, null, GunKinds.Auto, false, false };       // 换成别的枪不吃
        yield return new object[] { MaleJob, BuffCondition.RevolverOnly, null, GunKinds.Bowgun, false, false };
        yield return new object[] { MaleJob, BuffCondition.SkillWhitelist, new[] { 7 }, 0, false, false };    // 普攻的技能号是 0,不在任何名单里
        yield return new object[] { MaleJob, BuffCondition.SkillWhitelist, new int[0], 0, false, false };     // 白名单为空 = 永不生效
        yield return new object[] { FemaleJob, BuffCondition.None, null, 0, true, true };
        yield return new object[] { FemaleJob, BuffCondition.JumpShotOnly, null, 0, true, false };
        yield return new object[] { FemaleJob, BuffCondition.RevolverOnly, null, GunKinds.Revolver, true, true };
        yield return new object[] { FemaleJob, BuffCondition.RevolverOnly, null, GunKinds.Auto, false, false };
        yield return new object[] { FemaleJob, BuffCondition.SkillWhitelist, new[] { 7 }, 0, false, false };
    }

    [Theory]
    [MemberData(nameof(ChainConditions))]
    public void ATimedBuffsConditionDecidesPerHitClassInTheRealChain(int job, BuffCondition condition, int[] whitelist, int gun, bool airAmplified, bool groundAmplified)
    {
        RoomCombatSession air = _worlds.Session(job, gun, FourAt360);
        AdditionalPercent(air.Buffs, TimedSkillA, 100, condition, whitelist);
        RoomCombatSession ground = _worlds.Session(job, gun, EightAt420);
        AdditionalPercent(ground.Buffs, TimedSkillA, 100, condition, whitelist);

        long airFirst = AirDamages(air).First();
        long groundFirst = GroundDamages(ground, 110).First();

        // 一颗新怪物吃标准枪 k 的子弹 = 121 + 11 × k(= 100 × (1 + 加成) × 1.1 的整数结果);放大 = 同一把枪、同一条链的基线 × 2(+100 个百分点)
        long airBase = AirDamages(_worlds.Session(job, gun, FourAt360)).First();
        long groundBase = GroundDamages(_worlds.Session(job, gun, EightAt420), 110).First();
        Assert.Equal(FormulaBulletDamage + 11 * gun, airBase);
        Assert.Equal(FormulaBulletDamage + 11 * gun, groundBase);
        Assert.Equal(airAmplified ? 2 * airBase : airBase, airFirst);
        Assert.Equal(groundAmplified ? 2 * groundBase : groundBase, groundFirst);
        Assert.Equal(0, air.HoldingShotHits + ground.HoldingShotHits);  // 限时增益不是持有物
    }

    [Fact]
    public void TheHoldingAndTwoTimedBuffsStackAsAdditionalPercentPointsAndTheJumpOnlyOneFollowsTheJumpShot()
    {
        // 持有物列 A +100,无条件 +50,只限跳射 +50:地面子弹 = 100 + 50 = 150 个百分点 → 121 × 2.5 = 302;跳射 = 200 个百分点 → 121 × 3 = 363
        RoomCombatSession ground = _worlds.Session(MaleJob, 0, EightAt420);
        ground.Buffs.LoadHolding(Holding(ammo: 5, columnA: 100));
        AdditionalPercent(ground.Buffs, TimedSkillA, 50);
        AdditionalPercent(ground.Buffs, TimedSkillB, 50, BuffCondition.JumpShotOnly);
        RoomCombatSession air = _worlds.Session(MaleJob, 0, FourAt360);
        air.Buffs.LoadHolding(Holding(ammo: 5, columnA: 100));
        AdditionalPercent(air.Buffs, TimedSkillA, 50);
        AdditionalPercent(air.Buffs, TimedSkillB, 50, BuffCondition.JumpShotOnly);

        Assert.Equal(302, GroundDamages(ground, 80).First());
        Assert.Equal(363, AirDamages(air).First());
    }

    [Fact]
    public void ATimedBuffThatExpiresStopsAmplifyingTheNextBullets()
    {
        // 限时增益在命中那一刻才看身上有没有(出身里没有"增益"的记录):到期时已经在飞的子弹也回到基线
        RoomCombatSession s = _worlds.Session(MaleJob, 0, EightAt420);
        AdditionalPercent(s.Buffs, TimedSkillA, 100);
        var spy = new GunnerAimKit.Spy(s);
        var damages = new List<long>();
        long last = 0;
        for (int i = 0; i < 110; i++)
        {
            if (i == 45)
            {
                s.Buffs.Advance(600000);                                // 时间走完,增益到期:第二发(第 33 步放、第 42 步命中)已经打完,第三发(第 43 步放)在飞、第 52 步才命中
            }
            spy.Step = i;
            s.SkillsHeld = SkillKeys.Attack;
            s.Update(10, 0, 0, i == 0, false);
            if (s.TotalDamage != last)
            {
                damages.Add(s.TotalDamage - last);
                last = s.TotalDamage;
            }
        }

        Assert.Equal(new long[] { 2 * FormulaBulletDamage, 2 * FormulaBulletDamage, FormulaBulletDamage, FormulaBulletDamage }, damages.Take(4).ToArray());   // 第三发(第 43 步放)到期后才命中:121
    }
}
