using System.Globalization;
using Dnf.Game;
using Dnf.Play;
using Dnf.Render;

namespace Dnf.Cli.Analysis;

// gunner-check attack 的第二个文件(神枪手线 M5b-1):S30 前冲与 S31(借 S30 的表、部分实现)的核对。与 GunnerAttackCheck.cs 是同一个静态类:
// 采样器沿用那里的会话来源、Probe、Group;判据全是不依赖游戏数据的纯函数,测试用合成采样记录直接驱动,每个比较位置两侧都有失败样例。
// 期望值取自引擎常量(GunnerAttackRules)与字面清单,不回头读登记表自证;输出只有个数、匿名号与"通过 / 失败",不打印任何数值。
internal static partial class GunnerAttackCheck
{
    // ------------------------------------------------------------------ 字面预期(不读生产表)

    /// <summary>借表的一方:S31 不是自己的技能信息,借 S30 的 .skl 与等级(匿名号)。</summary>
    internal const string BorrowerLabel = "S31";

    /// <summary>被借的一方:S30。</summary>
    internal const string LenderLabel = "S30";

    /// <summary>"部分实现集合"的字面预期:只有 S31(缺连射,归 M5e-1)。M5e-1 合并时把它从集合里删掉,这里与对应测试要同步改。</summary>
    internal static readonly string[] ExpectedPartialLabels = { "S31" };

    /// <summary>身体命中带自己的出身技能号的登记项(字面预期):只有 S31,S30、S33、S58 保持缺省出身。</summary>
    internal static readonly string[] OriginLabels = { "S31" };

    /// <summary>顺着朝向按方向键也绝不位移的技能:S31(同一段身体动画,没有前冲规则)。</summary>
    internal static readonly string[] NoLungeLabels = { "S31" };

    /// <summary>
    /// 仍是占位(已知没做)的行为的字面清单,命令末尾那一行"占位行为 M 个"的 M 取它的个数(指挥官已定的取舍 8 的十项加被动附加体一项,共 11 项);
    /// 清单与个数都在测试里钉着(同 <see cref="GunnerStatusCheck.Placeholders"/> 的写法),做掉一项就删一项并同步测试。每一项都只是名字,没有任何数值。
    /// "连射阶段"不在这里:它是"部分实现"(S31 缺连射),单独计在"部分实现 K 条"里。
    /// </summary>
    internal static readonly string[] PlaceholderBehaviors =
    {
        "声音",
        "特效句柄",
        "非站立或奔跑进入时的对象",
        "前冲的速度类千分",
        "保持阶段的怪物控制",
        "保持阶段的受保护标志",
        "松开时的目标位置补间",
        "辅助体挂接",
        "动作从第 2 帧重播",
        "吃控制类与不免疫的判断",
        "被动附加体(叠层增益)",
    };

    /// <summary>位移比较的浮点容差(像素):吸收浮点往返,远小于任何一步的位移。</summary>
    internal const double MotionEpsilonPx = 1e-6;

    /// <summary>
    /// 前冲总位移的容差(像素):前冲是闭式积分(速度 × 时间 − 减速度 × 时间² ÷ 2),停止后位移精确等于速度² ÷ (2 × 减速度),不像对象的整数坐标会四舍五入,
    /// 所以比 <see cref="PositionTolerancePx"/>(一整个像素)紧得多;速度或减速度差 1 就会超出。
    /// </summary>
    internal const double LungeTolerancePx = 0.05;

    /// <summary>挑前冲朝向时主角往一个方向走几步(按住方向键)。</summary>
    internal const int WalkProbeSteps = 60;

    /// <summary>挑前冲朝向时:走够这么多像素才算"这个朝向够冲"(前冲的总位移再留一点余量)。</summary>
    internal const int LungeRoomPx = 40;

    /// <summary>等一个技能的冷却走完最多看多少步(够长的冷却也走得完,冷却卡死了就记成探测没跑成)。</summary>
    internal const int CooldownCap = 6000;

    /// <summary>从放出到保持阶段开始最多看多少步。</summary>
    internal const int HoldCap = 200;

    /// <summary>交接缝调用之后再看几步(接手了不再调用、没接手已经结束)。</summary>
    internal const int HoldLaterSteps = 5;

    /// <summary>保持中被打断之后看几步(要超过最短保持毫秒,才能看出"没有再调交接缝")。</summary>
    internal const int HoldInterruptSteps = 30;

    /// <summary>
    /// 命令末尾"占位行为 M 个"那一行:M 是 <see cref="PlaceholderBehaviors"/> 的个数(命令总是打它,与读不读得到本机数据无关)。
    /// </summary>
    internal static string PlaceholderBehaviorLine() => PlaceholderBehaviorLine(PlaceholderBehaviors);

    /// <summary>"占位行为 M 个……"那一行,M 取 <paramref name="behaviors"/> 的个数(测试给别的清单,钉住 M 真的是清单的个数)。</summary>
    internal static string PlaceholderBehaviorLine(IReadOnlyCollection<string> behaviors)
    {
        return "占位行为 " + behaviors.Count.ToString(CultureInfo.InvariantCulture) + " 个(声音、特效、对象、保持阶段的怪物控制……):已知还没做的行为,只计数不取数";
    }

    /// <summary>命令末尾"部分实现 K 条(缺连射:S31)"那一行:K 是部分实现集合的个数,括号里列匿名号。</summary>
    internal static string PartialLine(IReadOnlyList<string> labels)
    {
        return "部分实现 " + labels.Count.ToString(CultureInfo.InvariantCulture) + " 条(缺连射:" + string.Join("、", labels) + ")";
    }

    /// <summary>S30 前冲的总位移期望(像素):速度的平方除以两倍减速度——按配方常量独立积分,不调生产代码里算位移的那个函数。</summary>
    internal static double ExpectedLungeTotalPx()
    {
        double speed = GunnerAttackRules.S30LungeSpeed;
        double decel = GunnerAttackRules.S30LungeDecel;
        return speed * speed / (2.0 * decel);
    }

    // ------------------------------------------------------------------ 登记补充:取消类别与部分实现集合

    /// <summary>登记表里一条的取消类别(随条目登记)。</summary>
    internal readonly record struct ClassEntry(int Job, string Label, GunnerShotCancelClass Class);

    /// <summary>取消类别的采样:默认表里全部职业专属登记项的职业、匿名号与取消类别。</summary>
    internal static List<ClassEntry> SampleClasses(SkillRecipes recipes)
    {
        return recipes.AllJobRecipes.Select(e => new ClassEntry(e.Job, e.Label, e.ShotCancel)).ToList();
    }

    /// <summary>
    /// 取消类别核对:每个职业里每个预期匿名号都有登记项(没有一条红),每一条的取消类别都是 <paramref name="expected"/>(别的类别红:
    /// S31 与 S30 互换类别、S31 漏登成"没有取消能力"都会被抓到)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckClasses(IReadOnlyList<ClassEntry> entries, IReadOnlyList<int> jobs, IReadOnlyList<string> labels, GunnerShotCancelClass expected)
    {
        var checks = new List<(bool Ok, string What)>();
        foreach (int job in jobs)
        {
            foreach (string label in labels)
            {
                List<ClassEntry> mine = entries.Where(e => e.Job == job && e.Label == label).ToList();
                checks.Add((mine.Count > 0, "职业 " + job + " 的 " + label + " 没有登记项,取消类别核对不到"));
                foreach (ClassEntry e in mine)
                {
                    checks.Add((e.Class == expected, "职业 " + job + " 的 " + label + " 的取消类别不是无条件取消"));
                }
            }
        }
        return checks;
    }

