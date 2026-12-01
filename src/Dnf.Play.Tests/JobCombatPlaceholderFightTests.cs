using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using static Dnf.Play.Tests.PlaceholderKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 G-1c:整局合成战斗里,没武器的枪手每击的原版公式伤害(<see cref="RoomCombatSession.UsesFormulaDamage"/>)。
/// 数据是 <see cref="GunnerShapedFixture"/> 的伤害模型(<c>damageModel</c>:公式常量 + 带武器攻击力、必不暴击的普攻,随机幅度为 0,结果与种子无关;
/// 怪物零防御、1 级、生命只有 1,所以一击就倒——每只怪物各挨一击,而且都是这个主角第一次打它,算"额外命中"乘 1.1)。
/// 三只怪物站在 x = 350、360、370,主角在 (300, 100) 朝右,按一次攻击键:第 0 段普攻的攻击框(世界 x ∈ [320, 380])一次挥击打中三只,[damage bonus] 是 10。
/// 每一击 = (武器物攻 × (10 × 0.01 + 1)) × (面板物攻 / 100 + 1) × 1.1,公式常量里的物理伤害常量是 100,取整向零:
/// <list type="bullet">
/// <item>没有占位(武器攻击力 0):0 落到下限,每击 1 点。</item>
/// <item>占位武器(物攻 100):100 × 1.1 = 110;面板物攻 50 → ×1.5 = 165 → ×1.1 = 181.5 → 181;面板物攻 60 → 176 → 193.6 → 193;面板物攻 70 → 187 → 205.7 → 205。</item>
/// <item>枪手自己的真枪(物攻 40,外观里穿着,没有占位):40 × 1.1 = 44;面板物攻 50 → 66 → 72.6 → 72;60 → 70.4 → 77.44 → 77;70 → 74.8 → 82.28 → 82。</item>
/// </list>
/// 面板物攻按等级走:成长表里 1 级 50、每级 +10。每个用例有两种进度:<c>levelUps</c> 为假时每只怪给 0 经验,三击都在 1 级(面板物攻 50);
/// 为真时合成经验表每杀一只给 200 经验(到 2 级要 100、3 级要 300、4 级要 600),三击依次在 1、2、3 级(物攻 50、60、70)——
/// 同一次挥击里杀一只就涨一级,后面的击用涨级之后的面板,占位那一份装备加成要跟着带过去(涨级只换成长部分、保留装备)。
/// 同级鬼剑士(没有档案的默认路径,外观里穿着占位武器那一件当起手武器)同一份面板数,每击一样:两条路用的是同一个角色脚本,第 0 段的 [damage bonus] 都是 10,
/// 系数之比是 1,不需要折算(真实数据里两个职业的普攻系数不同,折算见 <c>dnf gunner-check combat</c> 的占位对照那一行)。
/// </summary>
public sealed class JobCombatPlaceholderFightTests
{
    private static readonly int[] MonsterXs = { 350, 360, 370 };

    private static HeroProgress Progress(bool levelUps)
    {
        return levelUps ? ExpTests.Progress() : ExpTests.Progress(mobExp: 0);
    }

    private static long[] Expected(bool levelUps, long[] flat, long[] growing)
    {
        return levelUps ? growing : flat;
    }

    /// <summary>
    /// 每一次命中的伤害,按命中的先后(同一步里的几击按怪物的次序):按一次攻击键、放 600 毫秒,每步之后把新冒出来的怪物伤害数字(<see cref="HitPopup.Value"/>)收下。
    /// 同时核对:数字的个数就是命中数,数字之和就是累计伤害。
    /// </summary>
    private static List<long> HitDamages(RoomCombatSession s)
    {
        var damages = new List<long>();
        var seen = new HashSet<HitPopup>();
        for (int t = 0; t < 600; t += 10)
        {
            s.Update(10, 0, 0, t == 0);
            foreach (HitPopup popup in s.Popups.ToList())
            {
                if (!popup.OnHero && seen.Add(popup))
                {
                    damages.Add(popup.Value);
                }
            }
        }
        Assert.Equal(s.Hits, damages.Count);
        Assert.Equal(s.TotalDamage, damages.Sum());
        return damages;
    }

