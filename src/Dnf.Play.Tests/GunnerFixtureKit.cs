using Dnf.Cli.Analysis;
using Dnf.Data;
using Dnf.Game;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 V1(夹具挑选命令 <c>gunner-fixture</c>)测试共用的合成技能与登记取用。技能的解锁等级、间隔与可学上限全是虚构的小数;
/// 九条增益与被动的技能号只取自默认登记表(只用来互相比较,不写死);不读真数据。
/// </summary>
internal static class GunnerFixtureKit
{
    /// <summary>九条增益的匿名号(五条限时增益在前、四条弹药制在后)。</summary>
    public static readonly string[] Nine = GunnerFixture.AllLabels;

    /// <summary>登记表里 <paramref name="job"/> 的某个匿名号(S21 等或被动的 Pa)的技能号;被动取弹药制配方持有物规格里的被动技能号。</summary>
    public static int RegisteredId(int job, string label)
    {
        if (label.StartsWith("P", StringComparison.Ordinal))
        {
            return SkillRecipes.Default.AllJobThrows.First(e => e.Job == job && e.Recipe.Label == "S04").Recipe.Holding.PassiveSkillId;
        }
        return label.StartsWith("S2", StringComparison.Ordinal)
            ? SkillRecipes.Default.AllJobBuffs.Single(e => e.Job == job && e.Recipe.Label == label).Recipe.SkillId
            : SkillRecipes.Default.AllJobThrows.Single(e => e.Job == job && e.Recipe.Label == label).Recipe.SkillId;
    }

    /// <summary>一个合成技能:解锁等级、等级间隔(0 = 只有一档解锁等级)、[maximum level]、可选的成长类型最高级表。</summary>
    public static SkillDef Def(int id, int required, int range, int maxLevel, int[] growtype = null)
    {
        var lines = new List<ScriptLine>
        {
            new ScriptLine("[type]", new[] { new ScriptValue(ScriptValueKind.String, 0, "[active]") }),
            GunnerBuffKit.Line("[required level]", required),
            GunnerBuffKit.Line("[maximum level]", maxLevel),
        };
        if (range != 0)
        {
            lines.Add(GunnerBuffKit.Line("[required level range]", range));
        }
        if (growtype != null)
        {
            lines.Add(GunnerBuffKit.Line("[growtype maximum level]", growtype));
        }
        return new SkillDef(id, "skill/test/v1_" + id + ".skl", lines.ToArray());
    }

    /// <summary>每个匿名号各自的可学上限(各不相同,看得出"每条取的是自己的定义"):S21 起依次 1、2、3、…,被动 10。</summary>
    public static int CapOf(string label) => label == "Pa" ? 10 : Array.IndexOf(Nine, label) + 1;

    /// <summary>九条加被动都有定义的技能目录:解锁等级统一 <paramref name="required"/>、不分档,可学上限见 <see cref="CapOf"/>;<paramref name="omit"/> 里的匿名号不放进去。</summary>
    public static SkillCatalog Catalog(int job, int required = 10, params string[] omit)
    {
        var defs = new List<SkillDef>();
        foreach (string label in Nine.Concat(new[] { "Pa" }))
        {
            if (!omit.Contains(label))
            {
                defs.Add(Def(RegisteredId(job, label), required, 0, CapOf(label)));
            }
        }
        return new SkillCatalog(job, defs);
    }

    /// <summary>按默认登记表与 <paramref name="catalog"/>(缺省是 <see cref="Catalog"/> 的全套)解出的目标;问题清单从 <paramref name="problems"/> 出来。</summary>
    public static List<GunnerFixture.Target> TargetsOf(int job, out List<string> problems, SkillCatalog catalog = null)
    {
        problems = new List<string>();
        return GunnerFixture.Targets(job, SkillRecipes.Default.AllJobBuffs, SkillRecipes.Default.AllJobThrows, catalog ?? Catalog(job), problems);
    }
}
