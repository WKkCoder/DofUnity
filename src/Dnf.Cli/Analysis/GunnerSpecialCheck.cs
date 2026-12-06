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
/// gunner-check special:神枪手线 M5c-1(枪手主动技能第二批:机制类 ② B1"单发特殊射击"——S46、S49,以及在它们之后落地的 S48、S47)的本机数据核对,只读本机数据、不联网、不写文件。
/// 对两个枪手职业(2、5)× 枪资料表里的每种枪,走<b>真实的链路</b>(联网主角进度 → 职业档案会话 → 按键放技能 → 主角的地面开枪链从挥击 2 的第 2 帧起手 → 一发终结弹 → 命中结算),
/// 对本批登记的每条技能做七类核对,每个比较位置两侧都有失败样例(M4W-F1 的教训:只拦一侧的判据会放过另一侧的同类错误)。S47 不起特殊链、起的是"两个挥击步变速的普通链",
/// 它的"链形状、时长、取消、回归"四类按它自己的规则核对(见各条末尾的 S47 说明),别的三类与另三条共用:
/// <list type="number">
/// <item>登记:本批登记集合恰等于预期集合(多一条与少一条都红)、每条带匿名号与取消类别(S46 与 S49 是无条件取消、S48 是条件类取消,类别互换会红)、
/// 职业作用域里没有越界项,也没有一条同时登记在另一张作用域表里。</item>
/// <item>放出:放得出;耗蓝恰好一次(少扣、多扣各红;魔法值恰等于耗蓝能放、少一点放不出);冷却启动且起点等于登记值;冷却内再按返回冷却且不再耗蓝;
/// 腾空、受伤、倒地、已在放别的技能时放不出(忙,不扣蓝、不进冷却、链不起);S47 放出来起的是普通链(链在走、特殊标记不亮)。S48 是 S46 的别名:耗蓝按 S46 那一槽的(耗成自己的 0 会红)、冷却是自己的、
/// S46 没学会时按键是没绑定(什么也不动)、S46 与 S48 的冷却互相独立(谁先放都不拦对方、也不动对方的冷却)。</item>
/// <item>链形状:步序 S46 与 S48 = 挥击 2 → 终结弹 → 换弹 → 站立,S49 = 挥击 2 → 终结弹 → 站立(S49 出现换弹、S46 缺换弹各红);第一步必须是挥击 2(出现挥击 1 或连发红);
/// 放行恰好一次(0 次与 2 次都红)、放在终结弹步的 tA 处(早、晚各红);首帧落在起点帧或其后一帧(从更早的帧起红);链里不挪位、不转身;
/// 挥击 2 的时长与"同方案、因子 1.0"的参照链之比等于 1 ÷ 因子(偏快、偏慢各红;S49 的因子恒为 1;S48 的因子取 S46 的列与等级)。
/// S47:放出后攻击键一直按着走一整轮,从挥击 1 起五步齐全、特殊标记全程不亮、子弹数与同会话里先走的一轮普通链相同。</item>
/// <item>时长:终结弹步的时长等于公式(S46 用普通尾量,S49 用技能自己的底数;偏短、偏长各红,差在一步之内)。
/// S47:两个挥击步的时长各自乘"(方案挥击速度千分 + 技能数据加项)÷ 方案挥击速度千分"后等于同会话里先走的那一轮普通链的挥击步时长(偏快、偏慢各红),
/// 连发、终结弹、换弹三步的时长与那一轮相同(差在一步之内,上下各红),技能数据里读到的加项为正(列读错了会红)。</item>
/// <item>子弹与伤害:一次特殊射击恰好一颗子弹;它带技能伤害覆盖,率与固定值等于槽上折好的数,槽上折好的数又等于技能数据列(各比一次大与小;S48 取自己的第 0 列);
/// 同一会话里的普通链子弹不带覆盖、不是技能伤害(特殊射击之前与之后各一遍);前方的怪被这颗子弹打到且只一次、身后的怪不被打到。</item>
/// <item>取消:普通链五步每一步按成员(S46、S49)放得出、特殊链起来(第一步是挥击 2)、耗蓝一次、进冷却、特殊链结束后攻击键仍按着则从第 1 步重新起手;
/// 按非成员(S21、S04)与条件类(S48)被挡住、蓝不变、链继续;成员被冷却或蓝量挡住时链继续;特殊链的每一步(挥击 2、终结弹、换弹)按任何别的技能键都被挡住
/// (蓝不变、冷却不动、特殊链继续),按它自己的键是冷却(冷却检查在忙之前)。
/// S47 的取消:普通链五步每一步按它的键放得出、起的是普通链(第一步是挥击 1、特殊标记不亮)、耗蓝一次、进冷却;加速链的每一步按别的键照普通链办
/// (非成员与条件类被挡、自己的键是冷却、特殊射击放得出且特殊链起来)。
/// "冷却内按自己的键"只在冷却还没过的链步上核对(<see cref="CoolingStillRunning"/>:冷却毫秒减去放出之后过去的毫秒仍比两步长):冷却比普通链短的技能(S47)在链的后几步
/// 按自己的键本来就放得出来,不是被挡;每个技能至少要有一个这样的链步(一个都没有说明冷却比链还短或根本没有冷却,记失败)。</item>
/// <item>回归:同一个会话里,特殊射击之前与之后各走一轮完整的普通链,步序、每步时长、子弹数逐位一致,子弹都不带覆盖,特殊标记全程为假;S47 的加速链前后也各走一轮,同此要求。</item>
/// </list>
/// 任何一项不满足退出码为 1。只输出个数、匿名号(S46 等)与"通过 / 失败"这类布尔词;不输出技能号、任何数值(伤害、帧时长、位置、冷却、蓝耗)、枪表整数或怪物编号。
/// 末尾打一行"未接线项 N 个(…)":已落表、还没有消费者的项的个数(<see cref="GunnerSpecialRules.PlaceholderCount"/>),让占位可见。
/// 判据全是不依赖游戏数据的纯函数(<see cref="CheckRegistration"/>、<see cref="CheckShape"/>、<see cref="CheckRelease"/>、<see cref="CheckFirstFrame"/>、<see cref="CheckSwingRatio"/>、
/// <see cref="CheckFinisherDuration"/>、<see cref="CheckBullet"/>、<see cref="CheckNormalBullets"/>、<see cref="CheckHits"/>、<see cref="CheckCancelAllowed"/>、
/// <see cref="CheckCancelDenied"/>、<see cref="CheckCancelInSpecial"/>、<see cref="CheckBusyHero"/>、<see cref="CheckRegression"/>,以及 S47 的
/// <see cref="CheckBoostShape"/>、<see cref="CheckBoostDurations"/>、<see cref="CheckBoostCancelAllowed"/>),测试用合成采样记录直接驱动;
/// 采样器只依赖"造会话"的委托(<see cref="SpecialWorld"/>),所以同一套采样加判据也能在测试的合成世界里整条跑通(<see cref="CheckWorld"/>)。
/// 期望值的来源:链的步序与收尾方式、起点帧、取消类别取自引擎常量与本检查自己的表(按匿名号独立推出,不回头读登记表自证),列号取自 <see cref="GunnerSpecialRules"/>,
/// 耗蓝与冷却取自技能槽(技能数据),放行时刻与尾量公式在这里独立算一遍(不调生产代码的同一个函数)。
/// </summary>
internal static class GunnerSpecialCheck
{
    /// <summary>探测时每步推进多少毫秒(与会话内部的切片同大)。</summary>
    internal const int StepMs = GunnerAttackCheck.StepMs;

    /// <summary>每次探测开始前先站稳的步数。</summary>
    internal const int SettleSteps = GunnerAttackCheck.SettleSteps;

    /// <summary>摆了怪物的命中探测先站稳多少步。</summary>
    internal const int HitSettleSteps = GunnerAttackCheck.HitSettleSteps;

    /// <summary>开枪链走到指定步或走完最多看多少步。</summary>
    internal const int ChainCap = GunnerAttackCheck.ChainCap;

    /// <summary>怪物离主角多远(像素)才算"范围之外":放技能期间它不动、也不挨打。</summary>
    internal const int FarDistance = GunnerAttackCheck.FarDistance;

    /// <summary>冷却内再按的那一步,距第一次放出隔几步(特殊链还在走)。</summary>
    internal const int AgainDelaySteps = GunnerAttackCheck.AgainDelaySteps;

    /// <summary>特殊链走完之后再看多少步,让那一颗子弹飞到怪物身上(命中探测用)。</summary>
    internal const int FlightSteps = 100;

    /// <summary>位置比较的容差(像素):主角在链里一步也不该挪,浮点往返最多差到这个量级。</summary>
    internal const double PositionTolerancePx = 0.5;

    /// <summary>浮点比较的容差:只吸收乘除法的舍入。</summary>
    internal const double Epsilon = 1e-9;

    /// <summary>本批登记的单发特殊射击(预期集合,按匿名号);每个枪手职业登记同一份。</summary>
    internal static readonly string[] Labels = { "S46", "S47", "S48", "S49" };

    /// <summary>别名技能(S48)借用的那一条:魔法值、挥击因子的列与等级、"学会了"的判断都取它那一槽的。</summary>
    internal const string AliasSourceLabel = "S46";

    /// <summary>"别的技能键"的代表:第一批主动技能(成员)与 M4 的限时增益、弹药制增益(非成员)。特殊链里按它们都该被挡住。</summary>
    internal static IEnumerable<string> OtherKeyLabels => GunnerAttackCheck.MemberLabels.Concat(GunnerAttackCheck.OutsiderLabels);

    /// <summary>开枪链的五步(<see cref="GroundShotStep"/> 去掉 None)。</summary>
    internal static readonly GroundShotStep[] ChainSteps = GunnerAttackCheck.ChainSteps;

    /// <summary>命中探测里怪物摆在主角前方的候选距离(像素,从近到远)。</summary>
    internal static readonly int[] DefaultHitGaps = GunnerAttackCheck.DefaultHitGaps;

    // ------------------------------------------------------------------ 期望表(按匿名号独立写,不读登记表)

    /// <summary>
    /// 这条技能在射击链里的取消类别期望:S46、S47 与 S49 是"无条件"(站着、冲刺、普通链里都能放);S48 是条件类(M5a 不接线:站着、冲刺放得出,普通链里放不出)。
    /// </summary>
    internal static GunnerShotCancelClass ExpectedCancel(string label) => label == "S48" ? GunnerShotCancelClass.ConditionalOnObject : GunnerShotCancelClass.Unconditional;

    /// <summary>这条技能是不是别名(S48 借 S46 的魔法值与挥击因子)。</summary>
    internal static bool IsAlias(string label) => label == "S48";

    /// <summary>这条技能能不能在普通开枪链里取消出来(取消类别是无条件);不能的在链里按键得到忙。</summary>
    internal static bool CancelsNormalChain(string label) => ExpectedCancel(label) == GunnerShotCancelClass.Unconditional;

    /// <summary>采样时要学的技能(按快捷格顺序):别名技能先学它借用的那一条再学自己,别的只学自己。</summary>
    internal static IReadOnlyList<string> LearnFor(string label) => IsAlias(label) ? new[] { AliasSourceLabel, label } : new[] { label };

    /// <summary>终结弹步结束后直接回站立(不换弹):S49;S46 进换弹一步再回站立。</summary>
    internal static bool ExpectedEndsStanding(string label) => label == "S49";

    /// <summary>这条技能是不是"挥击步变速"型(S47):放出来起的是普通链、不是特殊链,两个挥击步按"方案速度 + 技能数据加项"变速。</summary>
    internal static bool IsBoost(string label) => label == "S47";

    /// <summary>这条技能有没有挥击因子(S46 有、S48 取 S46 的;S49 的因子恒为 1.0;S47 不走特殊链、没有这个因子,它的变速另算)。</summary>
    internal static bool HasSwingFactor(string label) => label == "S46" || label == "S48";

    /// <summary>终结弹步的尾量底数取技能自己的 [static data]:S49;S46 用普通链的尾量。</summary>
    internal static bool HasOwnFinisherBase(string label) => label == "S49";

    /// <summary>特殊链的步序里应不应该有换弹步。</summary>
    internal static bool ExpectsReload(string label) => !ExpectedEndsStanding(label);

    /// <summary>
    /// 挥击因子的期望:1.0 + 列值 × 0.01,不为正按 1.0(在这里独立写一遍,不调生产代码的 <see cref="GunnerSpecialShotRules.SwingFactor"/>)。
    /// </summary>
    internal static double ExpectedSwingFactor(int columnValue)
    {
        double factor = 1.0 + columnValue * 0.01;
        return factor > 0.0 ? factor : 1.0;
    }

    /// <summary>
    /// 挥击步变速因子的期望(S47):(方案挥击速度千分 + 技能数据加项)÷ 方案挥击速度千分,和不到 1 按 1(下限 1 千分);方案速度不是正数按 1.0
    /// (这一条另有一项判据红)。在这里独立写一遍,不调生产代码的 <see cref="GroundShotPlan.SwingPermilleWith"/>。
    /// </summary>
    internal static double ExpectedBoostFactor(int planPermille, int addPermille)
    {
        if (planPermille <= 0)
        {
            return 1.0;
        }
        long sum = (long)planPermille + addPermille;
        return Math.Max(1L, sum) / (double)planPermille;
    }

