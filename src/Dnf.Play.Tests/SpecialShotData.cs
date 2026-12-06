using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5c-1(枪手主动技能第二批,单发特殊射击与挥击变速)的合成数据与它的手算底稿(<see cref="GunShotSpec.WithSpecialShots"/> 的世界用)。
/// 技能号取自默认登记表(<see cref="SkillRecipes.AllJobShots"/> 里按匿名号 <c>S46</c>、<c>S47</c>、<c>S48</c>、<c>S49</c> 找),所以测试源码里没有任何真实编号;
/// 下面的数值(耗蓝、冷却、[static data]、[level info])全是编的小数,与原版数据无关,只为手算时一眼看得出"取的是哪一列、哪一项"。
/// <para>
/// 挥击因子 = 1.0 + 列值 × 0.01:列值取 25、50、100(第 1 到 3 级)→ 因子 1.25、1.5、2.0,都是二进制能精确表示的数,手算时间轴不会有舍入的争议。
/// </para>
/// </summary>
internal static class SpecialShotData
{
    // ------------------------------------------------------------------ 技能号(取自默认登记表,按匿名号)

    private static JobShotEntry Entry(string label, int job)
    {
        return SkillRecipes.Default.AllJobShots.Single(e => e.Label == label && e.Job == job);
    }

    public static int S46Id => Entry("S46", JobCombatProfile.GunnerJob).Spec.SkillId;

    public static int S47Id => Entry("S47", JobCombatProfile.GunnerJob).Spec.SkillId;

    public static int S48Id => Entry("S48", JobCombatProfile.GunnerJob).Spec.SkillId;

    public static int S49Id => Entry("S49", JobCombatProfile.GunnerJob).Spec.SkillId;

    /// <summary>按匿名号与职业取那一条登记。</summary>
    public static JobShotEntry Registered(string label, int job) => Entry(label, job);

    /// <summary>按匿名号取技能号(两个职业同号;夹具的技能列表两个职业共用一份,所以登记表必须保持这一点,见 GunnerSpecialRegistryTests)。</summary>
    public static int IdOf(string label) => Entry(label, JobCombatProfile.GunnerJob).Spec.SkillId;

    // ------------------------------------------------------------------ .skl 数值

    /// <summary>S46:耗蓝与冷却(毫秒)。</summary>
    public const int S46Mp = 13;

    public const int S46CoolMs = 6000;

    /// <summary>
    /// S46 的 [level info](每级 4 列:第 0 列伤害百分比、第 1 列挥击速度增加率、第 2、3 列没人读的填充),第 1 到 3 级各一行。
    /// 挥击速度增加率 25、50、100 → 因子 1.25、1.5、2.0。
    /// </summary>
    public static readonly int[][] S46Levels = { new[] { 210, 25, 7, 8 }, new[] { 230, 50, 7, 8 }, new[] { 250, 100, 7, 8 } };

    /// <summary>
    /// S48(S46 的变体入口)的冷却(毫秒):它自己没有耗蓝(脚本里没有 [consume MP]:耗蓝借 S46 的),只有自己的冷却(与 S46 的 <see cref="S46CoolMs"/> 不同,看得出启动的是谁的)。
    /// </summary>
    public const int S48CoolMs = 4000;

    /// <summary>S48 的 [level info](每级只有 1 列:第 0 列伤害百分比;没有挥击速度列,它的挥击因子取被别名的 S46 的列与等级),第 1 到 3 级各一行。</summary>
    public static readonly int[][] S48Levels = { new[] { 410 }, new[] { 440 }, new[] { 470 } };

    /// <summary>S47(挥击变速):耗蓝与冷却(毫秒)。</summary>
    public const int S47Mp = 11;

    public const int S47CoolMs = 5000;

    /// <summary>
    /// S47 的 [level info](每级 3 列:第 0 列挥击速度加项(千分),第 1、2 列没人读的填充),第 1 到 3 级各一行。
    /// 加项 250、500、1000 → 挥击速度在方案的基础上 +0.25、+0.5、+1.0(男性方案 1.0 → 1.25、1.5、2.0)。
    /// </summary>
    public static readonly int[][] S47Levels = { new[] { 250, 7, 8 }, new[] { 500, 7, 8 }, new[] { 1000, 7, 8 } };

    /// <summary>S49:耗蓝与冷却(毫秒)。</summary>
    public const int S49Mp = 17;

    public const int S49CoolMs = 7000;

