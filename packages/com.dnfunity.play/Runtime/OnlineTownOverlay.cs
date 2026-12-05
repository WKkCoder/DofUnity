using System;
using System.Collections.Generic;
using Dnf.Render;

namespace Dnf.Play
{
    /// <summary>
    /// 联网城镇的状态叠层(借用 <see cref="OnlineShellArt"/> 与 <see cref="ShellPaint"/>,零新素材路径):
    /// <list type="bullet">
    /// <item>左上角常驻小条:明确标出当前道具/装备/金币暂未同步,并在非鬼剑士时明示“暂按鬼剑士显示”;</item>
    /// <item>切区同步等待、被拒、剩余开放分钟数或未映射时的非阻塞提示条。</item>
    /// </list>
    /// </summary>
    public static class OnlineTownOverlay
    {
        public const int MaxBadgeWidth = 520;
        public const int MaxPromptWidth = 560;
        public const int BadgeX = 12;
        public const int BadgeY = 10;
        public const int PromptY = 48;

        /// <summary>生成联网城镇的叠层精灵;外部没有任何需要画的内容时返回 null。</summary>
        public static List<SceneSprite> Build(OverlayArt art, OnlineHeroProfile profile, OnlineTownPrompt prompt, long timeMs)
        {
            if (art == null || profile == null)
            {
                return null;
            }
            var paint = new ShellPaint(art);
            var sprites = new List<SceneSprite>(16);
            int order = 0;

            bool hasFonts = art.HasFonts;
            string badge = StatusBadgeText(profile, hasFonts);
            int badgeW = OnlineShellArt.NoticeBarWidth(paint, badge, MaxBadgeWidth, icon: true);
            if (badgeW > 0)
            {
                OnlineShellArt.AddNoticeBar(sprites, ref order, paint, ShellTone.Info, badge, BadgeX, BadgeY, badgeW, timeMs, "onlinetown-status", icon: true);
            }

            if (prompt != null && prompt.Kind != OnlineTownPromptKind.None)
            {
                string promptText = prompt.Message(hasFonts);
                ShellTone tone = ToneOf(prompt.Kind);
                int promptW = OnlineShellArt.NoticeBarWidth(paint, promptText, MaxPromptWidth, icon: true);
                if (promptW > 0)
                {
                    int x = (OnlineShellArt.ScreenWidth - promptW) / 2;
                    OnlineShellArt.AddNoticeBar(sprites, ref order, paint, tone, promptText, x, PromptY, promptW, timeMs, "onlinetown-prompt", icon: true);
                }
            }

            return sprites.Count == 0 ? null : sprites;
        }

        /// <summary>
        /// 非鬼剑士且主角已按服务端职业显示外观(<see cref="OnlineHeroProfile.LookByJob"/>)时,状态条上的前缀:外观按职业画,副本里的战斗与技能暂按鬼剑士
        /// (只有外观是职业的,战斗仍是鬼剑士,不再说"暂按鬼剑士显示")。无字体时用英文短语,免得被条宽截断。
        /// 这是技能树还没落到主角时的说法(技能还没同步,城镇底栏也是留空或鬼剑士的);技能树已落下见 <see cref="LookByJobPrefix(bool, bool)"/>。
        /// </summary>
        public static string LookByJobPrefix(bool hasFonts)
        {
            return LookByJobPrefix(hasFonts, false);
        }

        /// <summary>
        /// <see cref="LookByJobPrefix(bool)"/> 的完整形式:<paramref name="skillsSynced"/> 为真(<see cref="OnlineHeroProfile.SkillsSynced"/>,服务端技能树已落下)时,
        /// 城镇底栏画的就是这个职业自己的技能(I-2 的视图簿与 I-5 的扩展行),所以只有副本战斗还是鬼剑士:"外观与城镇技能栏按职业显示,副本战斗暂按鬼剑士";
        /// 为假时与以前一个字不差。
        /// </summary>
        public static string LookByJobPrefix(bool hasFonts, bool skillsSynced)
        {
            if (skillsSynced)
            {
                return hasFonts ? "外观与城镇技能栏按职业显示，副本战斗暂按鬼剑士" : "JOB LOOK AND SKILLS / SWORDMAN COMBAT";
            }
            return hasFonts ? "外观按职业显示，副本战斗与技能暂按鬼剑士" : "JOB LOOK / SWORDMAN COMBAT";
        }

        /// <summary>
        /// <see cref="LookByJobPrefix(bool, bool)"/> 再加一个条件(I-6):<paramref name="jobCombat"/> 为真(<see cref="OnlineHeroProfile.JobCombat"/>,这一局副本战斗按职业档案打)
        /// 且技能树已落下(<paramref name="skillsSynced"/>)时,城镇与副本底栏画的都是这个职业自己的技能,副本战斗按枪手的射击来打(不再是鬼剑士的):
        /// "外观与城镇技能栏按职业显示,副本战斗按枪手射击"(无字体 "JOB LOOK AND SKILLS / GUNNER SHOOTING COMBAT");其余组合与两个参数的形式一个字不差。
        /// 神枪手线 M1 至 M4W 之后,穿着枪、子弹配方读得出时地面与空中都是按原版规则开枪(流程 §192、§194、§198、§203 至 §206;台账 E-518、E-521、E-532、E-543、E-544、E-549 至 E-551);
        /// 只有没穿枪或子弹配方读不出这一种边角情况,那一局的普攻仍是近战(状态条预知不了,不为它单列一句)。
        /// </summary>
        public static string LookByJobPrefix(bool hasFonts, bool skillsSynced, bool jobCombat)
        {
            if (skillsSynced && jobCombat)
            {
                return hasFonts ? "外观与城镇技能栏按职业显示，副本战斗按枪手射击" : "JOB LOOK AND SKILLS / GUNNER SHOOTING COMBAT";
            }
            return LookByJobPrefix(hasFonts, skillsSynced);
        }

