using System.Diagnostics;
using System.Globalization;
using Dnf.Data;
using Dnf.Game;
using Dnf.Game.Act;
using Dnf.Play;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Cli.Analysis;

/// <summary>
/// gunner-check attack:神枪手线 M5a(枪手主动技能第一批:S58 定点放对象、S33 与 S30 身体命中,以及开枪链里的"无条件取消")的本机数据核对,只读本机数据、不联网、不写文件。
/// 对两个枪手职业(2、5)× 枪资料表里的每种枪,走<b>真实的链路</b>(联网主角进度 → 职业档案会话 → 按键放技能 → 起手 → 对象 / 身体命中 → 命中结算;开枪链 → 取消门控 → 技能),
/// 对本批登记的每条技能做六类核对,每个比较位置两侧都有失败样例(M4W-F1 的教训:只拦一侧的判据会放过另一侧的同类错误):
/// <list type="number">
/// <item>登记:本批登记的集合恰等于预期集合(多一条与少一条都红)、每条带匿名号、职业作用域里没有越界项(不属于枪手系的职业与不带职业的查询都查不到枪手的配方)。</item>
/// <item>放出:放得出;耗蓝恰好一次(少扣、多扣各红;魔法值恰等于耗蓝能放、少一点放不出);冷却启动且起点等于登记值;冷却内再按返回冷却且不再耗蓝、不重置冷却;蓝不足返回魔法不足且不动冷却。</item>
/// <item>对象:放出的对象个数恰为期望(S58 为 1,S33 与 S30 为 0;0 个与 2 个都红);创建时刻落在"对象帧开头起"的一步窗口内(早、晚各红);
/// 横向偏移的符号随朝向、大小等于登记的前向像素(±1)、高度等于按职业的登记值(男女互换会红)。</item>
/// <item>命中:前方范围内的怪被打到且每个目标每次施放只打一次(0 次与 2 次以上各红);身后、范围之外的怪一次都不被打到(两个方向各一条)。</item>
/// <item>时长(S58 的保持规则):状态结束时刻 = 对象帧开头的墙钟毫秒 + 恢复值 × 1000 ÷ 收枪速度千分,差在一步之内(过短、过长各红)。</item>
/// <item>取消:开枪链的五步(挥击 1、连发、挥击 2、终结弹、换弹)每一步按成员技能键 → 技能开始、链作废、耗蓝一次、技能结束后攻击键从第 1 步重新起手;
/// 按非成员(限时增益 S21 与弹药制增益 S04)→ 挡住、蓝不变、链继续;成员被冷却或蓝量挡住 → 链继续。允许与拒绝两侧、五步每一步都覆盖。</item>
/// </list>
/// 神枪手线 M5b-1 在同一条命令里(不新增子命令)又加了 S30 前冲与 S31(借 S30 的表、部分实现)的八类核对,采样与判据在同一个静态类的第二个文件
/// <c>GunnerAttackCheck.M5b1.cs</c> 里(<see cref="CheckWorldM5b1"/>):登记补充(S31 的取消类别与"部分实现集合"恰为字面预期)、前冲(S30 顺按朝向一侧的方向键:起始帧前不动、
/// 朝向一侧单调前进到配方常量积分出的总位移后停住、一击只一次;不按、反按、只按上下都不动;换击重判;S31 从不位移)、借表(S31 的动画时长与伤害等于 S30 的;S30 槽缺失或 0 级时 S31 放不出、
/// 魔法与冷却不动)、出身(S31 带自己的号,其余缺省)、保持阶段与交接缝(命中后恰在最短保持毫秒到点时调一次、在场与否如实告知、接手与否决定技能结束与否、没命中与被打断都不调、S30 从不保持)、
/// 互斥(S30 与 S31 进行中、S31 保持中按任何技能键被挡,同键是冷却;腾空、受伤、倒地时不放宽)与回归(S58、S33、S30 的放出与命中不因 S31 学没学而变)。
/// 任何一项不满足退出码为 1。只输出个数、匿名号(S58 等)与"通过 / 失败"这类布尔词;不输出技能号、任何数值(伤害、帧时长、位置、冷却、蓝耗)、枪表整数或怪物编号。
/// 末尾三行:"未接线数据项 N 个(眩晕、击退、僵直……)"(已落表、还没有消费者的数据位的个数,<see cref="GunnerAttackRules.PlaceholderCount"/>)、
/// "占位行为 M 个(声音、特效、对象、保持阶段的怪物控制……)"(已知没做的行为的字面清单,<see cref="PlaceholderBehaviors"/>)与"部分实现 K 条(缺连射:S31)"
/// (<see cref="GunnerAttackRules.PartialSkillLabels"/> 的个数),让占位与半截都看得见。
/// 判据全是不依赖游戏数据的纯函数(<see cref="CheckRegistration"/>、<see cref="CheckCast"/>、<see cref="CheckRefusal"/>、<see cref="CheckObjects"/>、<see cref="CheckHits"/>、
/// <see cref="CheckDuration"/>、<see cref="CheckCancelAllowed"/>、<see cref="CheckCancelDenied"/>,以及第二个文件里的 <see cref="CheckLunge"/>、<see cref="CheckHoldTimeline"/> 等),
/// 测试用合成采样记录直接驱动;采样器只依赖"造会话"的委托(<see cref="AttackWorld"/>),所以同一套采样加判据也能在测试的合成世界里整条跑通(<see cref="CheckWorld"/>、<see cref="CheckWorldM5b1"/>)。
/// 期望值的来源:高度、前向像素、帧号、动作下标、前冲的速度与减速度、最短保持毫秒取自引擎常量(<see cref="GunnerAttackRules"/>,按职业独立推出,不回头读登记表自证),耗蓝与冷却取自技能槽(技能数据),
/// 对象帧的墙钟起点与恢复值取自动画与技能数据。S58 的保持公式里"恢复值 × 1000 ÷ 千分"、S30 前冲的总位移"速度² ÷ (2 × 减速度)"在这里独立算一遍,不调生产代码的同一个函数。
/// </summary>
internal static partial class GunnerAttackCheck
{
    /// <summary>探测时每步推进多少毫秒(与会话内部的切片同大)。</summary>
    internal const int StepMs = 10;

    /// <summary>每次探测开始前先站稳的步数。</summary>
    internal const int SettleSteps = 3;

    /// <summary>摆了怪物的命中探测先站稳多少步(让怪物过了出场阶段)。</summary>
    internal const int HitSettleSteps = 30;

    /// <summary>放一次技能(从按下技能键到技能动作与对象都结束)最多看多少步。</summary>
    internal const int CastCap = 800;

    /// <summary>开枪链走到指定步最多看多少步。</summary>
    internal const int ChainCap = 600;

    /// <summary>怪物离主角多远(像素)才算"范围之外":远到技能与子弹都够不着,放技能与开枪链期间它不动、也不挨打。</summary>
    internal const int FarDistance = 600;

    /// <summary>
    /// 要挨得住一击的怪(<see cref="AttackSessionRequest.Tough"/>)的生命上限加多少点:远大于主角任何一击能打出的数(占位伤害一击只有几百),
    /// 走怪物脚本里 [APPENDAGE] 改生命上限的同一条路(<see cref="MonsterActor.AddStatAppendage"/>),不依赖房间里是哪种怪、基础属性表怎么写。
    /// </summary>
    internal const int ToughHpBonus = 1_000_000_000;

    /// <summary>位置比较的容差(像素):对象的前向距离与高度都用整数像素,浮点往返最多差到这个量级。</summary>
    internal const int PositionTolerancePx = 1;

    /// <summary>冷却内再按的那一步,距第一次放出隔几步(技能还在放)。</summary>
    internal const int AgainDelaySteps = 3;

    /// <summary>
    /// 对象创建时刻的窗口宽度(毫秒):对象在"动画时钟到达对象帧开头"的那一步创建。动画时钟 = 状态计时 × 播放倍率,所以帧开头的墙钟时刻是实数(动画毫秒 ÷ 倍率,
    /// 不取整:取整会把帧开头压低不到 1 毫秒,正好卡在步边界上的几个倍率就会误报"晚了一步"——本机数据里就有这样的枪),创建时刻是不早于它的第一个步边界
    /// (<see cref="StepMs"/> 一步),落在 [帧开头, 帧开头 + 一步) 里。晚一步以上算晚;上沿含等号(<see cref="TimingEpsilonMs"/>):帧开头正好落在步边界上时,
    /// 浮点累加差一点点没到,会整整晚一步,这是浮点的、不是规则的差别。
    /// </summary>
    internal const int CreationWindowMs = StepMs;

