using System.Globalization;
using System.Text;
using Dnf.Play;
using Dnf.Render;

namespace Dnf.Cli.Analysis;

/// <summary>
/// job-look-check 的"整库时装原因直方图"(S-4):把数据里时装部位 0 到 9 的每一件装备(不限这个职业能穿的)交给诊断
/// (<see cref="OnlineLook.DiagnoseAvatar"/>,与联网主角城镇里读时装用的是同一个核心),按"部位 × 原因"数件数;
/// 其中"没有本职业 <c>[variation]</c>"的件,再按"哪些职业有 <c>[variation]</c>"分组数一遍(只列件数最多的前 <see cref="MaxCombos"/> 组)。
/// 起因:真服第一次进城,下发的 10 件时装只画出 1 件,而同一个职业的"能穿的时装"在本机核对里 97% 以上都可显示——
/// 下发的件很可能不在"能穿"的集合里,所以这里要看整库,不按"能穿"过滤。
/// 另外逐件核对"诊断说画得出来 ⇔ <see cref="OnlineLook.TryReadAvatar"/> 读得出",整库里不一致的件数应当是 0。
/// <para>
/// 只有部位、原因词与件数,不含物品名与路径,只在终端看;原因词与联网日志里 <c>event=lookwhy</c> 的 <c>reason=</c> 同一套(<see cref="AvatarSkip.ReasonToken"/>)。
/// 统计与排版都是纯函数,不碰数据目录与终端,可以用合成数据单测。
/// </para>
/// </summary>
internal sealed class AvatarSkipHistogram
{
    /// <summary>"没有本职业块"的分组最多列几组;更小的几组合并成一句"其余 n 组 m 件"。</summary>
    internal const int MaxCombos = 5;

    // 整库诊断里会出现的原因,按这个顺序排成列(与联网日志的原因词同名)。RuleRejected 与 WearRefused 是装扮会话在规则与穿戴两关记的,诊断本身不会给出;
    // 万一给出(或以后追加了新的原因)就把非零的合计追加在行尾,不丢数。
    private static readonly AvatarSkipReason[] FixedReasons =
    {
        AvatarSkipReason.None,
        AvatarSkipReason.ReadFailed,
        AvatarSkipReason.WrongPart,
        AvatarSkipReason.NoVariation,
        AvatarSkipReason.NoLayers,
        AvatarSkipReason.MissingImage,
        AvatarSkipReason.MissingSkinImage,
    };

    private static readonly HashSet<int> FixedReasonValues = new(FixedReasons.Select(r => (int)r));

    private static readonly int ReasonSlots = Enum.GetValues(typeof(AvatarSkipReason)).Cast<int>().Max() + 1;

    private readonly int[,] _counts = new int[AvatarWardrobe.PartCount, ReasonSlots];
    private readonly Dictionary<string, int> _combos = new(StringComparer.Ordinal);
    private int _offered;
    private int _counted;

    /// <summary>喂进来的件数(含部位或原因不认识、没有计入的)。</summary>
    public int Offered => _offered;

    /// <summary>计入了"部位 × 原因"表的件数。</summary>
    public int Counted => _counted;

    /// <summary>诊断说"画得出来"与 <see cref="OnlineLook.TryReadAvatar"/> 读得出的结论对不上的件数(只有 <c>Scan</c> 会数;应当是 0)。</summary>
    public int Mismatches { get; private set; }

    /// <summary>某个部位某个原因的件数;部位或原因不在表里是 0。</summary>
    public int Count(int part, AvatarSkipReason reason)
    {
        if (part < 0 || part >= AvatarWardrobe.PartCount || (int)reason < 0 || (int)reason >= ReasonSlots)
        {
            return 0;
        }
        return _counts[part, (int)reason];
    }

    /// <summary>喂进一件的诊断结果。部位不在 0 到 9、或原因不认识的只记在 <see cref="Offered"/> 里,不进表。</summary>
    public void Add(AvatarSkip skip)
    {
        _offered++;
        int part = skip.Part;
        int reason = (int)skip.Reason;
        if (part < 0 || part >= AvatarWardrobe.PartCount || reason < 0 || reason >= ReasonSlots)
        {
            return;
        }
        _counts[part, reason]++;
        _counted++;
        if (skip.Reason == AvatarSkipReason.NoVariation)
        {
            string key = ComboKey(skip.VariationJobs);
            _combos.TryGetValue(key, out int have);
            _combos[key] = have + 1;
        }
    }

    /// <summary>
    /// 整库扫一遍:每件(部位, 脚本路径)各问一次诊断与一次"读得出吗",诊断结果进表,两者对不上的数进 <see cref="Mismatches"/>。
    /// 两个函数都不该抛异常(诊断与 <see cref="OnlineLook.TryReadAvatar"/> 都吞了读脚本的异常);这里不再包一层。
    /// </summary>
    public static AvatarSkipHistogram Scan(IEnumerable<(int Part, string Path)> items, Func<string, int, AvatarSkip> diagnose, Func<string, int, bool> tryRead)
    {
        var histogram = new AvatarSkipHistogram();
        foreach ((int part, string path) in items)
        {
            AvatarSkip why = diagnose(path, part);
            histogram.Add(why);
            if ((why.Reason == AvatarSkipReason.None) != tryRead(path, part))
            {
                histogram.Mismatches++;
            }
        }
        return histogram;
    }

