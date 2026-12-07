using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Dnf.Data;
using Dnf.Game;
using Dnf.Game.Act;
using Dnf.Play;
using Dnf.Render;

namespace Dnf.Cli.Analysis;

// gunner-check status 的采样与命令入口里读本机数据的部分(判据与记录类型在 GunnerStatusCheck.cs)。
internal static partial class GunnerStatusCheck
{
    /// <summary>"身体命中技能"取样的候选距离(像素;与 <see cref="GunnerAttackCheck.DefaultHitGaps"/> 同一组):依次试,取第一个打中且怪物还活着的。</summary>
    internal static readonly int[] DefaultStunGaps = { 40, 80, 120, 170, 230, 300, 380 };

    /// <summary>"持有物的子弹"取样的候选距离(像素):远到近战挥击够不着,第一个命中是子弹。</summary>
    internal static readonly int[] DefaultFreezeGaps = { 220, 300, 380 };

    /// <summary>默认路径取样里怪物离主角多远(像素)。</summary>
    internal const int DefaultPlainGap = 150;

    /// <summary>放一次技能最多看多少步。</summary>
    internal const int CastCap = 800;

    /// <summary>按住攻击键等第一次命中最多看多少步。</summary>
    internal const int ShotCap = 400;

    /// <summary>等近处的怪物进入出招阶段(<see cref="SampleInterrupt"/>),或等被挂状态的怪物走出出招阶段(<see cref="RunTwin"/> 的 notAttacking)最多看多少步。</summary>
    internal const int AttackCatchCap = 600;

    /// <summary>出招取样挂状态的时刻,最多晚于出招阶段开始多少步(让打断发生在一招的中途,不只是刚起手);这一招放得不够久就少晚几步。</summary>
    internal const int AttackLead = 3;

    /// <summary>默认路径取样的整段步数。</summary>
    internal const int PlainSteps = 300;

    /// <summary>受击取样与隔离取样里挂的"很久"的状态(毫秒):取样期间不会到期。</summary>
    internal const int LongStatusMs = 5000;

    /// <summary>
    /// 造会话的请求:怪物摆在主角出生点朝向一侧的哪些距离上(像素,同一深度);主角有没有生命魔法;
    /// <c>Kind</c> 是怪物种类的序号(0 是来源自己的取样怪,1 起是载荷流程取样时备用的更厚的种类,见 <see cref="StatusWorld.FlowKinds"/>)。
    /// </summary>
    internal readonly record struct StatusSessionRequest(IReadOnlyList<int> MonsterDx, bool Vitals, int Kind = 0);

    /// <summary>
    /// 一个(职业 × 枪)格子的会话来源:<see cref="Make"/> 造会话(联网主角穿这把枪、学会 S05 与 S33,各占一个快捷格),<see cref="Ids"/> 给出匿名号对应的技能号(只在内存里用,不打印)。
    /// 命令行用本机数据造,测试用合成世界造。状态表由采样器装(<see cref="Table"/>),不由来源管。
    /// </summary>
    internal sealed class StatusWorld
    {
        public int Job;
        public string Name = "";
        public Func<StatusSessionRequest, RoomCombatSession?> Make = _ => null;
        public IReadOnlyDictionary<string, int> Ids = new Dictionary<string, int>();
        public IReadOnlyList<int> StunGaps = DefaultStunGaps;
        public IReadOnlyList<int> FreezeGaps = DefaultFreezeGaps;
        public int Far = FarDistance;
        public IReadOnlyList<int> Near = NearDistances;
        public int PlainGap = DefaultPlainGap;

        /// <summary>
        /// 载荷流程取样可用的怪物种类个数(缺省 1:只有来源自己的取样怪)。本机数据里怪物一击就死时第一个种类取不到"打中且还活着"的样本,
        /// 流程取样就依次换下一个种类(<see cref="StatusSessionRequest.Kind"/> 从 0 数)再试;其余取样只用种类 0。
        /// </summary>
        public int FlowKinds = 1;

        /// <summary>整套核对里遇到的、不算失败但要告诉读者的情形(例如取样怪一击即死):<see cref="CheckWorld"/> 往里加,调用方随结果行一起打印。</summary>
        public List<string> Notes = new();

        /// <summary>
        /// 几率列量纲取样的来源(每个匿名号 × 可学等级一条):命令行里由 <see cref="ChanceSourcesFor"/> 读本机技能数据造,合成世界的测试给自己的合成列。
        /// 空表示这个世界没有可取样的几率列——<see cref="CheckWorld"/> 里量纲那一组会把它记成"没有取到样本"的失败,不是通过。
        /// </summary>
        public IReadOnlyList<ChanceColumnSource> ChanceSources = Array.Empty<ChanceColumnSource>();

        /// <summary>整套核对产出的结果行(例如几率量纲那一行,只有个数与匿名号):<see cref="CheckWorld"/> 往里加,调用方随结果行一起打印。</summary>
        public List<string> Lines = new();

        /// <summary>
        /// 为空(命令行)时 S05 走真实链路:按快捷键放技能、等动作结束、持有物装好;测试的合成世界没有可放的 S05,给一个"直接把持有物装进会话"的委托代替放技能这一步。
        /// </summary>
        public Action<RoomCombatSession>? LoadFreeze;
    }

    /// <summary>探测没能摆出来(会话造不出、技能没学到、放不出……):由调用方记成一条失败,不是判据的失败。</summary>
    internal sealed class SampleFailed : Exception
    {
        public SampleFailed(string why)
            : base(why)
        {
        }
    }

    /// <summary>
    /// 一个等级的几率列取样来源:匿名号、技能等级、从技能数据里按登记的几率列直接读出的原始列值(不经折叠与换算)、产品折叠出来的槽。
    /// 几率列值不为正的等级不产生槽,不列入。
    /// </summary>
    internal readonly record struct ChanceColumnSource(string Label, int Level, int RawColumn, ActiveStatusEntry Entry);

    /// <summary>一次会话的操作封装:主角站着不动、只按给定的键;怪物自由行动(受控孪生比的就是它们)。</summary>
    internal sealed class Probe
    {
        public Probe(RoomCombatSession session)
        {
            S = session;
        }

        public RoomCombatSession S { get; }

        public TownHero Hero => S.Hero;

        public MonsterActor M(int index) => S.Monsters[index];

        public void Tick(SkillKeys cast = SkillKeys.None, bool press = false, bool held = false)
        {
            S.SkillsHeld = held ? SkillKeys.Attack : SkillKeys.None;
            S.Update(StepMs, 0, 0, press, false, cast);
        }

        public void Run(int steps)
        {
            for (int i = 0; i < steps; i++)
            {
                Tick();
            }
        }
    }

    private static readonly ActiveStatusTable SharedTable = Table();

    /// <summary>中性状态表:几率的等级差比率取 0,状态等级与怪物等级不同也不改几率(几率列量纲取样用它,把几率换算与等级差修正隔开)。</summary>
    private static readonly ActiveStatusTable NeutralTable = Table(0);

    private static ActiveStatusEntry Entry(ActiveStatusKind kind, float chance, int level, int duration)
    {
        return ActiveStatusEntry.Create(kind, chance, level, duration);
    }

    private static Probe Open(StatusWorld w, IReadOnlyList<int> dx, bool vitals = false, bool install = true, int kind = 0)
    {
        RoomCombatSession? s = w.Make(new StatusSessionRequest(dx, vitals, kind));
        if (s == null)
        {
            throw new SampleFailed("带怪物的会话造不出");
        }
        s.UseStatuses(install ? SharedTable : null);
        if (s.Monsters.Count != dx.Count)
        {
            throw new SampleFailed("会话里的怪物个数与摆放的不同");
        }
        // 怪物造出来时带着自己的状态抗性(MS-1-F2 R2,本机数据里有的怪物对冰冻、眩晕有抗性):取样要的是"几率就是几率",
        // 所以先把会话里每只怪物的抗性清成 0;抗性取样(SampleResistance)自己按格子装抗性。
        foreach (MonsterActor monster in s.Monsters)
        {
            monster.SetStatusResistance(null);
        }
        return new Probe(s);
    }

    private static HeroSkillSlot SlotOf(Probe p, StatusWorld w, string label)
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

    /// <summary>走到主角离开技能动作为止(最多 <see cref="CastCap"/> 步)。</summary>
    private static void RunOutSkill(Probe p)
    {
        int n = 0;
        while (p.Hero.Motion == HeroMotion.Skill)
        {
            if (++n > CastCap)
            {
                throw new SampleFailed("技能动作一直没有结束");
            }
            p.Tick();
        }
    }

    private static MonsterSample Sample(MonsterActor m)
    {
        return new MonsterSample(m.X, m.Y, m.Z, m.Phase, m.PhaseMs, m.AiClockMs, m.AttackIndex, m.CurrentFrame, m.CurrentAnimationPath, m.ControlLocked, m.ControlRemainingMs);
    }

