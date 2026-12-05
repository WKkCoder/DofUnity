using System;
using System.Collections.Generic;
using Dnf.Game;

// 神枪手线 M4X:副本里的"增益图标栏"(宿主界面,第一版)的数据模型。纯数据、不画图:输入是主角身上的限时增益与弹药制持有物,
// 输出是一排格子(每格:限时 / 弹药、图标的图包路径与帧号、匿名号、剩余比例、剩余发数)。画法在 HudArt.BuildBuffBar。
// 位置、格子大小、字体、排序都是本工程自己的设计,没有与原版界面对照过(原版增益图标栏的版式没读过)。
namespace Dnf.Play
{
    /// <summary>增益图标栏一格的种类。</summary>
    public enum BuffBarKind
    {
        /// <summary>限时增益:显示剩余时间的比例。</summary>
        Timed = 0,

        /// <summary>弹药制持有物:显示剩余发数。</summary>
        Ammo = 1,
    }

    /// <summary>增益图标栏上的一格(只读;<see cref="BuffBarModel"/> 造出来的)。</summary>
    public readonly struct BuffBarEntry
    {
        public BuffBarEntry(BuffBarKind kind, int skillId, int position, string iconImage, int iconFrame, string label, double fraction, int shots, bool fading)
        {
            Kind = kind;
            SkillId = skillId;
            Position = position;
            IconImage = iconImage;
            IconFrame = iconFrame;
            Label = label ?? "";
            Fraction = fraction;
            Shots = shots;
            Fading = fading;
        }

        public BuffBarKind Kind { get; }

        /// <summary>放出这一格的技能号(同一个种类下每个技能号只有一格)。</summary>
        public int SkillId { get; }

        /// <summary>这个技能在快捷栏里的位置(0 到 5,对应 A S D F G H);不在快捷栏、没有技能表是 -1。排序用。</summary>
        public int Position { get; }

        /// <summary>图标的图包路径(.skl [icon] 的图像,原样,画的时候走技能栏同一条图标管线);没有为 null。</summary>
        public string IconImage { get; }

        /// <summary>图标的帧号;没有为 -1。</summary>
        public int IconFrame { get; }

        /// <summary>匿名号(如 "S21",取自登记的配方或持有物规格,纯显示);缺图标时画在占位方块里。没有为空串。</summary>
        public string Label { get; }

        /// <summary>
        /// 剩余比例(0 到 1):限时增益是剩余时间占整段时长的比例;弹药制在弹药还没打光时是 1,打光后的淡出窗口里是窗口剩余的比例。
        /// </summary>
        public double Fraction { get; }

        /// <summary>剩余发数(弹药制;不小于 0,淡出窗口里是 0);限时增益是 0。</summary>
        public int Shots { get; }

        /// <summary>弹药已打光、正在淡出窗口里(<see cref="GunnerBuffRules.FadeWindowMs"/>,还显示 0 发)。</summary>
        public bool Fading { get; }
    }

    /// <summary>
    /// 增益图标栏的数据模型(神枪手线 M4X):每次画之前从会话此刻的状态现算一遍,不存任何状态,所以"到期消失、被顶掉消失、重放只留一格"都是状态本身决定的。
    /// 规则:
    /// 限时增益——每个生效中的增益一格(剩余时间不大于 0 的不出现;同一个技能号只留一格,后出现的换掉先出现的);剩余比例取 <see cref="HeroBuff.Fraction"/>。
    /// 弹药制持有物——仍在场(<see cref="GunnerHolding.Active"/>)才有一格:弹药没打光显示剩余发数;打光后的淡出窗口(1.2 秒)里仍显示、发数 0、比例随窗口走完递减【推:窗口里留着是为了
    /// 让"刚打光"看得见,原版有没有这格没读过】;窗口走完、被新装的顶掉、主角倒下清空之后都不再出现。
    /// 排序——限时在前、弹药在后;同一类里按技能在快捷栏里的位置从小到大(不在快捷栏的排在最后),再按技能号:这样同一个增益重放之后图标不会换位置【推】。
    /// 图标与匿名号——按技能号从技能表(<see cref="HeroSkills"/>)找槽:图标取槽上技能定义的 [icon](与技能栏同一条管线),匿名号取增益配方的 <see cref="BuffRecipe.Label"/> 或持有物规格的
    /// <see cref="GunnerHoldingSpec.Label"/>;找不到槽、没有图标时图标为空(画的时候用占位方块加匿名号),不抛异常。
    /// </summary>
    public static class BuffBarModel
    {
        /// <summary>会话此刻的增益栏:限时增益与持有物取自 <paramref name="buffs"/>,图标与匿名号取自 <paramref name="skills"/>(可为 null)。<paramref name="buffs"/> 为 null 返回空表。</summary>
        public static List<BuffBarEntry> Build(HeroBuffs buffs, HeroSkills skills)
        {
            return buffs == null ? new List<BuffBarEntry>() : Build(buffs.Active, buffs.Holding, skills);
        }

