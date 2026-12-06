using System.Diagnostics;
using System.Globalization;
using Dnf.Data;
using Dnf.Game;
using Dnf.Play;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Cli.Analysis;

/// <summary>
/// gunner-check status:神枪手线怪物侧受控状态(S05 弹药持有物的冰冻、S33 身体命中的眩晕;MS-1 第一版,MS-1-F2 按 N-14 的静态读码修订规则)的本机数据核对,只读本机数据、不联网、不写文件。
/// 九类核对,每个比较位置两侧都有失败样例(M4W-F1 的教训:只拦一侧的判据会放过另一侧的同类错误):
/// <list type="number">
/// <item>登记:每个枪手职业各有恰好一条 S05(持有物规格的列表)与一条 S33(配方的登记项);每条登记的类别词与"状态族"对得上(S05 只有冰冻三项、S33 只有眩晕三项,
/// 各恰一项、都是 [level info] 的列、没有另一族的词);用互不相同的合成值按类别折一遍,折出恰一个槽、种类对、几率/等级/持续各落在自己的字段(交换种类、少一项、多一项都红;
/// 几率列是千分数,合成列值 40 折出槽里几率 4.0);已接线的类别词集合恰是六个。</item>
/// <item>施加(在合成的状态表上,直接对怪物调公开的 <see cref="MonsterActor.ApplyStatus"/>,掷骰序列自己给):几率 0 恒不挂、必中(1000)恒挂、中间值每个样本都等于"掷骰 &lt; 几率"并且比例落在期望附近;
/// 等级差修正的方向(状态等级高于怪物提高、低于降低、相等不改;状态等级为 0 的槽对怪物不生效);持续 = 槽里写的毫秒数原样用(不折半)、没写或写负数取表里默认再按怪物折半;
/// 同种不叠加、更久的刷新、更短与同样久的保持;两种不同的状态并存、报告剩得最久的;带火属性的一击打碎冰冻、眩晕不被任何命中解除。</item>
/// <item>几率量纲(MS-1-F2 R1,<see cref="CheckChanceDimension"/>、<see cref="CheckHealth"/>):每个可学等级的几率列原始值折成槽后挂到真实怪物上(中性状态表:等级差不插手;抗性为 0),
/// 掷骰取"列值 ÷ 1000"这个阈值之下一点必挂、之上一点必不挂(阈值不小于 1 时之上也挂);折出来的几率读数都在 (0, 100] 内、持续读数都为正。读成百分数、×0.01、×0.2、×0.05 各红在对应的一侧。</item>
/// <item>抗性折算(R2,<see cref="CheckResistance"/>):怪物对这种状态的抗性按"几率 × (100 − 抗性) ÷ 100"折在等级差修正之后、掷骰之前,必中(1000)不折;抗性 0、50、100、−50 各取样:
/// 抗性 100 恒不挂、必中在任何抗性下都挂、另一种状态的抗性不波及这一种(下标不错位);普通怪物与首领(世界里有首领种类时)走同一组判据——没有"首领是否抵抗"的开关。</item>
/// <item>状态等级 0(R3,<see cref="CheckLevelZero"/>):状态等级不大于 0 的槽对怪物直接施加得 Ignored、不建状态集合、命中结算里不抽随机数;等级 1 的对照槽得 Applied。</item>
/// <item>行为(真实会话里的怪物,孪生对比:同种子同摆法的两个会话,一个自由一个被挂上状态;采样只取挂上那一刻怪物不在出招的):受控期间怪物的位置、阶段与阶段计时、AI 时钟、动画帧与出招序号逐步一个也不变,
/// 到期那一步恢复、进度不丢(远处的怪:受控孪生错开受控步数后与自由孪生逐步相同);受控期间仍然挨得到打(掉血、不解除)、被打死后不再受控且集合清空。</item>
/// <item>出招被打断(R4,<see cref="CheckAttackInterrupt"/>):出招途中被挂上受控状态的怪物,受控的第一步就回到站立(不接着放这一招、出招次数不变),受控期间冻结在站立起点,
/// 到期后第一步重新决定、新的一招从阶段计时 0 起、出招次数加 1;对照:同一时刻挂一个没挂上的槽,怪物接着出招(打断来自真的挂上了受控)。</item>
/// <item>默认路径:不带载荷的命中不掷骰、不建状态集,装不装状态表整段逐步指纹完全相同;S33 的身体命中与 S05 持有物的子弹命中(而不是没施放的普通子弹)才掷骰。</item>
/// <item>隔离:怪物被打死与清空会话的怪物状态之后不再受控,别的怪物不受影响(与自由孪生逐步相同)。</item>
/// </list>
/// 任何一项不满足退出码为 1。只输出个数、匿名号(S05、S33)、枚举词与"是 / 否 / 通过"这类布尔词;不输出技能号、任何数值(几率、等级、毫秒数、伤害)、枪表整数或怪物编号。
/// 末尾两行:"未接线项 N 个"(已落表、还没有消费者的数据位,击退比率之类)与"占位项 N 个"(<see cref="Placeholders"/> 的清单:动画与着色、受击加成……读不到原版规则、先按推断写或还没做的地方)。
/// 判据全是不依赖游戏数据的纯函数(<see cref="CheckSources"/>、<see cref="CheckPayloadSource"/>、<see cref="CheckWiredSet"/>、<see cref="CheckChance"/>、<see cref="CheckChanceDimension"/>、<see cref="CheckHealth"/>、
/// <see cref="CheckResistance"/>、<see cref="CheckLevelZero"/>、<see cref="CheckLevelDirection"/>、<see cref="CheckDuration"/>、<see cref="CheckStacking"/>、<see cref="CheckKinds"/>、<see cref="CheckShatter"/>、
/// <see cref="CheckControlled"/>、<see cref="CheckTimeShift"/>、<see cref="CheckBystander"/>、<see cref="CheckAttackInterrupt"/>、<see cref="CheckHittable"/>、<see cref="CheckSlotPayload"/>、
/// <see cref="CheckPayloadFlow"/>、<see cref="CheckLethalHit"/>、<see cref="CheckDefaultPath"/>、<see cref="CheckDeath"/>、<see cref="CheckClear"/>),
/// 测试用合成采样记录直接驱动;采样器只依赖"造会话"的委托(<see cref="StatusWorld"/>),所以同一套采样加判据也能在测试的合成世界里整条跑通(<see cref="CheckWorld"/>)。
/// 期望值的来源:登记的类别词与种类对应取自本文件里的字面表(<see cref="Families"/>)、状态表是本检查自己造的合成表(默认秒数与等级差比率都是编的)、
/// 几率列的量纲、抗性折算、等级差与持续的期望在判据里独立算一遍,不回头调生产代码的同一个函数。
/// </summary>
internal static partial class GunnerStatusCheck
{
    /// <summary>冰冻的匿名号:弹药制增益(持有物规格的列表里登记冰冻三项)。</summary>
    internal const string FreezeLabel = "S05";

    /// <summary>眩晕的匿名号:身体命中技能(配方登记项里登记眩晕三项)。</summary>
    internal const string StunLabel = "S33";

    /// <summary>探测时每步推进多少毫秒(与会话内部的切片同大)。</summary>
    internal const int StepMs = 10;

    /// <summary>每个孪生对在挂状态之前先走多少步(让怪物过了出场阶段)。</summary>
    internal const int WarmSteps = 40;

    /// <summary>孪生对比里受控持续多少步(受控毫秒数 = 步数 × <see cref="StepMs"/>)。</summary>
    internal const int ControlSteps = 25;

    /// <summary>受控结束之后再看多少步。</summary>
    internal const int AfterSteps = 20;

    /// <summary>"远处的怪"离主角多远(像素):走不到、打不到主角,孪生之间主角的状态始终相同,所以可以逐步比整套指纹。</summary>
    internal const int FarDistance = 600;

    /// <summary>"近处的怪"离主角多远(像素;两个距离各跑一遍):怪物在受控之前已经在走路、出招,主角会被打到,只比受控的那一段。</summary>
    internal static readonly int[] NearDistances = { 120, 200 };

    /// <summary>"别的怪物"摆在远处怪物再往外多少像素(像素):两只怪物隔得足够远,互不推挤。</summary>
    internal const int BystanderGap = 100;

    /// <summary>几率的取样个数(固定种子的掷骰序列)。</summary>
    internal const int ChanceSamples = 200;

    /// <summary>几率比例的容差(200 个样本、几率 50% 时三倍标准差约 0.106)。</summary>
    internal const double ChanceTolerance = 0.12;

    /// <summary>合成状态表里冰冻、眩晕"威力 1"一级值的秒数(满级取两倍);状态最高等级 11。怪物吃表里的默认时长要折半:冰冻 1000、眩晕 1500 毫秒。</summary>
    internal const float FreezeTableSeconds = 2f;

    internal const float StunTableSeconds = 3f;

    /// <summary>合成状态表里"几率的等级差比率"的表值:100 = 每差一级把几率乘以(1 ± 0.01)。时长的等级差比率取 0(不改时长)。</summary>
    internal const int LevelRateForProb = 100;

    /// <summary>等级差取样里状态等级比怪物高多少级。</summary>
    internal const int LevelGapUp = 10;

    /// <summary>等级差取样的基准几率(百分数,不是必中)。</summary>
    internal const double LevelBasePercent = 50.0;

    /// <summary>登记折叠用的合成值(按类别词取值;与真实数据无关):几率列、等级、持续毫秒。</summary>
    internal const int FoldChance = 40;

    /// <summary>
    /// 几率列合成值 <see cref="FoldChance"/> 折出来的槽里几率(百分数)的期望:几率列是千分数、×0.1 进槽,40 → 4.0。字面写死,不调产品的
    /// <see cref="MonsterStatusRules.ChanceFromColumn"/>——调它的话,换算写错时这条判据会跟着错而不红(期望值要独立于被测的函数)。
    /// </summary>
    internal const float FoldChanceExpected = 4.0f;

    internal const int FoldLevel = 7;