    private static MonsterActor Warmed(StatusWorld w, out Probe p)
    {
        p = Open(w, new[] { w.Far });
        p.Run(WarmSteps);
        MonsterActor m = p.M(0);
        if (!m.IsAlive || m.IsGone)
        {
            throw new SampleFailed("怪物在取样开始前就死了或消失了");
        }
        return m;
    }

    // ------------------------------------------------------------------ 采样:施加(在合成状态表上直接对怪物调公开的 ApplyStatus)

    /// <summary>
    /// 固定种子的掷骰序列 + 阈值上下各一个边界样本,逐个施加到一只刚清空状态的怪物上。几率 <paramref name="percent"/> 是百分数(1000 = 必中)。
    /// 槽的状态等级取怪物自己的等级:状态等级不大于 0 的槽对怪物不生效(MS-1-F2 R3),又要让几率不被等级差改动(差为 0 时因子恰为 1、绝对量项恰为 0)。
    /// </summary>
    internal static List<ApplyTrial> SampleChance(MonsterActor m, ActiveStatusKind kind, float percent, int seed)
    {
        var rolls = new List<double>();
        var rng = new Random(seed);
        for (int i = 0; i < ChanceSamples; i++)
        {
            rolls.Add(rng.NextDouble());
        }
        double edge = percent / 100.0;
        if (edge > 0.0 && edge < 1.0)
        {
            rolls.Add(edge - 1e-9);
            rolls.Add(edge);
        }
        rolls.Add(0.0);
        rolls.Add(0.999999);
        var trials = new List<ApplyTrial>();
        foreach (double roll in rolls)
        {
            m.ClearStatus();
            ActiveStatusApply r = m.ApplyStatus(Entry(kind, percent, Math.Max(1, m.Level), 300), SharedTable, roll);
            trials.Add(new ApplyTrial(roll, r, m.ControlLocked, m.ControlRemainingMs));
        }
        m.ClearStatus();
        return trials;
    }

    /// <summary>
    /// 几率列量纲取样(MS-1-F2 R1):对 <paramref name="w"/> 的每个取样来源(<see cref="StatusWorld.ChanceSources"/> 里这一种状态的每个等级),
    /// 把产品折出来的槽挂到一只新的真实怪物上——中性状态表(等级差不改几率)、槽的状态等级与持续取固定值(<see cref="ProbeStatusLevel"/>、<see cref="ProbeDurationMs"/>,把几率以外的因素隔开)、
    /// 每次先清状态——掷骰值取"列值 ÷ 1000 这个阈值之下一点 / 之上一点"(<see cref="DimensionRolls"/>,阈值由列值独立算出),记下各自挂上与否。
    /// 没有取样来源抛采样失败。
    /// </summary>
    internal static List<ChanceDimObs> SampleChanceDimension(StatusWorld w, ActiveStatusKind kind)
    {
        string label = KindWord(kind);
        List<ChanceColumnSource> sources = w.ChanceSources.Where(src => src.Label == label).ToList();
        if (sources.Count == 0)
        {
            throw new SampleFailed(label + " 没有可取样的几率列(技能数据里没有几率列为正的等级)");
        }
        MonsterActor m = Warmed(w, out _);                       // 新怪物:它的状态集在第一次挂上时拿中性表建
        var obs = new List<ChanceDimObs>();
        foreach (ChanceColumnSource src in sources)
        {
            (double below, double above) = DimensionRolls(src.RawColumn);
            bool landedBelow = LandsOnNeutral(m, src.Entry, below);
            bool landedAbove = LandsOnNeutral(m, src.Entry, above);
            obs.Add(new ChanceDimObs(w.Job, label, src.Level, src.RawColumn, landedBelow, landedAbove));
        }
        m.ClearStatus();
        return obs;
    }

    /// <summary>量纲取样把槽的状态等级整理成这个值(1:等级不大于 0 的槽对怪物不生效,又不能让来源里的等级差影响几率;中性状态表下任何不小于 1 的等级几率都不变)。</summary>
    internal const int ProbeStatusLevel = 1;

    /// <summary>量纲取样把槽的持续整理成这个毫秒数(正数即可,取样不看持续)。</summary>
    internal const int ProbeDurationMs = 300;

    /// <summary>
    /// 折出来的槽(只取它的种类与几率)挂到 <paramref name="m"/> 上:状态等级取 <see cref="ProbeStatusLevel"/>、持续取 <see cref="ProbeDurationMs"/>、用中性状态表、先清状态,
    /// 按给定掷骰值看挂不挂得上——几率以外的因素(等级差、持续、上一次的状态)都隔开。<paramref name="m"/> 的状态集必须还没建过(或建时用的就是中性表),否则怪物自己的集合会带着另一张表。
    /// </summary>
    internal static bool LandsOnNeutral(MonsterActor m, ActiveStatusEntry folded, double roll)
    {
        m.ClearStatus();
        ActiveStatusApply r = m.ApplyStatus(Entry(folded.Kind, folded.Probability, ProbeStatusLevel, ProbeDurationMs), NeutralTable, roll);
        m.ClearStatus();
        return r == ActiveStatusApply.Applied;
    }

