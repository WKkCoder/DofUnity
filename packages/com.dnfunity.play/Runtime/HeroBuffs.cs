using System;
using System.Collections.Generic;

// 证据:E-141(增益类技能:客户端把增益做成挂在主角附加体容器里的"属性附加体"——类型号取自服务端 .apd 的附加体类型枚举,数值加进合计属性的加和里,
// 带一个毫秒的持续时间;同一个技能再放就换掉旧的附加体、重新计时。持续时间走多久、倒下时清不清是推断,见下面各处标注)。
namespace Dnf.Play
{
    /// <summary>
    /// 增益改的属性。1 与 8 是服务端 .apd 附加体类型枚举里的号(E-141:1 魔法攻击力、8 跳跃力);100 起是本工程自己的内部编号
    /// (客户端里这类增益是专门的附加体类,不走"属性号 + 加和"那一套,没有对应的枚举号,E-142)。这里只收已经接上消费者的属性。
    /// </summary>
    public enum BuffStat
    {
        /// <summary>魔法攻击力:加进主角的魔法攻击力面板(<see cref="RoomCombatSession.RollFormulaDamage"/> 算伤害时用)。</summary>
        MagicalAttack = 1,

        /// <summary>跳跃力:加进起跳初速度公式里的跳跃力(<see cref="Dnf.Render.TownHero.JumpPowerBonus"/>)。</summary>
        JumpPower = 8,

        /// <summary>
        /// 出招被打时的霸体概率(0 到 1;内部编号,E-142):主角正在出招(普攻、技能;站着与正在放增益不算)时每挨一击掷一次,
        /// 掷中这一击不产生受击反应、伤害照扣(<see cref="RoomCombatSession.SuperArmorProcs"/>、<see cref="RoomCombatSession.SuperArmorAbsorbed"/>)。
        /// </summary>
        SuperArmorChance = 100,

        /// <summary>
        /// 被打时自动防御的概率(0 到 1;内部编号,客户端是专门的附加体类,不走属性号,同 E-142):客户端受击前钩子(0x00cb20a0)在防御姿态分支之后还有一段
        /// (0x00cb23a6 起,E-164 当时留着没做):这个附加体生效、两个技能都学过、一击能挡、主角不在倒地与冰冻类状态时,概率 × 100 与 [0, 10000) 的随机数比,
        /// 掷中就发防御姿态的状态(带"已挡下"标志)——主角站着、走着、跑着(<see cref="Dnf.Render.TownHero.CanBeginSkill"/>)时这里就是:转向攻击方、
        /// 进姿态、伤害乘防御姿态技能的穿过百分比、没有受击反应、后滑(<see cref="RoomCombatSession.AutoGuardBlocks"/>)。
        /// 借用哪个防御姿态技能由配方的 <see cref="BuffRecipe.GuardSkillId"/> 定。
        /// </summary>
        AutoGuardChance = 101,
    }

    /// <summary>一个生效中的增益(客户端:主角附加体容器里的一个属性附加体)。</summary>
    public sealed class HeroBuff
    {
        internal HeroBuff(int skillId, BuffStat stat, double amount, double durationMs)
        {
            SkillId = skillId;
            Stat = stat;
            Amount = amount;
            DurationMs = durationMs;
            RemainingMs = durationMs;
        }

        /// <summary>放出这个增益的技能编号;同一个技能同时只有一个增益。</summary>
        public int SkillId { get; }

        public BuffStat Stat { get; }

        /// <summary>加在属性上的数(加和的一部分,不是倍率)。</summary>
        public double Amount { get; }

        /// <summary>整段持续时间(毫秒)。</summary>
        public double DurationMs { get; }

        /// <summary>还剩的毫秒数;到 0 就失效。</summary>
        public double RemainingMs { get; internal set; }

        /// <summary>剩余的比例(0 到 1),画增益图标的倒计时遮罩用。</summary>
        public double Fraction => DurationMs > 0.0 ? Math.Min(1.0, Math.Max(0.0, RemainingMs / DurationMs)) : 0.0;