    /// <summary>时刻比较的浮点容差(毫秒):远小于一步,只吸收浮点累加的舍入。</summary>
    internal const double TimingEpsilonMs = 1e-6;

    /// <summary>
    /// 状态结束时刻与公式的容差(毫秒):状态计时到达结束时刻的那一步离开技能动作,所以量到的结束时刻(步数 × <see cref="StepMs"/>)只会落在 [公式值, 公式值 + 一步) 里;
    /// 早于公式值是过短,晚到一步以上是过长。
    /// </summary>
    internal const int DurationWindowMs = StepMs;

    /// <summary>
    /// M5a 登记的三条主动技能(按匿名号)。别的检查命令(<c>gunner-check special</c>)借它当"其他技能键"用,所以神枪手线 M5b-1 加 S31 时这一张表<b>保持原样</b>
    /// (special 的输出与测试都不动);本命令自己的成员表是 <see cref="RegisteredLabels"/>。
    /// </summary>
    internal static readonly string[] MemberLabels = { "S58", "S33", "S30" };

    /// <summary>
    /// 本命令核对的全部登记项(预期集合,按匿名号;每个枪手职业登记同一份):M5a 的 <see cref="MemberLabels"/> 加上 M5b-1 的 S31(借 S30 的表、部分实现)。
    /// 登记、放出、对象、命中、取消各组都按这一张表走;字面集合在测试里钉死。
    /// </summary>
    internal static readonly string[] RegisteredLabels = { "S58", "S33", "S30", "S31" };

    /// <summary>开枪链里要被挡住的非成员:M4 的限时增益 S21 与弹药制增益 S04 各一条。</summary>
    internal static readonly string[] OutsiderLabels = { "S21", "S04" };

    /// <summary>命中探测里怪物摆在主角前方的候选距离(像素,从近到远);够得着的取最远的一个再拿去摆身后。</summary>
    internal static readonly int[] DefaultHitGaps = { 40, 80, 120, 170, 230, 300, 380 };

    /// <summary>开枪链的五步(<see cref="GroundShotStep"/> 去掉 None)。</summary>
    internal static readonly GroundShotStep[] ChainSteps =
    {
        GroundShotStep.Swing1, GroundShotStep.Burst, GroundShotStep.Swing2, GroundShotStep.Finisher, GroundShotStep.Reload,
    };

    /// <summary>这条技能放出的对象个数期望:S58 一个,别的主动技能(身体命中)不放对象。</summary>
    internal static int ExpectedObjects(string label) => label == "S58" ? 1 : 0;

    /// <summary>这条技能有没有"从某一帧起算的保持"规则(时长核对只对它做)。</summary>
    internal static bool HasHoldRule(string label) => label == "S58";

    /// <summary>S58 放的对象离地高度的期望:按职业独立推出(女枪手一个、男枪手一个),不经过生产代码里按性别取值的那个函数,所以男女对调会被抓到。</summary>
    internal static int ExpectedHeight(int job) => job == JobCombatProfile.FemaleGunnerJob ? GunnerAttackRules.S58HeightFemale : GunnerAttackRules.S58HeightMale;

    // ------------------------------------------------------------------ 采样记录(纯数据,测试直接构造)

    /// <summary>登记表里的一条:职业与匿名号。</summary>
    internal readonly record struct RegisteredEntry(int Job, string Label);

    /// <summary>
    /// 作用域探测:本批每条配方被"不属于枪手系的职业"或"不带职业的查询"查到的次数、被它自己的职业查不到(或查到别的对象)的次数、
    /// 首职业的查询与不带职业的查询结果不一致的次数。
    /// </summary>
    internal readonly record struct ScopeProbe(int LeakedToOtherJobs, int LookupMisses, int BaseDiffers);

    /// <summary>一次放出的观察:按键那一步的结果与状态、耗蓝、冷却起点;<paramref name="MpAtEnd"/> 是技能动作结束时的魔法值(只升不降,恢复可以让它变大)。</summary>
    internal readonly record struct CastObs(SkillCastResult Result, bool InSkill, int MpBefore, int MpAfterCast, int MpAtEnd, int Cost, double CooldownAfterCast, int CooldownMs);

    /// <summary>
    /// 一次"被挡住"的观察:按键那一步的结果、此后主角是否在技能动作里、魔法值与冷却的前后值,以及这一步之间过去的毫秒数
    /// (冷却一直在走,被挡住不该动它:前后之差应当等于过去的毫秒数)。
    /// </summary>
    internal readonly record struct RefusalObs(SkillCastResult Result, bool InSkill, int MpBefore, int MpAfter, double CooldownBefore, double CooldownAfter, int ElapsedMs);

    /// <summary>
    /// 对象观察:放出的对象个数、放出那一步读不读得到它;创建时刻(状态计时,毫秒);主角与对象在创建那一步的位置与对象朝向。
    /// </summary>
    internal readonly record struct ObjectObs(int Spawned, bool Seen, int CreateMs, double HeroX, double HeroZ, double ObjX, double ObjZ, bool FacingLeft);

    /// <summary>命中观察:前方各候选距离上的命中数、身后(在够得着的最远距离上)的命中数、范围之外的命中数;每个元素是一次施放里单个怪物被打的次数。</summary>
    internal readonly record struct HitObs(IReadOnlyList<int> Front, IReadOnlyList<int> Behind, IReadOnlyList<int> Far);

    /// <summary>时长观察:量到的状态结束时刻(步数 × 一步毫秒)与公式算出的期望(毫秒)。</summary>
    internal readonly record struct DurationObs(int MeasuredMs, long ExpectedMs);

    /// <summary>
    /// 开枪链里按键的观察:按键那一步的"被挡住 / 放出"记录,按键前后链所在的步,按键后链还在不在,技能结束后攻击键仍按着、再过一步链所在的步
    /// (没有走到那一步的样本填 <see cref="GroundShotStep.None"/>)。
    /// </summary>
    internal readonly record struct CancelObs(RefusalObs Press, GroundShotStep Step, GroundShotStep StepAfter, bool ChainActive, GroundShotStep RestartStep);

    // ------------------------------------------------------------------ 纯判据(不依赖游戏数据)

    /// <summary>
    /// 登记核对:每个枪手职业里本批的每个匿名号恰有一条(少一条、重复各红),没有本批以外的项(多一条红);没有登记在枪手系之外的职业下的项;每条都带匿名号;
    /// 作用域探测里三个计数都为 0。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckRegistration(IReadOnlyList<RegisteredEntry> entries, IReadOnlyList<int> jobs, IReadOnlyList<string> expected, ScopeProbe probe)
    {
        var checks = new List<(bool Ok, string What)>();
        foreach (int job in jobs)
        {
            List<string> mine = entries.Where(e => e.Job == job).Select(e => e.Label).ToList();
            foreach (string label in expected)
            {
                int n = mine.Count(l => l == label);
                checks.Add((n >= 1, "职业 " + job + " 的登记里少了 " + label));
                checks.Add((n <= 1, "职业 " + job + " 的登记里 " + label + " 重复了"));
            }
            int extra = mine.Count(l => !expected.Contains(l));
            checks.Add((extra == 0, "职业 " + job + " 的登记里多了 " + extra.ToString(CultureInfo.InvariantCulture) + " 条本批预期之外的项"));
        }
        int outside = entries.Count(e => !jobs.Contains(e.Job));
        checks.Add((outside == 0, "登记在枪手系之外的职业下的项有 " + outside.ToString(CultureInfo.InvariantCulture) + " 条"));
        int unlabeled = entries.Count(e => string.IsNullOrEmpty(e.Label));
        checks.Add((unlabeled == 0, "有 " + unlabeled.ToString(CultureInfo.InvariantCulture) + " 条登记没有匿名号"));
        checks.Add((probe.LeakedToOtherJobs == 0, "枪手系的配方被别的职业或不带职业的查询查到了 " + probe.LeakedToOtherJobs.ToString(CultureInfo.InvariantCulture) + " 次"));
        checks.Add((probe.LookupMisses == 0, "枪手系的配方被自己的职业查不到 " + probe.LookupMisses.ToString(CultureInfo.InvariantCulture) + " 次"));
        checks.Add((probe.BaseDiffers == 0, "首职业的查询与不带职业的查询结果不一致 " + probe.BaseDiffers.ToString(CultureInfo.InvariantCulture) + " 次"));
        return checks;
    }