        /// <summary><see cref="OnlineHeroProfile.JobFallbackMessage"/> 在 <see cref="OnlineHeroProfile.LookByJob"/> 时的整句(技能树还没落下的说法)。</summary>
        public static string LookByJobMessage(bool hasFonts)
        {
            return LookByJobMessage(hasFonts, false);
        }

        /// <summary><see cref="LookByJobMessage(bool)"/> 的完整形式,<paramref name="skillsSynced"/> 的含义同 <see cref="LookByJobPrefix(bool, bool)"/>。</summary>
        public static string LookByJobMessage(bool hasFonts, bool skillsSynced)
        {
            if (hasFonts)
            {
                return LookByJobPrefix(true, skillsSynced);
            }
            return skillsSynced
                ? "JOB LOOK AND TOWN SKILLS SHOWN; DUNGEON COMBAT AS SWORDMAN FOR NOW"
                : "JOB LOOK SHOWN; DUNGEON COMBAT AND SKILLS AS SWORDMAN FOR NOW";
        }

        /// <summary><see cref="LookByJobMessage(bool, bool)"/> 再加 <paramref name="jobCombat"/>(含义同 <see cref="LookByJobPrefix(bool, bool, bool)"/>):技能树已落下且按职业档案战斗时改说副本战斗按枪手射击,其余组合不变。</summary>
        public static string LookByJobMessage(bool hasFonts, bool skillsSynced, bool jobCombat)
        {
            if (skillsSynced && jobCombat)
            {
                return hasFonts ? LookByJobPrefix(true, true, true) : "JOB LOOK AND TOWN SKILLS SHOWN; DUNGEON COMBAT USES GUNNER SHOOTING";
            }
            return LookByJobMessage(hasFonts, skillsSynced);
        }

        /// <summary>返回明确的未同步/职业退回说明文本。</summary>
        public static string StatusBadgeText(OnlineHeroProfile profile, bool hasFonts)
        {
            bool jobFallback = profile != null && profile.JobFallback;
            bool lookByJob = jobFallback && profile.LookByJob;
            bool invSynced = profile != null && profile.InventorySynced;
            bool eqSynced = profile != null && profile.EquipsSynced;
            bool goldSynced = profile != null && profile.GoldSynced;
            bool skillsSynced = profile != null && profile.SkillsSynced;
            bool jobCombat = profile != null && profile.JobCombat;

            if (!invSynced && !eqSynced && !goldSynced)
            {
                if (jobFallback)
                {
                    if (lookByJob)
                    {
                        return LookByJobPrefix(hasFonts, skillsSynced, jobCombat) + (hasFonts ? " · 道具/装备/金币未同步" : " / ITEMS EQUIPS GOLD UNSYNCED");
                    }
                    return hasFonts
                        ? "当前仅支持鬼剑士外观与技能，暂按鬼剑士显示 · 道具/装备/金币未同步"
                        : "SWORDMAN FALLBACK / ITEMS EQUIPS GOLD UNSYNCED";
                }
                return hasFonts
                    ? "联机城镇 · 道具/装备/金币暂未同步"
                    : "ONLINE TOWN / ITEMS EQUIPS GOLD UNSYNCED";
            }

            if (hasFonts)
            {
                string prefix = lookByJob
                    ? LookByJobPrefix(true, skillsSynced, jobCombat)
                    : jobFallback
                        ? "当前仅支持鬼剑士外观与技能，暂按鬼剑士显示"
                        : "联机城镇";
                var parts = new List<string>(4);
                if (!invSynced) parts.Add("道具");
                if (!eqSynced) parts.Add("装备");
                if (!goldSynced) parts.Add("金币");
                if (!skillsSynced) parts.Add("技能");
                return parts.Count == 0
                    ? prefix + " · 全部已同步"
                    : prefix + " · " + string.Join("/", parts) + "未同步";
            }
            else
            {
                string prefix = lookByJob ? LookByJobPrefix(false, skillsSynced, jobCombat) : jobFallback ? "SWORDMAN FALLBACK" : "ONLINE TOWN";
                var parts = new List<string>(4);
                if (!invSynced) parts.Add("ITEMS");
                if (!eqSynced) parts.Add("EQUIPS");
                if (!goldSynced) parts.Add("GOLD");
                if (!skillsSynced) parts.Add("SKILLS");
                return parts.Count == 0
                    ? prefix + " / ALL SYNCED"
                    : prefix + " / " + string.Join(" ", parts) + " UNSYNCED";
            }
        }

        private static ShellTone ToneOf(OnlineTownPromptKind kind)
        {
            switch (kind)
            {
                case OnlineTownPromptKind.Waiting:
                    return ShellTone.Wait;
                case OnlineTownPromptKind.ForbiddenMinutes:
                case OnlineTownPromptKind.Rejected:
                    return ShellTone.Error;
                default:
                    return ShellTone.Info;
            }
        }
    }
}
