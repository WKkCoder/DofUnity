using Dnf.Game;
using Dnf.Render;

// 本项目自己的设计(T-E):联网进城后主角的外观要跟服务端下发的职业走,而不是一律画成鬼剑士。
// 这里只把已有的几张职业表收在一处(角色脚本、换装布局的职业标签、装备根目录、基础形象),没有新规则。
namespace Dnf.Play
{
    /// <summary>
    /// 联网主角按服务端职业显示外观时要用的几样东西:
    /// <list type="bullet">
    /// <item>角色脚本(<see cref="ChrPath"/>):站立、走、跑、冲刺这些城镇动作取自它(<see cref="TownHero.Create"/>);</item>
    /// <item>换装布局的职业标签(<see cref="JobTag"/>)与装备根目录(<see cref="EquipRoot"/>):读时装与武器的 <c>[animation job]</c> 块、补全相对路径用;</item>
    /// <item>基础形象(<see cref="CreateBase"/>):不带武器的默认外观(<see cref="JobOutfits.CreateBase"/>;鬼剑士是城镇里原来那一套,带起手武器)。</item>
    /// </list>
    /// 职业号 0 到 10 都有(<see cref="EquipRules.JobCount"/>,在用户自备数据上 11 个职业的基础形象与城镇动作都读得出来,本线实测);
    /// 越界的职业号 <see cref="For"/> 返回 null,调用方退回鬼剑士外观(旧行为)。
    /// 这只管"画成什么样":副本里的战斗、技能仍然只有鬼剑士(见 <see cref="OnlineHeroProfile.CombatSupported"/>)。
    /// </summary>
    public sealed class JobLook
    {
        private JobLook(int job, string chrPath, string jobTag, string equipRoot)
        {
            Job = job;
            ChrPath = chrPath;
            JobTag = jobTag;
            EquipRoot = equipRoot;
        }

        /// <summary>职业号(<see cref="EquipRules.JobTag"/> 的下标,0 到 10)。</summary>
        public int Job { get; }

        /// <summary>这个职业的角色脚本路径(<see cref="DnfCharacterTitles.ChrPathOf"/>)。</summary>
        public string ChrPath { get; }

        /// <summary>换装布局里的职业标签(例如 <c>[gunner]</c>)。</summary>
        public string JobTag { get; }

        /// <summary>这个职业的装备根目录(<see cref="JobOutfits.EquipRootOf"/>,例如 <c>equipment/character/gunner</c>)。</summary>
        public string EquipRoot { get; }

        /// <summary>是不是鬼剑士(老外观,也是城镇里一直用的那一套)。</summary>
        public bool IsSwordman => Job == EquipRules.SwordmanJob;

        /// <summary>这个职业号有没有对应的外观(0 到 <see cref="EquipRules.JobCount"/> − 1)。</summary>
        public static bool IsSupported(int job) => job >= 0 && job < EquipRules.JobCount;

        /// <summary>职业号对应的外观描述;职业号越界返回 null。</summary>
        public static JobLook For(int job)
        {
            if (!IsSupported(job))
            {
                return null;
            }
            string chr = DnfCharacterTitles.ChrPathOf(job);
            string tag = EquipRules.JobTag(job);
            string root = JobOutfits.EquipRootOf(job);
            if (chr == null || tag == null || root == null)
            {
                return null;
            }
            return new JobLook(job, chr, tag, root);
        }

        /// <summary>
        /// 造这个职业的基础形象(皮肤加默认部件,<see cref="JobOutfits.CreateBase"/>);读不出时抛 <see cref="Dnf.Data.DnfFormatException"/>。
        /// 鬼剑士的基础形象带着起手武器,别的职业不带武器(武器由服务端下发的那一把补上)。
        /// </summary>
        public AvatarOutfit CreateBase(DnfAssets assets)
        {
            return JobOutfits.CreateBase(assets, Job);
        }
    }
}