    /// <summary>S49 的 [static data] 第 0 项(终结弹步尾量底数,毫秒);第 1、2 项是没人读的填充。</summary>
    public const int S49Base = 150;

    public static readonly int[] S49StaticFiller = { 3, 4 };

    /// <summary>
    /// S49 的 [level info](每级 5 列:第 0、1、4 列没人读的填充,第 2 列伤害百分比、第 3 列固定值),第 1 到 3 级各一行。S49 没有挥击因子列。
    /// </summary>
    public static readonly int[][] S49Levels = { new[] { 1, 2, 310, 40, 9 }, new[] { 1, 2, 330, 60, 9 }, new[] { 1, 2, 350, 80, 9 } };

    public const int MaxLevel = 20;

    /// <summary>
    /// 每个技能的 .skl 末尾另带一段决斗场([pvp] ... [/pvp])的 [static data](有的话)与 [level info]:形状同普通表,每个数 = 普通表的数 + 这个偏移(远大于任何普通值)。
    /// 产品代码只许读普通表(<c>SkillDef.GetLevel(.., false)</c> 与 <c>GetStatic(.., false)</c>);读成决斗场口径(<c>true</c>)会让每一个读点的数、时间轴与伤害都变得面目全非,
    /// 所以一个没有决斗段的世界里"按决斗场取"与"按普通取"分不出来(没有决斗表时 SkillDef 回落到普通表),有了这一段每个读点就两侧都有失败样例。
    /// </summary>
    public const int PvpOffset = 9000;

    // ------------------------------------------------------------------ 技能栏摆放

    /// <summary>
    /// 联网主角的服务端技能树:<paramref name="skills"/> 里的技能按顺序进快捷格 0、1、2……(键 A、S、D、F、G、H),等级各按给的。
    /// 技能必须是夹具技能列表里有的(M5a 的 S58、S33、S21、S30,以及 <see cref="GunShotSpec.WithSpecialShots"/> 追加的单发特殊射击)。
    /// </summary>
    public static OnlineSkillSyncData Sync(params (int SkillId, int Level)[] skills)
    {
        var rows = new List<OnlineSkillRow>();
        var cells = new List<int>();
        for (int i = 0; i < skills.Length; i++)
        {
            rows.Add(new OnlineSkillRow(skills[i].SkillId, skills[i].Level, i));
            cells.Add(skills[i].SkillId);
        }
        return new OnlineSkillSyncData(0, 0, rows, cells, null);
    }

    /// <summary>快捷格的键:格 0 是键 A,依次 S、D、F、G、H。</summary>
    public static SkillKeys KeyOfCell(int cell)
    {
        return (SkillKeys)(1 << cell);
    }
}

internal sealed partial class GunnerShapedFixture
{
    private const string S46Skl = "gs/s_e.skl";

    private const string S49Skl = "gs/s_f.skl";

    private const string S48Skl = "gs/s_g.skl";

    private const string S47Skl = "gs/s_h.skl";

    /// <summary>
    /// M5c-1(只有 <see cref="GunShotSpec.WithSpecialShots"/> 一类的规格才调,在 <see cref="AddAttackSkillCatalog"/> 里):单发特殊射击各技能在技能列表里的两个登记项(技能号 + .skl 路径)。
    /// </summary>
    private static IEnumerable<(int SkillId, string Path)> SpecialShotCatalogEntries()
    {
        yield return (SpecialShotData.S46Id, S46Skl);
        yield return (SpecialShotData.S49Id, S49Skl);
        yield return (SpecialShotData.S48Id, S48Skl);
        yield return (SpecialShotData.S47Id, S47Skl);
    }