    /// <summary>
    /// "部分实现集合"核对:集合恰等于字面预期(少一个、多一个各红)、没有重复项、每一项都在登记表里(没登记的匿名号红)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckPartialLabels(IReadOnlyList<string> actual, IReadOnlyList<string> expected, IReadOnlyList<string> registered)
    {
        var checks = new List<(bool Ok, string What)>();
        foreach (string label in expected)
        {
            checks.Add((actual.Contains(label), "部分实现的集合里少了 " + label));
        }
        int extra = actual.Count(l => !expected.Contains(l));
        checks.Add((extra == 0, "部分实现的集合里多了 " + extra.ToString(CultureInfo.InvariantCulture) + " 项预期之外的"));
        checks.Add((actual.Distinct().Count() == actual.Count, "部分实现的集合里有重复项"));
        int unregistered = actual.Count(l => !registered.Contains(l));
        checks.Add((unregistered == 0, "部分实现的集合里有 " + unregistered.ToString(CultureInfo.InvariantCulture) + " 项不在登记表里"));
        return checks;
    }

    // ------------------------------------------------------------------ 前冲:记录、判据

    /// <summary>放技能那一步按着什么方向键(相对朝向)。</summary>
    internal enum LungeInput
    {
        /// <summary>按着朝向一侧的方向键:前冲。</summary>
        Forward = 0,

        /// <summary>什么方向键也不按:原地。</summary>
        None = 1,

        /// <summary>按着朝向的反方向:原地(放技能那一步不先转向)。</summary>
        Reverse = 2,

        /// <summary>只按上:原地。</summary>
        UpOnly = 3,

        /// <summary>只按下:原地。</summary>
        DownOnly = 4,
    }

    /// <summary>前冲采样的一步:这一步结束时技能动画的帧号与主角的横坐标。</summary>
    internal readonly record struct LungeStep(int Frame, double X);

    /// <summary>
    /// 一击的前冲观察:放技能时的朝向、起点横坐标、从放技能那一步到离开技能动作为止每一步的记录、这一击里前冲的发射次数(<see cref="RoomCombatSession.BodySlides"/> 的增量)。
    /// </summary>
    internal readonly record struct LungeObs(bool FacingLeft, double StartX, IReadOnlyList<LungeStep> Steps, int Slides);

    /// <summary>某个方向输入在给定朝向下的 (横, 纵) 方向键值。</summary>
    internal static (int DirX, int DirY) DirectionOf(LungeInput input, bool facingLeft)
    {
        int forward = facingLeft ? -1 : 1;
        switch (input)
        {
            case LungeInput.Forward:
                return (forward, 0);
            case LungeInput.Reverse:
                return (-forward, 0);
            case LungeInput.UpOnly:
                return (0, -1);
            case LungeInput.DownOnly:
                return (0, 1);
            default:
                return (0, 0);
        }
    }

    /// <summary>
    /// 前冲核对(朝前按着的那一击):动画走到起始帧(<paramref name="startFrame"/>)之前一步也不位移(早冲红);起始帧之后的下一步就开始位移(发射在"帧号 ≥ 起始帧的第一步",
    /// 那一步本身不动、下一步起动;发晚了红);沿朝向一侧单调前进、不往回退(退一步红);
    /// 总位移等于 <paramref name="expectedTotalPx"/> ± <see cref="LungeTolerancePx"/>(小了、大了各红);动作结束时已停在总位移处(还在动红);这一击里恰发射一次(没发、发了两次各红)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckLunge(LungeObs o, double expectedTotalPx, int startFrame, string name)
    {
        var checks = new List<(bool Ok, string What)>
        {
            (o.Steps.Count >= 2, name + " 的采样步数不足(没有采到一整段动作)"),
        };
        if (o.Steps.Count < 2)
        {
            return checks;
        }
        int sign = o.FacingLeft ? -1 : 1;
        int first = -1;
        for (int i = 0; i < o.Steps.Count; i++)
        {
            if (o.Steps[i].Frame >= startFrame)
            {
                first = i;
                break;
            }
        }
        checks.Add((first >= 0, name + " 动画一直没有走到前冲的起始帧"));
        double movedBefore = 0;
        int before = first < 0 ? o.Steps.Count : first;
        for (int i = 0; i < before; i++)
        {
            movedBefore = Math.Max(movedBefore, Math.Abs(o.Steps[i].X - o.StartX));
        }
        checks.Add((movedBefore <= MotionEpsilonPx, name + " 在起始帧之前就已经位移了"));
        if (first >= 0 && first + 1 < o.Steps.Count)
        {
            checks.Add((sign * (o.Steps[first + 1].X - o.Steps[first].X) > MotionEpsilonPx, name + " 过了起始帧的下一步还没有开始位移(前冲发晚了)"));
        }
        double worstBack = 0;
        double previous = o.StartX;
        foreach (LungeStep step in o.Steps)
        {
            worstBack = Math.Max(worstBack, -sign * (step.X - previous));
            previous = step.X;
        }
        checks.Add((worstBack <= MotionEpsilonPx, name + " 前冲途中往朝向的反方向退过"));
        double total = sign * (o.Steps[o.Steps.Count - 1].X - o.StartX);
        checks.Add((total >= expectedTotalPx - LungeTolerancePx, name + " 前冲的总位移比配方常量积分出来的小"));
        checks.Add((total <= expectedTotalPx + LungeTolerancePx, name + " 前冲的总位移比配方常量积分出来的大"));
        checks.Add((Math.Abs(o.Steps[o.Steps.Count - 1].X - o.Steps[o.Steps.Count - 2].X) <= MotionEpsilonPx, name + " 动作结束时还在位移(没有停在总位移处)"));
        checks.Add((o.Slides >= 1, name + " 一次前冲也没有发出"));
        checks.Add((o.Slides <= 1, name + " 一击里前冲发出了不止一次"));
        return checks;
    }

    /// <summary>
    /// 不前冲核对(没按、反按、只按上下的 S30,或任何输入下的 S31):每一步的横坐标都等于起点(往前、往后挪都红),这一击里一次前冲也没发射(发了红)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckNoLunge(LungeObs o, string name)
    {
        double moved = 0;
        foreach (LungeStep step in o.Steps)
        {
            moved = Math.Max(moved, Math.Abs(step.X - o.StartX));
        }
        return new List<(bool Ok, string What)>
        {
            (o.Steps.Count > 0, name + " 的采样步数为 0"),
            (moved <= MotionEpsilonPx, name + " 该原地不动却位移了"),
            (o.Slides == 0, name + " 该原地不动却发出了前冲"),
        };
    }

    // ------------------------------------------------------------------ 前冲:采样