        /// <summary>
        /// 主属性(<see cref="Stat"/>)的取值方式(神枪手线 M4)。缺省 <see cref="BuffValueMode.Sum"/>;只有 <see cref="BuffValueMode.Sum"/> 的主属性才进
        /// <see cref="HeroBuffs.Total"/>——百分比类的数走 <see cref="Entries"/> 与 <see cref="GunnerBuffRules.Evaluate"/> 这条单独的读取路径,既有消费者不受影响。
        /// </summary>
        public BuffValueMode Mode { get; private set; }

        /// <summary>
        /// 这个增益的全部属性项(主属性与额外属性,按登记顺序,含取值方式、生效条件与按当前等级折算好的数值)。
        /// 只有经 <see cref="RoomCombatSession"/> 的施放收尾挂上的增益才有;直接 <see cref="HeroBuffs.Apply"/> 的增益是空表。
        /// </summary>
        public IReadOnlyList<HeroBuffEntry> Entries { get; private set; } = Array.Empty<HeroBuffEntry>();

        /// <summary><see cref="BuffCondition.SkillWhitelist"/> 条件用的技能白名单(缺省空表:白名单条件永不生效)。</summary>
        public IReadOnlyList<int> Whitelist { get; private set; } = Array.Empty<int>();

        internal void SetDetail(IReadOnlyList<HeroBuffEntry> entries, IReadOnlyList<int> whitelist, BuffValueMode mode)
        {
            Entries = entries ?? Array.Empty<HeroBuffEntry>();
            Whitelist = whitelist ?? Array.Empty<int>();
            Mode = mode;
        }

        /// <summary>换房间时抄一份(连同剩余时间与属性项)。</summary>
        internal HeroBuff CopyWithState()
        {
            var copy = new HeroBuff(SkillId, Stat, Amount, DurationMs) { RemainingMs = RemainingMs };
            copy.SetDetail(Entries, Whitelist, Mode);
            return copy;
        }
    }

    /// <summary>
    /// 主角身上生效中的增益(客户端的附加体容器,E-141)。放增益类技能时,施法动作正常结束的那一刻(状态结束钩子)才挂上,中途被打断就没有;
    /// 同一个技能再放,旧的被换掉、持续时间重新数(客户端:容器里已有这个附加体就先摘下来再挂,时间重写)。
    /// 属性取"加和"(<see cref="Total"/>):生效中的同属性增益的数相加;倍率那一半(百分比类增益)走 <see cref="GunnerBuffRules.Evaluate"/> 这条单独的读取路径(神枪手线 M4;
    /// M4W 起枪手会话的命中结算每一击都调它)。
    /// 持续时间按墙钟毫秒倒数(客户端附加体的计时单位与时钟没读,按毫秒与墙钟推断);没有时长的增益挂不上。
    /// </summary>
    public sealed class HeroBuffs
    {
        private readonly List<HeroBuff> _active = new List<HeroBuff>();

        /// <summary>生效中的增益,按挂上的先后。</summary>
        public IReadOnlyList<HeroBuff> Active => _active;

        public int Count => _active.Count;

        /// <summary>挂上过多少次(换掉旧的重新挂也算一次)。</summary>
        public int Applied { get; private set; }

        /// <summary>到时失效过多少个(被换掉、被清空的不算)。</summary>
        public int Expired { get; private set; }

        /// <summary>
        /// 挂一个增益;同一个技能的旧增益先被换掉。<paramref name="durationMs"/> 不大于 0 时挂不上,返回 null。
        /// </summary>
        public HeroBuff Apply(int skillId, BuffStat stat, double amount, double durationMs)
        {
            if (durationMs <= 0.0)
            {
                return null;
            }
            RemoveSkill(skillId);
            var buff = new HeroBuff(skillId, stat, amount, durationMs);
            _active.Add(buff);
            Applied++;
            return buff;
        }

        /// <summary>这个技能的增益此刻生效吗。</summary>
        public bool Has(int skillId)
        {
            return Find(skillId) != null;
        }

        /// <summary>这个技能的增益;没有返回 null。</summary>
        public HeroBuff Find(int skillId)
        {
            foreach (HeroBuff b in _active)
            {
                if (b.SkillId == skillId)
                {
                    return b;
                }
            }
            return null;
        }