    private static RoomCombatSession Gunner(GunnerShapedFixture fx, int job, bool levelUps)
    {
        return CreateJob(fx, job, Progress(levelUps), MonsterXs);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, false)]
    [InlineData(JobCombatProfile.GunnerJob, true)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, false)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, true)]
    public void Without_the_placeholder_a_gunner_does_one_point_per_hit(int job, bool levelUps)
    {
        using GunnerShapedFixture fx = Fixture(job, PlaceholderData.Missing, damageModel: true);
        RoomCombatSession s = Gunner(fx, job, levelUps);
        Assert.True(s.UsesFormulaDamage);
        Assert.Equal(Of(default(EquipmentStats)), Of(s.Panel.Equipment));

        List<long> damages = HitDamages(s);

        Assert.Equal(new long[] { 1, 1, 1 }, damages);
        Assert.Equal(3, s.Kills);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, false)]
    [InlineData(JobCombatProfile.GunnerJob, true)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, false)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, true)]
    public void With_the_placeholder_a_gunners_hit_is_the_hand_computed_formula_damage(int job, bool levelUps)
    {
        using GunnerShapedFixture fx = Fixture(job, PlaceholderData.Normal, damageModel: true);
        RoomCombatSession s = Gunner(fx, job, levelUps);
        Assert.True(s.UsesFormulaDamage);

        List<long> damages = HitDamages(s);

        Assert.Equal(Expected(levelUps, new long[] { 181, 181, 181 }, new long[] { 181, 193, 205 }), damages);
        Assert.Equal(levelUps ? 579 : 543, s.TotalDamage);
        Assert.Equal(3, s.Kills);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, false)]
    [InlineData(JobCombatProfile.GunnerJob, true)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, false)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, true)]
    public void A_gunner_with_the_placeholder_hits_at_least_as_hard_as_without_it_and_exactly_as_hard_as_a_same_level_swordman(int job, bool levelUps)
    {
        using GunnerShapedFixture withPlaceholder = Fixture(job, PlaceholderData.Normal, damageModel: true, EquipRules.SwordmanJob);
        using GunnerShapedFixture without = Fixture(job, PlaceholderData.Missing, damageModel: true);
        JobCombatProfile profile = JobCombatProfile.For(job);

        RoomCombatSession gunner = Gunner(withPlaceholder, job, levelUps);
        RoomCombatSession control = Gunner(without, job, levelUps);
        // 同级(1 级、同一张成长表)鬼剑士:没有档案的默认路径,外观里穿着占位武器那一件当起手武器,面板的装备加成就是那件自己的数
        AvatarOutfit starter = OutfitWithWeapon(withPlaceholder, profile.CreateBaseOutfit(withPlaceholder.Assets), JobCombatPanel.PlaceholderWeaponPath);
        RoomCombatSession swordman = CreateWith(withPlaceholder, starter, withPlaceholder.ChrPath, null, Progress(levelUps), JobCombatGate.None, MonsterXs);
        Assert.Equal(JobCombatGate.None, swordman.CombatJob);
        Assert.Equal(Of(swordman.Panel.Equipment), Of(gunner.Panel.Equipment));                             // 面板的装备加成相同
        Assert.Equal(swordman.Strikes[0].Input.DamagePercent, gunner.Strikes[0].Input.DamagePercent);       // 两条路的普攻系数相同:之比是 1,不需要折算

        List<long> gunnerHits = HitDamages(gunner);
        List<long> controlHits = HitDamages(control);
        List<long> swordmanHits = HitDamages(swordman);

        Assert.Equal(3, gunnerHits.Count);
        Assert.Equal(controlHits.Count, gunnerHits.Count);
        Assert.Equal(swordmanHits.Count, gunnerHits.Count);
        for (int i = 0; i < gunnerHits.Count; i++)
        {
            Assert.True(gunnerHits[i] >= controlHits[i], "有占位的每击不低于没有占位的");
            Assert.True(gunnerHits[i] > controlHits[i], "占位武器有攻击力,每击应当严格更高");
        }
        Assert.Equal(swordmanHits, gunnerHits);                                                             // 每击与同级鬼剑士一样
        Assert.Equal(swordman.TotalDamage, gunner.TotalDamage);
        Assert.Equal(Expected(levelUps, new long[] { 181, 181, 181 }, new long[] { 181, 193, 205 }), swordmanHits);       // 鬼剑士那一边的手算数
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob, false)]
    [InlineData(JobCombatProfile.GunnerJob, true)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, false)]
    [InlineData(JobCombatProfile.FemaleGunnerJob, true)]
    public void A_gunner_wearing_its_own_gun_fights_with_that_guns_numbers_alone(int job, bool levelUps)
    {
        using GunnerShapedFixture fx = Fixture(job, PlaceholderData.Normal, damageModel: true);
        JobCombatProfile profile = JobCombatProfile.For(job);
        AvatarOutfit armed = OutfitWithWeapon(fx, profile.CreateBaseOutfit(fx.Assets), GunPath(job));
        RoomCombatSession s = CreateWith(fx, armed, profile.ChrPath, profile.HoldFramePolicy, Progress(levelUps), job, MonsterXs);
        Assert.Equal(Of(GunStats), Of(s.Panel.Equipment));

        List<long> damages = HitDamages(s);

        Assert.Equal(Expected(levelUps, new long[] { 72, 72, 72 }, new long[] { 72, 77, 82 }), damages);   // 没有加占位:加了的话是 (100 + 40) 的数
        Assert.Equal(levelUps ? 231 : 216, s.TotalDamage);
    }
}