    /// <summary>
    /// 挑一个前冲朝向:空房间里主角朝出生朝向、再朝反方向各按住方向键走 <see cref="WalkProbeSteps"/> 步,先走够 <see cref="LungeRoomPx"/> 像素的那个朝向就是
    /// (真实房间的出生点离边缘的远近各不相同,前冲被可走区边缘截断就量不到整段位移);两边都走不开记成探测没跑成。返回的是 <c>facingLeft</c>。
    /// </summary>
    internal static bool PickLungeFacing(AttackWorld w)
    {
        foreach (bool flip in new[] { false, true })
        {
            Probe p = Open(w, false);
            p.Idle(SettleSteps);
            if (flip)
            {
                p.Hero.TurnTo(!p.Hero.FacingLeft);
            }
            bool left = p.Hero.FacingLeft;
            double x0 = p.Hero.X;
            for (int i = 0; i < WalkProbeSteps; i++)
            {
                p.Tick(dirX: left ? -1 : 1);
            }
            if (Math.Abs(p.Hero.X - x0) >= LungeRoomPx)
            {
                return left;
            }
        }
        throw new SampleFailed("主角朝两个方向都走不出够前冲的距离");
    }

    /// <summary>
    /// 空房间里(没有怪物、主角没有生命魔法值)朝 <paramref name="facingLeft"/> 站好,依次按 <paramref name="swings"/> 里的输入各放一次 <paramref name="label"/>(两次之间等冷却走完、站稳):
    /// 放技能那一步带着方向键,之后不再按;每一击记起点、逐步的帧号与横坐标(到离开技能动作为止)、前冲发射次数。
    /// </summary>
    internal static List<LungeObs> SampleLunges(AttackWorld w, string label, bool facingLeft, params LungeInput[] swings)
    {
        Probe p = Open(w, false);
        HeroSkillSlot slot = SlotOf(p, w, label);
        p.Idle(SettleSteps);
        p.Hero.TurnTo(facingLeft);
        p.Idle(1);
        var result = new List<LungeObs>();
        foreach (LungeInput input in swings)
        {
            int wait = 0;
            while (slot.CooldownLeftMs > 0)
            {
                if (++wait > CooldownCap)
                {
                    throw new SampleFailed(label + " 的冷却一直没有走完");
                }
                p.Tick();
            }
            p.Idle(SettleSteps);
            (int dx, int dy) = DirectionOf(input, facingLeft);
            double startX = p.Hero.X;
            int slides0 = p.S.BodySlides;
            var steps = new List<LungeStep>();
            p.Tick(cast: slot.Key, dirX: dx, dirY: dy);
            if (p.S.Skills.LastCastResult != SkillCastResult.Cast)
            {
                throw new SampleFailed(label + " 放不出来(结果是 " + p.S.Skills.LastCastResult + ")");
            }
            steps.Add(new LungeStep(p.Hero.CurrentFrame, p.Hero.X));
            int guard = 0;
            while (p.Hero.Motion == HeroMotion.Skill)
            {
                if (++guard > CastCap)
                {
                    throw new SampleFailed("技能动作一直没有结束");
                }
                p.Tick();
                steps.Add(new LungeStep(p.Hero.CurrentFrame, p.Hero.X));
            }
            result.Add(new LungeObs(facingLeft, startX, steps, p.S.BodySlides - slides0));
        }
        return result;
    }

    // ------------------------------------------------------------------ 借表:记录、判据、采样

    /// <summary>
    /// 借表观察:被借一方与借表一方各放一次的"状态结束时刻"(空房间里没命中、不进保持阶段,毫秒)与"一击打出的总伤害"(同一个种子、同一个位置的怪,各用一个新会话)。
    /// </summary>
    internal readonly record struct BorrowObs(int LenderEndMs, int BorrowerEndMs, long LenderDamage, long BorrowerDamage);

    /// <summary>
    /// 借表核对:借表的一方与被借的一方动画时长相等(短了、长了各红)、一击伤害相等(低了、高了各红);两边都真的打出了伤害(否则对照没有意义)。
    /// 借表的一方若读自己的列(自己的等级、自己的表),在把两条技能的列摆得不同的世界里这几条会红。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckBorrow(BorrowObs o, string name)
    {
        return new List<(bool Ok, string What)>
        {
            (o.LenderDamage > 0, name + " 被借的一方没打出伤害,借表对照没有意义"),
            (o.BorrowerDamage > 0, name + " 借表的一方没打出伤害"),
            (o.BorrowerDamage >= o.LenderDamage, name + " 的伤害比被借的一方低(没有取被借一方的表或等级)"),
            (o.BorrowerDamage <= o.LenderDamage, name + " 的伤害比被借的一方高(没有取被借一方的表或等级)"),
            (o.BorrowerEndMs >= o.LenderEndMs, name + " 的动画时长比被借的一方短"),
            (o.BorrowerEndMs <= o.LenderEndMs, name + " 的动画时长比被借的一方长"),
        };
    }

    /// <summary>摆在前方 <paramref name="gap"/> 的一个怪、主角没有生命魔法值,放一次 <paramref name="label"/>,走到技能结束:这一击打出的总伤害。</summary>
    private static long SampleStrikeDamage(AttackWorld w, string label, int gap)
    {
        Probe p = Open(w, false, gap);
        HeroSkillSlot slot = SlotOf(p, w, label);
        p.Idle(HitSettleSteps);
        long before = p.S.TotalDamage;
        p.Tick(cast: slot.Key);
        if (p.S.Skills.LastCastResult != SkillCastResult.Cast)
        {
            throw new SampleFailed(label + " 放不出来(结果是 " + p.S.Skills.LastCastResult + ")");
        }
        for (int i = 1; i < CastCap && (p.Hero.Motion == HeroMotion.Skill || p.S.HeroObjects.Count > 0); i++)
        {
            p.Tick();
        }
        return p.S.TotalDamage - before;
    }

    /// <summary>空房间里放一次 <paramref name="label"/>,走到技能结束:从放出那一步起到离开技能动作的毫秒数。</summary>
    private static int SampleEmptyRoomEndMs(AttackWorld w, string label)
    {
        Probe p = Open(w, false);
        HeroSkillSlot slot = SlotOf(p, w, label);
        p.Idle(SettleSteps);
        p.Tick(cast: slot.Key);
        if (p.S.Skills.LastCastResult != SkillCastResult.Cast)
        {
            throw new SampleFailed(label + " 放不出来(结果是 " + p.S.Skills.LastCastResult + ")");
        }
        return (RunOutSkill(p) + 1) * StepMs;
    }

    /// <summary>借表采样:被借一方与借表一方各一次空房间时长、各一次对前方 <paramref name="gap"/> 处怪物的一击伤害。</summary>
    internal static BorrowObs SampleBorrow(AttackWorld w, string borrower, string lender, int gap)
    {
        int lenderEnd = SampleEmptyRoomEndMs(w, lender);
        int borrowerEnd = SampleEmptyRoomEndMs(w, borrower);
        long lenderDamage = SampleStrikeDamage(w, lender, gap);
        long borrowerDamage = SampleStrikeDamage(w, borrower, gap);
        return new BorrowObs(lenderEnd, borrowerEnd, lenderDamage, borrowerDamage);
    }

