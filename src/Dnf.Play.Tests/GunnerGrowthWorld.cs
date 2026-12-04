using System.Text;
using Dnf.Game;
using Dnf.Game.Tests;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>枪手系角色脚本在合成数据里的状态(<see cref="GunnerGrowthWorld"/>)。</summary>
public enum ChrState
{
    /// <summary>完整:初始块、成长类型 1 到 3、觉醒块。</summary>
    Full,

    /// <summary>只有初始块,没有任何成长块。</summary>
    InitialOnly,

    /// <summary>有成长块与觉醒块,但没有 [initial value]。</summary>
    NoInitial,

    /// <summary>脚本里只有 [job] 一行(旧测试夹具里的样子)。</summary>
    JobTagOnly,

    /// <summary>character.lst 里没有这个职业。</summary>
    NotListed,

    /// <summary>character.lst 里有,脚本文件读不到。</summary>
    FileMissing,
}

/// <summary>
/// 一个职业的成长单位量(初始 / 成长类型 1 / 成长类型 2 / 成长类型 3 / 觉醒 1 / 觉醒 2;见 <see cref="GunnerGrowthWorld"/>)。
/// 物理攻击与魔法攻击两项的倍数可以单独改(缺省 3 与 5,即"项序号 + 1"),用来造"物攻与魔攻相对鬼剑士的高低不一致"的数据。
/// 生命上限、魔法上限两项还可以单独"借"另一份计划的单位量(<paramref name="HpLike"/>、<paramref name="MpLike"/>,缺省不借):
/// 用来造"生命(或魔法)曲线与鬼剑士的逐点相同、另一项仍是自己的"的数据,证明核对对两项各看各的。
/// </summary>
internal sealed record GrowthPlan(int Initial, int Growtype1, int Growtype2, int Growtype3, int Awakening1, int Awakening2,
    int PhysicalAttackScale = 3, int MagicalAttackScale = 5, GrowthPlan HpLike = null, GrowthPlan MpLike = null);

/// <summary>
/// 神枪手线 M2 的合成世界(联网枪手成长来源的测试与 <c>gunner-check</c> 成长来源一节的测试共用;与原版数据无关):每个职业一份角色脚本,
/// 九项属性在每个块里是"单位量 × (项序号 + 1)"(生命 ×1、魔法 ×2……命中恢复 ×9),所以一个标量 S 就能手算整块;
/// 各职业的单位量(初始 / 成长类型 1 / 成长类型 2 / 成长类型 3 / 觉醒 1 / 觉醒 2,觉醒块只挂在成长类型 2 下,成长类型 3 没有觉醒块,没有更高的成长类型):
/// 鬼剑士 11 / 2 / 3 / 13 / 5 / 7;枪手 17 / 19 / 23 / 37 / 29 / 31;女枪手 41 / 43 / 47 / 61 / 53 / 59;其它职业(法师等,共用一份)67 / 71 / 73 / 89 / 79 / 83(全是编的小质数)。
/// 等级 L 的标量 S = 初始 + 14 × 成长类型 1 + n1 × 所选成长类型 + n2 × 觉醒(没觉醒就仍是所选成长类型),n1 = min(L − 1, 49) − 14(不小于 0)、n2 = L − 50(不小于 0)——
/// 1 到 14 级的增量固定取成长类型 1 的块,15 到 49 级取所选的块,50 级起取所选成长类型的觉醒块;缺块全 0。期望值是按这个规则逐项手算的。
/// 经验表每级门槛 (级 − 1) × 100、技能点表每级 3 点;鬼剑士的技能目录有 901、902、903(分别由初始块、成长类型 2、成长类型 3 白送),枪手(职业 2)的目录是另一组 931、932。
/// </summary>
internal static class GunnerGrowthWorld
{
    public const int Slayer = EquipRules.SwordmanJob;
    public const int Gunner = JobCombatProfile.GunnerJob;
    public const int Female = JobCombatProfile.FemaleGunnerJob;

    /// <summary>成长曲线里九项的顺序(第 f 项的单位量倍数是 f + 1)。</summary>
    private static readonly string[] StatTags =
    {
        "[HP MAX]", "[MP MAX]", "[physical attack]", "[physical defense]", "[magical attack]",
        "[magical defense]", "[inventory limit]", "[MP regen speed]", "[hit recovery]",
    };

