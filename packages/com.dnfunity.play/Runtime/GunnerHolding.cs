using System;
using System.Collections.Generic;
using Dnf.Game;

// 神枪手"技能效果持有物"(神枪手线 M4,A1 四条弹药制):客户端状态 0x0d 一族的增益执行体(阶段 1 进来时调)把"技能号、技能等级、两个等级列值、
// 另压入的列表、被动加成"装进主角身上唯一的一个持有物,四条互斥——在场就先摘再装,后放的顶掉先放的,刷新就是弹药重新装满;
// 弹药只在"主角打出一发"时才减,减到不足 1 发后再留一个淡出窗口就失效,弹药打光之前没有任何时间限制。
// 这里只提供记录与耗弹接口;射击链的两个放行点每放进一颗子弹调一次耗弹(M4W,RoomCombat.Gunner.cs),伤害输入由命中结算读(GunnerBuffRules.Evaluate);冰冻等效果还没有接线。
namespace Dnf.Play
{
    /// <summary>
    /// 一条弹药制技能的持有物规格(登记数据,只含列号、静态位下标与模式下标这类引擎常量,没有 PVF 里的数值)。
    /// 会话在阶段 1 进来时按规格从技能数据里取值装载(<see cref="GunnerHolding.Create"/>)。
    /// </summary>
    public sealed class GunnerHoldingSpec
    {
        public GunnerHoldingSpec(string label, int modeIndex, int ammoColumn, int columnA, AdditionalPercentKind kindA, int columnB, ConditionalRateTarget targetB,
            bool targetBNeedsTypeMatch, int passiveSkillId, int passiveColumn, IEnumerable<UnwiredColumn> list = null, IEnumerable<UnwiredColumn> unwired = null)
        {
            if (ammoColumn < 0 || columnA < 0 || columnB < 0 || passiveColumn < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(ammoColumn), "列号不能为负");
            }
            if (passiveSkillId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(passiveSkillId), "被动技能号必须是正数");
            }
            Label = label ?? throw new ArgumentNullException(nameof(label));
            ModeIndex = modeIndex;
            AmmoColumn = ammoColumn;
            ColumnA = columnA;
            KindA = kindA;
            ColumnB = columnB;
            TargetB = targetB;
            TargetBNeedsTypeMatch = targetBNeedsTypeMatch;
            PassiveSkillId = passiveSkillId;
            PassiveColumn = passiveColumn;
            var listCopy = new List<UnwiredColumn>();
            foreach (UnwiredColumn item in list ?? Array.Empty<UnwiredColumn>())
            {
                if (item.IsStatic)
                {
                    throw new ArgumentException("列表项只能取 [level info] 的列", nameof(list));
                }
                listCopy.Add(item);
            }
            List = listCopy.AsReadOnly();
            Unwired = new List<UnwiredColumn>(unwired ?? Array.Empty<UnwiredColumn>()).AsReadOnly();
        }

        /// <summary>登记备注用的匿名号(如 "S04");M4X 起增益图标栏缺图标时把它画在占位方块里(纯显示),不参与任何游戏逻辑。</summary>
        public string Label { get; }

        /// <summary>
        /// 模式下标(客户端持有物里的"模式"字段,四条各不同:S04 → 0、S05 → 1、S06 → 3、S10 → 4;台账待登记)。
        /// 谁读它(射击链的元素变体选择)没读到,只存着。
        /// </summary>
        public int ModeIndex { get; }

        /// <summary>弹药初值取 [level info] 的哪一列(四条都是第 0 列)。</summary>
        public int AmmoColumn { get; }

        /// <summary>列 A 取 [level info] 的哪一列(持有物 +0xe8):附加攻击力百分比。</summary>
        public int ColumnA { get; }

        /// <summary>列 A 加在物理一侧还是魔法一侧。</summary>
        public AdditionalPercentKind KindA { get; }

        /// <summary>列 B 取 [level info] 的哪一列(持有物 +0xf4):对特定类型目标的百分比。</summary>
        public int ColumnB { get; }

        /// <summary>
        /// 列 B 落进哪几个条件伤害率(<c>HumanRate</c>、<c>FortRate</c>、<c>MonsterRate</c>)。【推】:按护甲类别三选一的形状(N-5 §3.5),
        /// "特定怪类型"具体指哪些读不到;选择点只在登记数据这一处。
        /// </summary>
        public ConditionalRateTarget TargetB { get; }

        /// <summary>列 B 要求"目标类型符合"(<see cref="GunnerShotContext.TargetTypeMatches"/>,怪物类型不在伤害结构里,由调用方判定)才生效。</summary>
        public bool TargetBNeedsTypeMatch { get; }

        /// <summary>被动加成来自哪个被动技能(技能号)。</summary>
        public int PassiveSkillId { get; }

        /// <summary>被动加成取被动技能 [level info] 的哪一列(S10 取第 1 列,别的取第 0 列)。</summary>
        public int PassiveColumn { get; }

        /// <summary>另压入列表的列(按压入顺序;S05 的冰冻等级、几率、持续时间),带类别词;只有 S05 有。</summary>
        public IReadOnlyList<UnwiredColumn> List { get; }

        /// <summary>没有取数的"已落表、未接线"位(例如 [static data] 里的爆炸次数上限与第二次爆炸比率:原生执行体不读,只落表)。</summary>
        public IReadOnlyList<UnwiredColumn> Unwired { get; }
    }

    /// <summary>
    /// 主角身上唯一的一个技能效果持有物(客户端:附着在主体的槽 +0x6034 里的"技能效果持有物",构造 0x00bfd990)。
    /// 单槽、四条互斥由 <see cref="HeroBuffs.LoadHolding"/> 保证。弹药减到不足 1 发时设一个淡出倒计时(<see cref="GunnerBuffRules.FadeWindowMs"/>),
    /// 倒计时走完失效(<see cref="Active"/> 变假);弹药打光之前没有任何时间限制。
    /// </summary>
    public sealed class GunnerHolding
    {
        private double _fadeLeftMs = -1.0;

        private GunnerHolding(GunnerHoldingSpec spec, int skillId, int skillLevel, int columnA, int columnB, IReadOnlyList<int> list, int passiveBonus, int ammo)
        {
            Spec = spec;
            SkillId = skillId;
            SkillLevel = skillLevel;
            ColumnA = columnA;
            ColumnB = columnB;
            List = list;
            PassiveBonus = passiveBonus;
            Ammo = ammo;
            Active = true;
        }

        /// <summary>装载时的规格。</summary>
        public GunnerHoldingSpec Spec { get; }

        /// <summary>放出它的技能号。</summary>
        public int SkillId { get; }

        /// <summary>放出时的技能等级。</summary>
        public int SkillLevel { get; }

        /// <summary>列 A 的值(向零取整的整数;附加攻击力百分比的百分点)。</summary>
        public int ColumnA { get; }

        /// <summary>列 B 的值(整数;对特定类型目标的百分点)。</summary>
        public int ColumnB { get; }

        /// <summary>另压入列表的值(整数,按 <see cref="GunnerHoldingSpec.List"/> 的顺序;没有列表为空)。</summary>
        public IReadOnlyList<int> List { get; }

        /// <summary>被动加成(整数;被动没学会是 0)。</summary>
        public int PassiveBonus { get; }

        /// <summary>剩余弹药。</summary>
        public int Ammo { get; private set; }

        /// <summary>模式下标(同 <see cref="GunnerHoldingSpec.ModeIndex"/>)。</summary>
        public int ModeIndex => Spec.ModeIndex;

        /// <summary>仍在场:没被摘掉、没到淡出的时限。</summary>
        public bool Active { get; private set; }

        /// <summary>弹药打光后的淡出倒计时还剩多少毫秒;弹药没打光(没有时限)为 −1。</summary>
        public double FadeLeftMs => _fadeLeftMs;

        /// <summary>淡出倒计时已经启动(弹药减到不足 1 发)。</summary>
        public bool Fading => _fadeLeftMs >= 0.0;

        /// <summary>被消耗了多少发。</summary>
        public int Consumed { get; private set; }

        /// <summary>
        /// 按规格从技能数据里取值,建一个持有物。弹药初值 = [level info] 的弹药列 + 被动加成【推:客户端说初值由受保护的附着尾段写入,弹药列与说明文字对得上】;
        /// 被动加成 = 被动技能学会(等级 ≥ 1)时它 [level info] 对应列的值,没学会是 0;各列值转整数的方式沿用客户端的取整:向零截断(<see cref="GunnerBuffRules.ToInt"/>)。
        /// 技能数据读不到时全按 0 取(不抛异常)。
        /// </summary>
        public static GunnerHolding Create(GunnerHoldingSpec spec, int skillId, int skillLevel, SkillDef def, int passiveLevel, SkillDef passiveDef)
        {
            if (spec == null)
            {
                throw new ArgumentNullException(nameof(spec));
            }
            int ammoBase = ReadColumn(def, skillLevel, spec.AmmoColumn);
            int bonus = passiveLevel >= 1 && passiveDef != null ? ReadColumn(passiveDef, passiveLevel, spec.PassiveColumn) : 0;
            var list = new List<int>(spec.List.Count);
            foreach (UnwiredColumn item in spec.List)
            {
                list.Add(ReadColumn(def, skillLevel, item.Index));
            }
            return new GunnerHolding(spec, skillId, skillLevel, ReadColumn(def, skillLevel, spec.ColumnA), ReadColumn(def, skillLevel, spec.ColumnB),
                list.AsReadOnly(), bonus, ammoBase + bonus);
        }

        private static int ReadColumn(SkillDef def, int level, int column)
        {
            return def == null ? 0 : GunnerBuffRules.ToInt(def.GetLevel(level, column, false));
        }

        /// <summary>
        /// 消耗 1 发(客户端 0x009b8770):弹药减 1,减到不足 1 发就把到期时间设成"现在 + 淡出窗口"。
        /// 已失效、或弹药已打光正在淡出时没有弹药可扣,返回 false、不改任何状态【推:客户端的调用方先判有没有弹药,这里的边界是项目的选择】。
        /// </summary>
        public bool Consume()
        {
            if (!Active || Fading)
            {
                return false;
            }
            Ammo--;
            Consumed++;
            if (Ammo < 1)
            {
                _fadeLeftMs = GunnerBuffRules.FadeWindowMs;
            }
            return true;
        }

        /// <summary>计时往前走 <paramref name="deltaMs"/> 毫秒:淡出倒计时走完就失效。弹药没打光时不动。返回这一步是否刚刚失效。</summary>
        public bool Advance(double deltaMs)
        {
            if (!Active || !Fading || deltaMs <= 0.0)
            {
                return false;
            }
            _fadeLeftMs -= deltaMs;
            if (_fadeLeftMs <= 0.0)
            {
                _fadeLeftMs = 0.0;
                Active = false;
                return true;
            }
            return false;
        }

        /// <summary>摘掉(被新装的顶掉、倒下清空):置为未激活。</summary>
        internal void Remove()
        {
            Active = false;
        }

        /// <summary>换房间时连同弹药与淡出倒计时一起抄一份。</summary>
        internal GunnerHolding Clone()
        {
            var copy = new GunnerHolding(Spec, SkillId, SkillLevel, ColumnA, ColumnB, List, PassiveBonus, Ammo);
            copy.Active = Active;
            copy._fadeLeftMs = _fadeLeftMs;
            copy.Consumed = Consumed;
            return copy;
        }
    }
}