    /// <summary>
    /// 借表被截断的采样:按 <paramref name="cut"/> 造会话(被借的一方没学、或学了但是 0 级),满蓝按借表一方的键,记按键前后的状态。
    /// 期望:放不出(<see cref="SkillCastResult.NotBound"/>)、不进技能动作、不扣蓝、不动冷却(<see cref="CheckRefusal"/>)。
    /// </summary>
    internal static RefusalObs SampleBorrowCut(AttackWorld w, string borrower, SessionCut cut)
    {
        Probe p = Open(w, new AttackSessionRequest(true, new[] { w.FarDx }, cut));
        HeroSkillSlot slot = SlotOf(p, w, borrower);
        HeroVitals v = VitalsOf(p);
        p.Idle(SettleSteps);
        v.Restore();
        int mpBefore = v.Mp;
        double cooldownBefore = slot.CooldownLeftMs;
        p.Tick(cast: slot.Key);
        return new RefusalObs(p.S.Skills.LastCastResult, p.Hero.Motion == HeroMotion.Skill, mpBefore, v.Mp, cooldownBefore, slot.CooldownLeftMs, StepMs);
    }

    // ------------------------------------------------------------------ 出身:记录、判据、采样

    /// <summary>一条技能槽上配方的出身:匿名号、技能号(只在内存里比较、不打印)与配方的出身技能号(0 = 缺省出身)。</summary>
    internal readonly record struct OriginObs(string Label, int SkillId, int OriginSkillId);

    /// <summary>
    /// 出身核对:<paramref name="carrying"/> 里的匿名号都被采到、且出身技能号等于它自己的技能号(0、别的号各红);别的匿名号的出身技能号为 0(带了红:S31 与 S30 互换会红);每条都有技能号。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckOrigins(IReadOnlyList<OriginObs> obs, IReadOnlyList<string> carrying, string name)
    {
        var checks = new List<(bool Ok, string What)>();
        foreach (string label in carrying)
        {
            checks.Add((obs.Any(o => o.Label == label), name + " " + label + " 没有采到(取不到技能槽的配方)"));
        }
        foreach (OriginObs o in obs)
        {
            checks.Add((o.SkillId != 0, name + " " + o.Label + " 没有技能号"));
            if (carrying.Contains(o.Label))
            {
                checks.Add((o.OriginSkillId == o.SkillId, name + " " + o.Label + " 的出身技能号不是它自己的号"));
            }
            else
            {
                checks.Add((o.OriginSkillId == 0, name + " " + o.Label + " 不该带出身技能号却带了"));
            }
        }
        return checks;
    }

    /// <summary>出身采样:真实会话里本批每个登记项的技能槽上配方的出身技能号(技能槽就是按键放技能时读的那份配方)。</summary>
    internal static List<OriginObs> SampleOrigins(AttackWorld w)
    {
        Probe p = Open(w, false);
        var result = new List<OriginObs>();
        foreach (string label in RegisteredLabels)
        {
            if (!w.Ids.ContainsKey(label))
            {
                continue;
            }
            HeroSkillSlot slot = SlotOf(p, w, label);
            result.Add(new OriginObs(label, slot.SkillId, slot.Recipe?.OriginSkillId ?? 0));
        }
        return result;
    }

    // ------------------------------------------------------------------ 保持阶段与交接缝:记录、判据、采样

    /// <summary>记录交接缝每次被调用时的上下文;<see cref="Answer"/> 是它对每次调用的回答(true = 接手)。</summary>
    internal sealed class HoldRecorder : IAuxCastHandover
    {
        public bool Answer;

        public List<AuxCastHandoverContext> Calls { get; } = new();

        public bool TryHandOver(in AuxCastHandoverContext ctx)
        {
            Calls.Add(ctx);
            return Answer;
        }
    }

    /// <summary>保持采样的情景:目标存活、接手方不接手;目标存活、接手方接手;目标在保持中死了;保持中主角被打断;怪物在范围之外(没命中)。</summary>
    internal enum HoldScenario
    {
        Alive = 0,
        AliveTaken = 1,
        Dead = 2,
        Interrupted = 3,
        NoHit = 4,
    }

    /// <summary>
    /// 保持阶段的一次观察(没进保持阶段时只有 <see cref="Entered"/>、<see cref="Hits"/> 与 <see cref="CallsLater"/>(交接缝被调的总次数)有意义):
    /// 进保持阶段了吗、这一次施放里的命中数、进入时主角是否被按住、被打中的怪物序号与保持阶段跟踪的序号、进入时与最短保持毫秒差 1 毫秒时与满了时与之后的交接缝调用次数、
    /// 交接缝收到的上下文(保持时间、在场与否、怪物序号)、结束时保持阶段的相位与主角是否还在技能里、是否仍被按住。
    /// </summary>
    internal readonly record struct HoldObs(
        bool Entered,
        int Hits,
        bool HeldAtEntry = false,
        int TargetId = -1,
        int TrackedAtEntry = -1,
        int CallsAtEntry = 0,
        int CallsBefore = 0,
        int CallsAtBoundary = 0,
        int CallsLater = 0,
        long ElapsedAtCall = 0,
        bool PresentAtCall = false,
        int TrackedAtCall = -1,
        AuxHoldPhase PhaseAtEnd = AuxHoldPhase.None,
        bool InSkillAtEnd = false,
        bool HeldAtEnd = false);

    /// <summary>
    /// 保持阶段时间线核对(命中仍存活的怪、保持满最短毫秒):命中了、进了保持阶段、进入时主角被按住、跟踪的是被打中的怪;
    /// 进入那一刻与差 1 毫秒时都没调交接缝(早调红)、满最短毫秒时恰调一次(不调、调两次各红)、之后不再调;交接缝收到的保持时间恰为最短毫秒(不足、超出各红)、
    /// 在场与否与目标死活一致(活着说不在场、死了说在场各红)、怪物序号是被打中的那个;
    /// 回答 true(<paramref name="answer"/>)记为已接手、技能不结束、主角仍被按住;回答 false 清账、技能结束、主角不再被按住。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckHoldTimeline(HoldObs o, int minHoldMs, bool targetAlive, bool answer, string name)
    {
        var checks = new List<(bool Ok, string What)>
        {
            (o.Hits >= 1, name + " 没有打中前方的怪,保持阶段无从触发"),
            (o.Entered, name + " 打中了仍存活的怪却没有进保持阶段"),
        };
        if (!o.Entered)
        {
            return checks;
        }
        checks.Add((o.HeldAtEntry, name + " 进保持阶段时主角没有被按住"));
        checks.Add((o.TrackedAtEntry == o.TargetId, name + " 保持阶段跟踪的不是被打中的怪物"));
        checks.Add((o.CallsAtEntry == 0, name + " 刚进保持阶段就调了交接缝"));
        checks.Add((o.CallsBefore == 0, name + " 保持没满最短毫秒就调了交接缝"));
        checks.Add((o.CallsAtBoundary >= 1, name + " 保持满了最短毫秒却没有调交接缝"));
        checks.Add((o.CallsAtBoundary <= 1, name + " 保持满了最短毫秒调了不止一次交接缝"));
        checks.Add((o.CallsLater <= 1, name + " 交接之后又调了交接缝"));
        checks.Add((o.ElapsedAtCall >= minHoldMs, name + " 交接缝收到的保持时间不足最短毫秒"));
        checks.Add((o.ElapsedAtCall <= minHoldMs, name + " 交接缝收到的保持时间超出最短毫秒"));
        checks.Add((o.PresentAtCall == targetAlive, name + (targetAlive ? " 目标还活着,交接缝却被告知不在场" : " 目标已经死了,交接缝却被告知仍在场")));
        checks.Add((o.TrackedAtCall == o.TargetId, name + " 交接缝收到的怪物序号不是被打中的那个"));
        if (answer)
        {
            checks.Add((o.PhaseAtEnd == AuxHoldPhase.TakenOver, name + " 交接缝接手(回答 true)之后没有记为已接手"));
            checks.Add((o.InSkillAtEnd, name + " 交接缝接手之后技能被结束了"));
            checks.Add((o.HeldAtEnd, name + " 交接缝接手之后主角不再被按住"));
        }
        else
        {
            checks.Add((o.PhaseAtEnd == AuxHoldPhase.None, name + " 交接缝没接手(回答 false)之后保持阶段没有清掉"));
            checks.Add((!o.InSkillAtEnd, name + " 交接缝没接手之后技能没有结束"));
            checks.Add((!o.HeldAtEnd, name + " 交接缝没接手之后主角仍被按住"));
        }
        return checks;
    }