    /// <summary>
    /// 一个技能所有可学等级的几率列取样来源:对等级 1 到 <paramref name="levels"/>,按登记的列(<paramref name="columns"/>,与产品折叠同一份,静态位按 0 读)
    /// 从技能数据的 [level info] 取这一级各列的值;原始几率列值取"这一族几率类别词那一列"的值(直接读出,不经折叠),折出的槽取产品折叠的结果;
    /// 几率列值不为正的等级(折叠时不产生槽)不列入。
    /// </summary>
    internal static List<ChanceColumnSource> ChanceSourcesFor(string label, IReadOnlyList<UnwiredColumn> columns, SkillDef def, int levels)
    {
        var family = Families.First(f => f.Label == label);
        int chanceAt = -1;
        for (int i = 0; i < columns.Count; i++)
        {
            if (columns[i].Category == family.Chance)
            {
                chanceAt = i;
            }
        }
        var list = new List<ChanceColumnSource>();
        if (chanceAt < 0)
        {
            return list;
        }
        for (int level = 1; level <= levels; level++)
        {
            var values = new int[columns.Count];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = columns[i].IsStatic ? 0 : def.GetLevel(level, columns[i].Index, false);
            }
            int raw = values[chanceAt];
            ActiveStatusEntry? entry = MonsterStatusRules.Fold(columns, values).FirstOrDefault(e => e.Kind == family.Kind);
            if (raw > 0 && entry != null)
            {
                list.Add(new ChanceColumnSource(label, level, raw, entry));
            }
        }
        return list;
    }

    /// <summary>
    /// 等级差取样:状态等级高于、低于、等于怪物与状态等级为 0,各取基准几率附近、离阈值至少 0.25 个百分点的掷骰值。
    /// 状态等级为 0 的槽对怪物不生效(MS-1-F2 R3):两个样本的掷骰值取 0.4975(基准几率之内,若没有这条规则就会挂上)与 0(最小的数,怎样的正几率都会挂上),都应挂不上。
    /// </summary>
    internal static List<LevelTrial> SampleLevels(MonsterActor m, ActiveStatusKind kind)
    {
        int victim = m.Level;
        var trials = new List<LevelTrial>();
        var plan = new List<(int Status, double Roll)>
        {
            (victim + LevelGapUp, 0.525),
            (victim, 0.4975),
            (victim, 0.5025),
            (0, 0.4975),
            (0, 0.0),
        };
        if (victim >= 2)
        {
            plan.Add((victim - Math.Min(victim - 1, LevelGapUp), 0.4975));
        }
        foreach ((int status, double roll) in plan)
        {
            m.ClearStatus();
            ActiveStatusApply r = m.ApplyStatus(Entry(kind, (float)LevelBasePercent, status, 300), SharedTable, roll);
            trials.Add(new LevelTrial(status, victim, roll, r == ActiveStatusApply.Applied));
        }
        m.ClearStatus();
        return trials;
    }

    // ------------------------------------------------------------------ 采样:抗性与状态等级 0(MS-1-F2 R2、R3)

    /// <summary>"另一种状态免疫"那几格里这一种自己的抗性(百分数):0 与 50。</summary>
    internal static readonly int[] OtherImmuneOwnResistances = { 0, 50 };

    /// <summary>
    /// 抗性取样(MS-1-F2 R2):对一只新的真实怪物逐格施加——<see cref="ResistanceGrid"/> × <see cref="ResistanceBases"/> 的非必中槽、每个抗性下的必中槽、
    /// "另一种状态免疫"的几格(<see cref="OtherImmuneOwnResistances"/>)。每一格先把抗性装成"这个种类自己那一项取格子里的值、另一种状态那一项取 0(或 100)、其余为 0",
    /// 槽的状态等级与持续取固定值(<see cref="ProbeStatusLevel"/>、<see cref="ProbeDurationMs"/>),用中性状态表(等级差不改几率)、每次先清状态,
    /// 按 <see cref="ResistRolls"/> 的掷骰值逐个施加,记下挂上与否。<paramref name="m"/> 的状态集必须还没建过(或建时用的就是中性表)。
    /// </summary>
    internal static void AddResistanceTrials(MonsterActor m, ActiveStatusKind kind, List<ResistTrial> trials)
    {
        void One(bool certain, double basePercent, int resist, bool otherImmune)
        {
            int[] percents = ResistanceArray(kind, resist, otherImmune);
            float chance = certain ? ActiveStatusFormulas.CertainProbability : (float)basePercent;
            foreach (double roll in ResistRolls(certain, basePercent, resist))
            {
                m.SetStatusResistance(percents);
                m.ClearStatus();
                ActiveStatusApply r = m.ApplyStatus(Entry(kind, chance, ProbeStatusLevel, ProbeDurationMs), NeutralTable, roll);
                trials.Add(new ResistTrial(kind, certain, basePercent, resist, otherImmune, roll, r == ActiveStatusApply.Applied));
                m.ClearStatus();
            }
        }

        foreach (int resist in ResistanceGrid)
        {
            foreach (double basePercent in ResistanceBases)
            {
                One(false, basePercent, resist, false);
            }
            One(true, ActiveStatusFormulas.CertainProbability, resist, false);
        }
        foreach (int resist in OtherImmuneOwnResistances)
        {
            One(false, 50.0, resist, true);
        }
        m.SetStatusResistance(null);
    }

    /// <summary>
    /// 抗性取样:一只普通取样怪、再加一只首领(种类候选里第一个首领;没有就在 <see cref="StatusWorld.Notes"/> 记一条,不算失败)各做一遍 <see cref="AddResistanceTrials"/>。
    /// R2 去掉了"首领抗性"的占位——首领与普通怪物走同一条折算。
    /// </summary>
    internal static List<ResistTrial> SampleResistance(StatusWorld w, ActiveStatusKind kind)
    {
        var trials = new List<ResistTrial>();
        AddResistanceTrials(Warmed(w, out _), kind, trials);
        MonsterActor? boss = WarmedBoss(w);
        if (boss != null)
        {
            AddResistanceTrials(boss, kind, trials);
        }
        else
        {
            w.Notes.Add("未取到首领样本:抗性折算只在普通怪物上核对");
        }
        return trials;
    }

    /// <summary>依次试各个怪物种类,返回第一只"是首领、活着、还在场"的怪物(新会话、已热身);没有返回 null。</summary>
    private static MonsterActor? WarmedBoss(StatusWorld w)
    {
        for (int kind = 0; kind < w.FlowKinds; kind++)
        {
            Probe p = Open(w, new[] { w.Far }, kind: kind);
            p.Run(WarmSteps);
            MonsterActor m = p.M(0);
            if (m.IsBoss && m.IsAlive && !m.IsGone)
            {
                return m;
            }
        }
        return null;
    }

    /// <summary>状态等级 0 取样把取样怪的生命上限加到这么多(点):大到第一击打不死,"挨了一击而怪物还活着"才会让"没掷骰"有意义。</summary>
    internal const int HardenedHp = 100_000_000;

    /// <summary>把取样怪的生命抬到打不死:经属性附加物加生命上限(来源取怪物自己),再回满。</summary>
    internal static void Harden(MonsterActor m)
    {
        m.AddStatAppendage(new StatChange(StatChangeTypes.HpMax, false, HardenedHp), 0, m.ActSelf);
        m.ActSelf.SetHp(m.HpMax);
    }

    /// <summary>把技能槽每一阶段命中信息带的怪物载荷换成 <paramref name="payload"/> 一个槽(阶段命中信息是可改的列表时;不是就抛采样失败)。</summary>
    internal static void InjectPayload(HeroSkillSlot slot, ActiveStatusEntry payload)
    {
        if (slot.StageStrikes is not IList<HeroStrikeInfo> strikes || strikes.IsReadOnly)
        {
            throw new SampleFailed(StunLabel + " 的阶段命中信息换不了载荷(不是可改的列表)");
        }
        for (int i = 0; i < strikes.Count; i++)
        {
            strikes[i] = strikes[i].WithMonsterStatuses(new[] { payload });
        }
    }

    /// <summary>
    /// 状态等级 0 取样(MS-1-F2 R3):各用一只从没挂过状态的新怪物直接施加一个等级 0 与一个等级 1 的必中眩晕槽;
    /// 再在真实会话里放 S33(技能槽每一击带的载荷换成一个必中眩晕槽,取样怪的生命抬到打不死):先换等级 1 的对照(必须"打中、怪物活着、掷了骰"才算有效样本),
    /// 同种类同距离再换等级 0 的,数会话给怪物掷了几次骰。候选距离里没有有效的对照样本抛采样失败。
    /// </summary>
    internal static LevelZeroObs SampleLevelZero(StatusWorld w)
    {
        MonsterActor zero = Warmed(w, out _);
        ActiveStatusApply r0 = zero.ApplyStatus(Entry(ActiveStatusKind.Stun, ActiveStatusFormulas.CertainProbability, 0, ProbeDurationMs), SharedTable, 0.0);
        bool created = zero.Status != null;
        MonsterActor one = Warmed(w, out _);
        ActiveStatusApply r1 = one.ApplyStatus(Entry(ActiveStatusKind.Stun, ActiveStatusFormulas.CertainProbability, 1, ProbeDurationMs), SharedTable, 0.0);

        Action<Probe, HeroSkillSlot> Carry(int statusLevel)
        {
            return (p, slot) =>
            {
                InjectPayload(slot, Entry(ActiveStatusKind.Stun, ActiveStatusFormulas.CertainProbability, statusLevel, ProbeDurationMs));
                Harden(p.M(0));
            };
        }

        var seen = new List<string>();
        for (int kind = 0; kind < w.FlowKinds; kind++)
        {
            foreach (int gap in w.StunGaps)
            {
                PayloadObs control = SampleStun(w, gap, kind, Carry(1));
                seen.Add(Seen(kind, gap, control));
                if (control.Hits < 1 || !control.Alive || control.Rolls < 1)
                {
                    continue;
                }
                PayloadObs level0 = SampleStun(w, gap, kind, Carry(0));
                if (level0.Hits < 1 || !level0.Alive)
                {
                    throw new SampleFailed("状态等级 0 的对照流程没有\"打中且怪物活着\"(" + Seen(kind, gap, level0) + ")");
                }
                return new LevelZeroObs(r0, created, level0.Rolls, r1);
            }
        }
        throw new SampleFailed("候选距离里没有\"打中、怪物活着、掷了骰\"的对照样本(各距离:" + string.Join(" ", seen) + ")");
    }

    /// <summary>持续取样:槽里写了正数、没写(0)、写了负数三种。必中、状态等级 1(合成表的默认时长取一级值)。</summary>
    internal static List<DurationTrial> SampleDurations(MonsterActor m, ActiveStatusKind kind)
    {
        var trials = new List<DurationTrial>();
        foreach (int written in new[] { 750, 0, -5 })
        {
            m.ClearStatus();
            m.ApplyStatus(Entry(kind, ActiveStatusFormulas.CertainProbability, 1, written), SharedTable, 0.0);
            trials.Add(new DurationTrial(written, m.ControlRemainingMs));
        }
        m.ClearStatus();
        return trials;
    }

    /// <summary>叠加取样:同种状态连续挂 500(新挂上)、300(更短)、900(更久)、900(一样久)、200(更短)毫秒,中间不过时间。</summary>
    internal static List<StackStep> SampleStacking(MonsterActor m, ActiveStatusKind kind)
    {
        var steps = new List<StackStep>();
        m.ClearStatus();
        foreach (int ms in new[] { 500, 300, 900, 900, 200 })
        {
            ActiveStatusApply r = m.ApplyStatus(Entry(kind, ActiveStatusFormulas.CertainProbability, 1, ms), SharedTable, 0.0);
            int count = m.Status == null ? 0 : m.Status.Active.Count(s => s.Kind == kind);
            steps.Add(new StackStep(ms, r, m.ControlRemainingMs, count));
        }
        m.ClearStatus();
        return steps;
    }

    /// <summary>两种不同状态取样:先冰冻后眩晕,三组毫秒数(先挂的更久、后挂的更久、一样久)。</summary>
    internal static List<KindPair> SampleKinds(MonsterActor m)
    {
        var pairs = new List<KindPair>();
        foreach ((int first, int second) in new[] { (800, 500), (500, 800), (600, 600) })
        {
            m.ClearStatus();
            m.ApplyStatus(Entry(ActiveStatusKind.Freeze, ActiveStatusFormulas.CertainProbability, 1, first), SharedTable, 0.0);
            m.ApplyStatus(Entry(ActiveStatusKind.Stun, ActiveStatusFormulas.CertainProbability, 1, second), SharedTable, 0.0);
            pairs.Add(new KindPair(ActiveStatusKind.Freeze, first, ActiveStatusKind.Stun, second, m.Status == null ? 0 : m.Status.Active.Count, m.ControlKind));
        }
        m.ClearStatus();
        return pairs;
    }

    /// <summary>打碎取样:冰冻、眩晕各吃一次带火与不带火的命中(都有受击反应)。</summary>
    internal static List<ShatterTrial> SampleShatter(MonsterActor m)
    {
        var trials = new List<ShatterTrial>();
        foreach (ActiveStatusKind kind in new[] { ActiveStatusKind.Freeze, ActiveStatusKind.Stun })
        {
            foreach (bool fire in new[] { false, true })
            {
                m.ClearStatus();
                m.ApplyStatus(Entry(kind, ActiveStatusFormulas.CertainProbability, 1, LongStatusMs), SharedTable, 0.0);
                m.NotifyStatusHit(true, fire);
                trials.Add(new ShatterTrial(kind, fire, m.ControlLocked));
            }
        }
        m.ClearStatus();
        return trials;
    }

    // ------------------------------------------------------------------ 采样:行为(孪生对比)

    /// <summary>孪生取样的结果:自由的会话与被挂上状态的会话,每只怪物各一串逐步采样([0] 是挂上状态的那一刻)。</summary>
    internal sealed class TwinRun
    {
        public readonly List<List<MonsterSample>> Free = new();
        public readonly List<List<MonsterSample>> Held = new();
    }

    /// <summary>
    /// 同种子同摆法造两个会话,各走 <see cref="WarmSteps"/> 步,然后在其中一个里给第 <paramref name="held"/> 只怪挂上 <see cref="ControlSteps"/> × <see cref="StepMs"/> 毫秒的状态,
    /// 再一起走 <paramref name="steps"/> 步(主角始终不动),逐步记下每只怪物。
    /// <paramref name="notAttacking"/> 为真时,预热之后两个会话一起再走,直到被挂状态的那只怪此刻不在出招(最多 <see cref="AttackCatchCap"/> 步,走不出来就是采样失败):
    /// 出招途中被控住的怪物这一招会被打断(MS-1-F2 R4),那类时刻由 <see cref="SampleInterrupt"/> 与 <see cref="CheckAttackInterrupt"/> 管,
    /// 这里喂给 <see cref="CheckControlled"/> 的采样必须是"挂状态时不在出招"的,判据才不用放松。
    /// </summary>
    internal static TwinRun RunTwin(StatusWorld w, ActiveStatusKind kind, IReadOnlyList<int> dx, int held, int steps, bool notAttacking = false)
    {
        Probe free = Open(w, dx);
        Probe hold = Open(w, dx);
        free.Run(WarmSteps);
        hold.Run(WarmSteps);
        if (notAttacking)
        {
            StepsUntilNotAttacking(() => IsAttacking(hold.M(held)), () =>
            {
                free.Tick();
                hold.Tick();
            }, AttackCatchCap);
        }
        ActiveStatusApply r = hold.M(held).ApplyStatus(Entry(kind, ActiveStatusFormulas.CertainProbability, 1, ControlSteps * StepMs), SharedTable, 0.0);
        if (r != ActiveStatusApply.Applied)
        {
            throw new SampleFailed("状态没有挂上(结果 " + r + ")");
        }
        var run = new TwinRun();
        for (int i = 0; i < dx.Count; i++)
        {
            run.Free.Add(new List<MonsterSample> { Sample(free.M(i)) });
            run.Held.Add(new List<MonsterSample> { Sample(hold.M(i)) });
        }
        for (int step = 0; step < steps; step++)
        {
            free.Tick();
            hold.Tick();
            for (int i = 0; i < dx.Count; i++)
            {
                run.Free[i].Add(Sample(free.M(i)));
                run.Held[i].Add(Sample(hold.M(i)));
            }
        }
        return run;
    }

    private static bool IsAttacking(MonsterActor m)
    {
        return m.IsAlive && !m.IsGone && m.Phase == MonsterPhase.Attack;
    }

    /// <summary>
    /// 一边走一边等 <paramref name="attacking"/> 变假:它还为真就先数一步(数到超过 <paramref name="cap"/> 步抛 <see cref="SampleFailed"/>)、再调一次 <paramref name="tick"/>;
    /// 返回走了几步(一开始就不在出招是 0;恰好走 <paramref name="cap"/> 步之后不在出招仍算成功)。
    /// </summary>
    internal static int StepsUntilNotAttacking(Func<bool> attacking, Action tick, int cap)
    {
        int steps = 0;
        while (attacking())
        {
            if (++steps > cap)
            {
                throw new SampleFailed("怪物一直在出招,取不到挂状态时不在出招的时刻");
            }
            tick();
        }
        return steps;
    }

    /// <summary>
    /// 从侦察会话逐步的"此刻在出招吗"序列(<paramref name="attacking"/>[j] 是走了 j + 1 步之后)里选挂状态的那一步(要再走的步数,从 1 数);还没有合适的返回 −1。
    /// 选法:找第一段连着在出招的步子;只有一步的不取(下一步未必还在出招,"没挂上就接着出招"的对照取不到);这一段要么已经连续 <see cref="AttackLead"/> + 2 步(够长),
    /// 要么已经结束(后面跟着一步不在出招、段长不小于 2),否则还在长、先不选(−1,等再走几步);选定的步 = 这段的第一步 + min(<see cref="AttackLead"/>, 段长 − 2):
    /// 挂的时候在出招、挂完的下一步仍在出招,并且尽量晚几步(让打断落在一招的中途)。
    /// </summary>
    internal static int InterruptAttachStep(IReadOnlyList<bool> attacking)
    {
        int i = 0;
        while (i < attacking.Count)
        {
            if (!attacking[i])
            {
                i++;
                continue;
            }
            int onset = i;
            int run = 0;
            while (i < attacking.Count && attacking[i] && run < AttackLead + 2)
            {
                run++;
                i++;
            }
            if (run >= AttackLead + 2)
            {
                return onset + 1 + AttackLead;
            }
            if (i >= attacking.Count)
            {
                return -1;
            }
            if (run >= 2)
            {
                return onset + 1 + (run - 2);
            }
        }
        return -1;
    }

    /// <summary>
    /// 出招取样(MS-1-F2 R4):摆一只近处的怪物(离主角 <paramref name="near"/> 像素,怪物种类 <paramref name="monsterKind"/>),先在一个侦察会话里一步步走,
    /// 按 <see cref="InterruptAttachStep"/> 选出挂状态的那一步;然后同种子造两个会话各走到那一步:一个挂 <see cref="ControlSteps"/> × <see cref="StepMs"/> 毫秒的受控状态(必中),
    /// 一个挂几率 0 的对照槽(挂不上),再一起走 <see cref="ControlSteps"/> + <see cref="AfterSteps"/> 步(对照只记前两步),逐步记下怪物与出招次数。
    /// 最多侦察 <see cref="AttackCatchCap"/> 步还选不出来的返回 null("未取到出招样本",不是失败:近处的怪物不一定会出招)。
    /// </summary>
    internal static InterruptObs? SampleInterrupt(StatusWorld w, ActiveStatusKind kind, int near, int monsterKind = 0)
    {
        int[] dx = { near };
        Probe scout = Open(w, dx, kind: monsterKind);
        var attacking = new List<bool>();
        int attach = -1;
        for (int step = 1; step <= AttackCatchCap && attach < 0; step++)
        {
            scout.Tick();
            attacking.Add(IsAttacking(scout.M(0)));
            attach = InterruptAttachStep(attacking);
        }
        if (attach < 0)
        {
            return null;
        }

        Probe hold = Open(w, dx, kind: monsterKind);
        hold.Run(attach);
        Probe miss = Open(w, dx, kind: monsterKind);
        miss.Run(attach);
        MonsterActor held = hold.M(0);
        MonsterActor missed = miss.M(0);
        if (!IsAttacking(held) || !IsAttacking(missed) || held.SwingNumber != missed.SwingNumber)
        {
            throw new SampleFailed("同种子的会话没有走到同一个出招时刻");
        }
        ActiveStatusApply landed = held.ApplyStatus(Entry(kind, ActiveStatusFormulas.CertainProbability, 1, ControlSteps * StepMs), SharedTable, 0.0);
        if (landed != ActiveStatusApply.Applied)
        {
            throw new SampleFailed("状态没有挂上(结果 " + landed + ")");
        }
        ActiveStatusApply miss0 = missed.ApplyStatus(Entry(kind, 0f, 1, ControlSteps * StepMs), SharedTable, 0.0);

        var heldTrace = new List<MonsterSample> { Sample(held) };
        var heldSwings = new List<long> { held.SwingNumber };
        var missTrace = new List<MonsterSample> { Sample(missed) };
        var missSwings = new List<long> { missed.SwingNumber };
        for (int step = 0; step < ControlSteps + AfterSteps; step++)
        {
            hold.Tick();
            heldTrace.Add(Sample(held));
            heldSwings.Add(held.SwingNumber);
            if (step < 2)
            {
                miss.Tick();
                missTrace.Add(Sample(missed));
                missSwings.Add(missed.SwingNumber);
            }
        }
        return new InterruptObs(heldTrace, heldSwings, missTrace, missSwings, miss0);
    }

    /// <summary>受控期间的受击取样:先挨一次非致命击,再挨一次致命击。</summary>
    internal static HitObs SampleHittable(StatusWorld w, ActiveStatusKind kind)
    {
        MonsterActor m = Warmed(w, out _);
        ActiveStatusApply r = m.ApplyStatus(Entry(kind, ActiveStatusFormulas.CertainProbability, 1, LongStatusMs), SharedTable, 0.0);
        if (r != ActiveStatusApply.Applied)
        {
            throw new SampleFailed("状态没有挂上(结果 " + r + ")");
        }
        const int damage = 1;
        int hpBefore = m.Hp;
        bool firstKilled = m.ApplyHit(damage, false, 0.0, false);
        int hpAfter = m.Hp;
        bool lockedAfter = m.ControlLocked;
        bool secondKilled = m.ApplyHit(m.Hp, false, 0.0, false);
        return new HitObs(hpBefore, damage, hpAfter, lockedAfter, firstKilled, secondKilled, m.IsAlive, m.ControlLocked, m.Status == null ? 0 : m.Status.Active.Count);
    }

    // ------------------------------------------------------------------ 采样:隔离

    /// <summary>两只怪都挂上长时间的状态:打死其中一只(别的怪仍受控、剩余不变),另开一个会话清空怪物状态(都不再受控、怪物仍活着)。</summary>
    internal static (DeathObs Death, ClearObs Clear) SampleIsolation(StatusWorld w)
    {
        int[] dx = { w.Far, w.Far + BystanderGap };
        Probe p = Open(w, dx);
        p.Run(WarmSteps);
        foreach (MonsterActor m in p.S.Monsters)
        {
            m.ApplyStatus(Entry(ActiveStatusKind.Stun, ActiveStatusFormulas.CertainProbability, 1, LongStatusMs), SharedTable, 0.0);
        }
        MonsterActor dead = p.M(0);
        MonsterActor other = p.M(1);
        double otherBefore = other.ControlRemainingMs;
        dead.ApplyHit(dead.Hp, false, 0.0, false);
        DeathObs death = ObserveDeath(dead, other, otherBefore);

        Probe q = Open(w, dx);
        q.Run(WarmSteps);
        foreach (MonsterActor m in q.S.Monsters)
        {
            m.ApplyStatus(Entry(ActiveStatusKind.Freeze, ActiveStatusFormulas.CertainProbability, 1, LongStatusMs), SharedTable, 0.0);
        }
        if (!q.M(0).ControlLocked || !q.M(1).ControlLocked)
        {
            throw new SampleFailed("清空之前两只怪物应都处于受控");
        }
        q.S.ClearMonsterStatuses();
        return (death, ObserveClear(q.S.Monsters));
    }

    /// <summary>怪物此刻集合里的状态个数(没建过集合是 0)。</summary>
    private static int ActiveCountOf(MonsterActor m) => m.Status == null ? 0 : m.Status.Active.Count;

    /// <summary>
    /// 打死 <paramref name="dead"/> 之后的观察:死者此刻是否活着、是否受控、集合里状态个数;另一只 <paramref name="other"/> 此刻是否受控、剩余毫秒与打死之前记下的预期剩余毫秒
    /// <paramref name="otherBefore"/>。每一位各读自己那只(测试里用两只状态各不相同的怪物钉住,读串了必红)。
    /// </summary>
    internal static DeathObs ObserveDeath(MonsterActor dead, MonsterActor other, double otherBefore)
    {
        return new DeathObs(dead.IsAlive, dead.ControlLocked, ActiveCountOf(dead), other.ControlLocked, other.ControlRemainingMs, otherBefore);
    }

    /// <summary>
    /// 清空会话怪物状态之后两只怪物各自的观察:是否仍受控、集合里状态个数、是否仍活着。每一位各读自己那只(测试里用两只状态各不相同的怪物钉住,读串了必红)。
    /// </summary>
    internal static ClearObs ObserveClear(MonsterActor first, MonsterActor second)
    {
        return new ClearObs(first.ControlLocked, second.ControlLocked, ActiveCountOf(first), ActiveCountOf(second), first.IsAlive, second.IsAlive);
    }

    /// <summary>
    /// 会话里头两只怪物(摆放顺序,<paramref name="monsters"/> 的第 0 只与第 1 只)的清空观察:第一位读第 0 只、第二位读第 1 只(与 <see cref="Probe.M"/> 的下标同一个)。
    /// 单抽出来是为了把"读哪两只"这条接线单独钉住:合成世界里清空之后两只怪物没有差别,读串了(两位都读同一只)看不出来,要拿两只状态各不相同的怪物直接测。
    /// </summary>
    internal static ClearObs ObserveClear(IReadOnlyList<MonsterActor> monsters)
    {
        return ObserveClear(monsters[0], monsters[1]);
    }

    // ------------------------------------------------------------------ 采样:载荷流程与默认路径(走真实的会话链路)

    /// <summary>
    /// S33:放一次,走到第一次命中为止(没有命中则走到技能结束),观察掷骰、挂上与怪物死活。
    /// <paramref name="prepare"/> 不为空时在会话造好、技能槽取到之后、热身之前调用(状态等级 0 取样用它换载荷、抬高取样怪的生命)。
    /// </summary>
    internal static PayloadObs SampleStun(StatusWorld w, int gap, int kind = 0, Action<Probe, HeroSkillSlot>? prepare = null)
    {
        Probe p = Open(w, new[] { gap }, kind: kind);
        HeroSkillSlot slot = SlotOf(p, w, StunLabel);
        prepare?.Invoke(p, slot);
        p.Run(WarmSteps);
        int hitsBefore = p.S.Hits;
        int rollsBefore = p.S.MonsterStatusRolls;
        p.Tick(cast: slot.Key);
        if (p.S.Skills.LastCastResult != SkillCastResult.Cast)
        {
            throw new SampleFailed(StunLabel + " 放不出来(结果是 " + p.S.Skills.LastCastResult + ")");
        }
        for (int i = 1; i < CastCap && p.S.Hits == hitsBefore && (p.Hero.Motion == HeroMotion.Skill || p.S.HeroObjects.Count > 0); i++)
        {
            p.Tick();
        }
        MonsterActor m = p.M(0);
        return new PayloadObs(p.S.Hits - hitsBefore, p.S.MonsterStatusRolls - rollsBefore, m.Status == null ? 0 : m.Status.AppliedCount, m.IsAlive);
    }

    /// <summary>
    /// S05:<paramref name="cast"/> 为真先放(等动作结束、持有物装好),再按住攻击键走到第一次命中为止;为假直接按住攻击键(没施放的普通子弹)。
    /// 观察掷骰、挂上与怪物死活。
    /// </summary>
    internal static PayloadObs SampleFreeze(StatusWorld w, int gap, bool cast, int kind = 0)
    {
        Probe p = Open(w, new[] { gap }, kind: kind);
        p.Run(WarmSteps);
        if (cast)
        {
            if (w.LoadFreeze != null)
            {
                w.LoadFreeze(p.S);
            }
            else
            {
                HeroSkillSlot slot = SlotOf(p, w, FreezeLabel);
                p.Tick(cast: slot.Key);
                if (p.S.Skills.LastCastResult != SkillCastResult.Cast)
                {
                    throw new SampleFailed(FreezeLabel + " 放不出来(结果是 " + p.S.Skills.LastCastResult + ")");
                }
                RunOutSkill(p);
            }
            if (p.S.Buffs.Holding is not { Active: true })
            {
                throw new SampleFailed(FreezeLabel + " 施放之后持有物没有装上");
            }
        }
        int hitsBefore = p.S.Hits;
        int rollsBefore = p.S.MonsterStatusRolls;
        for (int i = 0; i < ShotCap && p.S.Hits == hitsBefore; i++)
        {
            p.Tick(press: i % 25 == 0, held: true);
        }
        MonsterActor m = p.M(0);
        return new PayloadObs(p.S.Hits - hitsBefore, p.S.MonsterStatusRolls - rollsBefore, m.Status == null ? 0 : m.Status.AppliedCount, m.IsAlive);
    }

    /// <summary>默认路径取样:同种子的两个会话(装状态表与不装),主角按住攻击键打一整段,各记逐步指纹的摘要。</summary>
    internal static DefaultObs SampleDefault(StatusWorld w)
    {
        (string on, int hits, int rolls, bool created) = RunPlain(w, true);
        (string off, _, _, _) = RunPlain(w, false);
        return new DefaultObs(hits, rolls, created, on, off);
    }

    private static (string Digest, int Hits, int Rolls, bool Created) RunPlain(StatusWorld w, bool install)
    {
        Probe p = Open(w, new[] { w.PlainGap }, install: install);
        p.Run(WarmSteps);
        MonsterActor m = p.M(0);
        var text = new StringBuilder();
        for (int i = 0; i < PlainSteps; i++)
        {
            p.Tick(press: i % 40 == 0, held: true);
            text.Append(p.S.Hits).Append('|').Append(m.Hp).Append('|').Append(m.X.ToString("R", CultureInfo.InvariantCulture)).Append('|').Append(m.Phase).Append('|')
                .Append(m.AiClockMs.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
        }
        string digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
        return (digest, p.S.Hits, p.S.MonsterStatusRolls, m.Status != null);
    }

    // ------------------------------------------------------------------ 把采样与判据接起来

    private static void Apply(GunnerShoot.Tally tally, IEnumerable<(bool Ok, string What)> checks)
    {
        foreach ((bool ok, string what) in checks)
        {
            tally.Check(ok, what);
        }
    }

    private static string KindWord(ActiveStatusKind kind) => kind == ActiveStatusKind.Freeze ? FreezeLabel : StunLabel;

    private static void Guard(GunnerShoot.Tally tally, string name, Action body)
    {
        try
        {
            body();
        }
        catch (SampleFailed e)
        {
            tally.Check(false, name + " 没有取到样本:" + e.Message);
        }
    }

    /// <summary>
    /// 一个世界的整套核对。<paramref name="full"/> 为假时只跑真实链路的载荷流程(S33 与 S05 各一组;逐枪都跑),为真时还跑与枪无关的怪物侧部分
    /// (施加、行为、默认路径、隔离;每个职业跑一次)。返回新增的失败数。
    /// </summary>
    internal static int CheckWorld(StatusWorld w, GunnerShoot.Tally tally, bool full, int seed, Action<string>? log = null)
    {
        int failuresBefore = tally.Failures;
        string name = w.Name;
        int noAttack = 0;
        if (full)
        {
            foreach (ActiveStatusKind kind in new[] { ActiveStatusKind.Freeze, ActiveStatusKind.Stun })
            {
                string who = name + " " + KindWord(kind);
                Guard(tally, who + " 施加", () =>
                {
                    MonsterActor m = Warmed(w, out _);
                    Apply(tally, CheckChance(SampleChance(m, kind, 0f, seed), 0.0, ChanceTolerance, who + " 几率 0"));
                    Apply(tally, CheckChance(SampleChance(m, kind, ActiveStatusFormulas.CertainProbability, seed), ActiveStatusFormulas.CertainProbability, ChanceTolerance, who + " 必中"));
                    Apply(tally, CheckChance(SampleChance(m, kind, 50f, seed), 50.0, ChanceTolerance, who + " 几率中间值"));
                    Apply(tally, CheckLevelDirection(SampleLevels(m, kind), LevelBasePercent, who + " 等级差"));
                    Apply(tally, CheckDuration(SampleDurations(m, kind), TableDefaultMs(kind), who + " 持续"));
                    Apply(tally, CheckStacking(SampleStacking(m, kind), who + " 叠加"));
                });
                Guard(tally, who + " 几率量纲", () =>
                {
                    List<ChanceDimObs> dimension = SampleChanceDimension(w, kind);
                    Apply(tally, CheckChanceDimension(dimension, who + " 几率量纲"));
                    w.Lines.Add(ChanceDimensionLine(w.Job, KindWord(kind), dimension));
                });
                Guard(tally, who + " 抗性", () =>
                {
                    List<ResistTrial> resistance = SampleResistance(w, kind);
                    Apply(tally, CheckResistance(resistance, who + " 抗性"));
                    w.Lines.Add(ResistanceLine(w.Job, KindWord(kind), resistance));
                });
                Guard(tally, who + " 受控孪生(远)", () =>
                {
                    TwinRun run = RunTwin(w, kind, new[] { w.Far }, 0, ControlSteps + AfterSteps);
                    Apply(tally, CheckControlled(run.Held[0], ControlSteps, who + " 远处受控"));
                    Apply(tally, CheckTimeShift(run.Held[0], run.Free[0], ControlSteps, AfterSteps, who + " 远处时移"));
                });
                foreach (int near in w.Near)
                {
                    Guard(tally, who + " 受控孪生(近)", () =>
                    {
                        TwinRun run = RunTwin(w, kind, new[] { near }, 0, ControlSteps + 2, notAttacking: true);
                        Apply(tally, CheckControlled(run.Held[0], ControlSteps, who + " 近处受控"));
                    });
                    Guard(tally, who + " 出招被打断", () =>
                    {
                        InterruptObs? caught = null;
                        for (int monster = 0; monster < Math.Max(1, w.FlowKinds) && caught == null; monster++)
                        {
                            caught = SampleInterrupt(w, kind, near, monster);
                        }
                        if (caught == null)
                        {
                            noAttack++;
                            return;
                        }
                        Apply(tally, CheckAttackInterrupt(caught, ControlSteps, who + " 出招被打断"));
                    });
                }
                Guard(tally, who + " 受击", () => Apply(tally, CheckHittable(SampleHittable(w, kind), who + " 受控期间挨打")));
                Guard(tally, who + " 旁观", () =>
                {
                    TwinRun run = RunTwin(w, kind, new[] { w.Far, w.Far + BystanderGap }, 0, ControlSteps + AfterSteps);
                    Apply(tally, CheckBystander(run.Held[1], run.Free[1], who + " 旁观的怪物"));
                });
            }
            string? attackNote = NoAttackNote(noAttack);
            if (attackNote != null)
            {
                w.Notes.Add(attackNote);
            }
            Guard(tally, name + " 状态等级 0", () =>
            {
                LevelZeroObs zero = SampleLevelZero(w);
                Apply(tally, CheckLevelZero(zero, name + " 状态等级 0"));
                w.Lines.Add(LevelZeroLine(w.Job, zero));
            });
            Guard(tally, name + " 叠加(两种)", () =>
            {
                MonsterActor m = Warmed(w, out _);
                Apply(tally, CheckKinds(SampleKinds(m), name + " 冰冻与眩晕并存"));
                Apply(tally, CheckShatter(SampleShatter(m), name + " 打碎"));
            });
            Guard(tally, name + " 隔离", () =>
            {
                (DeathObs death, ClearObs clear) = SampleIsolation(w);
                Apply(tally, CheckDeath(death, name + " 死亡"));
                Apply(tally, CheckClear(clear, name + " 清空"));
            });
            Guard(tally, name + " 默认路径", () => Apply(tally, CheckDefaultPath(SampleDefault(w), name + " 不带载荷的普通攻击")));
        }

        Guard(tally, name + " S33 载荷", () =>
        {
            Apply(tally, CheckSlotPayload(SampleSlotPayload(w), ActiveStatusKind.Stun, name + " " + StunLabel + " 技能槽"));
            string who = name + " " + StunLabel + " 身体命中";
            (PayloadObs? good, PayloadObs? lethal, string seen) = FlowSample(w, w.StunGaps, (kind, gap) => SampleStun(w, gap, kind));
            if (good != null)
            {
                Apply(tally, CheckPayloadFlow(good.Value, true, who));
            }
            else if (lethal != null)
            {
                Apply(tally, CheckLethalHit(lethal.Value, who));
                w.Notes.Add(StunLabel + " 取样怪被第一击打死,载荷流程按致命一击核对");
            }
            else
            {
                tally.Check(false, who + ":候选距离里没有一个打中怪物的样本(各距离:" + seen + ")");
            }
        });
        Guard(tally, name + " S05 载荷", () =>
        {
            foreach (bool cast in new[] { true, false })
            {
                string who = name + " " + FreezeLabel + (cast ? " 持有物的子弹" : " 没施放的普通子弹");
                (PayloadObs? good, PayloadObs? lethal, string seen) = FlowSample(w, w.FreezeGaps, (kind, gap) => SampleFreeze(w, gap, cast, kind));
                if (good != null)
                {
                    Apply(tally, CheckPayloadFlow(good.Value, cast, who));
                }
                else if (lethal != null)
                {
                    Apply(tally, CheckLethalHit(lethal.Value, who));
                    w.Notes.Add(FreezeLabel + " 取样怪被第一击打死,载荷流程按致命一击核对");
                }
                else
                {
                    tally.Check(false, who + ":候选距离里没有一个打中怪物的样本(各距离:" + seen + ")");
                }
            }
        });
        int added = tally.Failures - failuresBefore;
        log?.Invoke(name + ":新增失败 " + added.ToString(CultureInfo.InvariantCulture));
        return added;
    }

    /// <summary>"未取到出招样本"的注:<paramref name="missed"/> 是没取到出招样本的(状态种类 × 近处距离)个数,一个也没缺(不大于 0)返回 null。</summary>
    internal static string? NoAttackNote(int missed)
    {
        return missed > 0 ? "未取到出招样本 " + missed.ToString(CultureInfo.InvariantCulture) + " 个:出招被打断只核对取到样本的" : null;
    }

    /// <summary>一个(种类、候选距离)的观察缩写(只有序号、距离与计数,给失败行用):"种类序号@距离:命中数/掷骰数/挂上数/活或死"。</summary>
    private static string Seen(int kind, int gap, PayloadObs o)
    {
        return kind.ToString(CultureInfo.InvariantCulture) + "@" + gap.ToString(CultureInfo.InvariantCulture) + ":" + o.Hits.ToString(CultureInfo.InvariantCulture) + "/"
            + o.Rolls.ToString(CultureInfo.InvariantCulture) + "/" + o.Applied.ToString(CultureInfo.InvariantCulture) + (o.Alive ? "活" : "死");
    }

    /// <summary>
    /// 载荷流程取样:依次换怪物种类、再依次换候选距离,返回第一个"打中且怪物还活着"的样本;没有的话返回第一个"打中了(怪物被打死)"的致命样本;
    /// 都没有两个都是 null。第三项是各(种类、距离)的观察缩写,给失败行用。
    /// </summary>
    private static (PayloadObs? Good, PayloadObs? Lethal, string Seen) FlowSample(StatusWorld w, IReadOnlyList<int> gaps, Func<int, int, PayloadObs> sample)
    {
        PayloadObs? lethal = null;
        var seen = new List<string>();
        for (int kind = 0; kind < w.FlowKinds; kind++)
        {
            foreach (int gap in gaps)
            {
                PayloadObs o = sample(kind, gap);
                seen.Add(Seen(kind, gap, o));
                if (o.Hits >= 1 && o.Alive)
                {
                    return (o, lethal, string.Join(" ", seen));
                }
                if (o.Hits >= 1 && lethal == null)
                {
                    lethal = o;
                }
            }
        }
        return (null, lethal, string.Join(" ", seen));
    }

    /// <summary>S33 学会之后、放出之前直接读技能槽:每个阶段命中信息带的怪物载荷(没有阶段命中信息时抛采样失败)。</summary>
    internal static List<IReadOnlyList<ActiveStatusEntry>> SampleSlotPayload(StatusWorld w)
    {
        Probe p = Open(w, new[] { w.Far });
        HeroSkillSlot slot = SlotOf(p, w, StunLabel);
        if (slot.StageStrikes == null)
        {
            throw new SampleFailed(StunLabel + " 的技能槽没有阶段命中信息");
        }
        return slot.StageStrikes.Select(st => st.MonsterStatuses).ToList();
    }

    /// <summary>首领房扫描的上限(张):只为找一个血量厚的种类。</summary>
    private const int MaxBossScan = 8;

    /// <summary>
    /// 载荷流程取样的怪物种类候选:种类 0 是房间的取样怪,接着是同一房间里别的种类(同种类只取第一个出现的),最后是副本房间池里第一个首领房的首领
    /// (血量最厚;别的怪被一击打死时留给它)。读不出的地图当没有。
    /// </summary>
    internal static List<RoomMonsterSpawn> FlowKindsOf(DnfAssets assets, string mapPath, string dungeon, RoomMonsterSpawn sample)
    {
        var kinds = new List<RoomMonsterSpawn> { sample };
        try
        {
            RoomMap? map = RoomMap.Read(assets, mapPath);
            if (map != null)
            {
                foreach (RoomMonsterSpawn spawn in map.Monsters)
                {
                    if (!spawn.IsBoss && kinds.All(k => k.Code != spawn.Code))
                    {
                        kinds.Add(spawn);
                    }
                }
            }
            DungeonRoomPool pool = DungeonRoomPool.ReadFor(assets, dungeon);
            int scanned = 0;
            foreach (RoomCandidate room in pool.Rooms)
            {
                if (!room.IsBoss || room.IsDummy)
                {
                    continue;
                }
                if (scanned++ >= MaxBossScan)
                {
                    break;
                }
                RoomMap? bossMap = RoomMap.Read(assets, room.MapPath);
                if (bossMap == null)
                {
                    continue;
                }
                foreach (RoomMonsterSpawn spawn in bossMap.Monsters)
                {
                    if (spawn.IsBoss)
                    {
                        kinds.Add(spawn);
                        return kinds;
                    }
                }
            }
        }
        catch (DnfFormatException)
        {
        }
        return kinds;
    }

    // ------------------------------------------------------------------ 读本机数据:职业与枪

    /// <summary>量纲读法的体检:一串折出来的槽里几率读数是否都在 (0, 100] 内、持续读数是否都为正(MS-1-F2 R1 起由 <see cref="CheckHealth"/> 计失败)。只给布尔词,不给数值。</summary>
    internal static (int Count, bool ChanceInPercent, bool DurationPositive) Health(IEnumerable<ActiveStatusEntry> entries)
    {
        int count = 0;
        bool chance = true;
        bool duration = true;
        foreach (ActiveStatusEntry e in entries)
        {
            count++;
            chance &= e.Probability > 0f && e.Probability <= 100f;
            duration &= e.Duration > 0;
        }
        return (count, chance, duration);
    }

    private static string YesNo(bool value) => value ? "是" : "否";

    /// <summary>一个职业核对前半的结果:要放的技能(S33、S05 各一个,缺一个就凑不齐两个)与几率列取样来源。</summary>
    internal sealed record JobPlan(List<GunnerWireCheck.Pick> Picks, List<ChanceColumnSource> ChanceSources);

    /// <summary>
    /// 一个职业核对的前半:从登记表取 S33 与 S05、对着这个职业的技能目录 <paramref name="skills"/> 找到技能定义(登记表里有而目录里没有记成失败、不抛异常),
    /// 对折出来的槽做量纲抽查(每个可学等级折一次、打印一行"量纲抽查"并计三条判据),收集要放的技能与几率列取样来源。
    /// <paramref name="recipes"/> 与 <paramref name="throws"/> 是登记表(命令行传 <see cref="SkillRecipes.AllJobRecipes"/> 与 <see cref="SkillRecipes.AllJobThrows"/>),
    /// <paramref name="findPick"/> 按匿名号找要放的技能(命令行传 <see cref="GunnerWireCheck.FindPick"/> 的闭包);抽成函数是为了让测试能塞合成登记表与技能目录。
    /// </summary>
    internal static JobPlan PlanJob(string name, int job, IReadOnlyList<JobRecipeEntry> recipes, IReadOnlyList<JobThrowEntry> throws, SkillCatalog skills,
        Func<string, GunnerWireCheck.Pick?> findPick, GunnerShoot.Tally tally)
    {
        var picks = new List<GunnerWireCheck.Pick>();
        var chanceSources = new List<ChanceColumnSource>();
        JobRecipeEntry? stun = recipes.FirstOrDefault(e => e.Job == job && e.Label == StunLabel);
        SkillDef? stunDef = stun == null ? null : skills.Find(stun.Recipe.SkillId);
        tally.Check(stun != null && stunDef != null, name + " " + StunLabel + " 在登记表或技能目录里找不到");
        if (stun != null && stunDef != null)
        {
            picks.Add(new GunnerWireCheck.Pick { Label = StunLabel, SkillId = stun.Recipe.SkillId, Level = GunnerBuffsCheck.LearnableLevels(stunDef), Ammo = false });
            var entries = new List<ActiveStatusEntry>();
            for (int level = 1; level <= GunnerBuffsCheck.LearnableLevels(stunDef); level++)
            {
                entries.AddRange(MonsterStatusRules.FromRecipe(stun.Recipe, stunDef, level));
            }
            (int count, bool chance, bool duration) = Health(entries);
            Console.WriteLine("  " + StunLabel + " 量纲抽查:带眩晕槽的等级 " + count + " 个,几率读数都在百分数范围内:" + YesNo(chance) + ",持续读数都为正:" + YesNo(duration));
            Apply(tally, CheckHealth((count, chance, duration), name + " " + StunLabel + " 量纲抽查"));
            chanceSources.AddRange(ChanceSourcesFor(StunLabel, stun.Recipe.UnwiredColumns, stunDef, GunnerBuffsCheck.LearnableLevels(stunDef)));
        }
        GunnerWireCheck.Pick? freeze = findPick(FreezeLabel);
        tally.Check(freeze != null, name + " " + FreezeLabel + " 在登记表或技能目录里找不到");
        if (freeze != null)
        {
            picks.Add(freeze);
            JobThrowEntry? entry = throws.FirstOrDefault(e => e.Job == job && e.Recipe.Label == FreezeLabel);
            SkillDef? def = skills.Find(freeze.SkillId);
            if (entry?.Recipe.Holding != null && def != null)
            {
                var entries = new List<ActiveStatusEntry>();
                for (int level = 1; level <= GunnerBuffsCheck.LearnableLevels(def); level++)
                {
                    var values = new List<int>();
                    foreach (UnwiredColumn c in entry.Recipe.Holding.List)
                    {
                        values.Add(c.IsStatic ? 0 : def.GetLevel(level, c.Index, false));
                    }
                    entries.AddRange(MonsterStatusRules.Fold(entry.Recipe.Holding.List, values));
                }
                (int count, bool chance, bool duration) = Health(entries);
                Console.WriteLine("  " + FreezeLabel + " 量纲抽查:带冰冻槽的等级 " + count + " 个,几率读数都在百分数范围内:" + YesNo(chance) + ",持续读数都为正:" + YesNo(duration));
                Apply(tally, CheckHealth((count, chance, duration), name + " " + FreezeLabel + " 量纲抽查"));
                chanceSources.AddRange(ChanceSourcesFor(FreezeLabel, entry.Recipe.Holding.List, def, GunnerBuffsCheck.LearnableLevels(def)));
            }
        }
        return new JobPlan(picks, chanceSources);
    }

    /// <summary>
    /// 一个职业往下核对的前提:职业档案与基础外观都读得到。缺哪一个(或两个都缺)都记一条失败并返回假,调用方停手;都有才返回真(不记失败也要计一项)。
    /// 抽成函数是为了让测试塞合成的"缺一半"(命令入口里读档案与外观要本机数据)。
    /// </summary>
    internal static bool JobReadable(string name, [NotNullWhen(true)] object? profile, [NotNullWhen(true)] object? baseOutfit, GunnerShoot.Tally tally)
    {
        bool readable = profile != null && baseOutfit != null;
        tally.Check(readable, name + " 没有档案或基础外观读不出");
        return readable;
    }

    /// <summary>一个职业:读技能目录、量纲抽查、每种枪造一个格子的会话来源并整套核对。</summary>
    private static void StatusJob(DnfAssets assets, GameData data, GunInfoTable table, List<ItemInfo> gear, string mapPath, List<RoomMonsterSpawn> kinds, int job, Options opts,
        GunnerShoot.Tally tally)
    {
        string name = "职业 " + job;
        Console.WriteLine(name + ":");
        JobCombatProfile? profile = JobCombatProfile.For(job);
        AvatarOutfit? baseOutfit = profile?.CreateBaseOutfit(assets);
        if (!JobReadable(name, profile, baseOutfit, tally))
        {
            return;
        }
        SkillCatalog skills = SkillCatalog.Load(data, job);

        JobPlan plan = PlanJob(name, job, SkillRecipes.Default.AllJobRecipes, SkillRecipes.Default.AllJobThrows, skills, label => GunnerWireCheck.FindPick(job, skills, label), tally);
        List<GunnerWireCheck.Pick> picks = plan.Picks;
        List<ChanceColumnSource> chanceSources = plan.ChanceSources;
        if (picks.Count != 2)
        {
            return;
        }

        Dictionary<int, ItemInfo> weapons = GunnerShoot.DrawableWeapons(assets, gear, profile, baseOutfit, out int usable, out int drawable);
        Console.WriteLine("  武器:能穿 " + usable + " 把,副本里每个动作都画得全 " + drawable + " 把,覆盖枪的种类 " + weapons.Count + " 种");
        bool first = true;
        foreach (GunInfoRow row in table.Rows)
        {
            if (!weapons.TryGetValue(row.SubType, out ItemInfo? weapon))
            {
                tally.Check(false, name + " 枪 " + row.SubType + " 没有这个职业能穿、副本里每个动作都画得全的这种枪");
                continue;
            }
            var rig = new GunnerWireCheck.Rig { Assets = assets, Data = data, MapPath = mapPath, Sample = kinds[0], Job = job, Row = row, Weapon = weapon, Opts = opts };
            StatusGun(rig, picks, first, kinds, chanceSources, tally);
            first = false;
        }
    }

    /// <summary>
    /// 一个(职业 × 枪)格子的整套核对:先 <paramref name="prepare"/>(缺省 <see cref="GunnerWireCheck.Rig.Prepare"/>:造一个空房间的联网主角会话、读出生点与朝向),
    /// 造不出就记一条失败并返回、不继续采样;造得出才造世界整套核对。<paramref name="prepare"/> 可注入,是为了让测试用替身钉住"造不出 → 记失败并返回"。
    /// </summary>
    internal static void StatusGun(GunnerWireCheck.Rig rig, List<GunnerWireCheck.Pick> picks, bool full, List<RoomMonsterSpawn> kinds, IReadOnlyList<ChanceColumnSource> chanceSources,
        GunnerShoot.Tally tally, Func<GunnerWireCheck.Rig, bool>? prepare = null)
    {
        string name = "职业 " + rig.Job + " 枪 " + rig.GunKind;
        try
        {
            bool ready = prepare != null ? prepare(rig) : rig.Prepare();
            tally.Check(ready, name + " 的联网主角会话造不出");
            if (!ready)
            {
                return;
            }
            var ids = new Dictionary<string, int>();
            foreach (GunnerWireCheck.Pick pick in picks)
            {
                ids[pick.Label] = pick.SkillId;
            }
            var world = new StatusWorld
            {
                Job = rig.Job,
                Name = name,
                Ids = ids,
                Make = request => MakeSession(rig, picks, kinds, request),
                FlowKinds = kinds.Count,
                ChanceSources = chanceSources,
            };
            int added = CheckWorld(world, tally, full, rig.Opts.Seed);
            foreach (string line in world.Lines)
            {
                Console.WriteLine("  " + line);
            }
            Console.WriteLine("  枪 " + rig.GunKind + (full ? "(含怪物侧整套)" : "(载荷流程)") + ":" + (added == 0 ? "通过" : "有 " + added + " 项失败")
                + (world.Notes.Count == 0 ? "" : "(注:" + string.Join(";", world.Notes.Distinct()) + ")"));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            tally.Check(false, name + " 核对中抛了 " + e.GetType().Name);
        }
    }

    /// <summary>
    /// 联网主角进度穿上 <paramref name="rig"/> 的武器、经服务端技能树把 <paramref name="picks"/> 全部学到并依次放进快捷格 0、1、……,
    /// 怪物摆在出生点朝向一侧(同一深度),用职业档案造副本房间会话(与联网副本宿主同一个入口)。
    /// </summary>
    private static RoomCombatSession? MakeSession(GunnerWireCheck.Rig rig, List<GunnerWireCheck.Pick> picks, List<RoomMonsterSpawn> kinds, StatusSessionRequest request)
    {
        var entries = new List<OnlineItemSlotEntry> { new OnlineItemSlotEntry((ushort)rig.Weapon.Part, (uint)rig.Weapon.Code) };
        var hero = new OnlineHeroProfile(0, 9201, 9202, rig.Job, 0, 0, 0, rig.Level, "sts", "sts", entries.Count, null, default, null, true, entries);
        HeroProgress? progress = HeroProgress.CreateOnline(rig.Data, null, hero);
        if (progress == null)
        {
            return null;
        }
        progress.ApplyOnlineSkills(SkillSyncOf(picks));
        RoomMonsterSpawn s = kinds[Math.Clamp(request.Kind, 0, kinds.Count - 1)];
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
        return FinishSampleSession(session);
    }

    /// <summary>采样会话造好之后的收尾:造出来了就按采样的散布政策改好(<see cref="ApplySampleScatter"/>),造不出(null)原样返回 null;抽成函数是为了让测试塞合成会话。</summary>
    internal static RoomCombatSession? FinishSampleSession(RoomCombatSession? session)
    {
        if (session != null)
        {
            ApplySampleScatter(session);
        }
        return session;
    }

    /// <summary>
    /// 联网技能同步包:每个要放的技能一行(技能号、学到的等级、快捷格号 = 它在 <paramref name="picks"/> 里的下标),快捷格按同一顺序放这些技能号。
    /// </summary>
    internal static OnlineSkillSyncData SkillSyncOf(IReadOnlyList<GunnerWireCheck.Pick> picks)
    {
        var rows = new List<OnlineSkillRow>();
        var quick = new List<int>();
        for (int i = 0; i < picks.Count; i++)
        {
            rows.Add(new OnlineSkillRow(picks[i].SkillId, picks[i].Level, i));
            quick.Add(picks[i].SkillId);
        }
        return new OnlineSkillSyncData(0, 0, rows, quick, null);
    }

    /// <summary>采样会话的散布政策:不要圆形散布(散布随机源换成恒为 0 的那一个),取样要确定、命中只由子弹与怪物的位置决定。</summary>
    internal static void ApplySampleScatter(RoomCombatSession session)
    {
        GunnerShoot.ApplyScatterPolicy(session, false);
    }
}