    /// <summary>
    /// 放出核对:放出来、进了技能动作;耗蓝恰好一次(扣少、扣多各红),放出之后魔法值不再往下掉;冷却启动、起点不高于登记值、也不比登记值低一步以上。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckCast(CastObs c, string name)
    {
        int spent = c.MpBefore - c.MpAfterCast;
        return new List<(bool Ok, string What)>
        {
            (c.Result == SkillCastResult.Cast, name + " 放不出来(结果是 " + c.Result + ")"),
            (c.InSkill, name + " 放出之后主角没有进技能动作"),
            (spent >= c.Cost, name + " 耗蓝扣少了(没扣够登记的一次)"),
            (spent <= c.Cost, name + " 耗蓝扣多了(超过登记的一次)"),
            (c.MpAtEnd >= c.MpAfterCast, name + " 放出之后魔法值还在往下掉(耗蓝不止一次)"),
            (c.CooldownAfterCast > 0 || c.CooldownMs <= 0, name + " 冷却没有启动"),
            (c.CooldownAfterCast <= c.CooldownMs, name + " 冷却的起点比登记的冷却还长"),
            (c.CooldownAfterCast >= c.CooldownMs - StepMs, name + " 冷却的起点比登记的冷却短了一步以上"),
        };
    }

    /// <summary>
    /// 被挡住的核对(冷却内再按、魔法不足、链里按非成员或被挡住的成员):结果是期望的那一种;<paramref name="mustBeOutOfSkill"/> 为真时主角没进技能动作;不扣魔法值(恢复可以让它变大);
    /// 冷却没被动过(前后之差等于过去的毫秒数,容差一步:重置、清零、新启动都红)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckRefusal(RefusalObs r, SkillCastResult expected, bool mustBeOutOfSkill, string name)
    {
        return new List<(bool Ok, string What)>
        {
            (r.Result == expected, name + " 被挡住时的结果不是 " + expected + "(是 " + r.Result + ")"),
            (!mustBeOutOfSkill || !r.InSkill, name + " 被挡住了主角却进了技能动作"),
            (r.MpAfter >= r.MpBefore, name + " 被挡住了还扣了魔法值"),
            (Math.Abs((r.CooldownBefore - r.CooldownAfter) - r.ElapsedMs) <= StepMs, name + " 被挡住时冷却被动过(重置、清零或新启动)"),
        };
    }

    /// <summary>
    /// 对象核对:个数恰为期望(多、少各红);期望大于 0 时:放出那一步读得到;创建时刻不早于对象帧开头的墙钟时刻(实数毫秒,见 <see cref="CreationWindowMs"/>)、
    /// 也不晚于它加一步;横向偏移的符号随朝向、大小等于登记的前向像素(±<see cref="PositionTolerancePx"/>);高度等于按职业的登记值(同一容差)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckObjects(ObjectObs o, int expectedCount, double frameStartMs, int forwardPx, int heightPx, string name)
    {
        var checks = new List<(bool Ok, string What)>
        {
            (o.Spawned >= expectedCount, name + " 放出的对象个数比期望少"),
            (o.Spawned <= expectedCount, name + " 放出的对象个数比期望多"),
        };
        if (expectedCount > 0)
        {
            checks.Add((o.Seen, name + " 放出的对象在放出那一步读不到"));
            if (o.Seen)
            {
                double dx = o.ObjX - o.HeroX;
                double dz = o.ObjZ - o.HeroZ;
                checks.Add((o.CreateMs >= frameStartMs - TimingEpsilonMs, name + " 对象放早了(早于对象帧开头)"));
                checks.Add((o.CreateMs - frameStartMs <= CreationWindowMs + TimingEpsilonMs, name + " 对象放晚了(晚于对象帧开头起的一步窗口)"));
                checks.Add((Math.Sign(dx) == (o.FacingLeft ? -1 : 1), name + " 对象的横向偏移没有随朝向"));
                checks.Add((Math.Abs(Math.Abs(dx) - forwardPx) <= PositionTolerancePx, name + " 对象的前向距离不等于登记的前向像素"));
                checks.Add((Math.Abs(dz - heightPx) <= PositionTolerancePx, name + " 对象的高度不等于按职业的登记值"));
            }
        }
        return checks;
    }

    /// <summary>
    /// 命中核对:有前方样本;前方够得着的怪被打到(次数 &gt; 0)且没有哪个被同一次施放打两次以上;身后与范围之外各有样本且一次都没被打到。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckHits(HitObs h, string name)
    {
        bool found = h.Front.Any(n => n >= 1);
        int most = h.Front.Count == 0 ? 0 : h.Front.Max();
        return new List<(bool Ok, string What)>
        {
            (h.Front.Count > 0 && h.Behind.Count > 0 && h.Far.Count > 0, name + " 的前方、身后或范围之外的样本没有摆出来"),
            (found, name + " 前方范围内的怪一次都没被打到"),
            (most <= 1, name + " 前方的怪被同一次施放打了两次以上(应每个目标只打一次)"),
            (h.Behind.Sum() == 0, name + " 身后的怪被打到了"),
            (h.Far.Sum() == 0, name + " 范围之外的怪被打到了"),
        };
    }

    /// <summary>时长核对:量到的状态结束时刻不早于公式值(过短红)、不晚于公式值加一步(过长红)。</summary>
    internal static List<(bool Ok, string What)> CheckDuration(DurationObs d, string name)
    {
        return new List<(bool Ok, string What)>
        {
            (d.MeasuredMs >= d.ExpectedMs, name + " 状态结束得比公式早(过短)"),
            (d.MeasuredMs - d.ExpectedMs < DurationWindowMs, name + " 状态结束得比公式晚(过长)"),
        };
    }

    /// <summary>
    /// S58 保持公式的期望(毫秒):对象帧开头以前的动画毫秒按挥击速度千分折墙钟(<see cref="SkillBodyHitRules.FrameStartWallMs"/>,折算本身由单测钉住),
    /// 加恢复值 × 1000 ÷ 收枪速度千分(整数除法;千分不为正按 1000、恢复值为负按 0)——后一段在这里独立写一遍。
    /// </summary>
    internal static long ExpectedHoldMs(int frameStartAnimMs, int swingPermille, int value, int reloadPermille)
    {
        double rate = swingPermille > 0 ? swingPermille / 1000.0 : 1.0;
        long permille = reloadPermille > 0 ? reloadPermille : 1000;
        return SkillBodyHitRules.FrameStartWallMs(frameStartAnimMs, rate) + Math.Max(0, value) * 1000L / permille;
    }

    /// <summary>
    /// 取消核对(成员,允许一侧):按下成员技能键 → 放出来、进了技能动作、开枪链作废、耗蓝恰好一次(扣少、扣多各红)、冷却启动;
    /// 技能结束后攻击键仍按着,链从第 1 步重新起手(没重新起手、或从中间接上都红)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckCancelAllowed(CancelObs o, int cost, string name)
    {
        int spent = o.Press.MpBefore - o.Press.MpAfter;
        return new List<(bool Ok, string What)>
        {
            (o.Press.Result == SkillCastResult.Cast, name + " 链里按成员技能键没有放出来(结果是 " + o.Press.Result + ")"),
            (o.Press.InSkill, name + " 放出之后主角没有进技能动作"),
            (!o.ChainActive && o.StepAfter == GroundShotStep.None, name + " 放出之后开枪链没有作废"),
            (spent >= cost, name + " 耗蓝扣少了"),
            (spent <= cost, name + " 耗蓝扣多了"),
            (o.Press.CooldownAfter > o.Press.CooldownBefore, name + " 冷却没有启动"),
            (o.RestartStep == GroundShotStep.Swing1, name + " 技能结束后攻击键没有从第 1 步重新起手"),
        };
    }