    /// <summary>
    /// 不保持核对(没命中的 S31、命中了的 S30):命中数与预期一致(<paramref name="expectHit"/> 为真时至少一次、为假时零次:否则对照没有意义),没进保持阶段,交接缝一次也没被调,结束时没有保持阶段。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckNoHold(HoldObs o, bool expectHit, string name)
    {
        return new List<(bool Ok, string What)>
        {
            (expectHit ? o.Hits >= 1 : o.Hits == 0, name + (expectHit ? " 没有打中前方的怪,对照没有意义" : " 本该没有命中却有命中,对照没有意义")),
            (!o.Entered, name + " 不该进保持阶段却进了"),
            (o.CallsLater == 0, name + " 不该调交接缝却调了"),
            (o.PhaseAtEnd == AuxHoldPhase.None, name + " 结束时保持阶段没有清掉"),
        };
    }

    /// <summary>
    /// 保持中被打断核对:进了保持阶段;打断之后(看了 <see cref="HoldInterruptSteps"/> 步,超过最短保持毫秒)交接缝一次也没被调(调了红)、保持阶段已清掉(没清红)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckHoldInterrupted(HoldObs o, string name)
    {
        return new List<(bool Ok, string What)>
        {
            (o.Entered, name + " 没进保持阶段,打断样本无从摆起"),
            (o.CallsLater == 0, name + " 保持中被打断之后还调了交接缝"),
            (o.PhaseAtEnd == AuxHoldPhase.None, name + " 保持中被打断之后保持阶段没有清掉"),
        };
    }

    /// <summary>
    /// 摆在前方的怪里取一个"够得着"的距离:候选距离从近到远各放一次 <paramref name="label"/>,取最远的、打得到的那个(与命中核对同口径);一个都打不到记成探测没跑成。
    /// </summary>
    internal static int ReachOf(AttackWorld w, string label)
    {
        int reach = -1;
        foreach (int gap in w.HitGaps)
        {
            if (SampleHitCount(w, label, gap, false) >= 1)
            {
                reach = gap;
            }
        }
        if (reach < 0)
        {
            throw new SampleFailed(label + " 在前方的每个候选距离上都打不到,保持阶段的怪摆不出来");
        }
        return reach;
    }

    /// <summary>
    /// 保持阶段采样:怪物(<see cref="AttackSessionRequest.Tough"/>:挨得住一击的)摆在前方 <paramref name="gap"/>(<see cref="HoldScenario.NoHit"/> 摆在范围之外)、主角没有生命魔法值、交接缝换成记录用的替身
    /// (<see cref="HoldScenario.AliveTaken"/> 回答 true,其余回答 false),放一次 <paramref name="label"/>,走到进入保持阶段(或技能结束)。
    /// 进入之后:(<see cref="HoldScenario.Interrupted"/>)主角挨一下打断、再走 <see cref="HoldInterruptSteps"/> 步;(<see cref="HoldScenario.Dead"/>)先把被跟踪的怪杀死;
    /// 然后走 (最短保持 - 1) 毫秒记调用次数、再走 1 毫秒记调用次数与上下文、再走 <see cref="HoldLaterSteps"/> 步记调用次数与结束时状态。
    /// 命中就把怪物打死(没有活的目标)记成探测没跑成:保持阶段只对仍存活的目标触发。
    /// </summary>
    internal static HoldObs SampleHold(AttackWorld w, string label, int gap, HoldScenario scenario, int minHoldMs)
    {
        Probe p = Open(w, new AttackSessionRequest(false, new[] { scenario == HoldScenario.NoHit ? w.FarDx : gap }, Tough: true));
        HeroSkillSlot slot = SlotOf(p, w, label);
        var recorder = new HoldRecorder { Answer = scenario == HoldScenario.AliveTaken };
        p.S.AuxHandover = recorder;
        p.Idle(HitSettleSteps);
        int hits0 = p.S.Hits;
        int targetId = p.S.Monsters.Count > 0 ? p.S.Monsters[0].Index : -1;
        p.Tick(cast: slot.Key);
        if (p.S.Skills.LastCastResult != SkillCastResult.Cast)
        {
            throw new SampleFailed(label + " 放不出来(结果是 " + p.S.Skills.LastCastResult + ")");
        }
        bool entered = false;
        for (int i = 0; i < HoldCap; i++)
        {
            if (p.S.AuxHoldState != AuxHoldPhase.None)
            {
                entered = true;
                break;
            }
            if (p.Hero.Motion != HeroMotion.Skill)
            {
                break;
            }
            p.Tick();
        }
        int hits = p.S.Hits - hits0;
        if (!entered)
        {
            if (hits >= 1 && p.S.Monsters.Count > 0 && !p.S.Monsters[0].IsAlive)
            {
                throw new SampleFailed("前方的怪被一击打死了,保持阶段只对仍存活的目标触发,这个样本摆不出");
            }
            return new HoldObs(false, hits, CallsLater: recorder.Calls.Count, PhaseAtEnd: p.S.AuxHoldState);
        }
        bool held = p.Hero.SkillHeld;
        int tracked = p.S.AuxHoldMonsterId;
        int callsAtEntry = recorder.Calls.Count;
        if (scenario == HoldScenario.Interrupted)
        {
            if (!p.Hero.BeginHurt(300, 0, 0, true))
            {
                throw new SampleFailed("主角在保持中受不了击,打断样本摆不出");
            }
            for (int i = 0; i < HoldInterruptSteps; i++)
            {
                p.Tick();
            }
            return new HoldObs(true, hits, held, targetId, tracked, callsAtEntry, CallsLater: recorder.Calls.Count, PhaseAtEnd: p.S.AuxHoldState);
        }
        if (scenario == HoldScenario.Dead)
        {
            MonsterActor target = p.S.Monsters.FirstOrDefault(m => m.Index == tracked) ?? throw new SampleFailed("被跟踪的怪物不在房间里");
            target.ApplyHit(target.Hp, false, 0.0, false);
            if (target.IsAlive)
            {
                throw new SampleFailed("被跟踪的怪物杀不死");
            }
        }
        int whole = (minHoldMs - 1) / StepMs;
        int rest = (minHoldMs - 1) % StepMs;
        for (int i = 0; i < whole; i++)
        {
            p.Tick();
        }
        if (rest > 0)
        {
            p.Advance(rest);
        }
        int before = recorder.Calls.Count;
        p.Advance(1);
        int atBoundary = recorder.Calls.Count;
        AuxCastHandoverContext first = recorder.Calls.Count > 0 ? recorder.Calls[0] : default;
        for (int i = 0; i < HoldLaterSteps; i++)
        {
            p.Tick();
        }
        return new HoldObs(true, hits, held, targetId, tracked, callsAtEntry, before, atBoundary, recorder.Calls.Count, first.ElapsedMs, first.TrackedPresent, first.TrackedMonsterId,
            p.S.AuxHoldState, p.Hero.Motion == HeroMotion.Skill, p.Hero.SkillHeld);
    }