    /// <summary>
    /// 在 S47 的加速链(普通链)里按 <paramref name="other"/> 的键的期望结果:自己的键是冷却(冷却检查在忙之前);无条件类(特殊射击 S46、S49)放得出;
    /// 条件类与非成员是忙。与普通链一样问取消闸门,所以这张表就是"普通链里按这个键"的表(只覆盖本批的四条与非成员,第一批的成员不在表里)。
    /// </summary>
    internal static SkillCastResult ExpectedInBoostChain(string owner, string other)
    {
        if (other == owner)
        {
            return SkillCastResult.Cooldown;
        }
        return Labels.Contains(other) && CancelsNormalChain(other) ? SkillCastResult.Cast : SkillCastResult.Busy;
    }

    /// <summary>
    /// 放出一个技能之后过了 <paramref name="elapsedMs"/> 毫秒,按它自己的键是不是"冷却内":冷却毫秒减去过去的毫秒仍比两步长(一步留给放出那一步里冷却先后更新的差,一步留给取整)才算,
    /// 否则这一步的冷却已经(或几乎)过了,技能放得出来,不是冷却内的样本——冷却比普通链短的技能(S47)在链的后几步就是这样。在这里独立写,不读槽上的剩余冷却。
    /// </summary>
    internal static bool CoolingStillRunning(int cooldownMs, int elapsedMs)
    {
        return cooldownMs - elapsedMs > 2 * StepMs;
    }

    /// <summary>
    /// 终结弹步时长的期望(毫秒):tA + tB 之差 + 尾量,尾量 = 底数 × 1000 ÷ 换弹速度千分(整数除法);没给底数用普通链的尾量分子(<see cref="GroundShotPlan.FinisherTailBaseMs"/>)。
    /// 底数为负按 0。在这里独立写一遍,不调生产代码的 <see cref="GroundShotPlan.FinisherEndMsFor"/> 与 <see cref="GroundShotPlan.FinisherEndMs"/>。
    /// </summary>
    internal static long ExpectedFinisherMs(int delayMs, int gapMs, int reloadPermille, int? baseValue)
    {
        long tail = baseValue.HasValue ? Math.Max(0, baseValue.Value) * 1000L : GroundShotPlan.FinisherTailBaseMs;
        return (long)delayMs + gapMs + tail / reloadPermille;
    }

    // ------------------------------------------------------------------ 采样记录(纯数据,测试直接构造)

    /// <summary>登记表里的一条:职业、匿名号与登记的取消类别。</summary>
    internal readonly record struct RegisteredShot(int Job, string Label, GunnerShotCancelClass Cancel);

    /// <summary>
    /// 作用域探测:本批每条规格被"不属于枪手系的职业"或"不带职业的查询"查到的次数、被它自己的职业查不到(或查到别的对象)的次数、
    /// 同一个(职业,技能号)同时登记在另一张作用域表(增益、防御姿态、投掷、普通配方)里的次数。
    /// </summary>
    internal readonly record struct ShotScopeProbe(int LeakedToOtherJobs, int LookupMisses, int ClassOverlaps);

    /// <summary>
    /// 一次特殊链的逐步时间线(下标 0 是按键那一步,每步一项):每步结束时链所在的步(链没在走是 None)、特殊标记、放行落在哪些步、子弹落在哪些步;
    /// 按键那一步结束时主角动画的帧号;链里主角的位置与朝向有没有保持;链结束后主角是否站立(回到静止)。
    /// </summary>
    internal readonly record struct ChainTimeline(IReadOnlyList<GroundShotStep> Steps, IReadOnlyList<bool> SpecialFlags, IReadOnlyList<int> ReleaseTicks, IReadOnlyList<int> BulletTicks,
        int FirstFrame, bool PositionKept, bool FacingKept, bool EndedStanding);

    /// <summary>
    /// 由时间线推出的事实(<see cref="Derive"/>):第一步与各步见没见过、步序是否只进不退且中途没有断、特殊标记是否全程为真、链是否在上限内结束、放行与子弹的个数、首帧;
    /// 挥击 2 与终结弹步的时长(毫秒 = 步数 × <see cref="StepMs"/>),放行相对终结弹步第一步的偏移(毫秒;没有放行或没见到终结弹步时无意义,判据不看)。
    /// </summary>
    internal readonly record struct ChainFacts(GroundShotStep FirstStep, bool SawSwing1, bool SawBurst, bool SawSwing2, bool SawFinisher, bool SawReload, bool OrderOk,
        bool SpecialThroughout, bool Finished, int Releases, int Bullets, int FirstFrame, int SwingMs, int FinisherMs, int ReleaseOffsetMs, bool PositionKept, bool FacingKept,
        bool EndedStanding);

    /// <summary>
    /// 特殊射击放出的那一颗子弹的快照:带不带覆盖、有效的攻击信息是不是技能伤害、率与固定值、除伤害数以外是否与模板一致。
    /// </summary>
    internal readonly record struct BulletSnap(bool HasOverride, bool SkillDamage, int Rate, int Fixed, bool OtherFieldsKept);

    /// <summary>子弹核对用的数:这次放出的子弹个数、槽上折好的率与固定值、技能数据列里读到的率与固定值(没有的列记 0)。</summary>
    internal readonly record struct BulletObs(int Count, BulletSnap Bullet, int SlotRate, int SlotFixed, int DataRate, int DataFixed);

    /// <summary>普通链子弹的计数:放出的个数、带覆盖的个数、攻击信息是技能伤害的个数。</summary>
    internal readonly record struct NormalBulletObs(int Count, int Overridden, int SkillDamage);

    /// <summary>
    /// 开枪链(或特殊链)里按键的观察:按键那一步的"被挡住 / 放出"记录(<see cref="GunnerAttackCheck.RefusalObs.InSkill"/> 在这里是"别的技能的动作起来了"),
    /// 按键前后链所在的步,按键后链还在不在、是不是特殊链,特殊链结束后攻击键仍按着、再过一步链所在的步(没有走到那一步的样本填 None)。
    /// </summary>
    internal readonly record struct SpecialCancelObs(GunnerAttackCheck.RefusalObs Press, GroundShotStep Step, GroundShotStep StepAfter, bool ChainActive, bool SpecialActive,
        GroundShotStep RestartStep);

    /// <summary>普通链一整轮(挥击 1 起到换弹结束)的观察:每一步连续占了多少个步(按出现顺序),放出的子弹数、带覆盖的个数、技能伤害的个数,特殊标记有没有出现过。</summary>
    internal readonly record struct NormalFacts(IReadOnlyList<(GroundShotStep Step, int Ticks)> Steps, int Bullets, int Overridden, int SkillDamage, bool AnySpecial);

    /// <summary>
    /// S47(挥击步变速)的一次整套观察,同一个会话里先后三轮:先走一轮普通链(基线,攻击键一直按着)、放 S47 后攻击键一直按着走一轮、再走一轮普通链;
    /// 外加开枪方案的挥击速度千分与技能数据里读到的加项(千分)。每一轮的观察与 <see cref="NormalFacts"/> 同形(逐步占了几个步、子弹数、覆盖数、特殊标记)。
    /// </summary>
    internal readonly record struct BoostObs(NormalFacts Before, NormalFacts Boosted, NormalFacts After, int PlanPermille, int AddPermille);

    /// <summary>
    /// 别名技能的独立性观察。被别名的技能先放、正在冷却时按别名技能的键:结果、是否起了特殊链、被别名技能的冷却在这一步前后的值与这一步过去的毫秒数;
    /// 别名技能先放、走完之后:被别名技能的冷却值、紧接着按被别名技能的键的结果。
    /// </summary>
    internal readonly record struct AliasObs(SkillCastResult AliasWhileSourceCooling, bool AliasInSpecial, double SourceCooldownBefore, double SourceCooldownAfter, int ElapsedMs,
        double SourceCooldownAfterAliasFirst, SkillCastResult SourceAfterAliasFirst);

    /// <summary>忙的几种情形(腾空、受伤、倒地、已在放别的技能)。</summary>
    internal enum BusyScenario
    {
        Airborne = 0,
        Hurt = 1,
        Down = 2,
        OtherSkill = 3,
    }

    // ------------------------------------------------------------------ 纯判据(不依赖游戏数据)

    /// <summary>
    /// 登记核对:每个枪手职业里本批的每个匿名号恰有一条(少一条、重复各红),没有本批以外的项(多一条红);每条的取消类别等于预期;没有登记在枪手系之外的职业下的项;
    /// 每条都带匿名号;作用域探测里三个计数都为 0。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckRegistration(IReadOnlyList<RegisteredShot> entries, IReadOnlyList<int> jobs, IReadOnlyList<string> expected, ShotScopeProbe probe)
    {
        var checks = new List<(bool Ok, string What)>();
        foreach (int job in jobs)
        {
            List<RegisteredShot> mine = entries.Where(e => e.Job == job).ToList();
            foreach (string label in expected)
            {
                List<RegisteredShot> these = mine.Where(e => e.Label == label).ToList();
                checks.Add((these.Count >= 1, "职业 " + job + " 的登记里少了 " + label));
                checks.Add((these.Count <= 1, "职业 " + job + " 的登记里 " + label + " 重复了"));
                GunnerShotCancelClass want = ExpectedCancel(label);
                checks.Add((these.All(e => e.Cancel == want), "职业 " + job + " 的 " + label + " 的取消类别不是预期的 " + want));
            }
            int extra = mine.Count(e => !expected.Contains(e.Label));
            checks.Add((extra == 0, "职业 " + job + " 的登记里多了 " + extra.ToString(CultureInfo.InvariantCulture) + " 条本批预期之外的项"));
        }
        int outside = entries.Count(e => !jobs.Contains(e.Job));
        checks.Add((outside == 0, "登记在枪手系之外的职业下的项有 " + outside.ToString(CultureInfo.InvariantCulture) + " 条"));
        int unlabeled = entries.Count(e => string.IsNullOrEmpty(e.Label));
        checks.Add((unlabeled == 0, "有 " + unlabeled.ToString(CultureInfo.InvariantCulture) + " 条登记没有匿名号"));
        checks.Add((probe.LeakedToOtherJobs == 0, "单发特殊射击的规格被别的职业或不带职业的查询查到了 " + probe.LeakedToOtherJobs.ToString(CultureInfo.InvariantCulture) + " 次"));
        checks.Add((probe.LookupMisses == 0, "单发特殊射击的规格被自己的职业查不到 " + probe.LookupMisses.ToString(CultureInfo.InvariantCulture) + " 次"));
        checks.Add((probe.ClassOverlaps == 0, "单发特殊射击的技能同时登记在另一张作用域表里 " + probe.ClassOverlaps.ToString(CultureInfo.InvariantCulture) + " 次"));
        return checks;
    }

    /// <summary>由时间线推出事实;纯函数。</summary>
    internal static ChainFacts Derive(ChainTimeline t)
    {
        IReadOnlyList<GroundShotStep> s = t.Steps;
        GroundShotStep first = s.Count > 0 ? s[0] : GroundShotStep.None;
        var sequence = new List<GroundShotStep>();
        bool seenNone = false;
        bool brokenInside = false;
        bool special = true;
        int swingTicks = 0;
        int finisherTicks = 0;
        int firstFinisher = -1;
        for (int i = 0; i < s.Count; i++)
        {
            GroundShotStep x = s[i];
            if (x == GroundShotStep.None)
            {
                seenNone = true;
                continue;
            }
            if (seenNone)
            {
                brokenInside = true;
            }
            if (sequence.Count == 0 || sequence[sequence.Count - 1] != x)
            {
                sequence.Add(x);
            }
            if (i >= t.SpecialFlags.Count || !t.SpecialFlags[i])
            {
                special = false;
            }
            if (x == GroundShotStep.Swing2)
            {
                swingTicks++;
            }
            if (x == GroundShotStep.Finisher)
            {
                finisherTicks++;
                if (firstFinisher < 0)
                {
                    firstFinisher = i;
                }
            }
        }
        bool order = !brokenInside;
        for (int i = 1; i < sequence.Count; i++)
        {
            order &= sequence[i] > sequence[i - 1];
        }
        int releaseOffset = t.ReleaseTicks.Count > 0 && firstFinisher >= 0 ? (t.ReleaseTicks[0] - firstFinisher) * StepMs : 0;
        return new ChainFacts(first, sequence.Contains(GroundShotStep.Swing1), sequence.Contains(GroundShotStep.Burst), sequence.Contains(GroundShotStep.Swing2),
            sequence.Contains(GroundShotStep.Finisher), sequence.Contains(GroundShotStep.Reload), order, special, s.Count > 0 && s[s.Count - 1] == GroundShotStep.None,
            t.ReleaseTicks.Count, t.BulletTicks.Count, t.FirstFrame, swingTicks * StepMs, finisherTicks * StepMs, releaseOffset, t.PositionKept, t.FacingKept, t.EndedStanding);
    }