    internal const int FoldDuration = 900;

    /// <summary>浮点比较的容差(毫秒):整数毫秒的往返只会差浮点舍入。</summary>
    internal const double Epsilon = 1e-6;

    /// <summary>
    /// 状态族与登记的对应(字面表,不回头读生产代码的表):匿名号 → 种类 → 几率、等级、持续三个类别词。
    /// 测试把它钉成字面集合;改表要同步改测试。
    /// </summary>
    internal static readonly (string Label, ActiveStatusKind Kind, UnwiredCategory Chance, UnwiredCategory Level, UnwiredCategory Duration)[] Families =
    {
        (FreezeLabel, ActiveStatusKind.Freeze, UnwiredCategory.FreezeChance, UnwiredCategory.FreezeLevel, UnwiredCategory.FreezeDuration),
        (StunLabel, ActiveStatusKind.Stun, UnwiredCategory.StunChance, UnwiredCategory.StunLevel, UnwiredCategory.StunDuration),
    };

    /// <summary>已接线的类别词(字面集合):冰冻与眩晕各自的几率、等级、持续共六个。</summary>
    internal static readonly UnwiredCategory[] WiredCategories =
    {
        UnwiredCategory.FreezeChance, UnwiredCategory.FreezeLevel, UnwiredCategory.FreezeDuration,
        UnwiredCategory.StunChance, UnwiredCategory.StunLevel, UnwiredCategory.StunDuration,
    };

    /// <summary>
    /// 仍是占位(读不到原版规则、先按推断写,或还没做)的地方,命令末尾那一行"占位项 N 个"的清单(字面集合,测试钉死;改表要同步改测试)。
    /// MS-1-F2 之后:首领抗性(改成数据驱动)与几率、持续的量纲读法(几率列读通为千分数)两项已不是占位,去掉;
    /// 新登记:类钩子免疫(没做)、表默认持续折半(沿用 MS-1 的推断)、S05 几率量纲(载荷路径没读通,按同形数据推)、眩晕等受击与倒地(可选条关,没做)。
    /// </summary>
    internal static readonly string[] Placeholders =
    {
        "动画与着色", "受击加成", "召唤物存活倒计时按墙钟", "类钩子免疫", "表默认持续折半", "S05 几率量纲", "眩晕等受击与倒地",
    };