    // ------------------------------------------------------------------ 互斥:记录、判据、采样

    /// <summary>
    /// 技能进行中按另一个键的观察:前提(第一个技能放出来了、按键时主角还在技能动作里)、按键那一步的拒绝记录、按键前后主角正在放的技能号、按键前后的施放总次数。
    /// </summary>
    internal readonly record struct BusyObs(bool Premise, RefusalObs Press, int SkillBefore, int SkillAfter, int CastsBefore, int CastsAfter);

    /// <summary>
    /// 技能进行中(含保持阶段)再按键的核对:前提成立;结果是 <paramref name="expected"/>(同一个键是冷却、别的键是 <see cref="SkillCastResult.Busy"/>:放成了、被别的原因挡住各红);
    /// 不扣蓝、不动冷却、主角仍在原来的技能里、正在放的技能号不变、没有多起一次施放。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckBusy(BusyObs o, SkillCastResult expected, string name)
    {
        List<(bool Ok, string What)> checks = CheckRefusal(o.Press, expected, false, name);
        checks.Insert(0, (o.Premise, name + " 前提不成立(第一个技能没有放出来、或按键时主角已不在技能动作里)"));
        checks.Add((o.Press.InSkill, name + " 被挡住之后主角却离开了原来的技能"));
        checks.Add((o.SkillAfter == o.SkillBefore, name + " 被挡住之后主角正在放的技能变了"));
        checks.Add((o.CastsAfter == o.CastsBefore, name + " 被挡住了施放总次数却变了"));
        return checks;
    }

    /// <summary>主角被弄进的、技能键不该放宽的状态。</summary>
    internal enum HeroState
    {
        Airborne = 0,
        Hurt = 1,
        Down = 2,
    }

    /// <summary>腾空、受伤、倒地时按技能键的观察:前提(主角确实进了这个状态)与按键那一步的拒绝记录。</summary>
    internal readonly record struct StateRefusalObs(bool Premise, RefusalObs Press);

    /// <summary>
    /// 腾空、受伤、倒地时按成员技能键的核对:前提成立;结果是 <see cref="SkillCastResult.Busy"/>(放成了、被冷却或蓝量挡住各红:这几个状态不放宽)、主角没进技能动作、不扣蓝、不动冷却。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckStateRefusal(StateRefusalObs o, string name)
    {
        List<(bool Ok, string What)> checks = CheckRefusal(o.Press, SkillCastResult.Busy, true, name);
        checks.Insert(0, (o.Premise, name + " 前提不成立(没能把主角弄进这个状态)"));
        return checks;
    }

    /// <summary>
    /// 等主角不再被命中停顿(E-077)定住(最多 <see cref="HoldCap"/> 步),返回走了几步;到上限还在停顿记成探测没跑成。停顿里按下的键存起来、停顿结束才生效,
    /// 那些步里没有放技能的判定,读到的"最近一次放技能的结果"还是上一次放出去的(已放出),不是这次按键的结果:所以保持中按键要等停顿过去再按
    /// (本机数据里每把枪的命中都有停顿;合成世界里有停顿的是 1 号枪)。
    /// </summary>
    internal static int WaitOutHeroPause(Probe p, string what)
    {
        int steps = 0;
        while (p.S.HeroPauseMs > 0.0)
        {
            if (steps >= HoldCap)
            {
                throw new SampleFailed(what + " 的命中停顿一直没有结束,保持中按键的样本摆不出");
            }
            p.Tick();
            steps++;
        }
        return steps;
    }

    /// <summary>
    /// 互斥采样:没有保持阶段的情景(<paramref name="duringHold"/> 为假)里怪物在范围之外、主角有生命魔法值:满蓝放 <paramref name="first"/>,再走几步,满蓝按 <paramref name="second"/>;
    /// 保持情景里怪物(<see cref="AttackSessionRequest.Tough"/>:挨得住一击的)摆在前方 <paramref name="gap"/>、主角没有生命魔法值(不被怪物打断):放 <paramref name="first"/> 并走到进入保持阶段,马上按 <paramref name="second"/>(魔法值观察为 0)。
    /// </summary>
    internal static BusyObs SampleBusy(AttackWorld w, string first, string second, bool duringHold, int gap)
    {
        Probe p = duringHold ? Open(w, new AttackSessionRequest(false, new[] { gap }, Tough: true)) : Open(w, true, w.FarDx);
        HeroSkillSlot a = SlotOf(p, w, first);
        HeroSkillSlot b = SlotOf(p, w, second);
        HeroVitals? v = duringHold ? null : VitalsOf(p);
        p.Idle(duringHold ? HitSettleSteps : SettleSteps);
        v?.Restore();
        p.Tick(cast: a.Key);
        if (p.S.Skills.LastCastResult != SkillCastResult.Cast)
        {
            throw new SampleFailed(first + " 放不出来(结果是 " + p.S.Skills.LastCastResult + ")");
        }
        if (duringHold)
        {
            for (int i = 0; p.S.AuxHoldState == AuxHoldPhase.None; i++)
            {
                if (i >= HoldCap || p.Hero.Motion != HeroMotion.Skill)
                {
                    throw new SampleFailed(first + " 没进保持阶段,保持中按键的样本摆不出");
                }
                p.Tick();
            }
            WaitOutHeroPause(p, first);
        }
        else
        {
            p.Idle(AgainDelaySteps);
        }
        bool premise = p.Hero.Motion == HeroMotion.Skill;
        v?.Restore();
        int mpBefore = v?.Mp ?? 0;
        double cooldownBefore = b.CooldownLeftMs;
        int skillBefore = p.Hero.SkillId;
        int castsBefore = p.S.SkillCasts;
        p.Tick(cast: b.Key);
        var press = new RefusalObs(p.S.Skills.LastCastResult, p.Hero.Motion == HeroMotion.Skill, mpBefore, v?.Mp ?? 0, cooldownBefore, b.CooldownLeftMs, StepMs);
        return new BusyObs(premise, press, skillBefore, p.Hero.SkillId, castsBefore, p.S.SkillCasts);
    }

    /// <summary>
    /// 状态采样:空房间(怪物在范围之外)、主角有生命魔法值,先把主角弄进 <paramref name="state"/>(跳起来、挨一下、被打倒),满蓝按 <paramref name="label"/> 的键,记按键前后状态。
    /// </summary>
    internal static StateRefusalObs SampleStateRefusal(AttackWorld w, string label, HeroState state)
    {
        Probe p = Open(w, true, w.FarDx);
        HeroSkillSlot slot = SlotOf(p, w, label);
        HeroVitals v = VitalsOf(p);
        p.Idle(SettleSteps);
        bool premise;
        switch (state)
        {
            case HeroState.Airborne:
                p.Tick(jump: true);
                p.Tick();
                premise = p.Hero.IsAirborne;
                break;
            case HeroState.Hurt:
                premise = p.Hero.BeginHurt(300, 0, 0, true) && p.Hero.IsHurt;
                break;
            default:
                premise = p.Hero.BeginDown() && p.Hero.IsDown;
                break;
        }
        v.Restore();
        int mpBefore = v.Mp;
        double cooldownBefore = slot.CooldownLeftMs;
        p.Tick(cast: slot.Key);
        var press = new RefusalObs(p.S.Skills.LastCastResult, p.Hero.Motion == HeroMotion.Skill, mpBefore, v.Mp, cooldownBefore, slot.CooldownLeftMs, StepMs);
        return new StateRefusalObs(premise, press);
    }