    /// <summary>用某个职业的衣柜扫一遍:诊断是 <see cref="OnlineLook.DiagnoseAvatar"/>,"读得出吗"是 <see cref="OnlineLook.TryReadAvatar"/>。</summary>
    public static AvatarSkipHistogram Scan(DnfAssets assets, AvatarWardrobe wardrobe, IEnumerable<(int Part, string Path)> items)
    {
        return Scan(
            items,
            (path, part) => OnlineLook.DiagnoseAvatar(assets, wardrobe, path, part),
            (path, part) => OnlineLook.TryReadAvatar(assets, wardrobe, path, part, out _));
    }

    /// <summary>"没有本职业块"的件按"有 [variation] 的职业"分组的件数,多的在前(同样多的按组合文字升序);key 是逗号分隔的职业号,没有一个职业有写 none。</summary>
    public IReadOnlyList<KeyValuePair<string, int>> Combos()
    {
        var list = new List<KeyValuePair<string, int>>(_combos);
        list.Sort((a, b) =>
        {
            int byCount = b.Value.CompareTo(a.Value);
            return byCount != 0 ? byCount : string.CompareOrdinal(a.Key, b.Key);
        });
        return list;
    }

    /// <summary>终端里的整段输出(每行已带两层缩进,没有结尾换行):一个标题、部位 0 到 9 各一行、合计一行、"没有本职业块"的分组一行、一致性一行。</summary>
    public IReadOnlyList<string> Lines()
    {
        var lines = new List<string>
        {
            "  整库原因直方图(时装部位 0 到 9 的全部装备 " + Number(_counted) + " 件,不限本职业能穿;原因词与联网日志 lookwhy 的 reason 一致,none 是画得出来):",
        };
        for (int part = 0; part < AvatarWardrobe.PartCount; part++)
        {
            lines.Add("    部位 " + Number(part) + ":" + Row(part));
        }
        lines.Add("    合计:" + Row(-1));
        lines.Add(ComboLine());
        if (_offered != _counted)
        {
            lines.Add("    另有 " + Number(_offered - _counted) + " 件部位或原因不认识,没有计入上表");
        }
        lines.Add("    诊断与 TryReadAvatar 的一致性:核对 " + Number(_offered) + " 件,不一致 " + Number(Mismatches) + " 件");
        return lines;
    }

    // part 为 -1 时是各部位的合计。
    private string Row(int part)
    {
        int total = 0;
        var cells = new StringBuilder();
        for (int r = 0; r < ReasonSlots; r++)
        {
            total += CountOf(part, r);
        }
        cells.Append("共 ").Append(Number(total));
        foreach (AvatarSkipReason reason in FixedReasons)
        {
            cells.Append(',').Append(AvatarSkip.ReasonToken(reason)).Append(' ').Append(Number(CountOf(part, (int)reason)));
        }
        for (int r = 0; r < ReasonSlots; r++)
        {
            int n = CountOf(part, r);
            if (n > 0 && !FixedReasonValues.Contains(r))
            {
                cells.Append(',').Append(AvatarSkip.ReasonToken((AvatarSkipReason)r)).Append(' ').Append(Number(n));
            }
        }
        return cells.ToString();
    }

    private int CountOf(int part, int reason)
    {
        if (part >= 0)
        {
            return _counts[part, reason];
        }
        int sum = 0;
        for (int p = 0; p < AvatarWardrobe.PartCount; p++)
        {
            sum += _counts[p, reason];
        }
        return sum;
    }

    private string ComboLine()
    {
        IReadOnlyList<KeyValuePair<string, int>> combos = Combos();
        int items = 0;
        foreach (KeyValuePair<string, int> combo in combos)
        {
            items += combo.Value;
        }
        if (combos.Count == 0)
        {
            return "    没有本职业块(novariation)的件:0";
        }
        var text = new StringBuilder("    没有本职业块(novariation)的 ").Append(Number(items)).Append(" 件,按“有 [variation] 的职业”分组(共 ").Append(Number(combos.Count)).Append(" 组");
        if (combos.Count > MaxCombos)
        {
            text.Append(",列前 ").Append(Number(MaxCombos)).Append(" 组");
        }
        text.Append("):");
        int listed = 0;
        int shown = Math.Min(MaxCombos, combos.Count);
        for (int i = 0; i < shown; i++)
        {
            text.Append(i == 0 ? string.Empty : ";").Append("varjobs=").Append(combos[i].Key).Append(':').Append(Number(combos[i].Value)).Append(" 件");
            listed += combos[i].Value;
        }
        if (combos.Count > shown)
        {
            text.Append(";其余 ").Append(Number(combos.Count - shown)).Append(" 组 ").Append(Number(items - listed)).Append(" 件");
        }
        return text.ToString();
    }

    private static string ComboKey(IReadOnlyList<int> jobs)
    {
        if (jobs == null || jobs.Count == 0)
        {
            return "none";
        }
        var key = new StringBuilder();
        for (int i = 0; i < jobs.Count; i++)
        {
            key.Append(i == 0 ? string.Empty : ",").Append(Number(jobs[i]));
        }
        return key.ToString();
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
