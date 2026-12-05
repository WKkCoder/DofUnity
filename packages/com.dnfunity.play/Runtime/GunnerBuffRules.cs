using System;
using System.Collections.Generic;

// 神枪手增益的属性消费规则(神枪手线 M4):客户端把所有增益折成同一组取数(E-534、E-535),条件(枪种、技能、跳跃状态)不在伤害结构里,
// 由调用方判定。这里把"属性号 × 取值方式 → 进哪个输入"与全部条件判定集中在一个纯函数里,不碰会话状态;调用方是房间会话的命中结算(M4W:枪手会话里每一击先折射击上下文再来这里,见 RoomCombat.Gunner.cs)。
namespace Dnf.Play
{
    /// <summary>
    /// 增益属性消费的规则与客户端常量。纯函数:输入是 <see cref="HeroBuffs"/> 与 <see cref="GunnerShotContext"/>,输出是 <see cref="ShotBuffEffects"/>。
    /// </summary>
    public static class GunnerBuffRules
    {
        /// <summary>
        /// 技能效果持有物打光子弹后的淡出窗口(毫秒):消耗函数把剩余弹药减到 1 以下时,把时限设成"现在 + 这个数";
        /// 同一个常数也是通用附加体"到期前闪烁"的窗口。来源:神枪手线 N-4 §1.1(静态读码,待入台账)。
        /// </summary>
        public const int FadeWindowMs = 1200;

        /// <summary>
        /// 攻击力合计的下限:客户端取数槽 = max(int(float(和) × 倍率), −1500)(cvttss2si,下限 0xfffffa24)。来源:台账 E-534(3)。
        /// </summary>
        public const int AttackTotalFloor = -1500;

        /// <summary>百分比与"值 × 0.01"类取值的比例常量(客户端 0x01565cc0)。来源:台账 E-534。</summary>
        public const float ValueUnit = 0.01f;

        /// <summary>
        /// "攻击力增加%"落进哪个属性号:客户端属性应用函数里有两种候选,技能脚本一侧没有读到每条增益用哪个号(受保护区,E-534 (5)),所以是推断(台账【推】)。
        /// 想换候选只改 <see cref="ChosenAttackUp"/> 这一处(测试把两种候选的落点都钉住了)。
        /// </summary>
        public enum AttackUpMapping
        {
            /// <summary>候选一:属性号 0 与 1、模式 ≠ 0:值 × 0.01 乘进攻击力的倍率格,攻击力合计 = max(int((面板 + 加和) × 倍率), −1500)。</summary>
            MultiplierCell = 0,

            /// <summary>候选二:属性号 6 与 7、模式 ≠ 0:整数加和进百分点格,基础项与固定加成项各乘 (百分点 × 0.01 + 1) 一次。</summary>
            PercentSumCell = 1,
        }

        /// <summary>登记用的"攻击力增加%"候选。台账【推】:默认取候选一(与 E-141 魔法攻击力临时加进面板同一个落点)。</summary>
        public const AttackUpMapping ChosenAttackUp = AttackUpMapping.MultiplierCell;

        /// <summary>某个候选对应的(物理、魔法)属性号。</summary>
        public static void AttackUpStats(AttackUpMapping mapping, out int physicalStat, out int magicalStat)
        {
            switch (mapping)
            {
                case AttackUpMapping.PercentSumCell:
                    physicalStat = BuffStatIds.PhysicalAttackPercent;
                    magicalStat = BuffStatIds.MagicalAttackPercent;
                    break;
                default:
                    physicalStat = BuffStatIds.PhysicalAttack;
                    magicalStat = BuffStatIds.MagicalAttack;
                    break;
            }
        }