    /// <summary>
    /// 取消核对(被挡住,拒绝一侧:非成员,或成员被冷却 / 蓝量挡住):结果是期望的那一种、不进技能动作、蓝不减、冷却没被动过;开枪链继续(没断、没倒退)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckCancelDenied(CancelObs o, SkillCastResult expected, string name)
    {
        List<(bool Ok, string What)> checks = CheckRefusal(o.Press, expected, true, name);
        checks.Add((o.ChainActive, name + " 被挡住了开枪链却断了"));
        checks.Add((o.StepAfter >= o.Step, name + " 被挡住了开枪链却倒退了"));
        return checks;
    }

    // ------------------------------------------------------------------ 采样:会话来源与操作

    /// <summary>
    /// 造会话时少学哪些技能(神枪手线 M5b-1 的借表与回归核对用;缺省都学):<see cref="WithoutS31"/> 不学 S31(回归核对:别的技能不因 S31 学没学而变);
    /// <see cref="LenderMissing"/> 不学 S30(S31 借的那条技能槽缺失);<see cref="LenderZero"/> 学了 S30 但等级是 0(借表读到的等级不是正数)。
    /// </summary>
    internal enum SessionCut
    {
        None = 0,
        WithoutS31 = 1,
        LenderMissing = 2,
        LenderZero = 3,
    }

    /// <summary>
    /// 造会话的请求:主角有没有生命魔法;怪物摆在主角出生点朝向一侧的哪些距离上(像素,同一深度);少学哪些技能(缺省都学);
    /// Tough 为真时怪物要挨得住主角的一击(保持阶段只对仍存活的目标触发,核对要有活着的目标:本机数据里主角取等级上限,普通怪一击就死,
    /// 房间里的首领类怪物也一样;命令行里这样的怪把生命上限加到 <see cref="ToughHpBonus"/> 点并补满血;缺省是房间里原来的怪)。
    /// </summary>
    internal readonly record struct AttackSessionRequest(bool Vitals, IReadOnlyList<int> MonsterDx, SessionCut Cut = SessionCut.None, bool Tough = false);

    /// <summary>
    /// 一个(职业 × 枪)格子的会话来源:<see cref="Make"/> 造会话(联网主角穿这把枪、学会本批全部技能与两个非成员,各占一个快捷格),
    /// <see cref="Ids"/> 给出匿名号对应的技能号(只在内存里用,不打印)。命令行用本机数据造,测试用合成世界造。
    /// </summary>
    internal sealed class AttackWorld
    {
        public int Job;
        public string Name = "";
        public Func<AttackSessionRequest, RoomCombatSession?> Make = _ => null;
        public IReadOnlyDictionary<string, int> Ids = new Dictionary<string, int>();

        /// <summary>"范围之外"的怪离主角多远(像素);合成世界的房间窄,取得比 <see cref="FarDistance"/> 近。</summary>
        public int FarDx = FarDistance;

        /// <summary>命中探测里前方的候选距离。</summary>
        public IReadOnlyList<int> HitGaps = DefaultHitGaps;
    }

    /// <summary>探测没能摆出来(会话造不出、技能没学到、链走不到那一步……):由调用方记成一条失败,不是判据的失败。</summary>
    private sealed class SampleFailed : Exception
    {
        public SampleFailed(string why)
            : base(why)
        {
        }
    }

    /// <summary>一次会话的操作封装:每步先把怪物钉在出生位置(不让它们走开),再推进一步;主角有生命时怪物也不会走到主角身边。</summary>
    internal sealed class Probe
    {
        private readonly List<(IActEntity Entity, float X, float Y)> _pins = new();

        public Probe(RoomCombatSession session)
        {
            S = session;
            foreach (MonsterActor m in session.Monsters)
            {
                IActEntity e = m.ActSelf;
                _pins.Add((e, e.X, e.Y));
            }
        }

        public RoomCombatSession S { get; }

        public TownHero Hero => S.Hero;

        /// <summary>
        /// 推进一步(<see cref="StepMs"/> 毫秒)。<paramref name="dirX"/>、<paramref name="dirY"/> 是这一步按着的方向键(-1、0、1),<paramref name="jump"/> 是这一步按下跳跃键
        /// (神枪手线 M5b-1 起:前冲核对要在放技能那一步按着方向键,互斥核对要把主角弄到空中);缺省都不按,与以前的调用逐位一致。
        /// </summary>
        public void Tick(SkillKeys cast = SkillKeys.None, bool press = false, bool held = false, int dirX = 0, int dirY = 0, bool jump = false)
        {
            Pin();
            S.SkillsHeld = held ? SkillKeys.Attack : SkillKeys.None;
            S.Update(StepMs, dirX, dirY, press, jump, cast);
        }

        /// <summary>把怪物钉回出生位置(每步推进之前做一次)。</summary>
        public void Pin()
        {
            foreach ((IActEntity entity, float x, float y) in _pins)
            {
                entity.ForcePosition(x, y, 0f);
            }
        }

        /// <summary>
        /// 不按任何键、只推进 <paramref name="ms"/> 毫秒(会话自己切成不超过一步的小步;怪物先钉回原位,但这一段之内不再钉):
        /// 保持阶段的最短毫秒要核对到 1 毫秒的边界,一步一步走只能分辨到 <see cref="StepMs"/>。
        /// </summary>
        public void Advance(double ms)
        {
            Pin();
            S.SkillsHeld = SkillKeys.None;
            S.Update(ms, 0, 0, false, false, SkillKeys.None);
        }

        public void Idle(int steps, bool held = false)
        {
            for (int i = 0; i < steps; i++)
            {
                Tick(held: held);
            }
        }
    }

    private static Probe Open(AttackWorld w, bool vitals, params int[] monsterDx)
    {
        return Open(w, new AttackSessionRequest(vitals, monsterDx));
    }

    private static Probe Open(AttackWorld w, AttackSessionRequest request)
    {
        RoomCombatSession? s = w.Make(request);
        if (s == null)
        {
            throw new SampleFailed("带怪物的会话造不出");
        }
        return new Probe(s);
    }

    private static HeroSkillSlot SlotOf(Probe p, AttackWorld w, string label)
    {
        if (!w.Ids.TryGetValue(label, out int id))
        {
            throw new SampleFailed(label + " 没有技能号");
        }
        HeroSkillSlot? slot = p.S.Skills.SlotOfSkill(id);
        if (slot == null)
        {
            throw new SampleFailed(label + " 没有进快捷格(没学到或没绑键)");
        }
        return slot;
    }

    private static HeroVitals VitalsOf(Probe p)
    {
        return p.S.Vitals ?? throw new SampleFailed("主角没有生命魔法值");
    }

    /// <summary>走到主角离开技能动作为止(最多 <see cref="CastCap"/> 步);返回走了几步。</summary>
    private static int RunOutSkill(Probe p, bool held = false)
    {
        int n = 0;
        while (p.Hero.Motion == HeroMotion.Skill)
        {
            if (++n > CastCap)
            {
                throw new SampleFailed("技能动作一直没有结束");
            }
            p.Tick(held: held);
        }
        return n;
    }

    /// <summary>把魔法值压到恰为 <paramref name="target"/>(只会往下压)。</summary>
    private static void DrainMpTo(Probe p, int target)
    {
        HeroVitals v = VitalsOf(p);
        int drain = v.Mp - target;
        if (drain > 0 && !v.TrySpendMp(drain))
        {
            throw new SampleFailed("魔法值压不下去");
        }
    }

    // ------------------------------------------------------------------ 采样:放出