    // ------------------------------------------------------------------ 回归:记录、判据、采样

    /// <summary>
    /// 一次放出的整体观察(S58、S33、S30 在"学了 S31"与"没学 S31"两种会话里各采一份对照):状态结束时刻(毫秒)、命中次数、总伤害,
    /// 以及技能槽上的耗蓝与冷却(技能数据)。
    /// </summary>
    internal readonly record struct RegressionObs(int EndMs, int Hits, long Damage, int Cost, int CooldownMs);

    /// <summary>
    /// 回归核对:S31 学了的会话里 S58、S33、S30 的放出与没学 S31 的会话里逐项相同(状态结束时刻、命中次数、总伤害、耗蓝、冷却:多了、少了各红);对照组本身真的命中了(否则对照没有意义)。
    /// </summary>
    internal static List<(bool Ok, string What)> CheckRegression(RegressionObs with, RegressionObs without, string name)
    {
        return new List<(bool Ok, string What)>
        {
            (without.Hits >= 1, name + " 对照组没有命中,回归对照没有意义"),
            (with.EndMs >= without.EndMs, name + " 学了 S31 之后状态结束得更早"),
            (with.EndMs <= without.EndMs, name + " 学了 S31 之后状态结束得更晚"),
            (with.Hits >= without.Hits, name + " 学了 S31 之后命中次数变少了"),
            (with.Hits <= without.Hits, name + " 学了 S31 之后命中次数变多了"),
            (with.Damage >= without.Damage, name + " 学了 S31 之后总伤害变低了"),
            (with.Damage <= without.Damage, name + " 学了 S31 之后总伤害变高了"),
            (with.Cost >= without.Cost, name + " 学了 S31 之后耗蓝变少了"),
            (with.Cost <= without.Cost, name + " 学了 S31 之后耗蓝变多了"),
            (with.CooldownMs >= without.CooldownMs, name + " 学了 S31 之后冷却变短了"),
            (with.CooldownMs <= without.CooldownMs, name + " 学了 S31 之后冷却变长了"),
        };
    }

    /// <summary>
    /// 回归采样:按 <paramref name="cut"/> 造会话,所有候选距离上各摆一个怪(主角没有生命魔法值),站稳,放一次 <paramref name="label"/>,走到技能与对象结束。
    /// 前提:被截成"没学 S31"的会话里 S31 真的没有技能槽(否则两边会话一模一样,回归对照恒绿);不成立记成探测没跑成,不改健康运行的核对项数。
    /// </summary>
    internal static RegressionObs SampleRegression(AttackWorld w, string label, SessionCut cut)
    {
        Probe p = Open(w, new AttackSessionRequest(false, w.HitGaps.ToArray(), cut));
        if (cut == SessionCut.WithoutS31 && w.Ids.TryGetValue(BorrowerLabel, out int borrowerId) && p.S.Skills.SlotOfSkill(borrowerId) != null)
        {
            throw new SampleFailed(BorrowerLabel + " 本该没学的对照会话里还有它的技能槽,回归对照没有意义");
        }
        HeroSkillSlot slot = SlotOf(p, w, label);
        p.Idle(HitSettleSteps);
        int hits0 = p.S.Hits;
        long damage0 = p.S.TotalDamage;
        p.Tick(cast: slot.Key);
        if (p.S.Skills.LastCastResult != SkillCastResult.Cast)
        {
            throw new SampleFailed(label + " 放不出来(结果是 " + p.S.Skills.LastCastResult + ")");
        }
        int steps = 1;
        for (int i = 1; i < CastCap && (p.Hero.Motion == HeroMotion.Skill || p.S.HeroObjects.Count > 0); i++)
        {
            p.Tick();
            steps++;
        }
        return new RegressionObs(steps * StepMs, p.S.Hits - hits0, p.S.TotalDamage - damage0, slot.ConsumeMp, slot.CooldownMs);
    }

    // ------------------------------------------------------------------ 一个格子的整套核对(M5b-1)

    private static readonly (LungeInput Input, string Word)[] LungeCases =
    {
        (LungeInput.Forward, "顺按"),
        (LungeInput.None, "不按"),
        (LungeInput.Reverse, "反按"),
        (LungeInput.UpOnly, "只按上"),
        (LungeInput.DownOnly, "只按下"),
    };

    private static readonly (HeroState State, string Word)[] StateCases =
    {
        (HeroState.Airborne, "腾空"),
        (HeroState.Hurt, "受伤"),
        (HeroState.Down, "倒地"),
    };