    public static readonly GrowthPlan SlayerPlan = new(11, 2, 3, 13, 5, 7);
    public static readonly GrowthPlan GunnerPlan = new(17, 19, 23, 37, 29, 31);
    public static readonly GrowthPlan FemalePlan = new(41, 43, 47, 61, 53, 59);
    public static readonly GrowthPlan OtherPlan = new(67, 71, 73, 89, 79, 83);

    /// <summary>既不是鬼剑士也不是枪手系的职业号(共用同一份"其它职业"角色脚本)。</summary>
    public static readonly int[] OtherJobs = { 1, 3, 4, 6, 7, 8, 9, 10 };

    /// <summary>写一个块:第 f 项 = 单位量 × 倍数;单位量由 <paramref name="unit"/> 从计划里取(生命、魔法两项若借了别的计划,就取那一份的)。</summary>
    private static void Block(TokenWriter w, string header, Func<GrowthPlan, int> unit, GrowthPlan plan)
    {
        w.Tag(header);
        for (int f = 0; f < StatTags.Length; f++)
        {
            GrowthPlan source = f == 0 && plan.HpLike != null ? plan.HpLike : f == 1 && plan.MpLike != null ? plan.MpLike : plan;
            int scale = f == 2 ? plan.PhysicalAttackScale : f == 4 ? plan.MagicalAttackScale : f + 1;
            w.Tag(StatTags[f]).Int(unit(source) * scale);
        }
    }

    private static void Gift(TokenWriter w, int[] gifts, int index)
    {
        if (index < gifts.Length && gifts[index] != 0)
        {
            w.Tag("[skill]").Int(gifts[index]).Int(1);
        }
    }

    private static void Chr(Fixture fx, string path, string jobTag, GrowthPlan plan, bool initial, bool blocks, int[] gifts)
    {
        fx.Tokens(path, w =>
        {
            w.Tag("[job]").Str(jobTag);
            if (initial)
            {
                Block(w, "[initial value]", p => p.Initial, plan);
                Gift(w, gifts, 0);
            }
            if (blocks)
            {
                Block(w, "[growtype 1]", p => p.Growtype1, plan);
                Block(w, "[growtype 2]", p => p.Growtype2, plan);
                Gift(w, gifts, 1);
                Block(w, "[awakening 1]", p => p.Awakening1, plan);
                Block(w, "[awakening 2]", p => p.Awakening2, plan);
                Block(w, "[growtype 3]", p => p.Growtype3, plan);
                Gift(w, gifts, 2);
            }
        });
    }

    /// <summary>枪手系的角色脚本按 <paramref name="state"/> 写(白送技能与鬼剑士的错开:谁用错了脚本,主技能簿的白送就会不同)。</summary>
    private static void GunnerChr(Fixture fx, string path, GrowthPlan plan, ChrState state)
    {
        int[] gifts = { 903, 901, 902 };
        switch (state)
        {
            case ChrState.Full:
                Chr(fx, path, "[gunner]", plan, true, true, gifts);
                break;
            case ChrState.InitialOnly:
                Chr(fx, path, "[gunner]", plan, true, false, gifts);
                break;
            case ChrState.NoInitial:
                Chr(fx, path, "[gunner]", plan, false, true, gifts);
                break;
            case ChrState.JobTagOnly:
                Chr(fx, path, "[gunner]", plan, false, false, gifts);
                break;
        }
    }

    private static void AddEntry(List<(int Id, string Path)> list, int job, string path, ChrState state)
    {
        if (state != ChrState.NotListed)
        {
            list.Add((job, path));
        }
    }

    private static void Skill(Fixture fx, string path)
    {
        fx.Tokens(path, w => w.Tag("[type]").Str("[active]").Tag("[maximum level]").Int(10));
    }