        /// <summary>
        /// 这个 (属性号, 取值方式) 有没有消费者(客户端的逐类型语义,E-534):
        /// 0 与 1 两种模式都有(加和 / 倍率格,<see cref="Evaluate"/>);6 与 7 只认百分比(<see cref="Evaluate"/>);50 只认加和(<see cref="Evaluate"/>);
        /// 五个"跳跃射击发射数上限"内部号(<see cref="ShotCapStatOf"/>)只认加和(消费者是 <see cref="JumpShotCapBonus"/>,会话问空中开枪方案时读,神枪手线 M4X);其余没有。
        /// </summary>
        public static bool IsConsumed(int statType, BuffValueMode mode)
        {
            switch (statType)
            {
                case BuffStatIds.PhysicalAttack:
                case BuffStatIds.MagicalAttack:
                    return true;
                case BuffStatIds.PhysicalAttackPercent:
                case BuffStatIds.MagicalAttackPercent:
                    return mode == BuffValueMode.Percent;
                case BuffStatIds.PhysicalCriticalDamage:
                case BuffStatIds.InternalShotCapRevolver:
                case BuffStatIds.InternalShotCapAuto:
                case BuffStatIds.InternalShotCapMusket:
                case BuffStatIds.InternalShotCapHandCannon:
                case BuffStatIds.InternalShotCapBowgun:
                    return mode == BuffValueMode.Sum;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 某个枪种(<see cref="GunKinds"/>)在 S21 里对应的"跳跃射击发射数上限"内部属性号(<see cref="BuffStatIds.InternalShotCapRevolver"/> 起五个,枪种顺序同 <see cref="GunKinds"/>);
        /// 枪种不在 0 到 4(含 <see cref="GunKinds.Unknown"/>)返回 -1:没有这一列,增益不给这把枪加发数。
        /// </summary>
        public static int ShotCapStatOf(int gunKind)
        {
            switch (gunKind)
            {
                case GunKinds.Revolver:
                    return BuffStatIds.InternalShotCapRevolver;
                case GunKinds.Auto:
                    return BuffStatIds.InternalShotCapAuto;
                case GunKinds.Musket:
                    return BuffStatIds.InternalShotCapMusket;
                case GunKinds.HandCannon:
                    return BuffStatIds.InternalShotCapHandCannon;
                case GunKinds.Bowgun:
                    return BuffStatIds.InternalShotCapBowgun;
                default:
                    return -1;
            }
        }

        /// <summary>
        /// 这一轮跳跃射击序列的发数上限要比枪表值多几发(神枪手线 M4X;规格:瞄准增益生效时上限 = 技能表这一枪种那一列 + 枪表 `[1]`,整数相加,E-517 (6)、E-520【观】)。
        /// 读 <paramref name="buffs"/> 里生效中的增益的属性项:属性号是 <paramref name="gunKind"/> 对应的那一个(<see cref="ShotCapStatOf"/>)、取值方式是加和、
        /// 生效条件在"这是跳射序列、枪种是 <paramref name="gunKind"/>、普攻放的"这个上下文里成立(条件判定仍只在 <see cref="ConditionHolds"/> 一处);数值相加后向零取整。
        /// 没有增益、枪种不认得、没有这一列、和不大于 0 都返回 0(调用方据此不改上限);和超出 int 范围夹在 <see cref="int.MaxValue"/>。
        /// 会话在序列开始、问方案的那一刻只算一次【推】(原版每发放行后都重读;序列中途增益到期不会缩短这一轮,新放的也不会加长)。
        /// </summary>
        public static int JumpShotCapBonus(HeroBuffs buffs, int gunKind)
        {
            int stat = ShotCapStatOf(gunKind);
            if (buffs == null || stat < 0)
            {
                return 0;
            }
            var context = new GunnerShotContext(true, gunKind, 0, false, false);
            double sum = 0.0;
            foreach (HeroBuff buff in buffs.Active)
            {
                foreach (HeroBuffEntry entry in buff.Entries)
                {
                    if (entry.StatType == stat && entry.Mode == BuffValueMode.Sum && ConditionHolds(entry.Condition, buff.Whitelist, in context))
                    {
                        sum += entry.Value;
                    }
                }
            }
            double whole = Math.Truncate(sum);
            if (!(whole > 0.0))
            {
                return 0;
            }
            return whole >= int.MaxValue ? int.MaxValue : (int)whole;
        }

        /// <summary>
        /// 攻击力合计:max(int(float(面板 + 加和) × 倍率), −1500)(向零取整、float32 逐步舍入,与工程里 <c>DamageFormula</c> 的 F() 口径一致;
        /// 客户端的 x87 与 SSE 取舍没有读到,【推】)。倍率格没有百分比项时是正好 1.0,合计就是 面板 + 加和(面板在 float 能精确表示的范围内,
        /// 即与 E-141 既有的"魔法攻击力加和临时加进面板"逐位相同);下限 −1500 对任何倍率都生效,与客户端取数槽一致。
        /// </summary>
        public static int AttackTotal(int panel, int sum, float multiplier)
        {
            float scaled = (float)((float)(panel + sum) * multiplier);
            int total = (int)scaled;
            return total < AttackTotalFloor ? AttackTotalFloor : total;
        }

        /// <summary>数值转整数:向零取整(客户端 ftol)。</summary>
        public static int ToInt(double value)
        {
            return (int)Math.Truncate(value);
        }

        /// <summary>
        /// 算一击时增益与持有物给出的各项输入。<paramref name="buffs"/> 为 null 时全是中性值。
        /// 规则(逐类型,E-534):
        /// 属性号 0、1:模式 0 的主属性是加和(<see cref="HeroBuffs.Total"/>,与 E-141 同一份,不看条件);模式 ≠ 0 的每项(条件成立时)给倍率格加 值 × 0.01;
        /// 属性号 6、7:只认模式 ≠ 0,值向零取整后加进百分点;属性号 50:只认模式 0,值 × 0.01 加进暴击倍率。
        /// 持有物(<see cref="GunnerHolding"/>)只在这一击的子弹是从它里面扣的弹药(<see cref="GunnerShotContext.UsesHolding"/>)且它还在场时生效:
        /// 列 A 进对应一侧的百分点,列 B 进 <see cref="GunnerHoldingSpec.TargetB"/> 指定的条件伤害率(要求类型符合的列,类型不符就不加)。
        /// </summary>
        public static ShotBuffEffects Evaluate(HeroBuffs buffs, in GunnerShotContext context)
        {
            int physicalSum = 0;
            int magicalSum = 0;
            float physicalMultiplier = 1.0f;
            float magicalMultiplier = 1.0f;
            float physicalAdditional = 0.0f;
            float magicalAdditional = 0.0f;
            float criticalAdd = 0.0f;
            float humanAdd = 0.0f;
            float fortAdd = 0.0f;
            float monsterAdd = 0.0f;
            if (buffs != null)
            {
                physicalSum = (int)buffs.Total((BuffStat)BuffStatIds.PhysicalAttack);
                magicalSum = (int)buffs.Total(BuffStat.MagicalAttack);
                foreach (HeroBuff buff in buffs.Active)
                {
                    foreach (HeroBuffEntry entry in buff.Entries)
                    {
                        if (!ConditionHolds(entry.Condition, buff.Whitelist, in context))
                        {
                            continue;
                        }
                        switch (entry.StatType)
                        {
                            case BuffStatIds.PhysicalAttack:
                                if (entry.Mode == BuffValueMode.Percent)
                                {
                                    physicalMultiplier += (float)entry.Value * ValueUnit;
                                }
                                break;
                            case BuffStatIds.MagicalAttack:
                                if (entry.Mode == BuffValueMode.Percent)
                                {
                                    magicalMultiplier += (float)entry.Value * ValueUnit;
                                }
                                break;
                            case BuffStatIds.PhysicalAttackPercent:
                                if (entry.Mode == BuffValueMode.Percent)
                                {
                                    physicalAdditional += ToInt(entry.Value);
                                }
                                break;
                            case BuffStatIds.MagicalAttackPercent:
                                if (entry.Mode == BuffValueMode.Percent)
                                {
                                    magicalAdditional += ToInt(entry.Value);
                                }
                                break;
                            case BuffStatIds.PhysicalCriticalDamage:
                                if (entry.Mode == BuffValueMode.Sum)
                                {
                                    criticalAdd += (float)entry.Value * ValueUnit;
                                }
                                break;
                        }
                    }
                }
                GunnerHolding holding = buffs.Holding;
                if (holding != null && holding.Active && context.UsesHolding)
                {
                    GunnerHoldingSpec spec = holding.Spec;
                    if (spec.KindA == AdditionalPercentKind.Physical)
                    {
                        physicalAdditional += holding.ColumnA;
                    }
                    else
                    {
                        magicalAdditional += holding.ColumnA;
                    }
                    if (spec.TargetB != ConditionalRateTarget.None && (!spec.TargetBNeedsTypeMatch || context.TargetTypeMatches))
                    {
                        if ((spec.TargetB & ConditionalRateTarget.Human) != 0)
                        {
                            humanAdd += holding.ColumnB;
                        }
                        if ((spec.TargetB & ConditionalRateTarget.Fort) != 0)
                        {
                            fortAdd += holding.ColumnB;
                        }
                        if ((spec.TargetB & ConditionalRateTarget.Monster) != 0)
                        {
                            monsterAdd += holding.ColumnB;
                        }
                    }
                }
            }
            return new ShotBuffEffects(physicalSum, magicalSum, physicalMultiplier, magicalMultiplier, physicalAdditional, magicalAdditional, criticalAdd,
                humanAdd, fortAdd, monsterAdd);
        }

        /// <summary>一条属性项的生效条件在这一击的上下文里成不成立(所有条件判定都在这里)。</summary>
        internal static bool ConditionHolds(BuffCondition condition, IReadOnlyList<int> whitelist, in GunnerShotContext context)
        {
            switch (condition)
            {
                case BuffCondition.None:
                    return true;
                case BuffCondition.JumpShotOnly:
                    return context.IsJumpShot;
                case BuffCondition.RevolverOnly:
                    return context.GunKind == GunKinds.Revolver;
                case BuffCondition.SkillWhitelist:
                    if (context.SkillId == 0 || whitelist == null)
                    {
                        return false;
                    }
                    for (int i = 0; i < whitelist.Count; i++)
                    {
                        if (whitelist[i] == context.SkillId)
                        {
                            return true;
                        }
                    }
                    return false;
                default:
                    return false;
            }
        }
    }
}