    /// <summary>满蓝放一次、在冷却内再按一次、等技能结束:放出观察与冷却内再按的观察。</summary>
    internal static (CastObs Cast, RefusalObs Again) SampleCast(AttackWorld w, string label)
    {
        Probe p = Open(w, true, w.FarDx);
        HeroSkillSlot slot = SlotOf(p, w, label);
        HeroVitals v = VitalsOf(p);
        p.Idle(SettleSteps);
        v.Restore();
        int mpBefore = v.Mp;
        p.Tick(cast: slot.Key);
        SkillCastResult result = p.S.Skills.LastCastResult;
        bool inSkill = p.Hero.Motion == HeroMotion.Skill;
        int mpAfter = v.Mp;
        double cooldownAfter = slot.CooldownLeftMs;
        p.Idle(AgainDelaySteps);
        int mpBeforeAgain = v.Mp;
        double cooldownBeforeAgain = slot.CooldownLeftMs;
        p.Tick(cast: slot.Key);
        var again = new RefusalObs(p.S.Skills.LastCastResult, p.Hero.Motion == HeroMotion.Skill, mpBeforeAgain, v.Mp, cooldownBeforeAgain, slot.CooldownLeftMs, StepMs);
        RunOutSkill(p);
        var cast = new CastObs(result, inSkill, mpBefore, mpAfter, v.Mp, slot.ConsumeMp, cooldownAfter, slot.CooldownMs);
        return (cast, again);
    }

    /// <summary>魔法值的两个边界:恰等于耗蓝(放得出,放完恰好扣光)与比耗蓝少一点(放不出,不动冷却)。</summary>
    internal static (CastObs Exact, RefusalObs Short) SampleMpEdges(AttackWorld w, string label)
    {
        Probe exact = Open(w, true, w.FarDx);
        HeroSkillSlot slot = SlotOf(exact, w, label);
        HeroVitals v = VitalsOf(exact);
        int cost = slot.ConsumeMp;
        if (cost < 1)
        {
            throw new SampleFailed("登记的耗蓝不是正数,魔法值边界摆不出");
        }
        exact.Idle(SettleSteps);
        v.Restore();
        DrainMpTo(exact, cost);
        int before = v.Mp;
        exact.Tick(cast: slot.Key);
        var edge = new CastObs(exact.S.Skills.LastCastResult, exact.Hero.Motion == HeroMotion.Skill, before, v.Mp, v.Mp, cost, slot.CooldownLeftMs, slot.CooldownMs);

        Probe low = Open(w, true, w.FarDx);
        HeroSkillSlot lowSlot = SlotOf(low, w, label);
        HeroVitals lowVitals = VitalsOf(low);
        low.Idle(SettleSteps);
        lowVitals.Restore();
        DrainMpTo(low, cost - 1);
        int lowBefore = lowVitals.Mp;
        double cooldownBefore = lowSlot.CooldownLeftMs;
        low.Tick(cast: lowSlot.Key);
        var refused = new RefusalObs(low.S.Skills.LastCastResult, low.Hero.Motion == HeroMotion.Skill, lowBefore, lowVitals.Mp, cooldownBefore, lowSlot.CooldownLeftMs, 0);
        return (edge, refused);
    }

    // ------------------------------------------------------------------ 采样:对象、时长

    /// <summary>一次放出的整段观察:对象观察,量到的状态结束时刻;S58 另有对象帧开头的墙钟毫秒与保持公式的期望。</summary>
    internal sealed class CastRun
    {
        public ObjectObs Obj;
        public int EndMs;

        /// <summary>对象帧开头的墙钟时刻(实数毫秒:动画毫秒 ÷ 播放倍率,不取整);没有保持规则的技能为 -1。</summary>
        public double FrameStartMs = -1;
        public long HoldExpectedMs = -1;
    }

    /// <summary>
    /// 空房间里(没有怪物、主角没有生命魔法值)放一次技能,<paramref name="flip"/> 为真时先朝反方向站好;每步看对象有没有新放出,放出那一步记主角与对象的位置;
    /// 走到主角离开技能动作、对象都消失。
    /// </summary>
    internal static CastRun SampleRun(AttackWorld w, string label, bool flip)
    {
        Probe p = Open(w, false);
        HeroSkillSlot slot = SlotOf(p, w, label);
        p.Idle(SettleSteps);
        if (flip)
        {
            p.Hero.TurnTo(!p.Hero.FacingLeft);
        }
        int spawnedBefore = p.S.HeroObjectsSpawned;
        var run = new CastRun();
        bool seen = false;
        bool created = false;
        int createMs = 0;
        double heroX = 0, heroZ = 0, objX = 0, objZ = 0;
        bool objLeft = false;
        int endMs = -1;
        for (int i = 0; i < CastCap; i++)
        {
            p.Tick(cast: i == 0 ? slot.Key : SkillKeys.None);
            if (i == 0 && p.S.Skills.LastCastResult != SkillCastResult.Cast)
            {
                throw new SampleFailed(label + " 放不出来(结果是 " + p.S.Skills.LastCastResult + ")");
            }
            if (!created && p.S.HeroObjectsSpawned > spawnedBefore)
            {
                created = true;
                createMs = (i + 1) * StepMs;
                heroX = p.Hero.X;
                heroZ = p.Hero.Z;
                if (p.S.HeroObjects.Count > 0)
                {
                    HeroObject o = p.S.HeroObjects[p.S.HeroObjects.Count - 1];
                    seen = true;
                    objX = o.X;
                    objZ = o.Z;
                    objLeft = o.FacingLeft;
                }
            }
            if (endMs < 0 && i > 0 && p.Hero.Motion != HeroMotion.Skill)
            {
                endMs = (i + 1) * StepMs;
            }
            if (endMs >= 0 && p.S.HeroObjects.Count == 0 && i > 0)
            {
                break;
            }
        }
        if (endMs < 0)
        {
            throw new SampleFailed("技能动作一直没有结束");
        }
        run.EndMs = endMs;
        run.Obj = new ObjectObs(p.S.HeroObjectsSpawned - spawnedBefore, seen, createMs, heroX, heroZ, objX, objZ, objLeft);
        if (HasHoldRule(label))
        {
            GroundShotPlan? plan = p.S.Skills.ShotPlanProbe?.Invoke(p.Hero);
            int swing = plan?.SwingPermille ?? 1000;
            int reload = plan?.ReloadPermille ?? 1000;
            int animMs = p.Hero.EtcFrameStartMs(GunnerAttackRules.S58MotionIndex, GunnerAttackRules.S58ObjectFrame);
            double rate = swing > 0 ? swing / 1000.0 : 1.0;
            run.FrameStartMs = animMs / rate;
            int value = slot.Def?.GetStatic(GunnerAttackRules.S58RecoveryStaticIndex, false) ?? 0;
            run.HoldExpectedMs = ExpectedHoldMs(animMs, swing, value, reload);
        }
        return run;
    }

    // ------------------------------------------------------------------ 采样:命中

    /// <summary>
    /// 一个怪物摆在主角前方 <paramref name="gap"/> 像素(<paramref name="behind"/> 为真时主角先转身背对它)、主角没有生命魔法值,先站稳,放一次技能,走到技能与对象结束;
    /// 返回这一次施放里总共的命中次数(只有一个怪物,所以就是这个怪物被打的次数)。
    /// </summary>
    internal static int SampleHitCount(AttackWorld w, string label, int gap, bool behind)
    {
        Probe p = Open(w, false, gap);
        HeroSkillSlot slot = SlotOf(p, w, label);
        p.Idle(HitSettleSteps);
        if (behind)
        {
            p.Hero.TurnTo(!p.Hero.FacingLeft);
        }
        int before = p.S.Hits;
        p.Tick(cast: slot.Key);
        if (p.S.Skills.LastCastResult != SkillCastResult.Cast)
        {
            throw new SampleFailed(label + " 放不出来(结果是 " + p.S.Skills.LastCastResult + ")");
        }
        for (int i = 1; i < CastCap && (p.Hero.Motion == HeroMotion.Skill || p.S.HeroObjects.Count > 0); i++)
        {
            p.Tick();
        }
        return p.S.Hits - before;
    }

    /// <summary>命中观察:前方每个候选距离各摆一个怪;身后摆在够得着的最远距离(都够不着时取第一个候选距离)上、主角背对它;范围之外摆在 <see cref="AttackWorld.FarDx"/> 上。</summary>
    internal static HitObs SampleHits(AttackWorld w, string label)
    {
        var front = new List<int>();
        int reach = -1;
        foreach (int gap in w.HitGaps)
        {
            int hits = SampleHitCount(w, label, gap, false);
            front.Add(hits);
            if (hits >= 1)
            {
                reach = gap;
            }
        }
        int behindGap = reach >= 0 ? reach : w.HitGaps[0];
        var behind = new List<int> { SampleHitCount(w, label, behindGap, true) };
        var far = new List<int> { SampleHitCount(w, label, w.FarDx, false) };
        return new HitObs(front, behind, far);
    }