    /// <summary>
    /// M5c-1:单发特殊射击的 .skl(主动,耗蓝、冷却、S49 的 [static data]、各技能的 [level info])。<paramref name="unwired"/> 是"没人读的位"的放大倍数(缺省 1)。
    /// </summary>
    private void AddSpecialShotSkillFiles(Func<string, int> intern, Action<string, (byte Type, int Value)[]> put, int unwired)
    {
        (byte Type, int Value) Tag(string text) => (TagType, intern(text));
        (byte Type, int Value) Str(string text) => (StrType, intern(text));
        (byte Type, int Value) Int(int value) => (IntType, value);

        // 决斗场段:每个数 + SpecialShotData.PvpOffset(形状同普通表;产品只许读普通表)
        void Pvp(List<(byte Type, int Value)> list, int[] staticData, int[][] levels)
        {
            list.Add(Tag("[pvp]"));
            if (staticData != null)
            {
                list.Add(Tag("[static data]"));
                list.AddRange(staticData.Select(v => Int(v + SpecialShotData.PvpOffset)));
            }
            list.Add(Tag("[level info]"));
            list.Add(Int(levels[0].Length));
            foreach (int[] row in levels)
            {
                list.AddRange(row.Select(v => Int(v + SpecialShotData.PvpOffset)));
            }
            list.Add(Tag("[/pvp]"));
        }

        var e = new List<(byte Type, int Value)>
        {
            Tag("[type]"), Str("[active]"), Tag("[maximum level]"), Int(SpecialShotData.MaxLevel),
            Tag("[consume MP]"), Int(SpecialShotData.S46Mp), Int(SpecialShotData.S46Mp),
            Tag("[cool time]"), Int(SpecialShotData.S46CoolMs), Int(SpecialShotData.S46CoolMs),
            Tag("[level info]"), Int(4),
        };
        foreach (int[] row in SpecialShotData.S46Levels)
        {
            e.AddRange(row.Select((v, i) => Int(i >= 2 ? v * unwired : v)));                  // 第 2、3 列是没人读的填充
        }
        Pvp(e, null, SpecialShotData.S46Levels);
        put("skill/" + S46Skl, e.ToArray());

        var f = new List<(byte Type, int Value)>
        {
            Tag("[type]"), Str("[active]"), Tag("[maximum level]"), Int(SpecialShotData.MaxLevel),
            Tag("[consume MP]"), Int(SpecialShotData.S49Mp), Int(SpecialShotData.S49Mp),
            Tag("[cool time]"), Int(SpecialShotData.S49CoolMs), Int(SpecialShotData.S49CoolMs),
            Tag("[static data]"), Int(SpecialShotData.S49Base), Int(SpecialShotData.S49StaticFiller[0] * unwired), Int(SpecialShotData.S49StaticFiller[1] * unwired),
            Tag("[level info]"), Int(5),
        };
        foreach (int[] row in SpecialShotData.S49Levels)
        {
            f.AddRange(row.Select((v, i) => Int(i == 2 || i == 3 ? v : v * unwired)));          // 第 0、1、4 列是没人读的填充
        }
        Pvp(f, new[] { SpecialShotData.S49Base, SpecialShotData.S49StaticFiller[0], SpecialShotData.S49StaticFiller[1] }, SpecialShotData.S49Levels);
        put("skill/" + S49Skl, f.ToArray());

        var g = new List<(byte Type, int Value)>                                      // S48:缺省没有 [consume MP](规格给了干扰数才有),只有自己的冷却与 1 列 [level info]
        {
            Tag("[type]"), Str("[active]"), Tag("[maximum level]"), Int(SpecialShotData.MaxLevel),
        };
        if (Shots.AliasOwnMp > 0)
        {
            g.AddRange(new[] { Tag("[consume MP]"), Int(Shots.AliasOwnMp), Int(Shots.AliasOwnMp) });
        }
        g.AddRange(new[]
        {
            Tag("[cool time]"), Int(SpecialShotData.S48CoolMs), Int(SpecialShotData.S48CoolMs),
            Tag("[level info]"), Int(1),
        });
        foreach (int[] row in SpecialShotData.S48Levels)
        {
            g.AddRange(row.Select(Int));
        }
        Pvp(g, null, SpecialShotData.S48Levels);
        put("skill/" + S48Skl, g.ToArray());

        var h = new List<(byte Type, int Value)>                                      // S47:耗蓝、冷却与 3 列 [level info](只有第 0 列有人读)
        {
            Tag("[type]"), Str("[active]"), Tag("[maximum level]"), Int(SpecialShotData.MaxLevel),
            Tag("[consume MP]"), Int(SpecialShotData.S47Mp), Int(SpecialShotData.S47Mp),
            Tag("[cool time]"), Int(Shots.BoostCoolMs), Int(Shots.BoostCoolMs),
            Tag("[level info]"), Int(3),
        };
        foreach (int[] row in SpecialShotData.S47Levels)
        {
            h.AddRange(row.Select((v, i) => Int(i >= 1 ? v * unwired : v)));                  // 第 1、2 列是没人读的填充
        }
        Pvp(h, null, SpecialShotData.S47Levels);
        put("skill/" + S47Skl, h.ToArray());
    }
}