    private static readonly int[] Jobs = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };

    /// <summary>要核对的职业:命令行给了 <c>--only-job</c> 就只有那一个;没给(负数)就是两个枪手职业。</summary>
    internal static IReadOnlyList<int> SelectedJobs(int filter) => Jobs.Where(job => filter < 0 || filter == job).ToList();

    /// <summary>
    /// 合成状态表:冰冻、眩晕的默认秒数与几率的等级差比率都是编的,与原版数据无关;时长与绝对量的等级差比率取 0。
    /// <paramref name="levelRateForProb"/> 缺省是 <see cref="LevelRateForProb"/>;传 0 得到"中性表"(状态等级与怪物等级不同也不改几率,几率量纲取样用它把几率与等级差隔开)。
    /// </summary>
    internal static ActiveStatusTable Table(int levelRateForProb = LevelRateForProb)
    {
        var power1 = new float[ActiveStatusTable.KindCount * 2];
        power1[(int)ActiveStatusKind.Freeze * 2] = FreezeTableSeconds;
        power1[(int)ActiveStatusKind.Freeze * 2 + 1] = FreezeTableSeconds * 2f;
        power1[(int)ActiveStatusKind.Stun * 2] = StunTableSeconds;
        power1[(int)ActiveStatusKind.Stun * 2 + 1] = StunTableSeconds * 2f;
        return ActiveStatusTable.Synthetic(11, new int[ActiveStatusTable.KindCount], power1, new float[ActiveStatusTable.KindCount * 2], null, 1f, 1f, 400,
            levelRateForProb, 0f, 0f);
    }

    /// <summary>怪物吃合成表里默认时长(一级状态)的毫秒数:表里的秒数 × 1000 再折半(怪物的对象类型)。</summary>
    internal static double TableDefaultMs(ActiveStatusKind kind)
    {
        float seconds = kind == ActiveStatusKind.Freeze ? FreezeTableSeconds : StunTableSeconds;
        return seconds * 1000.0 / 2.0;
    }

    // ------------------------------------------------------------------ 记录与判据:登记

    /// <summary>一条登记:职业、匿名号、预期的状态种类,以及它登记的列(S05 是持有物规格的列表、S33 是配方的登记项)。</summary>
    internal readonly record struct PayloadSource(int Job, string Label, ActiveStatusKind Kind, IReadOnlyList<UnwiredColumn> Columns);

    /// <summary>
    /// 登记在册的载荷来源恰等于预期:每个职业 × (S05、S33) 各恰一条;缺一条、多一条(含重复)各红。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckSources(IReadOnlyList<(int Job, string Label)> found, IReadOnlyList<int> jobs)
    {
        var checks = new List<(bool, string)>();
        int missing = 0;
        int duplicated = 0;
        foreach (int job in jobs)
        {
            foreach (var family in Families)
            {
                int n = found.Count(f => f.Job == job && f.Label == family.Label);
                if (n == 0)
                {
                    missing++;
                }
                else if (n > 1)
                {
                    duplicated++;
                }
            }
        }
        int extra = found.Count(f => !jobs.Contains(f.Job) || !Families.Any(family => family.Label == f.Label));
        checks.Add((missing == 0, "怪物载荷登记:缺 " + missing.ToString(CultureInfo.InvariantCulture) + " 条(每个职业应各有 S05 与 S33 一条)"));
        checks.Add((duplicated == 0, "怪物载荷登记:有 " + duplicated.ToString(CultureInfo.InvariantCulture) + " 条重复登记"));
        checks.Add((extra == 0, "怪物载荷登记:多出 " + extra.ToString(CultureInfo.InvariantCulture) + " 条不在预期集合里的登记"));
        return checks;
    }

    /// <summary>
    /// 一条登记的列:自己那一族的几率、等级、持续三个类别词各恰一项且都是 [level info] 的列;另一族的类别词一个也没有;
    /// 用互不相同的合成值按类别折一遍:折出恰一个槽,种类对,几率、等级、持续各落在自己的字段(少一项、多一项、种类交换、字段交换各红)。
    /// <paramref name="fold"/> 缺省就是产品的折法,只有测试会换成故意漂移的替身,证明每一项落点判据各自会红。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckPayloadSource(PayloadSource src, string name,
        Func<IReadOnlyList<UnwiredColumn>, IReadOnlyList<int>, ActiveStatusEntry[]>? fold = null)
    {
        var checks = new List<(bool, string)>();
        var own = Families.Where(f => f.Label == src.Label).ToList();
        checks.Add((own.Count == 1, name + ":" + src.Label + " 不是本批的怪物载荷技能"));
        if (own.Count != 1)
        {
            return checks;
        }
        var family = own[0];
        var other = Families.First(f => f.Label != src.Label);
        checks.Add((src.Kind == family.Kind, name + ":预期种类与登记的匿名号对不上"));
        foreach ((UnwiredCategory category, string word) in new[] { (family.Chance, "几率"), (family.Level, "等级"), (family.Duration, "持续") })
        {
            int count = src.Columns.Count(c => c.Category == category);
            checks.Add((count == 1, name + ":" + word + "类别词应恰有一项(实际 " + count.ToString(CultureInfo.InvariantCulture) + " 项)"));
            checks.Add((!src.Columns.Any(c => c.Category == category && c.IsStatic), name + ":" + word + "应是 [level info] 的列,不是 [static data] 的位"));
        }
        int foreign = src.Columns.Count(c => c.Category == other.Chance || c.Category == other.Level || c.Category == other.Duration);
        checks.Add((foreign == 0, name + ":出现了另一族状态的类别词 " + foreign.ToString(CultureInfo.InvariantCulture) + " 项"));

        var values = new int[src.Columns.Count];
        for (int i = 0; i < values.Length; i++)
        {
            UnwiredCategory c = src.Columns[i].Category;
            values[i] = c == family.Chance || c == other.Chance ? FoldChance
                : c == family.Level || c == other.Level ? FoldLevel
                : c == family.Duration || c == other.Duration ? FoldDuration
                : 0;
        }
        ActiveStatusEntry[] folded = (fold ?? MonsterStatusRules.Fold)(src.Columns, values);       // fold 只给测试塞替身用;命令行里恒是产品的折法
        checks.Add((folded.Length == 1, name + ":折出的槽应恰有一个(实际 " + folded.Length.ToString(CultureInfo.InvariantCulture) + " 个)"));
        if (folded.Length == 1)
        {
            ActiveStatusEntry e = folded[0];
            checks.Add((e.Kind == family.Kind, name + ":折出的槽种类不对"));
            checks.Add((Math.Abs(e.Probability - FoldChanceExpected) < Epsilon, name + ":几率没有落在几率字段上(或几率列没有按千分数 ×0.1 换成槽里的百分数)"));
            checks.Add((e.Level == FoldLevel, name + ":等级没有落在等级字段上"));
            checks.Add((e.Duration == FoldDuration, name + ":持续没有落在持续字段上"));
        }
        return checks;
    }

    /// <summary>已接线的类别词集合恰是六个(多一个、少一个各红;<paramref name="wired"/> 是把全部类别词逐个问过 <see cref="MonsterStatusRules.IsWired"/> 之后为真的那些)。</summary>
    internal static List<(bool Ok, string What)> CheckWiredSet(IReadOnlyCollection<UnwiredCategory> wired)
    {
        int extra = wired.Count(c => !WiredCategories.Contains(c));
        int missing = WiredCategories.Count(c => !wired.Contains(c));
        return new List<(bool, string)>
        {
            (missing == 0, "已接线的类别词缺 " + missing.ToString(CultureInfo.InvariantCulture) + " 个(冰冻三项、眩晕三项都应接线)"),
            (extra == 0, "已接线的类别词多出 " + extra.ToString(CultureInfo.InvariantCulture) + " 个(只有冰冻三项、眩晕三项接线)"),
        };
    }

    // ------------------------------------------------------------------ 记录与判据:施加

    /// <summary>一次施加:掷骰值、结果、施加之后怪物是否受控与剩余毫秒。</summary>
    internal readonly record struct ApplyTrial(double Roll, ActiveStatusApply Result, bool Locked, double RemainingMs);

    /// <summary>
    /// 几率:每个样本"挂上与否"恰等于"掷骰 × 100 &lt; 几率"(几率 0 恒不挂、1000 恒挂、中间值含边界上下各一个样本);挂上的样本此刻受控且剩余为正、没挂上的样本不受控;
    /// 挂上的比例与期望(几率百分数封顶 100)相差不超过 <paramref name="tolerance"/>。
    /// 这里的 <paramref name="percent"/> 是<b>槽里的几率(百分数)</b>,检查的是"槽里几率与掷骰"之间的关系;几率<b>列</b>的量纲(列值 ÷ 1000 才是概率)不归它管,
    /// 归 <see cref="CheckChanceDimension"/>(MS-1-F2 R1:只验槽里几率的判据看不出几率列被错读成别的量纲)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckChance(IReadOnlyList<ApplyTrial> trials, double percent, double tolerance, string name)
    {
        var checks = new List<(bool, string)>();
        checks.Add((trials.Count > 0, name + ":没有样本"));
        if (trials.Count == 0)
        {
            return checks;
        }
        int wrong = 0;
        int applied = 0;
        int inconsistent = 0;
        foreach (ApplyTrial t in trials)
        {
            bool did = t.Result == ActiveStatusApply.Applied;
            bool expected = t.Roll * 100.0 < percent;
            if (did != expected)
            {
                wrong++;
            }
            if (did)
            {
                applied++;
            }
            if (did != (t.Locked && t.RemainingMs > 0.0))
            {
                inconsistent++;
            }
        }
        checks.Add((wrong == 0, name + ":有 " + wrong.ToString(CultureInfo.InvariantCulture) + " 个样本的结果与\"掷骰 < 几率\"不一致"));
        checks.Add((inconsistent == 0, name + ":有 " + inconsistent.ToString(CultureInfo.InvariantCulture) + " 个样本\"挂上与否\"和\"此刻是否受控\"对不上"));
        double expectedShare = Math.Min(percent, 100.0) / 100.0;
        double share = (double)applied / trials.Count;
        checks.Add((Math.Abs(share - expectedShare) <= tolerance, name + ":挂上的比例偏离期望超过容差"));
        return checks;
    }

    // ------------------------------------------------------------------ 记录与判据:几率列的量纲(MS-1-F2 R1)

    /// <summary>量纲取样的掷骰余量:阈值 ± 这个数(几率列 ÷ 1000 是成功概率,阈值之下一点、之上一点各掷一次)。</summary>
    internal const double DimensionMargin = 1e-6;

    /// <summary>量纲取样的掷骰值封顶:阈值不小于 1(几率封顶 100%)的列值,两次掷骰都取它——它仍小于 1,所以几率 ≥ 100% 的槽都挂得上。</summary>
    internal const double DimensionRollCap = 0.999999;

    /// <summary>
    /// 几率列的原始列值 → 成功概率的期望:列是千分数,概率 = 列值 ÷ 1000。独立于产品的换算(不调 <see cref="MonsterStatusRules.ChanceFromColumn"/>、
    /// 不经 <see cref="MonsterStatusRules.Fold"/>)——期望值要由判据自己算,换算写错时这里才对得上"错"。
    /// </summary>
    internal static double ExpectedChance(int rawColumn) => rawColumn / 1000.0;

    /// <summary>量纲取样的两个掷骰值:期望阈值之下一点、之上一点(都封顶 <see cref="DimensionRollCap"/>)。</summary>
    internal static (double Below, double Above) DimensionRolls(int rawColumn)
    {
        double expected = ExpectedChance(rawColumn);
        return (Math.Min(expected - DimensionMargin, DimensionRollCap), Math.Min(expected + DimensionMargin, DimensionRollCap));
    }

    /// <summary>
    /// 一个(职业、匿名号、等级)的几率列量纲取样:从技能数据里按登记的列直接读出的原始列值 <paramref name="RawColumn"/>(不经折叠与换算),
    /// 以及把折出来的槽挂到一只真实怪物上(中性的状态表、等级差为 0、抗性为 0,每次先清状态),掷骰值取 <see cref="DimensionRolls"/> 的"阈值之下 / 之上"各自挂上与否。
    /// </summary>
    internal readonly record struct ChanceDimObs(int Job, string Label, int Level, int RawColumn, bool LandedJustBelow, bool LandedJustAbove);

    /// <summary>
    /// 各侧不符的个数:阈值之下的掷骰不论几率多大都该挂上;阈值之上的掷骰只有阈值不小于 1(几率封顶 100%)时才挂上、否则挂不上。
    /// 一个样本两侧各算一处:几率读小了(例如 ×0.01、×0.05)红在"之下"一侧,读大了(例如按百分数原样读、×0.2)红在"之上"一侧。
    /// </summary>
    internal static (int Below, int Above) DimensionMismatches(IReadOnlyList<ChanceDimObs> obs)
    {
        int below = 0;
        int above = 0;
        foreach (ChanceDimObs o in obs)
        {
            double expected = ExpectedChance(o.RawColumn);
            if (!o.LandedJustBelow)
            {
                below++;
            }
            if (o.LandedJustAbove != (expected >= 1.0))
            {
                above++;
            }
        }
        return (below, above);
    }

    /// <summary>
    /// 几率列的量纲:列值 ÷ 1000 才是成功概率——每个取样等级在阈值两侧各掷一次,之下一点必挂、之上一点必不挂(阈值不小于 1 时之上也挂);
    /// 至少取到一个等级、每个样本的列值为正(几率不为正的等级折叠时不产生槽,不该取样)。读成百分数、×0.01、×0.2、×0.05 与没有样本各红在对应的一侧或一条上。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckChanceDimension(IReadOnlyList<ChanceDimObs> obs, string name)
    {
        (int below, int above) = DimensionMismatches(obs);
        return new List<(bool, string)>
        {
            (obs.Count >= 1, name + ":没有取到可核对的等级"),
            (obs.All(o => o.RawColumn > 0), name + ":样本里有几率列不为正的等级(这样的等级不产生槽,不该取样)"),
            (below == 0, name + ":有 " + below.ToString(CultureInfo.InvariantCulture) + " 个等级在\"列值 ÷ 1000\"这个阈值之下的掷骰没有挂上(几率读小了,或几率列的量纲读错)"),
            (above == 0, name + ":有 " + above.ToString(CultureInfo.InvariantCulture) + " 个等级在阈值之上的掷骰结果不对(阈值小于 1 时该挂不上、不小于 1 时该挂上:几率读大了,或几率列的量纲读错)"),
        };
    }

    /// <summary>量纲取样的结果行:"怪物载荷几率量纲:职业 N S##:取样 K 个等级,边界两侧各 K 次,M 处不符"(只有个数与匿名号,不含任何数值)。</summary>
    internal static string ChanceDimensionLine(int job, string label, IReadOnlyList<ChanceDimObs> obs)
    {
        (int below, int above) = DimensionMismatches(obs);
        string count = obs.Count.ToString(CultureInfo.InvariantCulture);
        return "怪物载荷几率量纲:职业 " + job.ToString(CultureInfo.InvariantCulture) + " " + label + ":取样 " + count + " 个等级,边界两侧各 " + count + " 次,"
            + (below + above).ToString(CultureInfo.InvariantCulture) + " 处不符";
    }

    /// <summary>
    /// 量纲体检的判据(MS-1-F2 R1 起计失败,不再是"占位,不计失败"):至少有一个带槽的等级;折出来的几率读数都在 (0, 100] 内
    /// (千分数 ×0.1 之后该是百分数:不为正与超过 100 各红一侧——超过 100 说明量纲读大了);持续读数都为正。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckHealth((int Count, bool ChanceInPercent, bool DurationPositive) health, string name)
    {
        return new List<(bool, string)>
        {
            (health.Count >= 1, name + ":没有带槽的等级可做量纲体检"),
            (health.ChanceInPercent, name + ":有几率读数不在 (0, 100] 内(几率列是千分数,×0.1 之后应是百分数)"),
            (health.DurationPositive, name + ":有持续读数不为正"),
        };
    }

    // ------------------------------------------------------------------ 记录与判据:怪物状态抗性(MS-1-F2 R2)

    /// <summary>冰冻对应的怪物状态抗性下标(字面值,不回头读生产代码的映射):抗性标签的顺序是 缓慢 0、冰冻 1、中毒 2、眩晕 3……(<see cref="MonsterDef.StatusResistanceTags"/>)。</summary>
    internal const int FreezeResistanceIndex = 1;

    /// <summary>眩晕对应的怪物状态抗性下标(字面值,见 <see cref="FreezeResistanceIndex"/>)。</summary>
    internal const int StunResistanceIndex = 3;

    /// <summary>抗性取样用的抗性百分数:0(没有)、50(一半)、100(免疫)、−50(易感)。</summary>
    internal static readonly int[] ResistanceGrid = { 0, 50, 100, -50 };

    /// <summary>抗性取样用的非必中基准几率(百分数):50 在抗性 −50 时折成 75%;80 折成 120%(夹到 100%)。</summary>
    internal static readonly double[] ResistanceBases = { 50.0, 80.0 };

    /// <summary>
    /// 一次抗性取样:种类、槽是否必中(1000 的哨兵)、基准几率(百分数,必中时没有意义)、装给怪物的"这个种类自己那一项"抗性百分数、
    /// "另一种状态那一项"是否装成了免疫(为真是 100,为假是 0)、掷骰值、挂上与否。
    /// </summary>
    internal readonly record struct ResistTrial(ActiveStatusKind Kind, bool Certain, double BasePercent, int ResistPercent, bool OtherKindImmune, double Roll, bool Landed);

    /// <summary>
    /// 抗性折过之后的成功概率期望:非必中 = 基准几率 ÷ 100 × (100 − 抗性) ÷ 100,夹在 0 到 1 之间;必中(1000 的哨兵)恒为 1(哨兵不进抗性折算)。
    /// 判据自己算,不调产品的 <see cref="ActiveStatusFormulas.ResistedChance"/>——调它的话,公式写错时期望会跟着错而不红。
    /// </summary>
    internal static double ExpectedResisted(bool certain, double basePercent, int resistPercent)
    {
        if (certain)
        {
            return 1.0;
        }
        double chance = basePercent / 100.0 * (100.0 - resistPercent) / 100.0;
        return Math.Min(1.0, Math.Max(0.0, chance));
    }

    /// <summary>
    /// 抗性取样的掷骰值:0 与 <see cref="DimensionRollCap"/>(两个极端);期望阈值严格落在 (0, 1) 之内时再加阈值之下一点与之上一点
    /// (阈值为 0——免疫——或不小于 1——必中、被负抗性顶到 100%——时没有"阈值附近"可取,两个极端就够)。阈值由 <see cref="ExpectedResisted"/> 独立算出。
    /// 取样用的基准几率与抗性都是 <see cref="ResistanceBases"/>、<see cref="ResistanceGrid"/> 里的字面值,落在 (0, 1) 之内的阈值最大 0.8,加上一点之后不会越过封顶。
    /// </summary>
    internal static List<double> ResistRolls(bool certain, double basePercent, int resistPercent)
    {
        var rolls = new List<double> { 0.0, DimensionRollCap };
        if (certain)
        {
            return rolls;
        }
        double expected = ExpectedResisted(false, basePercent, resistPercent);
        if (expected > 0.0 && expected < 1.0)
        {
            rolls.Add(expected - DimensionMargin);
            rolls.Add(expected + DimensionMargin);
        }
        return rolls;
    }

    /// <summary>
    /// 一格抗性取样要装给怪物的抗性数组(下标是怪物状态抗性的顺序号,<see cref="MonsterDifficultyTable.StatusCount"/> 个):这个种类自己那一项取 <paramref name="resist"/>,
    /// <paramref name="otherImmune"/> 为真时另一种状态(冰冻与眩晕互为"另一种")那一项取 100,其余都是 0。下标用字面值(<see cref="FreezeResistanceIndex"/>、<see cref="StunResistanceIndex"/>),不读产品的映射。
    /// </summary>
    internal static int[] ResistanceArray(ActiveStatusKind kind, int resist, bool otherImmune)
    {
        int own = kind == ActiveStatusKind.Freeze ? FreezeResistanceIndex : StunResistanceIndex;
        int other = kind == ActiveStatusKind.Freeze ? StunResistanceIndex : FreezeResistanceIndex;
        var percents = new int[MonsterDifficultyTable.StatusCount];
        percents[own] = resist;
        if (otherImmune)
        {
            percents[other] = 100;
        }
        return percents;
    }

    /// <summary>结果与"掷骰 &lt; 抗性折过的成功概率"不一致的样本个数(各侧都算:该挂没挂与不该挂却挂了)。</summary>
    internal static int ResistanceMismatches(IReadOnlyList<ResistTrial> trials)
    {
        return trials.Count(t => t.Landed != (t.Roll < ExpectedResisted(t.Certain, t.BasePercent, t.ResistPercent)));
    }

    /// <summary>抗性取样的结果行:"怪物载荷抗性折算:职业 N S##:取样 K 次,M 处不符"(只有个数与匿名号,不含任何数值)。</summary>
    internal static string ResistanceLine(int job, string label, IReadOnlyList<ResistTrial> trials)
    {
        return "怪物载荷抗性折算:职业 " + job.ToString(CultureInfo.InvariantCulture) + " " + label + ":取样 " + trials.Count.ToString(CultureInfo.InvariantCulture) + " 次,"
            + ResistanceMismatches(trials).ToString(CultureInfo.InvariantCulture) + " 处不符";
    }

    /// <summary>
    /// 抗性折算(MS-1-F2 R2,N-14):非必中的几率 × (100 − 抗性) ÷ 100,必中不折;每个种类只吃自己那一项抗性(另一种状态的抗性装成免疫也不影响这一种)。
    /// 逐样本核对"挂上与否 = 掷骰 &lt; 抗性折过的成功概率"之外,另有几条分别只红在一侧的判据:抗性 100 时没抗性本会挂上的掷骰不挂(免疫)、必中在任何抗性下都挂上(不被折)、
    /// 另一种状态的抗性不波及这一种(下标没有错位);并要求每一类样本都有"有信息量"的一个——没有抗性时与有抗性时结果不同的掷骰(部分抗性、免疫、负抗性各一个)、
    /// 抗性 100 的必中样本、另一种免疫而这一种本该挂上的样本、没有抗性的对照——缺哪一类都红,不会因为样本少而放过某个方向。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckResistance(IReadOnlyList<ResistTrial> trials, string name)
    {
        var checks = new List<(bool, string)> { (trials.Count > 0, name + ":没有样本") };
        if (trials.Count == 0)
        {
            return checks;
        }
        int wrong = 0;
        int immuneLanded = 0;
        int certainMissed = 0;
        int crossed = 0;
        bool hasPlain = false;
        bool hasPartial = false;
        bool hasImmune = false;
        bool hasNegative = false;
        bool hasCertainImmune = false;
        bool hasCrossProbe = false;
        foreach (ResistTrial t in trials)
        {
            double expected = ExpectedResisted(t.Certain, t.BasePercent, t.ResistPercent);
            bool expectLanded = t.Roll < expected;
            if (t.Landed != expectLanded)
            {
                wrong++;
            }
            if (t.Certain)
            {
                if (!t.Landed)
                {
                    certainMissed++;
                }
                if (t.ResistPercent >= 100)
                {
                    hasCertainImmune = true;
                }
                continue;
            }
            if (t.OtherKindImmune)
            {
                if (expectLanded)
                {
                    hasCrossProbe = true;
                    if (!t.Landed)
                    {
                        crossed++;
                    }
                }
                continue;
            }
            // "有信息量":没有抗性时与有抗性时结果不同的掷骰(没有抗性时的成功概率是基准几率,封顶 100%)
            bool informative = (t.Roll < Math.Min(1.0, t.BasePercent / 100.0)) != expectLanded;
            if (t.ResistPercent >= 100 && t.Landed)
            {
                immuneLanded++;
            }
            hasPlain |= t.ResistPercent == 0;
            hasPartial |= t.ResistPercent > 0 && t.ResistPercent < 100 && informative;
            hasImmune |= t.ResistPercent >= 100 && informative;
            hasNegative |= t.ResistPercent < 0 && informative;
        }
        string count = wrong.ToString(CultureInfo.InvariantCulture);
        checks.Add((wrong == 0, name + ":有 " + count + " 个样本的结果与\"掷骰 < 几率 × (100 − 抗性) ÷ 100\"不一致(抗性没折、折了两次、符号反了或下标错位都会在这里露出来)"));
        checks.Add((immuneLanded == 0, name + ":抗性 100 的怪物挂上了非必中的状态 " + immuneLanded.ToString(CultureInfo.InvariantCulture) + " 次(免疫应恒不挂)"));
        checks.Add((certainMissed == 0, name + ":必中的槽有 " + certainMissed.ToString(CultureInfo.InvariantCulture) + " 次没挂上(必中的哨兵不该进抗性折算)"));
        checks.Add((crossed == 0, name + ":另一种状态的抗性波及了这一种 " + crossed.ToString(CultureInfo.InvariantCulture) + " 次(抗性下标错位)"));
        checks.Add((hasPlain, name + ":没有\"抗性为 0\"的对照样本"));
        checks.Add((hasPartial, name + ":没有\"部分抗性\"的有信息量样本(没有抗性时与有抗性时结果不同的掷骰)"));
        checks.Add((hasImmune, name + ":没有\"抗性 100\"的有信息量样本(没有抗性时会挂上的掷骰)"));
        checks.Add((hasNegative, name + ":没有\"负抗性\"的有信息量样本(没有抗性时挂不上、有负抗性时挂得上的掷骰)"));
        checks.Add((hasCertainImmune, name + ":没有\"抗性 100 的必中\"样本"));
        checks.Add((hasCrossProbe, name + ":没有\"另一种状态免疫而这一种本该挂上\"的样本"));
        return checks;
    }

    /// <summary>
    /// 状态等级为 0 的槽对怪物不生效(MS-1-F2 R3)的观察:<paramref name="ResultLevel0"/> = 直接对怪物施加一个等级 0 的必中槽的结果;
    /// <paramref name="StatusCreatedByLevel0"/> = 这之后怪物有没有建状态集合;<paramref name="RollsConsumedByLevel0"/> = 一次命中带着一个等级 0 的必中槽时会话给怪物掷了几次骰;
    /// <paramref name="ResultLevel1"/> = 对照:直接施加一个等级 1 的必中槽的结果(等级 1 不该被误拒)。
    /// </summary>
    internal readonly record struct LevelZeroObs(ActiveStatusApply ResultLevel0, bool StatusCreatedByLevel0, int RollsConsumedByLevel0, ActiveStatusApply ResultLevel1);

    /// <summary>状态等级 0 取样的结果行:"状态等级 0:职业 N:直接施加 Ignored,建状态集合 否,命中里掷骰 0 次;对照等级 1:Applied"(只有枚举词与个数)。</summary>
    internal static string LevelZeroLine(int job, LevelZeroObs o)
    {
        return "状态等级 0:职业 " + job.ToString(CultureInfo.InvariantCulture) + ":直接施加 " + o.ResultLevel0 + ",建状态集合 " + (o.StatusCreatedByLevel0 ? "是" : "否") + ",命中里掷骰 "
            + o.RollsConsumedByLevel0.ToString(CultureInfo.InvariantCulture) + " 次;对照等级 1:" + o.ResultLevel1;
    }

    /// <summary>
    /// 状态等级为 0 的槽对怪物不生效:直接施加得 <see cref="ActiveStatusApply.Ignored"/>、不建状态集合、命中结算里不抽随机数(0 次);
    /// 等级为 1 的对照槽直接施加得 <see cref="ActiveStatusApply.Applied"/>(拦住"把等级 1 也拒掉"的另一侧错误)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckLevelZero(LevelZeroObs o, string name)
    {
        return new List<(bool, string)>
        {
            (o.ResultLevel0 == ActiveStatusApply.Ignored, name + ":状态等级为 0 的必中槽直接施加的结果是 " + o.ResultLevel0 + ",应是 Ignored(对怪物不生效)"),
            (!o.StatusCreatedByLevel0, name + ":状态等级为 0 的槽建了状态集合(对怪物不生效的槽不该留下任何痕迹)"),
            (o.RollsConsumedByLevel0 == 0, name + ":命中带着状态等级为 0 的槽时掷了 " + o.RollsConsumedByLevel0.ToString(CultureInfo.InvariantCulture) + " 次骰(不生效的槽不该抽随机数)"),
            (o.ResultLevel1 == ActiveStatusApply.Applied, name + ":状态等级为 1 的必中槽直接施加的结果是 " + o.ResultLevel1 + ",应是 Applied(等级 1 不该被拒)"),
        };
    }

    /// <summary>一次等级差取样:状态等级、怪物等级、掷骰值、挂上与否。</summary>
    internal readonly record struct LevelTrial(int StatusLevel, int VictimLevel, double Roll, bool Applied);

    /// <summary>
    /// 等级差修正的方向(状态表的几率比率表值 <see cref="LevelRateForProb"/>、基准几率 <paramref name="basePercent"/>):
    /// 状态等级高于怪物 → 几率乘 (1 + 差 × 0.01)、低于 → 乘 (1 − 差 × 0.01)、相等 → 不改;状态等级为 0 的槽对怪物不生效(MS-1-F2 R3),不论掷骰值多小都挂不上;
    /// 其余每个样本的结果等于"掷骰 × 100 &lt; 修正后的几率",
    /// 并且升高、降低、相等、零等级四类样本各至少一个(缺哪一类都红,不会因为样本少而放过某个方向;只有怪物等级为 1 时没有可取的"更低"等级,不要求降低方向)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckLevelDirection(IReadOnlyList<LevelTrial> trials, double basePercent, string name)
    {
        var checks = new List<(bool, string)>();
        int wrong = 0;
        int up = 0;
        int down = 0;
        int equal = 0;
        int zero = 0;
        int zeroApplied = 0;
        foreach (LevelTrial t in trials)
        {
            double factor;
            if (t.StatusLevel == 0)
            {
                zero++;
                if (t.Applied)
                {
                    zeroApplied++;              // 等级 0 的槽对怪物不生效:挂上了就是错的(不看掷骰值)
                }
                continue;
            }
            else if (t.StatusLevel > t.VictimLevel)
            {
                factor = 1.0 + 0.01 * (t.StatusLevel - t.VictimLevel) * (LevelRateForProb / 100.0);
                up++;
            }
            else if (t.StatusLevel < t.VictimLevel)
            {
                factor = 1.0 - 0.01 * (t.VictimLevel - t.StatusLevel) * (LevelRateForProb / 100.0);
                down++;
            }
            else
            {
                factor = 1.0;
                equal++;
            }
            bool expected = t.Roll * 100.0 < basePercent * factor;
            if (t.Applied != expected)
            {
                wrong++;
            }
        }
        checks.Add((wrong == 0, name + ":有 " + wrong.ToString(CultureInfo.InvariantCulture) + " 个样本的结果与等级差修正后的几率不一致"));
        checks.Add((zeroApplied == 0, name + ":有 " + zeroApplied.ToString(CultureInfo.InvariantCulture) + " 个状态等级为 0 的样本挂上了(这样的槽对怪物不生效,一个也不该挂)"));
        checks.Add((up >= 1, name + ":没有\"状态等级高于怪物\"的样本"));
        bool canLower = trials.Any(t => t.VictimLevel >= 2);        // 一级的怪物没有"更低的状态等级"可取(0 级的槽对怪物不生效、不算更低),这时不要求降低方向的样本
        checks.Add((!canLower || down >= 1, name + ":没有\"状态等级低于怪物\"的样本"));
        checks.Add((equal >= 1, name + ":没有\"等级相等\"的样本"));
        checks.Add((zero >= 1, name + ":没有\"状态等级为 0\"的样本"));
        return checks;
    }

    /// <summary>一次持续取样:槽里写的毫秒数(0 或负数表示没写)与挂上之后量到的受控剩余毫秒。</summary>
    internal readonly record struct DurationTrial(int EntryMs, double MeasuredMs);

    /// <summary>持续:槽里写了正数就原样用(不折半);没写(0 或负数)取表里的默认毫秒数 <paramref name="tableDefaultMs"/>(已按怪物折半)。每个样本都要对,且两种情形各至少一个。</summary>
    internal static List<(bool Ok, string What)> CheckDuration(IReadOnlyList<DurationTrial> trials, double tableDefaultMs, string name)
    {
        var checks = new List<(bool, string)>();
        int wrong = 0;
        int written = 0;
        int missing = 0;
        foreach (DurationTrial t in trials)
        {
            double expected;
            if (t.EntryMs > 0)
            {
                expected = t.EntryMs;
                written++;
            }
            else
            {
                expected = tableDefaultMs;
                missing++;
            }
            if (Math.Abs(t.MeasuredMs - expected) > Epsilon)
            {
                wrong++;
            }
        }
        checks.Add((wrong == 0, name + ":有 " + wrong.ToString(CultureInfo.InvariantCulture) + " 个样本的持续毫秒数不对(写了就原样用、没写取表里默认并折半)"));
        checks.Add((written >= 1, name + ":没有\"槽里写了持续\"的样本"));
        checks.Add((missing >= 1, name + ":没有\"槽里没写持续\"的样本"));
        return checks;
    }

    /// <summary>叠加的一步:这一步槽里写的毫秒数、结果、挂上之后受控剩余毫秒与集合里同种状态的个数。</summary>
    internal readonly record struct StackStep(int DurationMs, ActiveStatusApply Result, double RemainingMs, int ActiveCount);

    /// <summary>
    /// 同种状态不叠加(中间不过时间):第一次挂上 → 新挂上;更久的 → 刷新(剩余变成新的);更短的与一样久的 → 保持(剩余不变);集合里同种恒只有一个。
    /// 序列里三种后续(更短、更久、一样)各至少一步。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckStacking(IReadOnlyList<StackStep> steps, string name)
    {
        var checks = new List<(bool, string)>();
        double current = 0.0;
        int wrongResult = 0;
        int wrongRemaining = 0;
        int wrongCount = 0;
        int shorter = 0;
        int longer = 0;
        int same = 0;
        for (int i = 0; i < steps.Count; i++)
        {
            StackStep s = steps[i];
            ActiveStatusApply expected;
            if (i == 0)
            {
                expected = ActiveStatusApply.Applied;
                current = s.DurationMs;
            }
            else if (s.DurationMs > current)
            {
                expected = ActiveStatusApply.Refreshed;
                current = s.DurationMs;
                longer++;
            }
            else
            {
                expected = ActiveStatusApply.Kept;
                if (s.DurationMs < current)
                {
                    shorter++;
                }
                else
                {
                    same++;
                }
            }
            if (s.Result != expected)
            {
                wrongResult++;
            }
            if (Math.Abs(s.RemainingMs - current) > Epsilon)
            {
                wrongRemaining++;
            }
            if (s.ActiveCount != 1)
            {
                wrongCount++;
            }
        }
        checks.Add((wrongResult == 0, name + ":有 " + wrongResult.ToString(CultureInfo.InvariantCulture) + " 步的结果不对(新挂上 / 刷新 / 保持)"));
        checks.Add((wrongRemaining == 0, name + ":有 " + wrongRemaining.ToString(CultureInfo.InvariantCulture) + " 步之后的剩余毫秒不对(只取更久的那个)"));
        checks.Add((wrongCount == 0, name + ":同种状态在集合里不止一个(" + wrongCount.ToString(CultureInfo.InvariantCulture) + " 步)"));
        checks.Add((shorter >= 1, name + ":序列里没有\"更短\"的一步"));
        checks.Add((longer >= 1, name + ":序列里没有\"更久\"的一步"));
        checks.Add((same >= 1, name + ":序列里没有\"一样久\"的一步"));
        return checks;
    }

    /// <summary>两种不同状态先后挂上:先挂的种类与毫秒数、后挂的种类与毫秒数、集合里的个数、报告的"让怪物失去控制的状态"种类。</summary>
    internal readonly record struct KindPair(ActiveStatusKind First, int FirstMs, ActiveStatusKind Second, int SecondMs, int ActiveCount, ActiveStatusKind Reported);

    /// <summary>两种不同状态并存(集合里两个);报告剩得最久的那个,一样久取先挂上的。</summary>
    internal static List<(bool Ok, string What)> CheckKinds(IReadOnlyList<KindPair> pairs, string name)
    {
        var checks = new List<(bool, string)>();
        int wrongCount = 0;
        int wrongReported = 0;
        foreach (KindPair p in pairs)
        {
            if (p.ActiveCount != 2)
            {
                wrongCount++;
            }
            ActiveStatusKind expected = p.SecondMs > p.FirstMs ? p.Second : p.First;
            if (p.Reported != expected)
            {
                wrongReported++;
            }
        }
        checks.Add((pairs.Count >= 3, name + ":样本不足(先挂的更久、后挂的更久、一样久各一个)"));
        checks.Add((wrongCount == 0, name + ":有 " + wrongCount.ToString(CultureInfo.InvariantCulture) + " 对没有并存(集合里应有两个)"));
        checks.Add((wrongReported == 0, name + ":有 " + wrongReported.ToString(CultureInfo.InvariantCulture) + " 对报告的种类不是\"剩得最久的、一样久取先挂上的\""));
        return checks;
    }

    /// <summary>一次受击:怪物身上挂着的状态种类、这一击是否带火属性、受击之后怪物是否仍受控。</summary>
    internal readonly record struct ShatterTrial(ActiveStatusKind Kind, bool Fire, bool LockedAfter);

    /// <summary>带火属性的一击只打碎冰冻;眩晕不被任何命中解除;不带火的命中不解除冰冻。四种组合每种至少一个样本。</summary>
    internal static List<(bool Ok, string What)> CheckShatter(IReadOnlyList<ShatterTrial> trials, string name)
    {
        var checks = new List<(bool, string)>();
        int wrong = 0;
        foreach (ShatterTrial t in trials)
        {
            bool expectedLocked = !(t.Kind == ActiveStatusKind.Freeze && t.Fire);
            if (t.LockedAfter != expectedLocked)
            {
                wrong++;
            }
        }
        checks.Add((wrong == 0, name + ":有 " + wrong.ToString(CultureInfo.InvariantCulture) + " 个样本的受击结果不对(只有带火的一击打碎冰冻)"));
        foreach (ActiveStatusKind kind in new[] { ActiveStatusKind.Freeze, ActiveStatusKind.Stun })
        {
            foreach (bool fire in new[] { false, true })
            {
                checks.Add((trials.Any(t => t.Kind == kind && t.Fire == fire), name + ":缺\"" + (kind == ActiveStatusKind.Freeze ? "冰冻" : "眩晕") + (fire ? "吃带火的一击" : "吃普通一击") + "\"的样本"));
            }
        }
        return checks;
    }

    // ------------------------------------------------------------------ 记录与判据:行为

    /// <summary>一个怪物此刻的可观察状态(受控与剩余另记)。</summary>
    internal readonly record struct MonsterSample(double X, double Y, double Z, MonsterPhase Phase, double PhaseMs, double AiClockMs, int AttackIndex, int Frame, string Anim,
        bool Locked, double RemainingMs);

    /// <summary>两次采样的"自己的进度"字段全部相同(位置、阶段与阶段计时、AI 时钟、出招序号、动画帧与路径);受控与剩余不比。</summary>
    internal static bool SameProgress(MonsterSample a, MonsterSample b)
    {
        return a.X == b.X && a.Y == b.Y && a.Z == b.Z && a.Phase == b.Phase && a.PhaseMs == b.PhaseMs && a.AiClockMs == b.AiClockMs
            && a.AttackIndex == b.AttackIndex && a.Frame == b.Frame && a.Anim == b.Anim;
    }

    /// <summary>
    /// 受控的怪物逐步采样(<paramref name="s"/>[0] 是挂上状态的那一刻,[k] 是之后第 k 步结束时;受控毫秒数 = <paramref name="controlSteps"/> × <see cref="StepMs"/>):
    /// 前 controlSteps 步里每一步怪物的进度字段都与挂上那一刻相同;这些步结束时(k &lt; controlSteps)仍受控、到期那一步(k = controlSteps)结束时不再受控;
    /// 到期之后的第一步怪物自己的时钟又走了(受控不会多持续一步)。
    /// 只对挂上那一刻怪物<b>不在出招</b>的采样成立(MS-1-F2 R4):出招途中被控住的怪物在受控的第一步里被打断、阶段从出招换成站立,进度字段当然变了——那一类采样由
    /// <see cref="CheckAttackInterrupt"/> 判;采样器(<see cref="RunTwin"/> 的 notAttacking)保证喂进来的采样挂状态时不在出招,所以这里的判据一条没松。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckControlled(IReadOnlyList<MonsterSample> s, int controlSteps, string name)
    {
        var checks = new List<(bool, string)>();
        bool enough = s.Count >= controlSteps + 2;
        checks.Add((enough, name + ":采样不足"));
        if (!enough)
        {
            return checks;
        }
        int broken = 0;
        for (int k = 1; k <= controlSteps; k++)
        {
            if (!SameProgress(s[k], s[0]))
            {
                broken++;
            }
        }
        int unlocked = 0;
        for (int k = 0; k < controlSteps; k++)
        {
            if (!s[k].Locked)
            {
                unlocked++;
            }
        }
        checks.Add((broken == 0, name + ":受控的 " + controlSteps.ToString(CultureInfo.InvariantCulture) + " 步里有 " + broken.ToString(CultureInfo.InvariantCulture)
            + " 步怪物的位置、阶段、阶段计时、AI 时钟、动画帧或出招序号变了(受控期间一个也不该变)"));
        checks.Add((unlocked == 0, name + ":到期之前有 " + unlocked.ToString(CultureInfo.InvariantCulture) + " 步结束时怪物不处于受控"));
        checks.Add((!s[controlSteps].Locked, name + ":到期那一步结束时怪物仍处于受控"));
        checks.Add((!SameProgress(s[controlSteps + 1], s[controlSteps]), name + ":到期之后的第一步怪物自己的时钟没有走(受控多持续了一步)"));
        return checks;
    }

    /// <summary>
    /// 受控孪生与自由孪生的时移比对(远处的怪,主角始终不动,两边只差怪物受控):受控孪生在受控结束之后的第 k 步(下标 controlSteps + k)与自由孪生挂上状态之后的第 k 步(下标 k)
    /// 的进度字段逐步相同(k 从 0 到 afterSteps)——到期恢复在到期那一步、进度一点不丢;自由孪生从不受控,并且这段时间里确实走了(否则比对没有意义)。
    /// 同 <see cref="CheckControlled"/>:只对挂上那一刻怪物不在出招的采样成立(远处的怪主角够不着、不会出招;出招途中被控的由 <see cref="CheckAttackInterrupt"/> 判)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckTimeShift(IReadOnlyList<MonsterSample> controlled, IReadOnlyList<MonsterSample> free, int controlSteps, int afterSteps, string name)
    {
        var checks = new List<(bool, string)>();
        bool enough = controlled.Count >= controlSteps + afterSteps + 1 && free.Count >= controlSteps + 1;
        checks.Add((enough, name + ":采样不足"));
        if (!enough)
        {
            return checks;
        }
        int differ = 0;
        for (int k = 0; k <= afterSteps && k < free.Count; k++)
        {
            if (!SameProgress(controlled[controlSteps + k], free[k]))
            {
                differ++;
            }
        }
        checks.Add((differ == 0, name + ":受控孪生与自由孪生错开受控步数之后有 " + differ.ToString(CultureInfo.InvariantCulture) + " 步不相同(恢复的时刻不对或进度丢了)"));
        checks.Add((!free.Any(f => f.Locked), name + ":自由孪生不该受控"));
        checks.Add((!SameProgress(free[0], free[controlSteps]), name + ":自由孪生在这段时间里没有走,比对没有意义"));
        return checks;
    }

    /// <summary>
    /// 旁观的怪物(同一个会话里另一只没被挂状态的怪)与自由孪生里同一只逐步相同(它不受任何影响),并且这段时间里它确实走了。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckBystander(IReadOnlyList<MonsterSample> bystander, IReadOnlyList<MonsterSample> reference, string name)
    {
        var checks = new List<(bool, string)>();
        bool enough = bystander.Count == reference.Count && bystander.Count >= 2;
        checks.Add((enough, name + ":采样不足或两边步数不同"));
        if (!enough)
        {
            return checks;
        }
        int differ = 0;
        for (int k = 0; k < bystander.Count; k++)
        {
            if (!SameProgress(bystander[k], reference[k]))
            {
                differ++;
            }
        }
        checks.Add((differ == 0, name + ":旁观的怪物有 " + differ.ToString(CultureInfo.InvariantCulture) + " 步与自由孪生不同(别的怪物受控不该影响它)"));
        checks.Add((bystander.All(b => !b.Locked), name + ":旁观的怪物不该受控"));
        checks.Add((!SameProgress(reference[0], reference[reference.Count - 1]), name + ":旁观的怪物在这段时间里没有走,比对没有意义"));
        return checks;
    }

    /// <summary>
    /// 出招途中被挂上受控状态的观察(MS-1-F2 R4):<paramref name="Held"/> 是被挂上状态的那只怪([0] 是挂上那一刻,怪物在出招;[k] 是之后第 k 步结束时),
    /// <paramref name="HeldSwings"/> 是与它逐项同步的出招次数(<see cref="MonsterActor.SwingNumber"/>:每进一次出招阶段加 1);
    /// 对照:另一个同种子会话里同一时刻挂一个"没挂上"的槽(几率 0,施加结果 <paramref name="MissResult"/>),<paramref name="Missed"/> 与 <paramref name="MissedSwings"/> 是它的逐步采样。
    /// </summary>
    internal sealed record InterruptObs(IReadOnlyList<MonsterSample> Held, IReadOnlyList<long> HeldSwings, IReadOnlyList<MonsterSample> Missed, IReadOnlyList<long> MissedSwings,
        ActiveStatusApply MissResult);

    /// <summary>
    /// 出招途中被控住的怪物这一招被打断(MS-1-F2 R4,N-14 静态读码:被控的攻击者被打断):
    /// 受控的第一步结束时阶段已回到站立(出招不接着放),出招次数不变(打断不是出完一招、也不是新的一招);之后到期之前每一步怪物的进度字段与出招次数一个也不变;
    /// 到期那一步结束时不再受控、之后第一步怪物自己的时钟又走了;到期之后怪物不接着播被打断的那一招(出招阶段而出招次数没变),新的一招(出招次数加 1)从阶段计时 0 起;
    /// 对照:同一时刻挂一个没挂上的槽,怪物接着出招(阶段仍是出招、出招次数不变、阶段计时往前走)——打断来自"真的挂上了受控",不来自采样本身。
    /// 每一项的两侧都有失败样例(接着出招 / 变成别的阶段、出招次数加 1 / 减 1、定住期间动了、到期后接着播同一招、新一招不从头起、对照槽挂上了 / 对照里怪物被打断了)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckAttackInterrupt(InterruptObs o, int controlSteps, string name)
    {
        var checks = new List<(bool, string)>();
        bool enough = controlSteps >= 1 && o.Held.Count >= controlSteps + 2 && o.HeldSwings.Count == o.Held.Count && o.Missed.Count >= 2 && o.MissedSwings.Count == o.Missed.Count;
        checks.Add((enough, name + ":采样不足,或出招次数与逐步采样的个数对不上"));
        if (!enough)
        {
            return checks;
        }
        IReadOnlyList<MonsterSample> s = o.Held;
        IReadOnlyList<long> swings = o.HeldSwings;
        checks.Add((s[0].Phase == MonsterPhase.Attack, name + ":取样前提不成立(挂上状态的那一刻怪物应在出招)"));
        checks.Add((s[1].Phase == MonsterPhase.Wait, name + ":受控的第一步结束时怪物应已被打断、回到站立(出招不该接着放)"));
        checks.Add((swings[1] == swings[0], name + ":打断不是出完一招也不是新的一招,出招次数不该变"));
        int moved = 0;
        for (int k = 2; k <= controlSteps; k++)
        {
            if (!SameProgress(s[k], s[1]) || swings[k] != swings[1])
            {
                moved++;
            }
        }
        checks.Add((moved == 0, name + ":被打断之后受控的 " + (controlSteps - 1).ToString(CultureInfo.InvariantCulture) + " 步里有 " + moved.ToString(CultureInfo.InvariantCulture)
            + " 步怪物的进度或出招次数变了(受控期间一个也不该变)"));
        int unlocked = 0;
        for (int k = 0; k < controlSteps; k++)
        {
            if (!s[k].Locked)
            {
                unlocked++;
            }
        }
        checks.Add((unlocked == 0, name + ":到期之前有 " + unlocked.ToString(CultureInfo.InvariantCulture) + " 步结束时怪物不处于受控"));
        checks.Add((!s[controlSteps].Locked, name + ":到期那一步结束时怪物仍处于受控"));
        checks.Add((!SameProgress(s[controlSteps + 1], s[controlSteps]), name + ":到期之后的第一步怪物自己的时钟没有走(受控多持续了一步)"));
        int resumed = 0;
        int lateStart = 0;
        for (int k = controlSteps + 1; k < s.Count; k++)
        {
            if (s[k].Phase == MonsterPhase.Attack && swings[k] == swings[0])
            {
                resumed++;
            }
            if (swings[k] > swings[k - 1] && s[k].PhaseMs > StepMs)
            {
                lateStart++;
            }
        }
        checks.Add((resumed == 0, name + ":到期之后有 " + resumed.ToString(CultureInfo.InvariantCulture) + " 步怪物仍在放被打断的那一招(应在站立里重新决定,不接着播)"));
        checks.Add((lateStart == 0, name + ":到期之后新的一招没有从阶段计时 0 起(有 " + lateStart.ToString(CultureInfo.InvariantCulture) + " 次)"));
        checks.Add((o.MissResult == ActiveStatusApply.Missed, name + ":对照的槽(几率 0)应没有挂上"));
        checks.Add((o.Missed[0].Phase == MonsterPhase.Attack, name + ":对照的取样前提不成立(挂对照槽的那一刻怪物应在出招)"));
        checks.Add((o.Missed[1].Phase == MonsterPhase.Attack && o.MissedSwings[1] == o.MissedSwings[0], name + ":没挂上的槽不该打断出招(阶段应仍是出招、出招次数不变)"));
        checks.Add((o.Missed[1].PhaseMs > o.Missed[0].PhaseMs, name + ":没挂上的槽之后怪物应接着出招(阶段计时往前走)"));
        checks.Add((!o.Missed[1].Locked, name + ":没挂上的槽之后怪物不该处于受控"));
        return checks;
    }

    /// <summary>受控期间的两次受击:受击前血量、受击后血量、受击后是否仍受控;一次致命击:返回值是不是"打死了"、之后怪物是否活着、是否受控、集合里状态个数。</summary>
    internal readonly record struct HitObs(int HpBefore, int Damage, int HpAfter, bool LockedAfter, bool FirstKilled, bool SecondKilled, bool AliveAfterKill, bool LockedAfterKill,
        int ActiveAfterKill);

    /// <summary>受控的怪物仍然挨得到打:一次非致命击掉的血恰等于伤害、没打死、状态不解除;一次致命击打死、之后不再受控、集合清空。</summary>
    internal static List<(bool Ok, string What)> CheckHittable(HitObs o, string name)
    {
        return new List<(bool, string)>
        {
            (o.HpAfter == o.HpBefore - o.Damage, name + ":受控期间挨一击,血量应恰减去伤害"),
            (!o.FirstKilled, name + ":非致命的一击不该返回\"打死了\""),
            (o.LockedAfter, name + ":普通的一击不该解除受控"),
            (o.SecondKilled, name + ":致命的一击应返回\"打死了\""),
            (!o.AliveAfterKill, name + ":致命的一击之后怪物应已死亡"),
            (!o.LockedAfterKill, name + ":死亡的怪物不该算受控"),
            (o.ActiveAfterKill == 0, name + ":死亡之后状态集合应清空"),
        };
    }

    // ------------------------------------------------------------------ 记录与判据:载荷与默认路径、隔离

    /// <summary>一次载荷流程:放出了没有、打中几次、给怪物掷了几次骰、挂上过几次、怪物是否还活着。</summary>
    internal readonly record struct PayloadObs(int Hits, int Rolls, int Applied, bool Alive);

    /// <summary>
    /// 载荷流程:至少打中一次、怪物还活着(否则取不到可比的样本);<paramref name="expectPayload"/> 为真时掷过骰(至少一次、不多于命中数),挂上过的不多于掷过的;
    /// 为假(没有载荷的命中)时一次骰也没掷、也没挂上。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckPayloadFlow(PayloadObs o, bool expectPayload, string name)
    {
        var checks = new List<(bool, string)>
        {
            (o.Hits >= 1, name + ":没有打中怪物"),
            (o.Alive, name + ":怪物在第一次命中里就死了,取不到可比的样本"),
        };
        if (expectPayload)
        {
            checks.Add((o.Rolls >= 1, name + ":带载荷的命中没有给怪物掷过骰"));
            checks.Add((o.Rolls <= o.Hits, name + ":掷骰次数多于命中次数(每一击每个槽只掷一次)"));
            checks.Add((o.Applied <= o.Rolls, name + ":挂上的次数多于掷骰次数"));
        }
        else
        {
            checks.Add((o.Rolls == 0, name + ":没有载荷的命中不该掷骰(掷了 " + o.Rolls.ToString(CultureInfo.InvariantCulture) + " 次)"));
            checks.Add((o.Applied == 0, name + ":没有载荷的命中不该挂上状态"));
        }
        return checks;
    }

    /// <summary>
    /// 致命一击:取样怪被第一击打死(本机数据里怪物血少、技能伤害大时常见,取不到"打中且还活着"的样本):打中了、怪物死了,
    /// 这一击不该再对死怪掷骰、也不该挂上状态(状态只对活着的怪生效)。取不到活样本时用它代替 <see cref="CheckPayloadFlow"/>;正面的载荷流程由合成世界的测试守。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckLethalHit(PayloadObs o, string name)
    {
        return new List<(bool, string)>
        {
            (o.Hits >= 1, name + ":没有打中怪物"),
            (!o.Alive, name + ":这一击没有打死怪物,不该走致命一击的判据"),
            (o.Rolls == 0, name + ":打死怪物的那一击不该再掷骰(掷了 " + o.Rolls.ToString(CultureInfo.InvariantCulture) + " 次)"),
            (o.Applied == 0, name + ":打死怪物的那一击不该挂上状态"),
        };
    }

    /// <summary>
    /// 技能槽里的载荷(学会之后、放出之前直接读槽):每个阶段命中信息带的怪物载荷 <paramref name="stages"/>。至少一个阶段带了载荷;
    /// 载荷里的槽都是 <paramref name="kind"/>、几率为正、持续为正;带了载荷的阶段带的是同一份。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckSlotPayload(IReadOnlyList<IReadOnlyList<ActiveStatusEntry>> stages, ActiveStatusKind kind, string name)
    {
        List<IReadOnlyList<ActiveStatusEntry>> carrying = stages.Where(st => st.Count > 0).ToList();
        List<ActiveStatusEntry> all = carrying.SelectMany(st => st).ToList();
        return new List<(bool, string)>
        {
            (carrying.Count >= 1, name + ":放出来的技能没有任何一个阶段带怪物载荷"),
            (all.All(e => e.Kind == kind), name + ":载荷里有种类不对的槽"),
            (all.All(e => e.Probability > 0f), name + ":载荷里有几率不为正的槽"),
            (all.All(e => e.Duration > 0), name + ":载荷里有持续不为正的槽"),
            (carrying.Count == 0 || carrying.All(st => SameEntries(st, carrying[0])), name + ":带了载荷的各阶段带的不是同一份"),
        };
    }

    private static bool SameEntries(IReadOnlyList<ActiveStatusEntry> a, IReadOnlyList<ActiveStatusEntry> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i].Kind != b[i].Kind || a[i].Probability != b[i].Probability || a[i].Level != b[i].Level || a[i].Duration != b[i].Duration)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>默认路径:一整段普通攻击里打中了几次、给怪物掷骰几次、有没有建过状态集,以及装状态表与不装状态表两份整段逐步指纹。</summary>
    internal readonly record struct DefaultObs(int Hits, int Rolls, bool StatusCreated, string DigestOn, string DigestOff);

    /// <summary>不带载荷的命中不抽随机数、不建状态集,装不装状态表整段逐步指纹逐位相同;样本里确实打中过。</summary>
    internal static List<(bool Ok, string What)> CheckDefaultPath(DefaultObs o, string name)
    {
        return new List<(bool, string)>
        {
            (o.Hits >= 1, name + ":这一段没有打中怪物,比对没有意义"),
            (o.Rolls == 0, name + ":没有载荷的命中掷了 " + o.Rolls.ToString(CultureInfo.InvariantCulture) + " 次骰"),
            (!o.StatusCreated, name + ":没有载荷的命中建了状态集"),
            (o.DigestOn == o.DigestOff, name + ":装不装状态表,整段逐步指纹不同(默认路径被改了)"),
        };
    }

    /// <summary>两只怪物都被挂上长时间的状态后打死其中一只:死者此刻是否活着、是否受控、集合里状态个数;另一只此刻是否受控、剩余毫秒与预期剩余毫秒。</summary>
    internal readonly record struct DeathObs(bool DeadAlive, bool DeadLocked, int DeadActive, bool OtherLocked, double OtherRemainingMs, double ExpectedOtherRemainingMs);

    /// <summary>死亡清空自己、不波及别的怪物(别的怪物仍受控、剩余毫秒不变)。</summary>
    internal static List<(bool Ok, string What)> CheckDeath(DeathObs o, string name)
    {
        return new List<(bool, string)>
        {
            (!o.DeadAlive, name + ":样本里被打的怪物应已死亡"),
            (!o.DeadLocked, name + ":死亡的怪物不该算受控"),
            (o.DeadActive == 0, name + ":死亡的怪物的状态集合应清空"),
            (o.OtherLocked, name + ":别的怪物不该因此解除受控"),
            (Math.Abs(o.OtherRemainingMs - o.ExpectedOtherRemainingMs) <= Epsilon, name + ":别的怪物的受控剩余时间被改动了"),
        };
    }

    /// <summary>清空会话里怪物状态之后:两只怪物是否仍受控、各自集合里状态个数、它们是否仍活着。</summary>
    internal readonly record struct ClearObs(bool FirstLocked, bool SecondLocked, int FirstActive, int SecondActive, bool FirstAlive, bool SecondAlive);

    /// <summary>清空怪物状态(换房间时宿主调):所有怪物都不再受控、集合清空,怪物本身不受影响(仍活着)。</summary>
    internal static List<(bool Ok, string What)> CheckClear(ClearObs o, string name)
    {
        return new List<(bool, string)>
        {
            (!o.FirstLocked && !o.SecondLocked, name + ":清空之后仍有怪物受控"),
            (o.FirstActive == 0 && o.SecondActive == 0, name + ":清空之后状态集合没有清空"),
            (o.FirstAlive && o.SecondAlive, name + ":清空状态不该影响怪物的死活"),
        };
    }

    // ------------------------------------------------------------------ 命令入口(读本机数据)

    /// <summary>命令末尾那一行:"未接线项 N 个(类别词……)"(命令总是打它,没核对到任何职业时 N 为 0)。</summary>
    internal static string UnwiredLine(int count, IEnumerable<UnwiredCategory> categories)
    {
        return "未接线项 " + count.ToString(CultureInfo.InvariantCulture) + " 个(" + string.Join("、", categories.Distinct().OrderBy(c => c)) + "):已落表、还没有消费者的数据位,只计数不取数";
    }

    /// <summary>命令末尾的另一行:"占位项 N 个(<see cref="Placeholders"/> 的清单……)"。</summary>
    internal static string PlaceholderLine()
    {
        return "占位项 " + Placeholders.Length.ToString(CultureInfo.InvariantCulture) + " 个(" + string.Join("、", Placeholders) + "……):读不到原版规则、先按推断写的地方,读到后只改一处";
    }

    /// <summary>某个职业登记的、仍没有消费者的数据位(S05 持有物规格的列表与静态位、S33 配方的登记项里不属于六个接线类别词的那些)。</summary>
    internal static List<UnwiredCategory> UnwiredOf(IEnumerable<JobThrowEntry> throws, IEnumerable<JobRecipeEntry> recipes, int job)
    {
        var list = new List<UnwiredCategory>();
        foreach (JobThrowEntry e in throws)
        {
            if (e.Job == job && e.Recipe.Label == FreezeLabel && e.Recipe.Holding != null)
            {
                list.AddRange(e.Recipe.Holding.List.Concat(e.Recipe.Holding.Unwired).Where(c => !MonsterStatusRules.IsWired(c.Category)).Select(c => c.Category));
            }
        }
        foreach (JobRecipeEntry e in recipes)
        {
            if (e.Job == job && e.Label == StunLabel)
            {
                list.AddRange(e.Recipe.UnwiredColumns.Where(c => !MonsterStatusRules.IsWired(c.Category)).Select(c => c.Category));
            }
        }
        return list;
    }

    /// <summary>登记采样:两个枪手职业各自登记的 S05(持有物规格的列表)与 S33(配方的登记项);没登记的不出现在结果里(<see cref="CheckSources"/> 会数出缺的)。</summary>
    internal static List<PayloadSource> SampleSources(SkillRecipes recipes, IReadOnlyList<int> jobs)
    {
        var list = new List<PayloadSource>();
        foreach (int job in jobs)
        {
            foreach (JobThrowEntry e in recipes.AllJobThrows)
            {
                if (e.Job == job && e.Recipe.Label == FreezeLabel)
                {
                    list.Add(new PayloadSource(job, FreezeLabel, ActiveStatusKind.Freeze, e.Recipe.Holding?.List ?? Array.Empty<UnwiredColumn>()));
                }
            }
            foreach (JobRecipeEntry e in recipes.AllJobRecipes)
            {
                if (e.Job == job && e.Label == StunLabel)
                {
                    list.Add(new PayloadSource(job, StunLabel, ActiveStatusKind.Stun, e.Recipe.UnwiredColumns));
                }
            }
        }
        return list;
    }

    public static int Run(DnfLocation loc, Options opts)
    {
        if (opts.JobFilter >= 0 && !JobCombatProfile.IsGunner(opts.JobFilter))
        {
            throw new UserError("gunner-check 的 --only-job 只能是 2(枪手)或 5(女枪手)");
        }
        var watch = Stopwatch.StartNew();
        var tally = new GunnerShoot.Tally();

        // 1. 登记(两个职业都核对,不受 --only-job 影响;不读游戏数据)
        List<PayloadSource> sources = SampleSources(SkillRecipes.Default, Jobs);
        int before = tally.Failures;
        foreach ((bool ok, string what) in CheckSources(sources.Select(s => (s.Job, s.Label)).ToList(), Jobs))
        {
            tally.Check(ok, what);
        }
        foreach (PayloadSource src in sources)
        {
            foreach ((bool ok, string what) in CheckPayloadSource(src, "职业 " + src.Job + " " + src.Label))
            {
                tally.Check(ok, what);
            }
        }
        var wired = Enum.GetValues<UnwiredCategory>().Where(MonsterStatusRules.IsWired).ToList();
        foreach ((bool ok, string what) in CheckWiredSet(wired))
        {
            tally.Check(ok, what);
        }
        Console.WriteLine("登记:怪物载荷 " + sources.Count + " 条(" + Jobs.Length + " 个职业 × " + Families.Length + " 个技能),已接线的类别词 " + wired.Count + " 个,折叠核对:"
            + (tally.Failures == before ? "通过" : "有失败"));

        // 2. 本机数据:每个职业 × 每种枪
        using DnfAssets assets = DnfAssets.Open(loc.DnfDir);
        var data = new GameData(new PvfScriptSource(assets.Pvf));
        string? mapPath = null;
        int monsters = 0;
        try
        {
            mapPath = GunnerShoot.PickRoom(assets, opts.Dungeon, out monsters);
            tally.Check(mapPath != null, "副本的房间池里挑不出带怪的普通房间");
        }
        catch (DnfFormatException e)
        {
            tally.Check(false, "副本的房间池读不出(" + e.GetType().Name + ")");
        }
        GunInfoTable? table = null;
        try
        {
            table = data.GunInfo;
            tally.Check(table.Count > 0, "枪资料表读不到或没有行");
        }
        catch (DnfFormatException e)
        {
            tally.Check(false, "枪资料表读不出(" + e.GetType().Name + ")");
        }
        var unwired = new List<UnwiredCategory>();
        int unwiredCount = 0;
        if (mapPath != null && table != null && table.Count > 0)
        {
            RoomMonsterSpawn? sample = GunnerShoot.FirstMonster(assets, mapPath);
            tally.Check(sample != null, "房间的地图读不出可用的怪物");
            if (sample != null)
            {
                var catalog = new ItemCatalog(data);
                var gear = new List<ItemInfo>();
                foreach (int code in catalog.EquipmentCodes())
                {
                    ItemInfo? item = catalog.Get(code);
                    if (item != null && item.IsEquipment)
                    {
                        gear.Add(item);
                    }
                }
                List<RoomMonsterSpawn> kinds = FlowKindsOf(assets, mapPath, opts.Dungeon, sample.Value);
                Console.WriteLine("枪的种类 " + table.Count + " 种;装备总数 " + gear.Count + ";房间:怪物 " + monsters + " 只;载荷流程可换的怪物种类 " + kinds.Count + " 个;种子 "
                    + opts.Seed.ToString(CultureInfo.InvariantCulture) + ";主角固定取等级上限;状态表用本检查自己造的合成表");
                foreach (int job in SelectedJobs(opts.JobFilter))
                {
                    List<UnwiredCategory> left = UnwiredOf(SkillRecipes.Default.AllJobThrows, SkillRecipes.Default.AllJobRecipes, job);
                    unwiredCount += left.Count;
                    unwired.AddRange(left);
                    StatusJob(assets, data, table, gear, mapPath, kinds, job, opts, tally);
                }
            }
        }
        Console.WriteLine(UnwiredLine(unwiredCount, unwired));
        Console.WriteLine(PlaceholderLine());
        Console.WriteLine("核对 " + tally.Checks + " 项,失败 " + tally.Failures + " 项(用时 " + watch.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + " 秒)");
        Console.WriteLine(tally.Failures == 0 ? "全部通过" : "有 " + tally.Failures + " 项失败");
        return tally.Failures == 0 ? 0 : 1;
    }
}