        /// <summary>同上,限时增益与持有物直接给(测试可以喂重复项、已到期项)。</summary>
        public static List<BuffBarEntry> Build(IReadOnlyList<HeroBuff> timed, GunnerHolding holding, HeroSkills skills)
        {
            var entries = new List<BuffBarEntry>();
            if (timed != null)
            {
                foreach (HeroBuff buff in timed)
                {
                    if (buff == null || buff.RemainingMs <= 0.0)
                    {
                        continue;
                    }
                    HeroSkillSlot slot = skills?.SlotOfSkill(buff.SkillId);
                    Put(entries, Make(BuffBarKind.Timed, buff.SkillId, slot, slot?.Buff?.Label, buff.Fraction, 0, false));
                }
            }
            if (holding != null && holding.Active)
            {
                HeroSkillSlot slot = skills?.SlotOfSkill(holding.SkillId);
                bool fading = holding.Fading;
                // 淡出中:窗口剩余的比例(Active 且 Fading 时剩余毫秒在 (0, 窗口] 里,不用再夹);弹药没打光:不限时,1。发数不小于 0(装进来时弹药列可能不大于 0)
                double fraction = fading ? holding.FadeLeftMs / GunnerBuffRules.FadeWindowMs : 1.0;
                Put(entries, Make(BuffBarKind.Ammo, holding.SkillId, slot, holding.Spec.Label, fraction, Math.Max(0, holding.Ammo), fading));
            }
            entries.Sort(Compare);
            return entries;
        }

        private static BuffBarEntry Make(BuffBarKind kind, int skillId, HeroSkillSlot slot, string label, double fraction, int shots, bool fading)
        {
            SkillDef def = slot?.Def;
            return new BuffBarEntry(kind, skillId, slot == null ? -1 : slot.Position, def?.IconImage, def == null ? -1 : def.IconFrame, label, fraction, shots, fading);
        }

        /// <summary>同一个种类、同一个技能号只留一格:后来的换掉先来的(与 <see cref="HeroBuffs.Apply"/> "重放换掉旧的"同一个意思)。</summary>
        private static void Put(List<BuffBarEntry> entries, BuffBarEntry entry)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].Kind == entry.Kind && entries[i].SkillId == entry.SkillId)
                {
                    entries[i] = entry;
                    return;
                }
            }
            entries.Add(entry);
        }

        /// <summary>排序:种类(限时在前)→ 快捷栏位置(不在快捷栏的排最后)→ 技能号。同一个 (种类, 技能号) 只有一格,所以是全序,结果与输入顺序无关。</summary>
        private static int Compare(BuffBarEntry a, BuffBarEntry b)
        {
            int byKind = a.Kind.CompareTo(b.Kind);
            if (byKind != 0)
            {
                return byKind;
            }
            int byPosition = PositionKey(a.Position).CompareTo(PositionKey(b.Position));
            return byPosition != 0 ? byPosition : a.SkillId.CompareTo(b.SkillId);
        }

        private static int PositionKey(int position)
        {
            return position < 0 ? int.MaxValue : position;
        }
    }
}
