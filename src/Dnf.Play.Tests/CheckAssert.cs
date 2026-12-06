namespace Dnf.Play.Tests;

/// <summary>
/// 检查命令的纯判据(<c>List&lt;(bool Ok, string What)&gt;</c>)的断言工具:风格同 <see cref="GunnerAttackCheckTests"/> 里那几个私有工具,
/// 给神枪手线 M5b-1 新增的判据测试共用。核心约定(M4W-F1 的教训):每个失败样例只让它对应的那一项红(<see cref="Only"/>),不会被别的项顺带抓到而掩盖这一项漏拦。
/// </summary>
internal static class CheckAssert
{
    public static string[] Failed(IEnumerable<(bool Ok, string What)> checks)
    {
        return checks.Where(c => !c.Ok).Select(c => c.What).ToArray();
    }

    /// <summary>全部通过。</summary>
    public static void Green(IEnumerable<(bool Ok, string What)> checks)
    {
        string[] failed = Failed(checks);
        Assert.True(failed.Length == 0, "期望全部通过,实际红了 " + failed.Length + " 项:" + string.Join(" / ", failed));
    }

    /// <summary>恰好一项判据红,而且说明里带 <paramref name="phrase"/>。</summary>
    public static void Only(IEnumerable<(bool Ok, string What)> checks, string phrase)
    {
        string[] failed = Failed(checks);
        Assert.True(failed.Length == 1 && failed[0].Contains(phrase, StringComparison.Ordinal),
            "期望恰有一项失败且含「" + phrase + "」,实际红了 " + failed.Length + " 项:" + string.Join(" / ", failed));
    }

    /// <summary>至少有一项红,而且其中一项的说明带 <paramref name="phrase"/>(一个坏样例同时违反两个条件时用)。</summary>
    public static void Fails(IEnumerable<(bool Ok, string What)> checks, string phrase)
    {
        string[] failed = Failed(checks);
        Assert.True(failed.Any(w => w.Contains(phrase, StringComparison.Ordinal)), "期望有一项失败含「" + phrase + "」,实际红了 " + failed.Length + " 项:" + string.Join(" / ", failed));
    }

    /// <summary>红的恰好就是 <paramref name="phrases"/> 里的每一项各一条(不多不少,顺序无关)。</summary>
    public static void Exactly(IEnumerable<(bool Ok, string What)> checks, params string[] phrases)
    {
        string[] failed = Failed(checks);
        bool same = failed.Length == phrases.Length && phrases.All(p => failed.Count(w => w.Contains(p, StringComparison.Ordinal)) == 1);
        Assert.True(same, "期望恰有 " + phrases.Length + " 项失败(" + string.Join("、", phrases) + "),实际红了 " + failed.Length + " 项:" + string.Join(" / ", failed));
    }

    /// <summary>没有任何一项红的说明里带 <paramref name="phrase"/>(这个样例不该触发那一项)。</summary>
    public static void NoneContains(IEnumerable<(bool Ok, string What)> checks, string phrase)
    {
        string[] failed = Failed(checks);
        Assert.True(!failed.Any(w => w.Contains(phrase, StringComparison.Ordinal)), "不该有失败含「" + phrase + "」,实际红了:" + string.Join(" / ", failed));
    }
}