    /// <summary>
    /// 链形状核对:第一步是挥击 2、没有挥击 1 与连发;进了终结弹步;步序只进不退且中途不断;换弹步有无与期望一致(该有没有、不该有却有各红);
    /// 特殊标记全程为真;链在上限内结束、结束后站立;链里主角没挪位、没转身。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckShape(ChainFacts f, bool expectReload, string name)
    {
        return new List<(bool Ok, string What)>
        {
            (f.FirstStep == GroundShotStep.Swing2, name + " 特殊链的第一步不是挥击 2(是 " + f.FirstStep + ")"),
            (!f.SawSwing1, name + " 特殊链里出现了挥击 1"),
            (!f.SawBurst, name + " 特殊链里出现了连发步"),
            (f.SawFinisher, name + " 特殊链没有走到终结弹步"),
            (f.OrderOk, name + " 特殊链的步序不是只进不退(或中途断过)"),
            (f.SawReload || !expectReload, name + " 特殊链缺换弹步"),
            (!f.SawReload || expectReload, name + " 特殊链里不该有换弹步却有"),
            (f.SpecialThroughout, name + " 特殊标记在链走的过程中丢了"),
            (f.Finished, name + " 特殊链在上限内没有结束"),
            (f.EndedStanding, name + " 特殊链结束后主角不在站立"),
            (f.PositionKept, name + " 特殊链里主角挪了位"),
            (f.FacingKept, name + " 特殊链里主角转了身"),
        };
    }

    /// <summary>
    /// 放行核对:恰好放行一次(0 次与 2 次以上各红);放行时刻相对终结弹步第一步的偏移等于 tA(<paramref name="delayMs"/>),差在一步之内(放早、放晚各红)。
    /// 没有恰好一次或没见到终结弹步时不比偏移(前面已经红了)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckRelease(ChainFacts f, int delayMs, string name)
    {
        var checks = new List<(bool Ok, string What)>
        {
            (f.Releases >= 1, name + " 特殊链没有放行"),
            (f.Releases <= 1, name + " 特殊链放行了不止一次"),
        };
        if (f.Releases == 1 && f.SawFinisher)
        {
            checks.Add((f.ReleaseOffsetMs >= delayMs - StepMs, name + " 放行早于终结弹步的 tA"));
            checks.Add((f.ReleaseOffsetMs <= delayMs + StepMs, name + " 放行晚于终结弹步的 tA"));
        }
        return checks;
    }

    /// <summary>首帧核对:按键那一步结束时主角的动画帧不早于起点帧(从更早的帧起红),也不晚于起点帧之后一帧(一步的动画推进最多越过一帧)。</summary>
    internal static List<(bool Ok, string What)> CheckFirstFrame(int firstFrame, int startFrame, string name)
    {
        return new List<(bool Ok, string What)>
        {
            (firstFrame >= startFrame, name + " 特殊链起手的帧早于起点帧"),
            (firstFrame <= startFrame + 1, name + " 特殊链起手的帧晚于起点帧一帧以上"),
        };
    }

    /// <summary>
    /// 挥击因子核对:特殊链里挥击 2 的时长(<paramref name="specialMs"/>)乘因子,等于"同方案、因子 1.0"的参照链里挥击 2 的时长(<paramref name="referenceMs"/>),差在
    /// (1 + 因子)步之内(两个时长各自按步取整,取整的方向相反);偏慢(因子没乘上或乘小了)、偏快各红;两个时长都要量得到(为正)。
    /// S47 对两个挥击步各调用一次(<paramref name="swing"/> 给出说明里的步名)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckSwingRatio(int specialMs, int referenceMs, double factor, string name, string swing = "挥击 2")
    {
        double scaled = specialMs * factor;
        double tolerance = StepMs * (1.0 + factor) + Epsilon;
        return new List<(bool Ok, string What)>
        {
            (specialMs > 0 && referenceMs > 0, name + " " + swing + " 的时长量不到"),
            (scaled - referenceMs <= tolerance, name + " " + swing + " 比因子预期的慢"),
            (referenceMs - scaled <= tolerance, name + " " + swing + " 比因子预期的快"),
        };
    }

    /// <summary>终结弹步时长核对:量到的时长(步数 × 一步毫秒)与公式值之差在一步之内(过短、过长各红;步之间的余量带进下一步,所以上下各差到一步)。</summary>
    internal static List<(bool Ok, string What)> CheckFinisherDuration(int measuredMs, long expectedMs, string name)
    {
        return new List<(bool Ok, string What)>
        {
            (measuredMs >= expectedMs - StepMs, name + " 终结弹步比公式短"),
            (measuredMs <= expectedMs + StepMs, name + " 终结弹步比公式长"),
        };
    }

    /// <summary>
    /// 子弹与伤害核对:一次特殊射击恰好一颗子弹(0 颗、2 颗以上各红);它带覆盖、是技能伤害;率与固定值等于槽上折好的值(各比低与高);
    /// 槽上折好的值等于技能数据列里的值(各比低与高);除伤害数以外与模板一致。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckBullet(BulletObs o, string name)
    {
        var checks = new List<(bool Ok, string What)>
        {
            (o.Count >= 1, name + " 一次特殊射击没有放出子弹"),
            (o.Count <= 1, name + " 一次特殊射击放出了不止一颗子弹"),
        };
        if (o.Count == 1)
        {
            checks.Add((o.Bullet.HasOverride, name + " 子弹没有带技能伤害覆盖"));
            checks.Add((o.Bullet.SkillDamage, name + " 子弹的攻击信息不是技能伤害"));
            checks.Add((o.Bullet.Rate >= o.SlotRate, name + " 子弹的伤害百分比比槽上折好的低"));
            checks.Add((o.Bullet.Rate <= o.SlotRate, name + " 子弹的伤害百分比比槽上折好的高"));
            checks.Add((o.Bullet.Fixed >= o.SlotFixed, name + " 子弹的固定伤害比槽上折好的低"));
            checks.Add((o.Bullet.Fixed <= o.SlotFixed, name + " 子弹的固定伤害比槽上折好的高"));
            checks.Add((o.Bullet.OtherFieldsKept, name + " 子弹的攻击信息除伤害数以外与模板不一致"));
        }
        checks.Add((o.SlotRate >= o.DataRate, name + " 槽上折好的伤害百分比比技能数据列低"));
        checks.Add((o.SlotRate <= o.DataRate, name + " 槽上折好的伤害百分比比技能数据列高"));
        checks.Add((o.SlotFixed >= o.DataFixed, name + " 槽上折好的固定伤害比技能数据列低"));
        checks.Add((o.SlotFixed <= o.DataFixed, name + " 槽上折好的固定伤害比技能数据列高"));
        return checks;
    }

    /// <summary>普通链子弹核对:有样本;没有带覆盖的、没有攻击信息是技能伤害的(特殊射击的覆盖不得漏到普通链的子弹上)。</summary>
    internal static List<(bool Ok, string What)> CheckNormalBullets(NormalBulletObs o, string name)
    {
        return new List<(bool Ok, string What)>
        {
            (o.Count >= 1, name + " 没有取到普通链的子弹样本"),
            (o.Overridden == 0, name + " 普通链有 " + o.Overridden.ToString(CultureInfo.InvariantCulture) + " 颗子弹带了覆盖"),
            (o.SkillDamage == 0, name + " 普通链有 " + o.SkillDamage.ToString(CultureInfo.InvariantCulture) + " 颗子弹的攻击信息是技能伤害"),
        };
    }

    /// <summary>
    /// 命中核对(只算子弹的命中):前方有样本、身后有样本;前方够得着的怪被打到(次数 &gt; 0)且没有哪个被同一次施放的那颗子弹打两次以上;身后的怪一次都没被打到。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckHits(IReadOnlyList<int> front, IReadOnlyList<int> behind, string name)
    {
        bool found = front.Any(n => n >= 1);
        int most = front.Count == 0 ? 0 : front.Max();
        return new List<(bool Ok, string What)>
        {
            (front.Count > 0 && behind.Count > 0, name + " 的前方或身后的样本没有摆出来"),
            (found, name + " 前方范围内的怪一次都没被子弹打到"),
            (most <= 1, name + " 前方的怪被同一次施放的子弹打了两次以上"),
            (behind.Sum() == 0, name + " 身后的怪被子弹打到了"),
        };
    }

    /// <summary>
    /// 取消核对(成员,允许一侧):在普通链的某一步按成员技能键 → 放出来、特殊链起来、第一步是挥击 2、耗蓝恰好一次(扣少、扣多各红)、冷却启动;
    /// 特殊链结束后攻击键仍按着,链从第 1 步重新起手。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckCancelAllowed(SpecialCancelObs o, int cost, string name)
    {
        int spent = o.Press.MpBefore - o.Press.MpAfter;
        return new List<(bool Ok, string What)>
        {
            (o.Press.Result == SkillCastResult.Cast, name + " 链里按成员技能键没有放出来(结果是 " + o.Press.Result + ")"),
            (o.SpecialActive, name + " 放出之后特殊链没有起来"),
            (o.StepAfter == GroundShotStep.Swing2, name + " 放出之后特殊链的第一步不是挥击 2(是 " + o.StepAfter + ")"),
            (spent >= cost, name + " 耗蓝扣少了"),
            (spent <= cost, name + " 耗蓝扣多了"),
            (o.Press.CooldownAfter > o.Press.CooldownBefore, name + " 冷却没有启动"),
            (o.RestartStep == GroundShotStep.Swing1, name + " 特殊链结束后攻击键没有从第 1 步重新起手"),
        };
    }

    /// <summary>
    /// 取消核对(被挡住,拒绝一侧:非成员,或成员被冷却 / 蓝量挡住):结果是期望的那一种、别的技能的动作没起来、蓝不减、冷却没被动过;
    /// 普通开枪链继续(没断、没倒退、没变成特殊链)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckCancelDenied(SpecialCancelObs o, SkillCastResult expected, string name)
    {
        List<(bool Ok, string What)> checks = GunnerAttackCheck.CheckRefusal(o.Press, expected, true, name);
        checks.Add((o.ChainActive, name + " 被挡住了开枪链却断了"));
        checks.Add((o.StepAfter >= o.Step, name + " 被挡住了开枪链却倒退了"));
        checks.Add((!o.SpecialActive, name + " 被挡住了开枪链却变成了特殊链"));
        return checks;
    }

    /// <summary>
    /// 取消核对(特殊链里按键):结果是期望的那一种(别的键是忙,自己的键是冷却)、别的技能的动作没起来、蓝不减、冷却没被动过;特殊链继续(没断、没倒退、仍是特殊链)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckCancelInSpecial(SpecialCancelObs o, SkillCastResult expected, string name)
    {
        List<(bool Ok, string What)> checks = GunnerAttackCheck.CheckRefusal(o.Press, expected, true, name);
        checks.Add((o.ChainActive, name + " 被挡住了特殊链却断了"));
        checks.Add((o.StepAfter >= o.Step, name + " 被挡住了特殊链却倒退了"));
        checks.Add((o.SpecialActive, name + " 被挡住了特殊链却不再是特殊链"));
        return checks;
    }

    /// <summary>忙的核对(腾空、受伤、倒地、已在放别的技能):按键得到忙、蓝不减、冷却没被动过、特殊链没有起来。</summary>
    internal static List<(bool Ok, string What)> CheckBusyHero(SpecialCancelObs o, string name)
    {
        List<(bool Ok, string What)> checks = GunnerAttackCheck.CheckRefusal(o.Press, SkillCastResult.Busy, true, name);
        checks.Add((!o.ChainActive && !o.SpecialActive, name + " 主角忙的时候特殊链起来了"));
        return checks;
    }

    /// <summary>
    /// 别名技能的独立性核对(S48 与 S46):被别名的技能在冷却中,别名技能照放(冷却是各自的)、起得了特殊链,放出时被别名技能的冷却没被动过(没重置、没重新启动,前后之差等于过去的毫秒数);
    /// 别名技能先放时没有启动被别名技能的冷却,被别名技能紧接着放得出。样本摆不出(被别名技能放完没进冷却)也红。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckAlias(AliasObs o, string name)
    {
        return new List<(bool Ok, string What)>
        {
            (o.AliasWhileSourceCooling == SkillCastResult.Cast, name + " 被别名的技能在冷却中时别名技能放不出来(结果是 " + o.AliasWhileSourceCooling + ")"),
            (o.AliasInSpecial, name + " 被别名的技能在冷却中时放出别名技能没有起特殊链"),
            (o.SourceCooldownBefore > 0, name + " 被别名的技能放出之后没有进冷却(冷却独立性的样本没摆出来)"),
            (Math.Abs((o.SourceCooldownBefore - o.SourceCooldownAfter) - o.ElapsedMs) <= StepMs, name + " 放别名技能时被别名技能的冷却被动过(重置或重新启动)"),
            (o.SourceCooldownAfterAliasFirst <= 0, name + " 别名技能放出后被别名技能的冷却被启动了"),
            (o.SourceAfterAliasFirst == SkillCastResult.Cast, name + " 别名技能放出后被别名技能放不出来(结果是 " + o.SourceAfterAliasFirst + ")"),
        };
    }