    // ------------------------------------------------------------------ 采样:开枪链里的取消

    /// <summary>怎么按键:成员(允许)、非成员(拒绝)、成员在冷却内(拒绝)、成员魔法不足(拒绝)。</summary>
    internal enum CancelMode
    {
        Member = 0,
        Outsider = 1,
        Cooling = 2,
        NoMp = 3,
    }

    /// <summary>
    /// 开枪链里按键的一次探测:远处一个怪物、主角有生命魔法值;(冷却内的模式先放一次这个技能并等它结束)起一轮链(第 0 步按下并一直按着攻击键),走到链进入 <paramref name="step"/>;
    /// (魔法不足的模式把魔法值压到耗蓝的一半)下一步按下 <paramref name="label"/> 的键;记按键那一步的结果与前后状态。成员放出来了就走到技能结束再多走一步,看链有没有从第 1 步重新起手。
    /// </summary>
    internal static (CancelObs Obs, int Cost) SampleCancel(AttackWorld w, string label, GroundShotStep step, CancelMode mode)
    {
        Probe p = Open(w, true, w.FarDx);
        HeroSkillSlot slot = SlotOf(p, w, label);
        HeroVitals v = VitalsOf(p);
        p.Idle(SettleSteps);
        v.Restore();
        if (mode == CancelMode.Cooling)
        {
            p.Tick(cast: slot.Key);
            if (p.S.Skills.LastCastResult != SkillCastResult.Cast)
            {
                throw new SampleFailed(label + " 的冷却内样本放不出第一次(结果是 " + p.S.Skills.LastCastResult + ")");
            }
            RunOutSkill(p);
        }
        p.Tick(press: true, held: true);
        int guard = 0;
        while (p.Hero.GroundShotStep != step)
        {
            if (++guard > ChainCap)
            {
                throw new SampleFailed("开枪链走不到第 " + ((int)step + 1).ToString(CultureInfo.InvariantCulture) + " 步");
            }
            p.Tick(held: true);
        }
        if (mode == CancelMode.NoMp)
        {
            DrainMpTo(p, slot.ConsumeMp / 2);
        }
        int mpBefore = v.Mp;
        double cooldownBefore = slot.CooldownLeftMs;
        p.Tick(cast: slot.Key, held: true);
        SkillCastResult result = p.S.Skills.LastCastResult;
        bool inSkill = p.Hero.Motion == HeroMotion.Skill;
        bool active = p.Hero.GroundShotActive;
        GroundShotStep after = p.Hero.GroundShotStep;
        var press = new RefusalObs(result, inSkill, mpBefore, v.Mp, cooldownBefore, slot.CooldownLeftMs, StepMs);
        GroundShotStep restart = GroundShotStep.None;
        if (result == SkillCastResult.Cast && inSkill)
        {
            RunOutSkill(p, held: true);
            p.Tick(held: true);
            restart = p.Hero.GroundShotStep;
        }
        return (new CancelObs(press, step, after, active, restart), slot.ConsumeMp);
    }

    // ------------------------------------------------------------------ 一个格子的整套核对

    private static string Word(bool ok) => ok ? "通过" : "失败";

    /// <summary>跑一组"采样 + 判据":采样没摆出来记一条失败、抛别的异常也记一条;返回这一组有没有新增失败。</summary>
    internal static bool Group(GunnerShoot.Tally tally, string name, Func<List<(bool Ok, string What)>> body)
    {
        int before = tally.Failures;
        try
        {
            foreach ((bool ok, string what) in body())
            {
                tally.Check(ok, what);
            }
        }
        catch (SampleFailed e)
        {
            tally.Check(false, name + " 的探测没跑成:" + e.Message);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            tally.Check(false, name + " 核对中抛了 " + e.GetType().Name);
        }
        return tally.Failures == before;
    }

    /// <summary>
    /// 一个(职业 × 枪)格子的整套核对(放出、对象、命中、时长、取消),每组的结果写一行。<paramref name="log"/> 为空写到控制台。
    /// 命令行与测试共用:命令行的 <see cref="AttackWorld"/> 用本机数据造会话,测试用合成世界造。
    /// </summary>
    internal static void CheckWorld(AttackWorld w, GunnerShoot.Tally tally, Action<string>? log = null)
    {
        log ??= Console.WriteLine;
        foreach (string label in RegisteredLabels)
        {
            if (!w.Ids.ContainsKey(label))
            {
                continue;
            }
            string who = w.Name + " " + label;
            var words = new List<string>();

            bool cast = Group(tally, who + " 放出", () =>
            {
                var checks = new List<(bool Ok, string What)>();
                (CastObs c, RefusalObs again) = SampleCast(w, label);
                checks.AddRange(CheckCast(c, who + " 满蓝放出"));
                checks.AddRange(CheckRefusal(again, SkillCastResult.Cooldown, false, who + " 冷却内再按"));
                (CastObs exact, RefusalObs low) = SampleMpEdges(w, label);
                checks.AddRange(CheckCast(exact, who + " 魔法值恰等于耗蓝时放出"));
                checks.AddRange(CheckRefusal(low, SkillCastResult.NoMp, true, who + " 魔法值比耗蓝少一点时"));
                return checks;
            });
            words.Add("放出 " + Word(cast));

            bool objects = Group(tally, who + " 对象", () =>
            {
                var checks = new List<(bool Ok, string What)>();
                foreach (bool flip in ExpectedObjects(label) > 0 ? new[] { false, true } : new[] { false })
                {
                    CastRun run = SampleRun(w, label, flip);
                    checks.AddRange(CheckObjects(run.Obj, ExpectedObjects(label), run.FrameStartMs, GunnerAttackRules.S58ForwardX, ExpectedHeight(w.Job),
                        who + (flip ? " 朝反向放时" : " 朝出生朝向放时")));
                }
                return checks;
            });
            words.Add("对象 " + Word(objects));

            bool hits = Group(tally, who + " 命中", () => CheckHits(SampleHits(w, label), who + " 命中"));
            words.Add("命中 " + Word(hits));

            if (HasHoldRule(label))
            {
                bool duration = Group(tally, who + " 时长", () =>
                {
                    CastRun run = SampleRun(w, label, false);
                    return CheckDuration(new DurationObs(run.EndMs, run.HoldExpectedMs), who + " 状态结束时刻");
                });
                words.Add("时长 " + Word(duration));
            }
            log("    " + label + ":" + string.Join("、", words));
        }

        var present = RegisteredLabels.Where(l => w.Ids.ContainsKey(l)).ToList();
        var outsiders = OutsiderLabels.Where(l => w.Ids.ContainsKey(l)).ToList();
        string firstMember = present.Count > 0 ? present[0] : "";
        bool allowed = true;
        bool denied = true;
        bool blocked = true;
        foreach (GroundShotStep step in ChainSteps)
        {
            string at = " 链第 " + ((int)step + 1).ToString(CultureInfo.InvariantCulture) + " 步";
            foreach (string label in present)
            {
                string who = w.Name + " " + label + " 取消" + at;
                allowed &= Group(tally, who, () =>
                {
                    (CancelObs o, int cost) = SampleCancel(w, label, step, CancelMode.Member);
                    return CheckCancelAllowed(o, cost, who);
                });
            }
            foreach (string label in outsiders)
            {
                string who = w.Name + " " + label + " 被挡" + at;
                denied &= Group(tally, who, () => CheckCancelDenied(SampleCancel(w, label, step, CancelMode.Outsider).Obs, SkillCastResult.Busy, who));
            }
            if (firstMember.Length > 0)
            {
                string coolWho = w.Name + " " + firstMember + " 冷却内取消" + at;
                blocked &= Group(tally, coolWho, () => CheckCancelDenied(SampleCancel(w, firstMember, step, CancelMode.Cooling).Obs, SkillCastResult.Cooldown, coolWho));
                string mpWho = w.Name + " " + firstMember + " 魔法不足取消" + at;
                blocked &= Group(tally, mpWho, () => CheckCancelDenied(SampleCancel(w, firstMember, step, CancelMode.NoMp).Obs, SkillCastResult.NoMp, mpWho));
            }
        }
        log("    取消(链五步):成员 " + string.Join(" ", present) + " 允许 " + Word(allowed) + ";非成员 " + string.Join(" ", outsiders) + " 被挡 " + Word(denied)
            + ";成员被冷却或蓝量挡住时链继续 " + Word(blocked));
    }