    /// <summary>
    /// 合成游戏数据;<paramref name="gunnerPlan"/>、<paramref name="femalePlan"/> 缺省为 <see cref="GunnerPlan"/>、<see cref="FemalePlan"/>;
    /// <paramref name="extraSlayerSkills"/> 给鬼剑士的技能目录多加几项(904 起,没人白送,只让目录个数不同;缺省 0)。
    /// </summary>
    public static GameData MakeData(ChrState gunner = ChrState.Full, ChrState female = ChrState.Full, GrowthPlan gunnerPlan = null, GrowthPlan femalePlan = null,
        int extraSlayerSkills = 0)
    {
        var thresholds = new int[99];
        for (int i = 0; i < thresholds.Length; i++)
        {
            thresholds[i] = (i + 1) * 100;
        }
        var fx = new Fixture();
        var list = new List<(int Id, string Path)> { (Slayer, "slayer/test.chr") };
        foreach (int job in OtherJobs)
        {
            list.Add((job, "other/test.chr"));
        }
        AddEntry(list, Gunner, "gunner/test.chr", gunner);
        AddEntry(list, Female, "female/test.chr", female);
        fx.List(GameData.CharacterListPath, list.ToArray());
        Chr(fx, "character/slayer/test.chr", "[swordman]", SlayerPlan, true, true, new[] { 901, 902, 903 });
        Chr(fx, "character/other/test.chr", "[mage]", OtherPlan, true, true, new[] { 901, 902, 903 });
        GunnerChr(fx, "character/gunner/test.chr", gunnerPlan ?? GunnerPlan, gunner);
        GunnerChr(fx, "character/female/test.chr", femalePlan ?? FemalePlan, female);
        fx.Tokens(ExpTable.Path, w => w.Ints(thresholds))
            .Tokens(SpTable.Path, w =>
            {
                w.Tag("[sp table]");
                for (int level = 1; level <= 60; level++)
                {
                    w.Int(level).Int(3);
                }
            });
        var slayerSkills = new List<(int Id, string Path)> { (901, "slayer/s901.skl"), (902, "slayer/s902.skl"), (903, "slayer/s903.skl") };
        for (int i = 0; i < extraSlayerSkills; i++)
        {
            slayerSkills.Add((904 + i, "slayer/s" + (904 + i) + ".skl"));
        }
        fx.List("skill/skilllist.lst", (Slayer, "slayer.lst"), (Gunner, "gunner.lst"))
            .List("skill/slayer.lst", slayerSkills.ToArray())
            .List("skill/gunner.lst", (931, "gunner/s931.skl"), (932, "gunner/s932.skl"));
        foreach ((int id, string _) in slayerSkills)
        {
            Skill(fx, "skill/slayer/s" + id + ".skl");
        }
        foreach (int id in new[] { 931, 932 })
        {
            Skill(fx, "skill/gunner/s" + id + ".skl");
        }
        return new GameData(fx.Build());
    }

    /// <summary>只把职业 <paramref name="job"/>(2 或 5)的角色脚本做成 <paramref name="state"/>,另一个枪手系职业照旧完整。</summary>
    public static GameData MakeDataWith(int job, ChrState state)
    {
        return MakeData(job == Gunner ? state : ChrState.Full, job == Female ? state : ChrState.Full);
    }

    public static OnlineHeroProfile Profile(int job, int growTypeByte = 0x00, int level = 60)
    {
        var entry = new OnlineCharacterEntry(9301, Encoding.UTF8.GetBytes("GrowthHero"), 0, (byte)job, (byte)growTypeByte, (byte)level,
            0, 0, null, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        return OnlineHeroProfile.FromEntry(entry, 0);
    }

    public static HeroProgress Hero(int job, int growTypeByte = 0x00, int level = 60, GameData data = null)
    {
        HeroProgress progress = HeroProgress.CreateOnline(data ?? MakeData(), null, Profile(job, growTypeByte, level));
        Assert.NotNull(progress);
        return progress;
    }

    /// <summary>九项属性都等于 S × (项序号 + 1) × 10(十分之一单位)。</summary>
    public static void AssertStats(long s, StatBlock actual)
    {
        Assert.Equal(10 * s * 1, actual.HpMax);
        Assert.Equal(10 * s * 2, actual.MpMax);
        Assert.Equal(10 * s * 3, actual.PhysicalAttack);
        Assert.Equal(10 * s * 4, actual.PhysicalDefense);
        Assert.Equal(10 * s * 5, actual.MagicalAttack);
        Assert.Equal(10 * s * 6, actual.MagicalDefense);
        Assert.Equal(10 * s * 7, actual.InventoryLimit);
        Assert.Equal(10 * s * 8, actual.MpRegenSpeed);
        Assert.Equal(10 * s * 9, actual.HitRecovery);
    }

    public static int[] LearnedFlat(HeroProgress progress)
    {
        return progress.Skills.Learned.SelectMany(p => new[] { p.Key, p.Value }).ToArray();
    }
}