    /// <summary>
    /// 回归核对:特殊射击之前与之后各走一轮完整的普通链(都从挥击 1 起、五步齐全),步序与每步占的步数逐项一致、子弹数一致;
    /// 两轮的子弹都有、都不带覆盖、都不是技能伤害;特殊标记全程为假。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckRegression(NormalFacts before, NormalFacts after, string name)
    {
        GroundShotStep[] full = ChainSteps;
        return new List<(bool Ok, string What)>
        {
            (before.Steps.Select(x => x.Step).SequenceEqual(full), name + " 特殊射击之前的普通链没有走满五步"),
            (after.Steps.Select(x => x.Step).SequenceEqual(full), name + " 特殊射击之后的普通链没有走满五步"),
            (before.Steps.SequenceEqual(after.Steps), name + " 特殊射击之后普通链的步序或某一步的时长变了"),
            (before.Bullets >= 1 && after.Bullets >= 1, name + " 普通链的一轮里没有取到子弹"),
            (before.Bullets == after.Bullets, name + " 特殊射击之后普通链放出的子弹数变了"),
            (before.Overridden == 0 && after.Overridden == 0, name + " 普通链的子弹带了覆盖"),
            (before.SkillDamage == 0 && after.SkillDamage == 0, name + " 普通链的子弹的攻击信息是技能伤害"),
            (!before.AnySpecial && !after.AnySpecial, name + " 普通链里特殊标记亮了"),
        };
    }

    /// <summary>某一步在一轮观察里一共占了多少个步(没出现过是 0)。</summary>
    internal static int TicksOf(NormalFacts f, GroundShotStep step)
    {
        int n = 0;
        foreach ((GroundShotStep s, int ticks) in f.Steps)
        {
            if (s == step)
            {
                n += ticks;
            }
        }
        return n;
    }

    /// <summary>
    /// S47 链形状核对:放出后(攻击键一直按着)的一轮从挥击 1 起五步齐全、不跳步;特殊标记没亮过(起的是普通链,不是特殊链);放出了子弹,子弹数与基线的一轮相同(多、少各红),
    /// 没有带覆盖的、没有攻击信息是技能伤害的(S47 不改伤害)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckBoostShape(BoostObs o, string name)
    {
        NormalFacts b = o.Boosted;
        return new List<(bool Ok, string What)>
        {
            (b.Steps.Select(x => x.Step).SequenceEqual(ChainSteps), name + " 加速链没有从挥击 1 起走满五步"),
            (!b.AnySpecial, name + " 加速链里特殊标记亮了(S47 起的该是普通链)"),
            (b.Bullets >= 1, name + " 加速链没有放出子弹"),
            (b.Bullets >= o.Before.Bullets, name + " 加速链放出的子弹比普通链少"),
            (b.Bullets <= o.Before.Bullets, name + " 加速链放出的子弹比普通链多"),
            (b.Overridden == 0, name + " 加速链有 " + b.Overridden.ToString(CultureInfo.InvariantCulture) + " 颗子弹带了覆盖"),
            (b.SkillDamage == 0, name + " 加速链有 " + b.SkillDamage.ToString(CultureInfo.InvariantCulture) + " 颗子弹的攻击信息是技能伤害"),
        };
    }

    /// <summary>
    /// S47 时长核对:技能数据里读到的加项为正、方案的挥击速度为正;两个挥击步的时长各自乘变速因子(<see cref="ExpectedBoostFactor"/>)后等于基线那一轮的挥击步时长(<see cref="CheckSwingRatio"/>,
    /// 偏快、偏慢各红);连发、终结弹、换弹三步的时长与基线相同,差在一步之内(过短、过长各红:变速只该动两个挥击步)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckBoostDurations(BoostObs o, string name)
    {
        var checks = new List<(bool Ok, string What)>
        {
            (o.AddPermille > 0, name + " 技能数据里读到的挥击速度加项不是正数(列读错了?)"),
            (o.PlanPermille > 0, name + " 开枪方案的挥击速度不是正数"),
        };
        double factor = ExpectedBoostFactor(o.PlanPermille, o.AddPermille);
        foreach ((GroundShotStep swing, string swingName) in new[] { (GroundShotStep.Swing1, "挥击 1"), (GroundShotStep.Swing2, "挥击 2") })
        {
            checks.AddRange(CheckSwingRatio(TicksOf(o.Boosted, swing) * StepMs, TicksOf(o.Before, swing) * StepMs, factor, name, swingName));
        }
        foreach ((GroundShotStep step, string stepName) in new[] { (GroundShotStep.Burst, "连发"), (GroundShotStep.Finisher, "终结弹"), (GroundShotStep.Reload, "换弹") })
        {
            int boosted = TicksOf(o.Boosted, step);
            int baseline = TicksOf(o.Before, step);
            checks.Add((boosted >= baseline - 1, name + " 加速链的" + stepName + "步比普通链短(变速只该动挥击步)"));
            checks.Add((boosted <= baseline + 1, name + " 加速链的" + stepName + "步比普通链长(变速只该动挥击步)"));
        }
        return checks;
    }

    /// <summary>
    /// S47 取消核对(普通链的某一步按它的键,允许一侧):放出来、链在走、起的是普通链(特殊标记不亮)、第一步是挥击 1(从头起手)、耗蓝恰好一次(扣少、扣多各红)、冷却启动。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckBoostCancelAllowed(SpecialCancelObs o, int cost, string name)
    {
        int spent = o.Press.MpBefore - o.Press.MpAfter;
        return new List<(bool Ok, string What)>
        {
            (o.Press.Result == SkillCastResult.Cast, name + " 链里按它的键没有放出来(结果是 " + o.Press.Result + ")"),
            (o.ChainActive, name + " 放出之后加速链没有起来"),
            (!o.SpecialActive, name + " 放出之后起的是特殊链(应是普通链)"),
            (o.StepAfter == GroundShotStep.Swing1, name + " 放出之后加速链的第一步不是挥击 1(是 " + o.StepAfter + ")"),
            (spent >= cost, name + " 耗蓝扣少了"),
            (spent <= cost, name + " 耗蓝扣多了"),
            (o.Press.CooldownAfter > o.Press.CooldownBefore, name + " 冷却没有启动"),
        };
    }

    // ------------------------------------------------------------------ 采样:会话来源与操作

    /// <summary>造会话的请求:主角有没有生命魔法;学哪几条技能(按顺序各占一个快捷格);怪物摆在主角出生点朝向一侧的哪些距离上(像素,同一深度)。</summary>
    internal readonly record struct SpecialRequest(bool Vitals, IReadOnlyList<string> Learn, IReadOnlyList<int> MonsterDx);

    /// <summary>
    /// 一个(职业 × 枪)格子的会话来源:<see cref="Make"/> 造会话(联网主角穿这把枪、学会请求里的技能,各占一个快捷格),<see cref="Ids"/> 给出匿名号对应的技能号(只在内存里用,不打印)。
    /// 命令行用本机数据造,测试用合成世界造。
    /// </summary>
    internal sealed class SpecialWorld
    {
        public int Job;
        public string Name = "";
        public Func<SpecialRequest, RoomCombatSession?> Make = _ => null;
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

    /// <summary>一次会话的操作封装:每步先把怪物钉在出生位置(不让它们走开),再推进一步。</summary>
    private sealed class Probe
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
            // 房间里的可破坏物件先全部打碎:子弹的命中数(HeroShotHits)里物件与怪物是一起算的,物件挡在前后会把"前方的怪被打到"、"身后的怪没被打到"的核对污染
            // (本机数据的副本房间里有物件:不打碎时子弹朝身后打也会打中背后的物件,命中数不为 0;合成世界的房间没有物件,这一步不起作用)
            foreach (BreakableObject b in session.Breakables)
            {
                b.Object.Destroy();
            }
        }

        public RoomCombatSession S { get; }

        public TownHero Hero => S.Hero;

        /// <summary>已经推进的步数(每次 <see cref="Tick"/> 一步,<see cref="Idle"/> 也算):冷却内的样本拿它算"放出之后过去了多少毫秒"。</summary>
        public int Ticks { get; private set; }

        public void Tick(SkillKeys cast = SkillKeys.None, bool press = false, bool held = false, bool jump = false)
        {
            foreach ((IActEntity entity, float x, float y) in _pins)
            {
                entity.ForcePosition(x, y, 0f);
            }
            S.SkillsHeld = held ? SkillKeys.Attack : SkillKeys.None;
            S.Update(StepMs, 0, 0, press, jump, cast);
            Ticks++;
        }