    /// <summary>
    /// 一个(职业 × 枪)格子的 M5b-1 核对(前冲、借表、出身、保持阶段、互斥、回归),每组的结果写一行;格子里没有 S30 或 S31 的技能号时,对应的组跳过。
    /// 命令行与测试共用:命令行的 <see cref="AttackWorld"/> 用本机数据造会话,测试用合成世界造。<paramref name="log"/> 为空写到控制台。
    /// </summary>
    internal static void CheckWorldM5b1(AttackWorld w, GunnerShoot.Tally tally, Action<string>? log = null)
    {
        log ??= Console.WriteLine;
        bool hasLender = w.Ids.ContainsKey(LenderLabel);
        bool hasBorrower = w.Ids.ContainsKey(BorrowerLabel);
        var reaches = new Dictionary<string, int>();
        int Reach(string label)
        {
            if (!reaches.TryGetValue(label, out int gap))
            {
                gap = ReachOf(w, label);
                reaches[label] = gap;
            }
            return gap;
        }

        // 1. 前冲
        if (hasLender)
        {
            string who = w.Name + " " + LenderLabel + " 前冲";
            var words = new List<string>();
            bool? facing = null;
            if (!Group(tally, who + " 朝向", () =>
            {
                facing = PickLungeFacing(w);
                return new List<(bool Ok, string What)>();
            }))
            {
                words.Add("朝向 失败");
            }
            if (facing != null)
            {
                bool left = facing.Value;
                foreach ((LungeInput input, string word) in LungeCases)
                {
                    string name = who + " " + word;
                    bool ok = Group(tally, name, () =>
                    {
                        LungeObs o = SampleLunges(w, LenderLabel, left, input)[0];
                        return input == LungeInput.Forward ? CheckLunge(o, ExpectedLungeTotalPx(), GunnerAttackRules.S30LungeStartFrame, name) : CheckNoLunge(o, name);
                    });
                    words.Add(word + " " + Word(ok));
                }
                string swingName = who + " 换击重判";
                bool swings = Group(tally, swingName, () =>
                {
                    LungeInput[] inputs = { LungeInput.Forward, LungeInput.None, LungeInput.Forward };
                    List<LungeObs> obs = SampleLunges(w, LenderLabel, left, inputs);
                    var checks = new List<(bool Ok, string What)>();
                    for (int i = 0; i < inputs.Length; i++)
                    {
                        string swing = swingName + "第 " + (i + 1).ToString(CultureInfo.InvariantCulture) + " 击";
                        checks.AddRange(inputs[i] == LungeInput.Forward ? CheckLunge(obs[i], ExpectedLungeTotalPx(), GunnerAttackRules.S30LungeStartFrame, swing) : CheckNoLunge(obs[i], swing));
                    }
                    return checks;
                });
                words.Add("换击重判 " + Word(swings));
            }
            log("    " + LenderLabel + " 前冲:" + string.Join("、", words));

            foreach (string label in NoLungeLabels)
            {
                if (!w.Ids.ContainsKey(label) || facing == null)
                {
                    continue;
                }
                string noName = w.Name + " " + label + " 前冲";
                bool still = Group(tally, noName, () =>
                {
                    LungeInput[] inputs = LungeCases.Select(c => c.Input).ToArray();
                    List<LungeObs> obs = SampleLunges(w, label, facing.Value, inputs);
                    var checks = new List<(bool Ok, string What)>();
                    for (int i = 0; i < inputs.Length; i++)
                    {
                        checks.AddRange(CheckNoLunge(obs[i], noName + " " + LungeCases[i].Word));
                    }
                    return checks;
                });
                log("    " + label + " 前冲:五种按法都不位移 " + Word(still));
            }
        }

        // 2. 借表
        if (hasLender && hasBorrower)
        {
            string who = w.Name + " " + BorrowerLabel + " 借表";
            var words = new List<string>();
            bool values = Group(tally, who, () => CheckBorrow(SampleBorrow(w, BorrowerLabel, LenderLabel, Reach(BorrowerLabel)), who));
            words.Add("动画与伤害取 " + LenderLabel + " 的 " + Word(values));
            foreach ((SessionCut cut, string word) in new[] { (SessionCut.LenderMissing, LenderLabel + " 槽缺失"), (SessionCut.LenderZero, LenderLabel + " 零级") })
            {
                string name = who + " " + word + "时";
                bool ok = Group(tally, name, () => CheckRefusal(SampleBorrowCut(w, BorrowerLabel, cut), SkillCastResult.NotBound, true, name));
                words.Add(word + "时放不出 " + Word(ok));
            }
            log("    " + BorrowerLabel + " 借表:" + string.Join("、", words));
        }

        // 3. 出身
        if (RegisteredLabels.Any(l => w.Ids.ContainsKey(l)))
        {
            string who = w.Name + " 出身";
            bool ok = Group(tally, who, () => CheckOrigins(SampleOrigins(w), OriginLabels, who));
            log("    出身:带自己出身号的 " + string.Join(" ", OriginLabels) + "、其余缺省 " + Word(ok));
        }

        // 4. 保持阶段与交接缝
        if (hasBorrower)
        {
            string who = w.Name + " " + BorrowerLabel + " 保持";
            var words = new List<string>();
            int minHold = GunnerAttackRules.S31MinHoldMs;
            foreach ((HoldScenario scenario, bool alive, bool answer, string word) in new[]
            {
                (HoldScenario.Alive, true, false, "命中后按时交接、没接手就结束"),
                (HoldScenario.AliveTaken, true, true, "接手后技能不结束"),
                (HoldScenario.Dead, false, false, "目标死了如实告知"),
            })
            {
                string name = who + " " + word;
                bool ok = Group(tally, name, () => CheckHoldTimeline(SampleHold(w, BorrowerLabel, Reach(BorrowerLabel), scenario, minHold), minHold, alive, answer, name));
                words.Add(word + " " + Word(ok));
            }
            string interruptName = who + " 被打断";
            bool interrupted = Group(tally, interruptName, () => CheckHoldInterrupted(SampleHold(w, BorrowerLabel, Reach(BorrowerLabel), HoldScenario.Interrupted, minHold), interruptName));
            words.Add("被打断不交接 " + Word(interrupted));
            string noHitName = who + " 没命中";
            bool noHit = Group(tally, noHitName, () => CheckNoHold(SampleHold(w, BorrowerLabel, Reach(BorrowerLabel), HoldScenario.NoHit, minHold), false, noHitName));
            words.Add("没命中不保持 " + Word(noHit));
            if (hasLender)
            {
                string lenderName = w.Name + " " + LenderLabel + " 不保持";
                bool lender = Group(tally, lenderName, () => CheckNoHold(SampleHold(w, LenderLabel, Reach(LenderLabel), HoldScenario.Alive, minHold), true, lenderName));
                words.Add(LenderLabel + " 不保持 " + Word(lender));
            }
            log("    " + BorrowerLabel + " 保持:" + string.Join("、", words));
        }

        // 5. 互斥:S30 与 S31 进行中、S31 保持中按任何技能键;腾空、受伤、倒地时 S30 与 S31 不放宽
        List<string> keys = RegisteredLabels.Where(l => w.Ids.ContainsKey(l)).Concat(OutsiderLabels.Where(l => w.Ids.ContainsKey(l))).ToList();
        bool busyOk = true;
        foreach (string first in new[] { LenderLabel, BorrowerLabel })
        {
            if (!w.Ids.ContainsKey(first))
            {
                continue;
            }
            foreach (string second in keys)
            {
                string name = w.Name + " " + first + " 进行中按 " + second;
                busyOk &= Group(tally, name, () => CheckBusy(SampleBusy(w, first, second, false, 0), first == second ? SkillCastResult.Cooldown : SkillCastResult.Busy, name));
            }
        }
        bool holdBusyOk = true;
        if (hasBorrower)
        {
            foreach (string second in keys)
            {
                string name = w.Name + " " + BorrowerLabel + " 保持中按 " + second;
                holdBusyOk &= Group(tally, name, () => CheckBusy(SampleBusy(w, BorrowerLabel, second, true, Reach(BorrowerLabel)), BorrowerLabel == second ? SkillCastResult.Cooldown : SkillCastResult.Busy, name));
            }
        }
        bool statesOk = true;
        foreach (string label in new[] { LenderLabel, BorrowerLabel })
        {
            if (!w.Ids.ContainsKey(label))
            {
                continue;
            }
            foreach ((HeroState state, string word) in StateCases)
            {
                string name = w.Name + " " + word + "时按 " + label;
                statesOk &= Group(tally, name, () => CheckStateRefusal(SampleStateRefusal(w, label, state), name));
            }
        }
        if (hasLender || hasBorrower)
        {
            log("    互斥:" + LenderLabel + " 与 " + BorrowerLabel + " 进行中按任何键被挡(同键是冷却) " + Word(busyOk) + ";" + BorrowerLabel + " 保持中按任何键被挡 " + Word(holdBusyOk)
                + ";腾空、受伤、倒地时不放宽 " + Word(statesOk));
        }

        // 6. 回归:S58、S33、S30 的放出与命中不因 S31 学没学而变
        if (hasBorrower)
        {
            var words = new List<string>();
            foreach (string label in new[] { "S58", "S33", LenderLabel })
            {
                if (!w.Ids.ContainsKey(label))
                {
                    continue;
                }
                string name = w.Name + " " + label + " 不受 " + BorrowerLabel + " 影响";
                bool ok = Group(tally, name, () => CheckRegression(SampleRegression(w, label, SessionCut.None), SampleRegression(w, label, SessionCut.WithoutS31), name));
                words.Add(label + " " + Word(ok));
            }
            log("    回归:学了 " + BorrowerLabel + " 之后 " + string.Join("、", words));
        }
    }
}