        /// <summary>
        /// 某个属性上所有生效中增益的数之和(没有为 0)。只加"加和"取值方式的主属性(<see cref="HeroBuff.Mode"/> 为 <see cref="BuffValueMode.Sum"/>,缺省就是);
        /// 百分比类的主属性不进这个和(它们不是整数加和,走 <see cref="GunnerBuffRules.Evaluate"/>)。生效条件不在这里判:没有条件的既有消费者读它。
        /// </summary>
        public double Total(BuffStat stat)
        {
            double sum = 0.0;
            foreach (HeroBuff b in _active)
            {
                if (b.Stat == stat && b.Mode == BuffValueMode.Sum)
                {
                    sum += b.Amount;
                }
            }
            return sum;
        }

        /// <summary>
        /// 主角身上唯一的技能效果持有物(神枪手 A1 弹药制,<see cref="GunnerHolding"/>);没有为 null。倒下、冷启动清空;换房间连同弹药抄过去。
        /// 失效(淡出走完)后对象还在,<see cref="GunnerHolding.Active"/> 为假。
        /// </summary>
        public GunnerHolding Holding { get; private set; }

        /// <summary>装过多少次持有物(顶掉旧的重装也算一次)。</summary>
        public int HoldingLoads { get; private set; }

        /// <summary>装的时候在场、被顶掉的旧持有物个数(四条互斥,后放的顶掉先放的)。</summary>
        public int HoldingReplaced { get; private set; }

        /// <summary>淡出走完而失效的持有物个数(被顶掉、被清空的不算)。</summary>
        public int HoldingExpired { get; private set; }

        /// <summary>装一个持有物:单槽,在场则先摘再装(客户端执行体:持有物已在场就先从主体摘下来再附着),弹药重新装满。</summary>
        public void LoadHolding(GunnerHolding holding)
        {
            if (holding == null)
            {
                throw new ArgumentNullException(nameof(holding));
            }
            if (Holding != null && Holding.Active)
            {
                Holding.Remove();
                HoldingReplaced++;
            }
            Holding = holding;
            HoldingLoads++;
        }

        /// <summary>计时往前走 <paramref name="deltaMs"/> 毫秒,到点的增益失效(同一步里先挂上的先失效)。持有物的淡出倒计时也在这里走。</summary>
        public void Advance(double deltaMs)
        {
            if (deltaMs <= 0.0)
            {
                return;
            }
            if (Holding != null && Holding.Advance(deltaMs))
            {
                HoldingExpired++;
            }
            if (_active.Count == 0)
            {
                return;
            }
            for (int i = 0; i < _active.Count; i++)
            {
                _active[i].RemainingMs -= deltaMs;
            }
            for (int i = _active.Count - 1; i >= 0; i--)
            {
                if (_active[i].RemainingMs <= 0.0)
                {
                    _active.RemoveAt(i);
                    Expired++;
                }
            }
        }

        /// <summary>摘掉全部增益与持有物(主角倒下:推断,附加体随死亡清掉)。</summary>
        public void Clear()
        {
            _active.Clear();
            Holding?.Remove();
            Holding = null;
        }

        /// <summary>
        /// 换房间时把生效中的增益连同剩余时间抄过来(增益跟着人走);原先的先清掉,计数不抄。
        /// 持有物也抄(连同弹药与淡出倒计时;客户端持有物附着在主体上、主体跟着人走,【推】)。
        /// </summary>
        public void CopyStateFrom(HeroBuffs other)
        {
            if (other == null || ReferenceEquals(other, this))
            {
                return;
            }
            _active.Clear();
            foreach (HeroBuff b in other._active)
            {
                _active.Add(b.CopyWithState());
            }
            Holding = other.Holding?.Clone();
        }

        private void RemoveSkill(int skillId)
        {
            for (int i = 0; i < _active.Count; i++)
            {
                if (_active[i].SkillId == skillId)
                {
                    _active.RemoveAt(i);
                    return;
                }
            }
        }
    }
}