        public void Idle(int steps, bool held = false)
        {
            for (int i = 0; i < steps; i++)
            {
                Tick(held: held);
            }
        }
    }

    private static Probe Open(SpecialWorld w, bool vitals, IReadOnlyList<string> learn, params int[] monsterDx)
    {
        RoomCombatSession? s = w.Make(new SpecialRequest(vitals, learn, monsterDx));
        if (s == null)
        {
            throw new SampleFailed("带怪物的会话造不出");
        }
        return new Probe(s);
    }

    /// <summary>
    /// 放出之后"这条技能自己的链起来了":S47 起的是普通链(链在走、特殊标记不亮),别的技能起特殊链。
    /// </summary>
    private static bool InChain(TownHero hero, string label)
    {
        return IsBoost(label) ? hero.GroundShotActive && !hero.GroundShotSpecialActive : hero.GroundShotSpecialActive;
    }

    private static HeroSkillSlot SlotOf(Probe p, SpecialWorld w, string label)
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

    /// <summary>
    /// 放出来该耗的魔法值(期望值):别名技能取被别名那一条的槽自己的耗蓝(S48 借 S46 的),别的技能取自己的。
    /// 不读槽上的 <see cref="HeroSkillSlot.EffectiveConsumeMp"/>:检查不拿被测的实现给自己出期望值(别名耗成自己的 0 要红)。
    /// </summary>
    private static int CostOf(Probe p, SpecialWorld w, string label, HeroSkillSlot slot)
    {
        return IsAlias(label) ? SlotOf(p, w, AliasSourceLabel).ConsumeMp : slot.ConsumeMp;
    }

    private static HeroVitals VitalsOf(Probe p)
    {
        return p.S.Vitals ?? throw new SampleFailed("主角没有生命魔法值");
    }

    /// <summary>走到开枪链结束为止(最多 <see cref="ChainCap"/> 步);<paramref name="held"/> 为真时攻击键一直按着。返回走了几步。</summary>
    private static int RunOutChain(Probe p, bool held = false)
    {
        int n = 0;
        while (p.Hero.GroundShotActive)
        {
            if (++n > ChainCap)
            {
                throw new SampleFailed("开枪链一直没有结束");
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

    private static IReadOnlyList<string> One(string label) => new[] { label };

    // ------------------------------------------------------------------ 采样:登记(不读本机数据)

    /// <summary>登记核对的采样:默认表里本批(单发特殊射击)的全部项,与作用域探测。</summary>
    internal static (List<RegisteredShot> Entries, ShotScopeProbe Probe) SampleRegistration(SkillRecipes recipes)
    {
        var entries = new List<RegisteredShot>();
        int leaked = 0;
        int misses = 0;
        int overlaps = 0;
        IEnumerable<int> others = Enumerable.Range(0, 11).Where(j => !JobCombatProfile.IsGunner(j));
        foreach (JobShotEntry e in recipes.AllJobShots)
        {
            int id = e.Spec.SkillId;
            entries.Add(new RegisteredShot(e.Job, e.Label, recipes.ShotCancelOf(e.Job, id)));
            foreach (int other in others)
            {
                if (recipes.FindShot(other, id) != null)
                {
                    leaked++;
                }
            }
            if (recipes.FindShot(-1, id) != null)
            {
                leaked++;
            }
            if (!ReferenceEquals(recipes.FindShot(e.Job, id), e.Spec))
            {
                misses++;
            }
            overlaps += recipes.AllJobBuffs.Count(x => x.Job == e.Job && x.Recipe.SkillId == id);
            overlaps += recipes.AllJobGuards.Count(x => x.Job == e.Job && x.Recipe.SkillId == id);
            overlaps += recipes.AllJobThrows.Count(x => x.Job == e.Job && x.Recipe.SkillId == id);
            overlaps += recipes.AllJobRecipes.Count(x => x.Job == e.Job && x.Recipe.SkillId == id);
        }
        return (entries, new ShotScopeProbe(leaked, misses, overlaps));
    }

    // ------------------------------------------------------------------ 采样:放出

    /// <summary>满蓝放一次、在冷却内再按一次、等特殊链结束:放出观察与冷却内再按的观察。进"技能动作"在这里指特殊链起来了。</summary>
    internal static (GunnerAttackCheck.CastObs Cast, GunnerAttackCheck.RefusalObs Again) SampleCast(SpecialWorld w, string label)
    {
        Probe p = Open(w, true, LearnFor(label), w.FarDx);
        HeroSkillSlot slot = SlotOf(p, w, label);
        HeroVitals v = VitalsOf(p);
        p.Idle(SettleSteps);
        v.Restore();
        int mpBefore = v.Mp;
        p.Tick(cast: slot.Key);
        SkillCastResult result = p.S.Skills.LastCastResult;
        bool inSkill = InChain(p.Hero, label);
        int mpAfter = v.Mp;
        double cooldownAfter = slot.CooldownLeftMs;
        p.Idle(AgainDelaySteps);
        int mpBeforeAgain = v.Mp;
        double cooldownBeforeAgain = slot.CooldownLeftMs;
        p.Tick(cast: slot.Key);
        var again = new GunnerAttackCheck.RefusalObs(p.S.Skills.LastCastResult, p.Hero.Motion == HeroMotion.Skill, mpBeforeAgain, v.Mp, cooldownBeforeAgain, slot.CooldownLeftMs, StepMs);
        RunOutChain(p);
        var cast = new GunnerAttackCheck.CastObs(result, inSkill, mpBefore, mpAfter, v.Mp, CostOf(p, w, label, slot), cooldownAfter, slot.CooldownMs);
        return (cast, again);
    }

    /// <summary>魔法值的两个边界:恰等于耗蓝(放得出,放完恰好扣光)与比耗蓝少一点(放不出,不动冷却)。</summary>
    internal static (GunnerAttackCheck.CastObs Exact, GunnerAttackCheck.RefusalObs Short) SampleMpEdges(SpecialWorld w, string label)
    {
        Probe exact = Open(w, true, LearnFor(label), w.FarDx);
        HeroSkillSlot slot = SlotOf(exact, w, label);
        HeroVitals v = VitalsOf(exact);
        int cost = CostOf(exact, w, label, slot);
        if (cost < 1)
        {
            throw new SampleFailed("登记的耗蓝不是正数,魔法值边界摆不出");
        }
        exact.Idle(SettleSteps);
        v.Restore();
        DrainMpTo(exact, cost);
        int before = v.Mp;
        exact.Tick(cast: slot.Key);
        var edge = new GunnerAttackCheck.CastObs(exact.S.Skills.LastCastResult, InChain(exact.Hero, label), before, v.Mp, v.Mp, cost, slot.CooldownLeftMs, slot.CooldownMs);

        Probe low = Open(w, true, LearnFor(label), w.FarDx);
        HeroSkillSlot lowSlot = SlotOf(low, w, label);
        HeroVitals lowVitals = VitalsOf(low);
        low.Idle(SettleSteps);
        lowVitals.Restore();
        DrainMpTo(low, cost - 1);
        int lowBefore = lowVitals.Mp;
        double cooldownBefore = lowSlot.CooldownLeftMs;
        low.Tick(cast: lowSlot.Key);
        var refused = new GunnerAttackCheck.RefusalObs(low.S.Skills.LastCastResult, InChain(low.Hero, label), lowBefore, lowVitals.Mp, cooldownBefore, lowSlot.CooldownLeftMs, 0);
        return (edge, refused);
    }

    /// <summary>
    /// 主角忙的时候按键:腾空(跳一下再按)、受伤、倒地、已在放别的技能(先放一条第一批的身体命中技能再按);记按键那一步的结果与状态。
    /// </summary>
    internal static SpecialCancelObs SampleBusy(SpecialWorld w, string label, BusyScenario scenario)
    {
        var learn = new List<string>(LearnFor(label));
        if (scenario == BusyScenario.OtherSkill)
        {
            learn.Add(GunnerAttackCheck.MemberLabels[1]);
        }
        Probe p = Open(w, true, learn, w.FarDx);
        HeroSkillSlot slot = SlotOf(p, w, label);
        HeroVitals v = VitalsOf(p);
        p.Idle(SettleSteps);
        v.Restore();
        switch (scenario)
        {
            case BusyScenario.Airborne:
                p.Tick(jump: true);
                p.Idle(1);
                if (!p.Hero.IsAirborne)
                {
                    throw new SampleFailed("主角跳不起来");
                }
                break;
            case BusyScenario.Hurt:
                p.Hero.BeginHurt(100, 0, 100, false);
                if (!p.Hero.IsHurt)
                {
                    throw new SampleFailed("主角进不了受伤");
                }
                break;
            case BusyScenario.Down:
                p.Hero.BeginDown();
                if (!p.Hero.IsDown)
                {
                    throw new SampleFailed("主角进不了倒地");
                }
                break;
            default:
                HeroSkillSlot other = SlotOf(p, w, GunnerAttackCheck.MemberLabels[1]);
                p.Tick(cast: other.Key);
                if (p.S.Skills.LastCastResult != SkillCastResult.Cast || p.Hero.Motion != HeroMotion.Skill)
                {
                    throw new SampleFailed("别的技能放不出来");
                }
                break;
        }
        v.Restore();
        int mpBefore = v.Mp;
        double cooldownBefore = slot.CooldownLeftMs;
        p.Tick(cast: slot.Key);
        var press = new GunnerAttackCheck.RefusalObs(p.S.Skills.LastCastResult, InChain(p.Hero, label), mpBefore, v.Mp, cooldownBefore, slot.CooldownLeftMs, StepMs);
        return new SpecialCancelObs(press, GroundShotStep.None, p.Hero.GroundShotStep, p.Hero.GroundShotActive, p.Hero.GroundShotSpecialActive, GroundShotStep.None);
    }

    /// <summary>
    /// 别名技能在"被别名的技能没学会"时按键(只学别名技能自己,魔法值补满):按键那一步的结果与状态;期望是没绑定、什么也没动。
    /// </summary>
    internal static GunnerAttackCheck.RefusalObs SampleAliasWithoutSource(SpecialWorld w, string label)
    {
        Probe p = Open(w, true, One(label), w.FarDx);
        HeroSkillSlot slot = SlotOf(p, w, label);
        HeroVitals v = VitalsOf(p);
        p.Idle(SettleSteps);
        v.Restore();
        int mpBefore = v.Mp;
        double cooldownBefore = slot.CooldownLeftMs;
        p.Tick(cast: slot.Key);
        return new GunnerAttackCheck.RefusalObs(p.S.Skills.LastCastResult, p.Hero.GroundShotSpecialActive || p.Hero.GroundShotActive, mpBefore, v.Mp, cooldownBefore, slot.CooldownLeftMs, StepMs);
    }

    /// <summary>
    /// 别名技能与被别名技能的冷却独立性:(一)被别名的技能先放、走完、冷却中,按别名技能的键;(二)另起一个会话,别名技能先放、走完,看被别名技能的冷却,再按被别名技能的键。
    /// 每次放之前魔法值补满(这里只看冷却,不看耗蓝)。
    /// </summary>
    internal static AliasObs SampleAliasIndependence(SpecialWorld w, string label)
    {
        Probe first = Open(w, true, LearnFor(label), w.FarDx);
        HeroSkillSlot alias = SlotOf(first, w, label);
        HeroSkillSlot source = SlotOf(first, w, AliasSourceLabel);
        HeroVitals v = VitalsOf(first);
        first.Idle(SettleSteps);
        v.Restore();
        first.Tick(cast: source.Key);
        if (first.S.Skills.LastCastResult != SkillCastResult.Cast)
        {
            throw new SampleFailed(AliasSourceLabel + " 放不出来(结果是 " + first.S.Skills.LastCastResult + ")");
        }
        RunOutChain(first);
        first.Idle(SettleSteps);
        v.Restore();
        double sourceBefore = source.CooldownLeftMs;
        first.Tick(cast: alias.Key);
        SkillCastResult aliasResult = first.S.Skills.LastCastResult;
        bool inSpecial = first.Hero.GroundShotSpecialActive;
        double sourceAfter = source.CooldownLeftMs;

        Probe second = Open(w, true, LearnFor(label), w.FarDx);
        HeroSkillSlot alias2 = SlotOf(second, w, label);
        HeroSkillSlot source2 = SlotOf(second, w, AliasSourceLabel);
        HeroVitals v2 = VitalsOf(second);
        second.Idle(SettleSteps);
        v2.Restore();
        second.Tick(cast: alias2.Key);
        if (second.S.Skills.LastCastResult != SkillCastResult.Cast)
        {
            throw new SampleFailed(label + " 放不出来(结果是 " + second.S.Skills.LastCastResult + ")");
        }
        RunOutChain(second);
        second.Idle(SettleSteps);
        double sourceAfterAliasFirst = source2.CooldownLeftMs;
        v2.Restore();
        second.Tick(cast: source2.Key);
        return new AliasObs(aliasResult, inSpecial, sourceBefore, sourceAfter, StepMs, sourceAfterAliasFirst, second.S.Skills.LastCastResult);
    }

    // ------------------------------------------------------------------ 采样:链

    /// <summary>一次特殊链的整段观察:逐步时间线、放出的子弹快照、算出的开枪方案、技能槽。</summary>
    internal sealed class ChainRun
    {
        public ChainTimeline Timeline;
        public List<BulletSnap> Bullets = new();
        public GroundShotPlan Plan = null!;
        public int Cost;
        public int SlotRate;
        public int SlotFixed;
        public int DataRate;
        public int DataFixed;
        public int FactorColumn;
        public int FinisherBase = -1;
    }

    private static BulletSnap Snapshot(HeroProjectile b)
    {
        HeroStrikeInfo s = b.Strike;
        HeroStrikeInfo t = b.Template.Strike;
        return new BulletSnap(b.StrikeOverride.HasValue, s.IsSkillDamage, s.SkillRatePercent, s.SkillFixed, s.WithSkillDamage(0, 0).Equals(t.WithSkillDamage(0, 0)));
    }

    /// <summary>某条技能的数据列在技能数据里的取值(按匿名号用引擎常量的列号读);没有这一项的列记 0。</summary>
    private static (int Rate, int Fixed, int FactorColumn, int FinisherBase) DataColumns(HeroSkillSlot slot, string label, HeroSkillSlot? source)
    {
        SkillDef? def = slot.Def;
        if (def == null)
        {
            return (0, 0, 0, -1);
        }
        if (label == "S49")
        {
            return (def.GetLevel(slot.Level, GunnerSpecialRules.S49RateColumn, false), def.GetLevel(slot.Level, GunnerSpecialRules.S49FixedColumn, false), 0,
                def.GetStatic(GunnerSpecialRules.S49FinisherBaseStaticIndex, false));
        }
        if (label == "S48")
        {
            // 伤害百分比取 S48 自己的第 0 列;挥击因子取被别名的 S46 那一槽的第 1 列与 S46 的等级(不是 S48 自己的)
            SkillDef? sourceDef = source?.Def;
            int factorColumn = source == null || sourceDef == null ? 0 : sourceDef.GetLevel(source.Level, GunnerSpecialRules.S46SwingFactorColumn, false);
            return (def.GetLevel(slot.Level, GunnerSpecialRules.S48RateColumn, false), 0, factorColumn, -1);
        }
        return (def.GetLevel(slot.Level, GunnerSpecialRules.S46RateColumn, false), 0, def.GetLevel(slot.Level, GunnerSpecialRules.S46SwingFactorColumn, false), -1);
    }

    /// <summary>
    /// 空房间(远处有一个钉住的怪物,主角有生命魔法值)里站着放一次这条技能,逐步记下链的时间线:每步链所在的步、特殊标记、放行与子弹落在哪一步、按键那一步的动画帧;
    /// 走到链结束(最多 <see cref="ChainCap"/> 步)。放出来的子弹快照放进 <see cref="ChainRun.Bullets"/>。
    /// </summary>
    internal static ChainRun SampleChain(SpecialWorld w, string label)
    {
        Probe p = Open(w, true, LearnFor(label), w.FarDx);
        HeroSkillSlot slot = SlotOf(p, w, label);
        HeroSkillSlot? source = IsAlias(label) ? SlotOf(p, w, AliasSourceLabel) : null;
        HeroVitals v = VitalsOf(p);
        p.Idle(SettleSteps);
        v.Restore();
        GroundShotPlan? plan = p.S.Skills.ShotPlanProbe?.Invoke(p.Hero);
        if (plan == null)
        {
            throw new SampleFailed("开枪方案算不出来");
        }
        var run = new ChainRun { Plan = plan, Cost = CostOf(p, w, label, slot), SlotRate = slot.ShotRatePercent, SlotFixed = slot.ShotFixed };
        (run.DataRate, run.DataFixed, run.FactorColumn, run.FinisherBase) = DataColumns(slot, label, source);
        double x0 = p.Hero.X;
        double y0 = p.Hero.Y;
        bool left0 = p.Hero.FacingLeft;
        long releases = p.Hero.GroundShotReleases;
        int fired = p.S.HeroShotsFired;
        var steps = new List<GroundShotStep>();
        var specials = new List<bool>();
        var releaseTicks = new List<int>();
        var bulletTicks = new List<int>();
        int firstFrame = -1;
        for (int i = 0; i < ChainCap; i++)
        {
            p.Tick(cast: i == 0 ? slot.Key : SkillKeys.None);
            if (i == 0)
            {
                if (p.S.Skills.LastCastResult != SkillCastResult.Cast)
                {
                    throw new SampleFailed(label + " 放不出来(结果是 " + p.S.Skills.LastCastResult + ")");
                }
                firstFrame = p.Hero.CurrentFrame;
            }
            steps.Add(p.Hero.GroundShotStep);
            specials.Add(p.Hero.GroundShotSpecialActive);
            if (p.Hero.GroundShotReleases > releases)
            {
                releaseTicks.Add(i);
                releases = p.Hero.GroundShotReleases;
            }
            int newShots = p.S.HeroShotsFired - fired;
            fired = p.S.HeroShotsFired;
            for (int k = 0; k < newShots; k++)
            {
                bulletTicks.Add(i);
                int index = p.S.HeroShots.Count - newShots + k;
                if (index >= 0 && index < p.S.HeroShots.Count)
                {
                    run.Bullets.Add(Snapshot(p.S.HeroShots[index]));
                }
            }
            if (p.Hero.GroundShotStep == GroundShotStep.None)
            {
                break;
            }
        }
        bool kept = Math.Abs(p.Hero.X - x0) <= PositionTolerancePx && Math.Abs(p.Hero.Y - y0) <= PositionTolerancePx;
        run.Timeline = new ChainTimeline(steps, specials, releaseTicks, bulletTicks, firstFrame, kept, p.Hero.FacingLeft == left0, !p.Hero.GroundShotActive && p.Hero.Motion == HeroMotion.Rest);
        return run;
    }

    /// <summary>
    /// "同方案、因子 1.0"的参照链:不经技能、直接请主角起一条因子为 1.0 的特殊链(与技能放出的链同一个起点帧、同一份开枪方案),量挥击 2 占的毫秒(步数 × 一步)。
    /// </summary>
    internal static int SampleReferenceSwing(SpecialWorld w, string label)
    {
        Probe p = Open(w, false, One(label), w.FarDx);
        p.Idle(SettleSteps);
        if (!w.Ids.TryGetValue(label, out int id))
        {
            throw new SampleFailed(label + " 没有技能号");
        }
        if (!p.Hero.BeginSpecialShot(new SpecialShotPlan(id, 1.0, null, false), 0, 0))
        {
            throw new SampleFailed("因子 1.0 的参照链起不来");
        }
        int n = 0;
        for (int i = 0; i < ChainCap; i++)
        {
            p.Tick();
            if (p.Hero.GroundShotStep != GroundShotStep.Swing2)
            {
                break;
            }
            n++;
        }
        return n * StepMs;
    }

    // ------------------------------------------------------------------ 采样:普通链(回归)

    /// <summary>
    /// 从静止起按下并一直按着攻击键,走完一整轮普通链(从挥击 1 起,直到走过换弹步),逐步记每一步连续占了几个步、放出的子弹快照、特殊标记有没有亮过;
    /// 走完之后松开攻击键、等链结束。最多看 <see cref="ChainCap"/> 步。<paramref name="cast"/> 不为空时第 0 步放那条技能的键(S47 的加速链),不再按攻击键起手。
    /// </summary>
    private static NormalFacts RunNormalCycle(Probe p, SkillKeys cast = SkillKeys.None)
    {
        var steps = new List<(GroundShotStep Step, int Ticks)>();
        int bullets = 0;
        int overridden = 0;
        int skillDamage = 0;
        bool anySpecial = false;
        int fired = p.S.HeroShotsFired;
        bool sawReload = false;
        for (int i = 0; i < ChainCap; i++)
        {
            if (i == 0)
            {
                // 默认按下攻击键起手;给了技能键就改成放那条技能(攻击键同一步起一直按着)
                p.Tick(cast: cast, press: cast == SkillKeys.None, held: true);
                if (cast != SkillKeys.None && p.S.Skills.LastCastResult != SkillCastResult.Cast)
                {
                    throw new SampleFailed("放不出来(结果是 " + p.S.Skills.LastCastResult + ")");
                }
            }
            else
            {
                p.Tick(held: true);
            }
            GroundShotStep step = p.Hero.GroundShotStep;
            anySpecial |= p.Hero.GroundShotSpecialActive;
            int newShots = p.S.HeroShotsFired - fired;
            fired = p.S.HeroShotsFired;
            for (int k = 0; k < newShots; k++)
            {
                bullets++;
                int index = p.S.HeroShots.Count - newShots + k;
                if (index >= 0 && index < p.S.HeroShots.Count)
                {
                    BulletSnap b = Snapshot(p.S.HeroShots[index]);
                    overridden += b.HasOverride ? 1 : 0;
                    skillDamage += b.SkillDamage ? 1 : 0;
                }
            }
            if (step == GroundShotStep.Reload)
            {
                sawReload = true;
            }
            else if (sawReload)
            {
                break;
            }
            if (step == GroundShotStep.None)
            {
                break;
            }
            if (steps.Count > 0 && steps[steps.Count - 1].Step == step)
            {
                steps[steps.Count - 1] = (step, steps[steps.Count - 1].Ticks + 1);
            }
            else
            {
                steps.Add((step, 1));
            }
        }
        RunOutChain(p);
        return new NormalFacts(steps, bullets, overridden, skillDamage, anySpecial);
    }

    /// <summary>回归采样:同一个会话里,先走一轮普通链,再放一次特殊射击(站着放、走完),再走一轮普通链;返回前后两轮的观察与中间那颗特殊子弹的快照个数。</summary>
    internal static (NormalFacts Before, NormalFacts After, int SpecialBullets) SampleRegression(SpecialWorld w, string label)
    {
        Probe p = Open(w, true, LearnFor(label), w.FarDx);
        HeroSkillSlot slot = SlotOf(p, w, label);
        HeroVitals v = VitalsOf(p);
        p.Idle(SettleSteps);
        v.Restore();
        NormalFacts before = RunNormalCycle(p);
        p.Idle(SettleSteps);
        v.Restore();
        int fired = p.S.HeroShotsFired;
        p.Tick(cast: slot.Key);
        if (p.S.Skills.LastCastResult != SkillCastResult.Cast)
        {
            throw new SampleFailed(label + " 放不出来(结果是 " + p.S.Skills.LastCastResult + ")");
        }
        RunOutChain(p);
        int special = p.S.HeroShotsFired - fired;
        p.Idle(SettleSteps);
        NormalFacts after = RunNormalCycle(p);
        return (before, after, special);
    }

    /// <summary>普通链子弹的计数:从回归采样的两轮观察里合起来。</summary>
    internal static NormalBulletObs NormalBulletsOf(NormalFacts before, NormalFacts after)
    {
        return new NormalBulletObs(before.Bullets + after.Bullets, before.Overridden + after.Overridden, before.SkillDamage + after.SkillDamage);
    }

    /// <summary>
    /// S47 的整套采样:同一个会话里先走一轮普通链(基线)、再放 S47 并让攻击键一直按着走一轮(第 0 步放技能而不是按攻击键)、最后再走一轮普通链;
    /// 外加开枪方案的挥击速度千分与技能数据里读到的加项(按引擎常量的列号读,没有数据记 0)。魔法值每轮之前补满。
    /// </summary>
    internal static BoostObs SampleBoost(SpecialWorld w, string label)
    {
        Probe p = Open(w, true, LearnFor(label), w.FarDx);
        HeroSkillSlot slot = SlotOf(p, w, label);
        HeroVitals v = VitalsOf(p);
        p.Idle(SettleSteps);
        v.Restore();
        GroundShotPlan? plan = p.S.Skills.ShotPlanProbe?.Invoke(p.Hero);
        if (plan == null)
        {
            throw new SampleFailed("开枪方案算不出来");
        }
        int add = slot.Def == null ? 0 : slot.Def.GetLevel(slot.Level, GunnerSpecialRules.S47SwingAddColumn, false);
        NormalFacts before = RunNormalCycle(p);
        p.Idle(SettleSteps);
        v.Restore();
        NormalFacts boosted = RunNormalCycle(p, slot.Key);
        p.Idle(SettleSteps);
        v.Restore();
        NormalFacts after = RunNormalCycle(p);
        return new BoostObs(before, boosted, after, plan.SwingPermille, add);
    }

    // ------------------------------------------------------------------ 采样:命中

    /// <summary>
    /// 一个怪物摆在主角前方 <paramref name="gap"/> 像素(<paramref name="behind"/> 为真时主角先转身背对它)、主角没有生命魔法值,先站稳,站着放一次技能,走完特殊链再看
    /// <see cref="FlightSteps"/> 步;返回这一次施放里子弹的命中次数(<see cref="RoomCombatSession.HeroShotHits"/> 的增量,不含近战挥击的命中)。
    /// </summary>
    internal static int SampleHitCount(SpecialWorld w, string label, int gap, bool behind)
    {
        Probe p = Open(w, false, LearnFor(label), gap);
        HeroSkillSlot slot = SlotOf(p, w, label);
        p.Idle(HitSettleSteps);
        if (behind)
        {
            p.Hero.TurnTo(!p.Hero.FacingLeft);
        }
        int before = p.S.HeroShotHits;
        p.Tick(cast: slot.Key);
        if (p.S.Skills.LastCastResult != SkillCastResult.Cast)
        {
            throw new SampleFailed(label + " 放不出来(结果是 " + p.S.Skills.LastCastResult + ")");
        }
        RunOutChain(p);
        p.Idle(FlightSteps);
        return p.S.HeroShotHits - before;
    }

    /// <summary>命中观察:前方每个候选距离各摆一个怪;身后摆在够得着的最远距离(都够不着时取第一个候选距离)上、主角背对它。</summary>
    internal static (List<int> Front, List<int> Behind) SampleHits(SpecialWorld w, string label)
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
        return (front, new List<int> { SampleHitCount(w, label, behindGap, true) });
    }

    // ------------------------------------------------------------------ 采样:取消

    /// <summary>怎么按键:成员(允许)、非成员(拒绝)、成员在冷却内(拒绝)、成员魔法不足(拒绝)。</summary>
    internal enum CancelMode
    {
        Member = 0,
        Outsider = 1,
        Cooling = 2,
        NoMp = 3,
    }

    /// <summary>
    /// 普通开枪链里按键的一次探测:远处一个怪物、主角有生命魔法值;(冷却内的模式先放一次这个技能并等特殊链结束)起一轮普通链(第 0 步按下并一直按着攻击键),走到链进入
    /// <paramref name="step"/>;(魔法不足的模式把魔法值压到耗蓝的一半)下一步按下 <paramref name="label"/> 的键;记按键那一步的结果与前后状态。
    /// 成员放出来了就走到特殊链结束再多走一步,看链有没有从第 1 步重新起手。
    /// </summary>
    internal static (SpecialCancelObs Obs, int Cost) SampleCancel(SpecialWorld w, string label, GroundShotStep step, CancelMode mode)
    {
        (SpecialCancelObs obs, int cost, _, _) = SampleCancelCore(w, label, step, mode);
        return (obs, cost);
    }

    /// <summary>
    /// 冷却内取消的探测(<see cref="CancelMode.Cooling"/>):同 <see cref="SampleCancel"/>,另返回"放出那一步结束到按键这一步之前过去了多少毫秒"与这个技能的冷却毫秒——
    /// 调用方用 <see cref="CoolingStillRunning"/> 判断这一步的冷却是不是还没过:技能的冷却比普通链短时(S47),链的后几步按它自己的键本来就放得出来,不是冷却内的样本。
    /// </summary>
    internal static (SpecialCancelObs Obs, int ElapsedMs, int CooldownMs) SampleCooling(SpecialWorld w, string label, GroundShotStep step)
    {
        (SpecialCancelObs obs, _, int elapsedMs, int cooldownMs) = SampleCancelCore(w, label, step, CancelMode.Cooling);
        return (obs, elapsedMs, cooldownMs);
    }

    private static (SpecialCancelObs Obs, int Cost, int ElapsedMs, int CooldownMs) SampleCancelCore(SpecialWorld w, string label, GroundShotStep step, CancelMode mode)
    {
        Probe p = Open(w, true, LearnFor(label), w.FarDx);
        HeroSkillSlot slot = SlotOf(p, w, label);
        HeroVitals v = VitalsOf(p);
        p.Idle(SettleSteps);
        v.Restore();
        int cost = CostOf(p, w, label, slot);
        int castTick = 0;
        if (mode == CancelMode.Cooling)
        {
            p.Tick(cast: slot.Key);
            if (p.S.Skills.LastCastResult != SkillCastResult.Cast)
            {
                throw new SampleFailed(label + " 的冷却内样本放不出第一次(结果是 " + p.S.Skills.LastCastResult + ")");
            }
            castTick = p.Ticks;
            RunOutChain(p);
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
            DrainMpTo(p, cost / 2);
        }
        int mpBefore = v.Mp;
        double cooldownBefore = slot.CooldownLeftMs;
        int elapsedMs = mode == CancelMode.Cooling ? (p.Ticks - castTick) * StepMs : 0;
        p.Tick(cast: slot.Key, held: true);
        SkillCastResult result = p.S.Skills.LastCastResult;
        var press = new GunnerAttackCheck.RefusalObs(result, p.Hero.Motion == HeroMotion.Skill, mpBefore, v.Mp, cooldownBefore, slot.CooldownLeftMs, StepMs);
        bool active = p.Hero.GroundShotActive;
        bool special = p.Hero.GroundShotSpecialActive;
        GroundShotStep after = p.Hero.GroundShotStep;
        GroundShotStep restart = GroundShotStep.None;
        if (result == SkillCastResult.Cast && special)
        {
            int n = 0;
            while (p.Hero.GroundShotSpecialActive)
            {
                if (++n > ChainCap)
                {
                    throw new SampleFailed("特殊链一直没有结束");
                }
                p.Tick(held: true);
            }
            p.Tick(held: true);
            restart = p.Hero.GroundShotStep;
        }
        return (new SpecialCancelObs(press, step, after, active, special, restart), cost, elapsedMs, slot.CooldownMs);
    }

    /// <summary>
    /// 特殊链里按键的一次探测:站着放 <paramref name="owner"/>,走到特殊链进入 <paramref name="step"/>;魔法值补满,下一步按下 <paramref name="other"/> 的键
    /// (<paramref name="other"/> 与 <paramref name="owner"/> 相同就是按它自己的键);记按键那一步的结果与前后状态。
    /// </summary>
    internal static SpecialCancelObs SampleCancelInSpecial(SpecialWorld w, string owner, GroundShotStep step, string other)
    {
        var learn = new List<string>(LearnFor(owner));
        foreach (string extra in LearnFor(other))
        {
            if (!learn.Contains(extra))
            {
                learn.Add(extra);
            }
        }
        Probe p = Open(w, true, learn, w.FarDx);
        HeroSkillSlot ownerSlot = SlotOf(p, w, owner);
        HeroSkillSlot otherSlot = SlotOf(p, w, other);
        HeroVitals v = VitalsOf(p);
        p.Idle(SettleSteps);
        v.Restore();
        p.Tick(cast: ownerSlot.Key);
        if (p.S.Skills.LastCastResult != SkillCastResult.Cast)
        {
            throw new SampleFailed(owner + " 放不出来(结果是 " + p.S.Skills.LastCastResult + ")");
        }
        int guard = 0;
        while (p.Hero.GroundShotStep != step)
        {
            if (++guard > ChainCap || !p.Hero.GroundShotActive)
            {
                throw new SampleFailed("特殊链走不到 " + step + " 步");
            }
            p.Tick();
        }
        v.Restore();
        int mpBefore = v.Mp;
        double cooldownBefore = otherSlot.CooldownLeftMs;
        p.Tick(cast: otherSlot.Key);
        var press = new GunnerAttackCheck.RefusalObs(p.S.Skills.LastCastResult, p.Hero.Motion == HeroMotion.Skill, mpBefore, v.Mp, cooldownBefore, otherSlot.CooldownLeftMs, StepMs);
        return new SpecialCancelObs(press, step, p.Hero.GroundShotStep, p.Hero.GroundShotActive, p.Hero.GroundShotSpecialActive, GroundShotStep.None);
    }

    /// <summary>
    /// S47 的加速链里按键的一次探测:站着放 <paramref name="owner"/>(S47)、攻击键一直按着,走到链进入 <paramref name="step"/>;魔法值补满,下一步按下 <paramref name="other"/> 的键
    /// (<paramref name="other"/> 与 <paramref name="owner"/> 相同就是按它自己的键);记按键那一步的结果与前后状态。
    /// 放出来的是特殊链(按的是特殊射击)就走到特殊链结束再多走一步,看链有没有从第 1 步重新起手。
    /// 返回观察、<paramref name="other"/> 的耗蓝(期望值,取自技能槽)、放出 <paramref name="owner"/> 那一步结束到按键这一步之前过去的毫秒数与 <paramref name="owner"/> 的冷却毫秒
    /// (按自己的键时,用 <see cref="CoolingStillRunning"/> 判断冷却是不是还没过:过了就放得出来,不是冷却内的样本)。
    /// </summary>
    internal static (SpecialCancelObs Obs, int Cost, int ElapsedMs, int CooldownMs) SampleBoostPress(SpecialWorld w, string owner, GroundShotStep step, string other)
    {
        var learn = new List<string>(LearnFor(owner));
        foreach (string extra in LearnFor(other))
        {
            if (!learn.Contains(extra))
            {
                learn.Add(extra);
            }
        }
        Probe p = Open(w, true, learn, w.FarDx);
        HeroSkillSlot ownerSlot = SlotOf(p, w, owner);
        HeroSkillSlot otherSlot = SlotOf(p, w, other);
        HeroVitals v = VitalsOf(p);
        p.Idle(SettleSteps);
        v.Restore();
        int cost = CostOf(p, w, other, otherSlot);
        p.Tick(cast: ownerSlot.Key, held: true);
        if (p.S.Skills.LastCastResult != SkillCastResult.Cast)
        {
            throw new SampleFailed(owner + " 放不出来(结果是 " + p.S.Skills.LastCastResult + ")");
        }
        int castTick = p.Ticks;
        int guard = 0;
        while (p.Hero.GroundShotStep != step)
        {
            if (++guard > ChainCap || !p.Hero.GroundShotActive)
            {
                throw new SampleFailed("加速链走不到 " + step + " 步");
            }
            p.Tick(held: true);
        }
        v.Restore();
        int mpBefore = v.Mp;
        double cooldownBefore = otherSlot.CooldownLeftMs;
        int elapsedMs = (p.Ticks - castTick) * StepMs;
        p.Tick(cast: otherSlot.Key, held: true);
        SkillCastResult result = p.S.Skills.LastCastResult;
        var press = new GunnerAttackCheck.RefusalObs(result, p.Hero.Motion == HeroMotion.Skill, mpBefore, v.Mp, cooldownBefore, otherSlot.CooldownLeftMs, StepMs);
        bool active = p.Hero.GroundShotActive;
        bool special = p.Hero.GroundShotSpecialActive;
        GroundShotStep after = p.Hero.GroundShotStep;
        GroundShotStep restart = GroundShotStep.None;
        if (result == SkillCastResult.Cast && special)
        {
            int n = 0;
            while (p.Hero.GroundShotSpecialActive)
            {
                if (++n > ChainCap)
                {
                    throw new SampleFailed("特殊链一直没有结束");
                }
                p.Tick(held: true);
            }
            p.Tick(held: true);
            restart = p.Hero.GroundShotStep;
        }
        return (new SpecialCancelObs(press, step, after, active, special, restart), cost, elapsedMs, ownerSlot.CooldownMs);
    }

    // ------------------------------------------------------------------ 一个格子的整套核对

    private static string Word(bool ok) => ok ? "通过" : "失败";

    /// <summary>跑一组"采样 + 判据":采样没摆出来记一条失败、抛别的异常也记一条;返回这一组有没有新增失败。</summary>
    private static bool Group(GunnerShoot.Tally tally, string name, Func<List<(bool Ok, string What)>> body)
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

    private static string StepName(GroundShotStep step) => "第 " + ((int)step + 1).ToString(CultureInfo.InvariantCulture) + " 步";

    /// <summary>特殊链里按键探测要覆盖的步:挥击 2、终结弹;S46 型再加换弹。</summary>
    internal static IEnumerable<GroundShotStep> SpecialSteps(string label)
    {
        yield return GroundShotStep.Swing2;
        yield return GroundShotStep.Finisher;
        if (ExpectsReload(label))
        {
            yield return GroundShotStep.Reload;
        }
    }

    /// <summary>
    /// 一个(职业 × 枪)格子的整套核对(放出、链形状、时长、子弹、命中、取消、回归),每条技能的结果写一行。<paramref name="log"/> 为空写到控制台。
    /// S47(挥击步变速)不起特殊链,链形状、时长、子弹、取消、回归五组换成它自己的采样与判据(见 <see cref="IsBoost"/>)。
    /// 命令行与测试共用:命令行的 <see cref="SpecialWorld"/> 用本机数据造会话,测试用合成世界造。
    /// </summary>
    internal static void CheckWorld(SpecialWorld w, GunnerShoot.Tally tally, Action<string>? log = null)
    {
        log ??= Console.WriteLine;
        var present = Labels.Where(l => w.Ids.ContainsKey(l)).ToList();
        var outsiders = GunnerAttackCheck.OutsiderLabels.Where(l => w.Ids.ContainsKey(l)).ToList();
        var others = OtherKeyLabels.Where(l => w.Ids.ContainsKey(l)).ToList();
        bool allowed = true;
        bool denied = true;
        bool blocked = true;
        bool closed = true;
        bool boostAllowed = true;
        bool boostOpen = true;
        foreach (string label in present)
        {
            string who = w.Name + " " + label;
            bool boost = IsBoost(label);
            var words = new List<string>();

            bool cast = Group(tally, who + " 放出", () =>
            {
                var checks = new List<(bool Ok, string What)>();
                (GunnerAttackCheck.CastObs c, GunnerAttackCheck.RefusalObs again) = SampleCast(w, label);
                checks.AddRange(GunnerAttackCheck.CheckCast(c, who + " 满蓝放出"));
                checks.AddRange(GunnerAttackCheck.CheckRefusal(again, SkillCastResult.Cooldown, false, who + " 冷却内再按"));
                (GunnerAttackCheck.CastObs exact, GunnerAttackCheck.RefusalObs low) = SampleMpEdges(w, label);
                checks.AddRange(GunnerAttackCheck.CheckCast(exact, who + " 魔法值恰等于耗蓝时放出"));
                checks.AddRange(GunnerAttackCheck.CheckRefusal(low, SkillCastResult.NoMp, true, who + " 魔法值比耗蓝少一点时"));
                foreach (BusyScenario scenario in new[] { BusyScenario.Airborne, BusyScenario.Hurt, BusyScenario.Down, BusyScenario.OtherSkill })
                {
                    checks.AddRange(CheckBusyHero(SampleBusy(w, label, scenario), who + " 主角忙(" + scenario + ")时"));
                }
                if (IsAlias(label))
                {
                    // 别名技能:被别名的技能没学会就是没绑定(什么也不动);两者的冷却互相独立
                    checks.AddRange(GunnerAttackCheck.CheckRefusal(SampleAliasWithoutSource(w, label), SkillCastResult.NotBound, true, who + " 被别名的 " + AliasSourceLabel + " 没学会时"));
                    checks.AddRange(CheckAlias(SampleAliasIndependence(w, label), who));
                }
                return checks;
            });
            words.Add("放出 " + Word(cast));

            ChainRun? run = null;
            BoostObs? boostObs = null;
            bool shape = Group(tally, who + " 链形状", () =>
            {
                if (boost)
                {
                    boostObs = SampleBoost(w, label);
                    return CheckBoostShape(boostObs.Value, who);
                }
                run = SampleChain(w, label);
                ChainFacts f = Derive(run.Timeline);
                var checks = new List<(bool Ok, string What)>();
                checks.AddRange(CheckShape(f, ExpectsReload(label), who));
                checks.AddRange(CheckRelease(f, run.Plan.DelayMs, who));
                checks.AddRange(CheckFirstFrame(f.FirstFrame, SpecialShotPlan.StartFrame, who));
                double factor = HasSwingFactor(label) ? ExpectedSwingFactor(run.FactorColumn) : 1.0;
                checks.AddRange(CheckSwingRatio(f.SwingMs, SampleReferenceSwing(w, label), factor, who));
                return checks;
            });
            words.Add("链形状 " + Word(shape));

            bool duration = Group(tally, who + " 时长", () =>
            {
                if (boost)
                {
                    boostObs ??= SampleBoost(w, label);
                    return CheckBoostDurations(boostObs.Value, who);
                }
                run ??= SampleChain(w, label);
                ChainFacts f = Derive(run.Timeline);
                int? baseValue = HasOwnFinisherBase(label) ? run.FinisherBase : null;
                long expected = ExpectedFinisherMs(run.Plan.DelayMs, run.Plan.GapMs, run.Plan.ReloadPermille, baseValue);
                return CheckFinisherDuration(f.FinisherMs, expected, who + " 终结弹步");
            });
            words.Add("时长 " + Word(duration));

            bool bullets = Group(tally, who + " 子弹", () =>
            {
                var checks = new List<(bool Ok, string What)>();
                if (boost)
                {
                    // S47 不放特殊子弹:加速链放出的是普通子弹,不带覆盖;命中照常(同一套命中探测)
                    boostObs ??= SampleBoost(w, label);
                    NormalFacts b = boostObs.Value.Boosted;
                    checks.AddRange(CheckNormalBullets(new NormalBulletObs(b.Bullets, b.Overridden, b.SkillDamage), who + " 加速链"));
                }
                else
                {
                    run ??= SampleChain(w, label);
                    BulletSnap snap = run.Bullets.Count > 0 ? run.Bullets[0] : default;
                    checks.AddRange(CheckBullet(new BulletObs(run.Bullets.Count, snap, run.SlotRate, run.SlotFixed, run.DataRate, run.DataFixed), who));
                }
                (List<int> front, List<int> behind) = SampleHits(w, label);
                checks.AddRange(CheckHits(front, behind, who + " 命中"));
                return checks;
            });
            words.Add("子弹 " + Word(bullets));

            bool cancelAllowed = true;
            bool cancelDenied = true;
            if (CancelsNormalChain(label))
            {
                cancelAllowed = Group(tally, who + " 取消(允许)", () =>
                {
                    var checks = new List<(bool Ok, string What)>();
                    foreach (GroundShotStep step in ChainSteps)
                    {
                        (SpecialCancelObs o, int cost) = SampleCancel(w, label, step, CancelMode.Member);
                        string at = who + " 取消 链" + StepName(step);
                        checks.AddRange(boost ? CheckBoostCancelAllowed(o, cost, at) : CheckCancelAllowed(o, cost, at));
                    }
                    return checks;
                });
            }
            else
            {
                // 条件类(M5a 不接线):普通开枪链的任何一步里按它的键都是忙,链继续
                cancelDenied = Group(tally, who + " 取消(条件类,链里被挡)", () =>
                {
                    var checks = new List<(bool Ok, string What)>();
                    foreach (GroundShotStep step in ChainSteps)
                    {
                        checks.AddRange(CheckCancelDenied(SampleCancel(w, label, step, CancelMode.Outsider).Obs, SkillCastResult.Busy, who + " 条件类取消 链" + StepName(step)));
                    }
                    return checks;
                });
            }
            bool cancelBlocked = Group(tally, who + " 取消(冷却或魔法不足)", () =>
            {
                var checks = new List<(bool Ok, string What)>();
                int coolingSamples = 0;
                foreach (GroundShotStep step in ChainSteps)
                {
                    string at = " 链" + StepName(step);
                    (SpecialCancelObs cooling, int elapsedMs, int cooldownMs) = SampleCooling(w, label, step);
                    if (CoolingStillRunning(cooldownMs, elapsedMs))
                    {
                        coolingSamples++;
                        checks.AddRange(CheckCancelDenied(cooling, SkillCastResult.Cooldown, who + " 冷却内取消" + at));
                    }
                    checks.AddRange(CheckCancelDenied(SampleCancel(w, label, step, CancelMode.NoMp).Obs, SkillCastResult.NoMp, who + " 魔法不足取消" + at));
                }
                checks.Add((coolingSamples >= 1, who + " 冷却内取消 没有一个链步的冷却还没过(技能冷却比链短,取不到冷却内的样本)"));
                return checks;
            });
            bool cancelClosed = Group(tally, who + (boost ? " 取消(加速链里)" : " 取消(特殊链里)"), () =>
            {
                var checks = new List<(bool Ok, string What)>();
                if (boost)
                {
                    // S47 的加速链是普通链:每一步按别的键照普通链办;非成员与条件类忙,自己的键冷却,特殊射击放得出
                    int ownKeySamples = 0;
                    foreach (GroundShotStep step in ChainSteps)
                    {
                        foreach (string other in outsiders.Concat(present))
                        {
                            (SpecialCancelObs o, int cost, int elapsedMs, int cooldownMs) = SampleBoostPress(w, label, step, other);
                            if (other == label)
                            {
                                if (!CoolingStillRunning(cooldownMs, elapsedMs))
                                {
                                    continue;       // 冷却已经过了:按自己的键放得出来(取消允许那一组核对过),这一步不是冷却内的样本
                                }
                                ownKeySamples++;
                            }
                            string at = who + " 加速链" + StepName(step) + "按 " + other;
                            SkillCastResult expected = ExpectedInBoostChain(label, other);
                            checks.AddRange(expected == SkillCastResult.Cast ? CheckCancelAllowed(o, cost, at) : CheckCancelDenied(o, expected, at));
                        }
                    }
                    checks.Add((ownKeySamples >= 1, who + " 加速链里按自己的键 没有一个链步的冷却还没过(技能冷却比链短,取不到冷却内的样本)"));
                    return checks;
                }
                foreach (GroundShotStep step in SpecialSteps(label))
                {
                    foreach (string other in others.Concat(present))
                    {
                        string at = " 特殊链" + StepName(step) + "按 " + other;
                        SkillCastResult expected = other == label ? SkillCastResult.Cooldown : SkillCastResult.Busy;
                        checks.AddRange(CheckCancelInSpecial(SampleCancelInSpecial(w, label, step, other), expected, who + at));
                    }
                }
                return checks;
            });
            words.Add("取消 " + Word(cancelAllowed && cancelDenied && cancelBlocked && cancelClosed));
            if (boost)
            {
                boostAllowed &= cancelAllowed;
                boostOpen &= cancelClosed;
            }
            else
            {
                allowed &= cancelAllowed;
                closed &= cancelClosed;
            }
            denied &= cancelDenied;
            blocked &= cancelBlocked;

            bool regression = Group(tally, who + " 回归", () =>
            {
                var checks = new List<(bool Ok, string What)>();
                if (boost)
                {
                    // S47:加速链之前与之后各一轮普通链,与特殊射击同一套回归判据;加速链自己的那一轮另在链形状与时长里核对
                    boostObs ??= SampleBoost(w, label);
                    checks.AddRange(CheckRegression(boostObs.Value.Before, boostObs.Value.After, who));
                    checks.AddRange(CheckNormalBullets(NormalBulletsOf(boostObs.Value.Before, boostObs.Value.After), who));
                    return checks;
                }
                (NormalFacts before, NormalFacts after, int special) = SampleRegression(w, label);
                checks.AddRange(CheckRegression(before, after, who));
                checks.AddRange(CheckNormalBullets(NormalBulletsOf(before, after), who));
                checks.Add((special == 1, who + " 回归采样里特殊射击放出的子弹数不是 1"));
                return checks;
            });
            words.Add("回归 " + Word(regression));

            log("    " + label + ":" + string.Join("、", words));
        }

        foreach (string outsider in outsiders)
        {
            foreach (GroundShotStep step in ChainSteps)
            {
                string who = w.Name + " " + outsider + " 被挡 链" + StepName(step);
                denied &= Group(tally, who, () => CheckCancelDenied(SampleCancel(w, outsider, step, CancelMode.Outsider).Obs, SkillCastResult.Busy, who));
            }
        }
        string members = string.Join(" ", present.Where(l => CancelsNormalChain(l) && !IsBoost(l)));
        string conditional = string.Join(" ", present.Where(l => !CancelsNormalChain(l)));
        string boosts = string.Join(" ", present.Where(IsBoost));
        log("    取消:普通链五步按成员 " + members + " 放得出、特殊链起来 " + Word(allowed) + ";按非成员 " + string.Join(" ", outsiders)
            + (conditional.Length > 0 ? " 与条件类 " + conditional : "") + " 被挡 " + Word(denied)
            + ";成员被冷却或蓝量挡住时链继续 " + Word(blocked) + ";特殊链每一步按别的键被挡 " + Word(closed)
            + (boosts.Length > 0 ? ";按 " + boosts + " 放得出、加速的普通链起来 " + Word(boostAllowed) + ";加速链每一步按别的键照普通链办 " + Word(boostOpen) : ""));
    }

    // ------------------------------------------------------------------ 命令

    private static readonly int[] GunnerJobs = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };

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

        // 1. 登记(两个职业都核对,不受 --only-job 影响)
        (List<RegisteredShot> entries, ShotScopeProbe probe) = SampleRegistration(SkillRecipes.Default);
        int before = tally.Failures;
        foreach ((bool ok, string what) in CheckRegistration(entries, GunnerJobs, Labels, probe))
        {
            tally.Check(ok, what);
        }
        Console.WriteLine("登记:本批 " + entries.Count + " 条(" + GunnerJobs.Length + " 个职业 × " + Labels.Length + " 个技能),越界 "
            + entries.Count(e => !GunnerJobs.Contains(e.Job)) + " 条,作用域探测:" + Word(tally.Failures == before));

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
                foreach (int job in SelectedJobs(opts.JobFilter))
                {
                    placeholders += SpecialJob(assets, data, table, gear, mapPath, sample.Value, job, opts, tally);
                }
            }
        }
        Console.WriteLine("未接线项 " + placeholders + " 个(屏闪、画面特效对象、起手声、变体声、槽标记……):已落表、还没有消费者的项,只计数不取数;"
            + "变体旗与衔接旗恒为假(与原版在这一批里等价),不算占位");
        Console.WriteLine("核对 " + tally.Checks + " 项,失败 " + tally.Failures + " 项(用时 " + watch.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + " 秒)");
        Console.WriteLine(tally.Failures == 0 ? "全部通过" : "有 " + tally.Failures + " 项失败");
        return tally.Failures == 0 ? 0 : 1;
    }

    /// <summary>一个职业:读技能目录、每种枪造一个格子的会话来源并整套核对;返回这个职业登记的、仍算占位的未接线项个数。</summary>
    private static int SpecialJob(DnfAssets assets, GameData data, GunInfoTable table, List<ItemInfo> gear, string mapPath, RoomMonsterSpawn sample, int job, Options opts,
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
        int placeholders = 0;
        foreach (JobShotEntry e in SkillRecipes.Default.AllJobShots)
        {
            if (e.Job == job)
            {
                placeholders += GunnerSpecialRules.PlaceholderCount(e.Spec);
            }
        }
        Console.WriteLine("  未接线项 " + placeholders + " 个");

        var picks = new Dictionary<string, GunnerWireCheck.Pick>();
        foreach (string label in Labels)
        {
            JobShotEntry? entry = SkillRecipes.Default.AllJobShots.FirstOrDefault(e => e.Job == job && e.Label == label);
            SkillDef? def = entry == null ? null : skills.Find(entry.Spec.SkillId);
            tally.Check(entry != null && def != null, name + " " + label + " 在登记表或技能目录里找不到");
            if (entry != null && def != null)
            {
                picks[label] = new GunnerWireCheck.Pick { Label = label, SkillId = entry.Spec.SkillId, Level = GunnerBuffsCheck.LearnableLevels(def), Ammo = false };
            }
        }
        foreach (string label in GunnerAttackCheck.MemberLabels)
        {
            JobRecipeEntry? entry = SkillRecipes.Default.AllJobRecipes.FirstOrDefault(e => e.Job == job && e.Label == label);
            SkillDef? def = entry == null ? null : skills.Find(entry.Recipe.SkillId);
            tally.Check(entry != null && def != null, name + " " + label + " 在登记表或技能目录里找不到");
            if (entry != null && def != null)
            {
                picks[label] = new GunnerWireCheck.Pick { Label = label, SkillId = entry.Recipe.SkillId, Level = GunnerBuffsCheck.LearnableLevels(def), Ammo = false };
            }
        }
        foreach (string label in GunnerAttackCheck.OutsiderLabels)
        {
            GunnerWireCheck.Pick? pick = GunnerWireCheck.FindPick(job, skills, label);
            tally.Check(pick != null, name + " " + label + " 在登记表或技能目录里找不到");
            if (pick != null)
            {
                picks[label] = pick;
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
            SpecialGun(rig, picks, tally);
        }
        return placeholders;
    }

    private static void SpecialGun(GunnerWireCheck.Rig rig, Dictionary<string, GunnerWireCheck.Pick> picks, GunnerShoot.Tally tally)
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
            foreach (KeyValuePair<string, GunnerWireCheck.Pick> pair in picks)
            {
                ids[pair.Key] = pair.Value.SkillId;
            }
            var world = new SpecialWorld
            {
                Job = rig.Job,
                Name = name,
                Ids = ids,
                FarDx = FarDistance,
                Make = request => MakeSession(rig, picks, request),
            };
            CheckWorld(world, tally);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            tally.Check(false, name + " 核对中抛了 " + e.GetType().Name);
        }
    }

    /// <summary>
    /// 联网主角进度穿上 <paramref name="rig"/> 的武器、经服务端技能树把请求里的技能全部学到并依次放进快捷格 0、1、2……,
    /// 怪物摆在出生点朝向一侧(与 <see cref="GunnerWireCheck.Rig.FarPlan"/> 同一个摆法),用职业档案造副本房间会话(与联网副本宿主同一个入口)。
    /// </summary>
    private static RoomCombatSession? MakeSession(GunnerWireCheck.Rig rig, Dictionary<string, GunnerWireCheck.Pick> picks, SpecialRequest request)
    {
        var entries = new List<OnlineItemSlotEntry> { new OnlineItemSlotEntry((ushort)rig.Weapon.Part, (uint)rig.Weapon.Code) };
        var hero = new OnlineHeroProfile(0, 9201, 9202, rig.Job, 0, 0, 0, rig.Level, "spc", "spc", entries.Count, null, default, null, true, entries);
        HeroProgress? progress = HeroProgress.CreateOnline(rig.Data, null, hero);
        if (progress == null)
        {
            return null;
        }
        var rows = new List<OnlineSkillRow>();
        var quick = new List<int>();
        for (int i = 0; i < request.Learn.Count; i++)
        {
            if (!picks.TryGetValue(request.Learn[i], out GunnerWireCheck.Pick? pick))
            {
                return null;
            }
            rows.Add(new OnlineSkillRow(pick.SkillId, pick.Level, i));
            quick.Add(pick.SkillId);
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
        }
        return session;
    }
}