    // ------------------------------------------------------------------ 登记(不读本机数据)

    private static readonly int[] GunnerJobs = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };

    /// <summary>登记核对的采样:默认表里本批(职业作用域的主动技能)的全部项,与作用域探测。</summary>
    internal static (List<RegisteredEntry> Entries, ScopeProbe Probe) SampleRegistration(SkillRecipes recipes)
    {
        var entries = new List<RegisteredEntry>();
        int leaked = 0;
        int misses = 0;
        int baseDiffers = 0;
        IEnumerable<int> others = Enumerable.Range(0, 11).Where(j => !JobCombatProfile.IsGunner(j));
        foreach (JobRecipeEntry e in recipes.AllJobRecipes)
        {
            entries.Add(new RegisteredEntry(e.Job, e.Label));
            int id = e.Recipe.SkillId;
            foreach (int other in others)
            {
                if (ReferenceEquals(recipes.Find(other, id), e.Recipe))
                {
                    leaked++;
                }
            }
            if (ReferenceEquals(recipes.Find(id), e.Recipe))
            {
                leaked++;
            }
            if (!ReferenceEquals(recipes.Find(e.Job, id), e.Recipe))
            {
                misses++;
            }
            if (!ReferenceEquals(recipes.Find(0, id), recipes.Find(id)))
            {
                baseDiffers++;
            }
        }
        return (entries, new ScopeProbe(leaked, misses, baseDiffers));
    }

    // ------------------------------------------------------------------ 命令

    /// <summary>要核对的职业:命令行给了 <c>--only-job</c> 就只有那一个;没给(负数)就是两个枪手职业。</summary>
    internal static IReadOnlyList<int> SelectedJobs(int filter) => GunnerJobs.Where(job => filter < 0 || filter == job).ToList();

    public static int Run(DnfLocation loc, Options opts)
    {
        if (opts.JobFilter >= 0 && !JobCombatProfile.IsGunner(opts.JobFilter))
        {
            throw new UserError("gunner-check 的 --only-job 只能是 2(枪手)或 5(女枪手)");
        }
        var watch = Stopwatch.StartNew();
        var tally = new GunnerShoot.Tally();

        // 1. 登记与登记补充(两个职业都核对,不受 --only-job 影响)
        CheckRegistrationPhase(SkillRecipes.Default, GunnerAttackRules.PartialSkillLabels, tally, Console.WriteLine);

        // 2. 本机数据:每个职业 × 每种枪
        int placeholders = 0;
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
                Console.WriteLine("枪的种类 " + table.Count + " 种;装备总数 " + gear.Count + ";房间:怪物 " + monsters + " 只;种子 "
                    + opts.Seed.ToString(CultureInfo.InvariantCulture) + ";主角固定取等级上限(魔法值才放得起各技能)");
                placeholders = SumPlaceholders(SelectedJobs(opts.JobFilter), job => AttackJob(assets, data, table, gear, mapPath, sample.Value, job, opts, tally));
            }
        }
        return Conclude(tally, watch.Elapsed, placeholders, GunnerAttackRules.PartialSkillLabels, Console.WriteLine);
    }

    /// <summary>
    /// 命令的第一步(两个职业都核对):登记(集合恰为预期、作用域探测)与登记补充(M5b-1:每条登记的取消类别都是无条件取消——S31 与 S30 互换类别会红;
    /// "部分实现集合"恰等于字面预期),各写一行;失败项记进 <paramref name="tally"/>。从 <see cref="Run"/> 里拎出来:测试把登记表与部分实现集合换成故意做错的,
    /// 钉住"采样真的喂给了各自的判据、结果真的进了汇总"(接线)。
    /// </summary>
    internal static void CheckRegistrationPhase(SkillRecipes recipes, IReadOnlyList<string> partialLabels, GunnerShoot.Tally tally, Action<string> log)
    {
        (List<RegisteredEntry> entries, ScopeProbe probe) = SampleRegistration(recipes);
        int before = tally.Failures;
        foreach ((bool ok, string what) in CheckRegistration(entries, GunnerJobs, RegisteredLabels, probe))
        {
            tally.Check(ok, what);
        }
        log("登记:本批 " + entries.Count + " 条(" + GunnerJobs.Length + " 个职业 × " + RegisteredLabels.Length + " 个技能),越界 "
            + entries.Count(e => !GunnerJobs.Contains(e.Job)) + " 条,作用域探测:" + Word(tally.Failures == before));

        int beforeClasses = tally.Failures;
        foreach ((bool ok, string what) in CheckClasses(SampleClasses(recipes), GunnerJobs, RegisteredLabels, GunnerShotCancelClass.Unconditional))
        {
            tally.Check(ok, what);
        }
        bool classesOk = tally.Failures == beforeClasses;
        int beforePartial = tally.Failures;
        foreach ((bool ok, string what) in CheckPartialLabels(partialLabels, ExpectedPartialLabels, RegisteredLabels))
        {
            tally.Check(ok, what);
        }
        log("登记补充:每条登记的取消类别都是无条件取消 " + Word(classesOk) + ";部分实现的集合恰为预期 " + Word(tally.Failures == beforePartial));
    }

    /// <summary>
    /// 命令的收尾(退出码规则):依次写"未接线数据项 N 个"、"占位行为 M 个"、"部分实现 K 条"、汇总行与结论行;有一项失败退出码为 1,否则 0。
    /// 从 <see cref="Run"/> 里拎出来:测试直接喂一个有/没有失败的汇总,钉住五行的顺序、三个数各自的来源与退出码规则(真数据上才有"全部通过"那一支)。
    /// </summary>
    internal static int Conclude(GunnerShoot.Tally tally, TimeSpan elapsed, int placeholders, IReadOnlyList<string> partialLabels, Action<string> log)
    {
        log(UnwiredLine(placeholders));
        log(PlaceholderBehaviorLine());
        log(PartialLine(partialLabels));
        log("核对 " + tally.Checks + " 项,失败 " + tally.Failures + " 项(用时 " + elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + " 秒)");
        log(tally.Failures == 0 ? "全部通过" : "有 " + tally.Failures + " 项失败");
        return tally.Failures == 0 ? 0 : 1;
    }

    /// <summary>
    /// 一个职业登记的、仍算占位的未接线数据项个数:只数 <paramref name="job"/> 自己的登记(别的职业的不数),每条按 <see cref="GunnerAttackRules.PlaceholderCount"/> 计
    /// (<paramref name="find"/> 按技能号取技能定义,读不到给 null)。从 <see cref="AttackJob"/> 里拎出来,让测试用合成登记与合成技能定义直接钉住"按职业数、每条数一次"
    /// (M5a 验收的存活项 N21:职业过滤被改成恒真时整套测试仍绿,真数据上两个职业的计数各翻倍)。
    /// </summary>
    internal static int PlaceholdersOf(IEnumerable<JobRecipeEntry> entries, int job, Func<int, SkillDef?> find)
    {
        int placeholders = 0;
        foreach (JobRecipeEntry e in entries)
        {
            if (e.Job == job)
            {
                placeholders += GunnerAttackRules.PlaceholderCount(e.Recipe, find(e.Recipe.SkillId));
            }
        }
        return placeholders;
    }

    /// <summary>
    /// 各职业的占位数加总(命令末尾那一行"未接线数据项 N 个"的 N):每个职业只调一次 <paramref name="perJob"/>、各数各的、累加(不是取最后一个)。
    /// 从 <see cref="Run"/> 里拎出来,让测试能钉住累加(M5a 验收的存活项 N20:返回值不累加时整套测试仍绿,真数据上那一行从 N 变成 0)。
    /// </summary>
    internal static int SumPlaceholders(IEnumerable<int> jobs, Func<int, int> perJob)
    {
        int placeholders = 0;
        foreach (int job in jobs)
        {
            placeholders += perJob(job);
        }
        return placeholders;
    }

    /// <summary>命令末尾那一行:"未接线数据项 N 个……"(命令总是打它,没核对到任何职业时 N 为 0)。</summary>
    internal static string UnwiredLine(int placeholders)
    {
        return "未接线数据项 " + placeholders.ToString(CultureInfo.InvariantCulture) + " 个(眩晕、击退、僵直……):已落表、还没有消费者的数据位,只计数不取数";
    }

    /// <summary>一个职业:读技能目录、每种枪造一个格子的会话来源并整套核对;返回这个职业登记的、仍算占位的未接线数据项个数。</summary>
    internal static int AttackJob(DnfAssets assets, GameData data, GunInfoTable table, List<ItemInfo> gear, string mapPath, RoomMonsterSpawn sample, int job, Options opts,
        GunnerShoot.Tally tally)
    {
        string name = "职业 " + job;
        Console.WriteLine(name + ":");
        JobCombatProfile? profile = JobCombatProfile.For(job);
        AvatarOutfit? baseOutfit = profile?.CreateBaseOutfit(assets);
        tally.Check(profile != null && baseOutfit != null, name + " 没有档案或基础外观读不出");
        if (profile == null || baseOutfit == null)
        {
            return 0;
        }
        SkillCatalog skills = SkillCatalog.Load(data, job);
        int placeholders = PlaceholdersOf(SkillRecipes.Default.AllJobRecipes, job, skills.Find);
        Console.WriteLine("  未接线数据项 " + placeholders + " 个");

        var picks = new List<GunnerWireCheck.Pick>();
        foreach (string label in RegisteredLabels)
        {
            JobRecipeEntry? entry = SkillRecipes.Default.AllJobRecipes.FirstOrDefault(e => e.Job == job && e.Label == label);
            SkillDef? def = entry == null ? null : skills.Find(entry.Recipe.SkillId);
            tally.Check(entry != null && def != null, name + " " + label + " 在登记表或技能目录里找不到");
            if (entry != null && def != null)
            {
                picks.Add(new GunnerWireCheck.Pick { Label = label, SkillId = entry.Recipe.SkillId, Level = GunnerBuffsCheck.LearnableLevels(def), Ammo = false });
            }
        }
        foreach (string label in OutsiderLabels)
        {
            GunnerWireCheck.Pick? pick = GunnerWireCheck.FindPick(job, skills, label);
            tally.Check(pick != null, name + " " + label + " 在登记表或技能目录里找不到");
            if (pick != null)
            {
                picks.Add(pick);
            }
        }

        Dictionary<int, ItemInfo> weapons = GunnerShoot.DrawableWeapons(assets, gear, profile, baseOutfit, out int usable, out int drawable);
        Console.WriteLine("  武器:能穿 " + usable + " 把,副本里每个动作都画得全 " + drawable + " 把,覆盖枪的种类 " + weapons.Count + " 种");
        foreach (GunInfoRow row in table.Rows)
        {
            if (!weapons.TryGetValue(row.SubType, out ItemInfo? weapon))
            {
                tally.Check(false, name + " 枪 " + row.SubType + " 没有这个职业能穿、副本里每个动作都画得全的这种枪");
                continue;
            }
            var rig = new GunnerWireCheck.Rig { Assets = assets, Data = data, MapPath = mapPath, Sample = sample, Job = job, Row = row, Weapon = weapon, Opts = opts };
            AttackGun(rig, picks, tally);
        }
        return placeholders;
    }

    private static void AttackGun(GunnerWireCheck.Rig rig, List<GunnerWireCheck.Pick> picks, GunnerShoot.Tally tally)
    {
        string name = "职业 " + rig.Job + " 枪 " + rig.GunKind;
        try
        {
            bool ready = rig.Prepare();
            tally.Check(ready, name + " 的联网主角会话造不出");
            if (!ready)
            {
                return;
            }
            Console.WriteLine("  枪 " + rig.GunKind + ":");
            var ids = new Dictionary<string, int>();
            foreach (GunnerWireCheck.Pick pick in picks)
            {
                ids[pick.Label] = pick.SkillId;
            }
            var world = new AttackWorld
            {
                Job = rig.Job,
                Name = name,
                Ids = ids,
                FarDx = FarDistance,
                Make = request => MakeSession(rig, picks, request),
            };
            CheckWorld(world, tally);
            CheckWorldM5b1(world, tally);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            tally.Check(false, name + " 核对中抛了 " + e.GetType().Name);
        }
    }

    /// <summary>
    /// 联网主角进度穿上 <paramref name="rig"/> 的武器、经服务端技能树把 <paramref name="picks"/> 全部学到并依次放进快捷格 0、1、2……,
    /// 怪物摆在出生点朝向一侧(与 <see cref="GunnerWireCheck.Rig.FarPlan"/> 同一个摆法;请求里 <see cref="AttackSessionRequest.Tough"/> 为真时再让怪物挨得住一击,
    /// 见 <see cref="MakeMonstersTough"/>),用职业档案造副本房间会话(与联网副本宿主同一个入口)。
    /// </summary>
    internal static RoomCombatSession? MakeSession(GunnerWireCheck.Rig rig, List<GunnerWireCheck.Pick> picks, AttackSessionRequest request)
    {
        var entries = new List<OnlineItemSlotEntry> { new OnlineItemSlotEntry((ushort)rig.Weapon.Part, (uint)rig.Weapon.Code) };
        var hero = new OnlineHeroProfile(0, 9201, 9202, rig.Job, 0, 0, 0, rig.Level, "atk", "atk", entries.Count, null, default, null, true, entries);
        HeroProgress? progress = HeroProgress.CreateOnline(rig.Data, null, hero);
        if (progress == null)
        {
            return null;
        }
        var rows = new List<OnlineSkillRow>();
        var quick = new List<int>();
        for (int i = 0; i < picks.Count; i++)
        {
            string label = picks[i].Label;
            if ((request.Cut == SessionCut.WithoutS31 && label == BorrowerLabel) || (request.Cut == SessionCut.LenderMissing && label == LenderLabel))
            {
                quick.Add(0);                    // 没学:这一格空着,别的技能的格号不变
                continue;
            }
            int level = request.Cut == SessionCut.LenderZero && label == LenderLabel ? 0 : picks[i].Level;
            rows.Add(new OnlineSkillRow(picks[i].SkillId, level, i));
            quick.Add(picks[i].SkillId);
        }
        progress.ApplyOnlineSkills(new OnlineSkillSyncData(0, 0, rows, quick, null));
        RoomMonsterSpawn s = rig.Sample;
        Func<RoomMap, IReadOnlyList<RoomMonsterSpawn>> plan = _ =>
        {
            var placed = new List<RoomMonsterSpawn>();
            foreach (int dx in request.MonsterDx)
            {
                double x = rig.StartX + (rig.StartFacingLeft ? -dx : dx);
                placed.Add(new RoomMonsterSpawn(s.Code, s.FlagA, s.FlagB, (int)Math.Round(x), (int)Math.Round(rig.StartY), 0, s.Grade, s.FlagC, s.Placement, s.Class));
            }
            return placed;
        };
        RoomCombatSession? session = DemoCombat.CreateJobSession(rig.Assets, rig.MapPath, rig.Job, rig.Opts.Seed, request.Vitals, progress, plan);
        if (session != null)
        {
            GunnerShoot.ApplyScatterPolicy(session, false);
            if (request.Tough)
            {
                MakeMonstersTough(session);
            }
        }
        return session;
    }

    /// <summary>
    /// 让会话里的每只怪物挨得住主角的一击:生命上限加 <see cref="ToughHpBonus"/> 点(怪物脚本 [APPENDAGE] 改 [hp max] 的同一条路,来源是它自己),再把当前生命补满
    /// (加上限不会自己补当前生命)。只改血量,不动位置、类别、动作与别的数值。
    /// </summary>
    internal static void MakeMonstersTough(RoomCombatSession session)
    {
        foreach (MonsterActor m in session.Monsters)
        {
            m.AddStatAppendage(new StatChange(StatChangeTypes.HpMax, false, ToughHpBonus), 0, m.ActSelf);
            m.ActSelf.SetHp(m.HpMax);
        }
    }
}
