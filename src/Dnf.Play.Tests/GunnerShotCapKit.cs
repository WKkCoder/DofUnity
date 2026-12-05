using Dnf.Game;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4X(S21 的"跳跃射击发射数上限"接进空中开枪序列)测试共用的零件。技能号、列值、毫秒数全是虚构的,与原版数据无关;
/// 登记表只通过公开的工厂方法 <see cref="SkillRecipes.GunnerBuffS21"/>(技能号由测试自己给)取用,测试里不出现任何真实的 (职业, 技能号)。
/// </summary>
internal static class GunnerShotCapKit
{
    /// <summary>S21 形状的限时增益的虚构技能号(同一个技能号只能挂一个增益)。</summary>
    public const int AimSkill = 921;

    /// <summary>另一条也带发射数列的虚构增益的技能号(与 <see cref="AimSkill"/> 并存,用来钉"多条加和"与"同技能重放只留一条")。</summary>
    public const int OtherSkill = 922;

    /// <summary>
    /// 一行 S21 的 [level info]:列 0 时长、列 1 攻击力百分比、列 2 到 6 五个枪种的跳射发射数上限(枪种顺序同 <see cref="GunKinds"/>:左轮、自动、火枪、手炮、弩)。
    /// </summary>
    public static int[] Row(int[] caps, int durationMs = 600000, int attackPercent = 15)
    {
        if (caps == null || caps.Length != 5)
        {
            throw new ArgumentException("要五个枪种各一个数", nameof(caps));
        }
        return new[] { durationMs, attackPercent, caps[0], caps[1], caps[2], caps[3], caps[4] };
    }

    /// <summary>
    /// 按真登记(<see cref="SkillRecipes.GunnerBuffS21"/>)挂一个 S21 形状的限时增益,属性项的记法与会话的施放收尾(<c>RecordBuffDetail</c>)一样:
    /// 登记里每一项按合成技能数据的一行折成数值。<paramref name="caps"/> 是五个枪种各自的发射数上限列值;<paramref name="durationMs"/> 是剩余时长(缺省 60 万毫秒,测试里不会到期)。
    /// </summary>
    public static HeroBuff Aim(HeroBuffs buffs, int skillId, int[] caps, double durationMs = 600000.0)
    {
        BuffRecipe recipe = SkillRecipes.GunnerBuffS21(skillId);
        SkillDef def = GunnerBuffKit.Def(skillId, 1, new[] { 1000, 1000 }, new[] { 1, 1 }, null, null, new[] { Row(caps) });
        HeroBuff buff = buffs.Apply(skillId, recipe.Stat, 0.0, durationMs);
        var entries = new List<HeroBuffEntry>();
        foreach (BuffStatEntry entry in recipe.AllStatEntries())
        {
            entries.Add(new HeroBuffEntry(entry.StatType, entry.Mode, entry.Condition, entry.Evaluate(def, 1)));
        }
        buff.SetDetail(entries, recipe.SkillWhitelist, recipe.PrimaryMode);
        return buff;
    }

    /// <summary>五个枪种都给同一个数。</summary>
    public static int[] All(int value)
    {
        return new[] { value, value, value, value, value };
    }

    /// <summary>只有第 <paramref name="gunKind"/> 个枪种给 <paramref name="value"/>,别的枪种是 0。</summary>
    public static int[] Only(int gunKind, int value)
    {
        var caps = new int[5];
        caps[gunKind] = value;
        return caps;
    }
}
