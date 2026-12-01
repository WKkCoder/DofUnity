using System;
using Dnf.Data;
using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play
{
    /// <summary>
    /// 联网主角在副本里按自己职业战斗要用的一份"档案"(G-1,神枪手线第 0 步):角色脚本、换装布局的职业标签、装备根目录、起手武器、攻击动画定住帧的放行策略、
    /// 语音表与"这个职业能不能进新战斗路径"的标志。值取自已有的职业表(<see cref="JobLook"/>:<see cref="DnfCharacterTitles.ChrPathOf"/>、<see cref="EquipRules.JobTag"/>、
    /// <see cref="JobOutfits.EquipRootOf"/>),不重算、不新增规则。
    /// <para>
    /// 档案只在 Play 程序集里流动:宿主(<c>Dnf.Client</c>)看到的只有基本类型(职业号,<see cref="JobCombatGate"/> 的返回值);Render 层拿到的只有纯数据
    /// (<see cref="HoldFramePolicy"/>、角色脚本路径字符串)。<b>默认关闭</b>:没有档案(<see cref="RoomCombatSession.Create"/> 的 <c>combatJob</c> 缺省)时,
    /// 战斗会话的每一步都走原来的鬼剑士路径,一字不变。
    /// </para>
    /// <para>
    /// <see cref="For"/>:职业 0(鬼剑士)的值与 <see cref="DemoHero"/> 的常量字面相等(它只用来对照与回归,宿主从不为鬼剑士选这条路径,见 <see cref="JobCombatGate"/>);
    /// 职业 2(枪手)与 5(女枪手)是枪手档案:没有起手武器(基础外观空手)、定住帧放行策略是占位值、语音表只有受击与死亡;其余职业返回 null。
    /// </para>
    /// <para>
    /// 这份档案只管"副本里按谁的角色脚本、什么外观、什么声音打";不含子弹、射击、换弹、真实成长与枪手技能(那些是后面几步)。
    /// 定住帧放行的毫秒数是<b>占位</b>,没有原版录像或原生核对过。
    /// </para>
    /// </summary>
    public sealed class JobCombatProfile
    {
        /// <summary>枪手的职业号(<see cref="EquipRules.JobTag"/> 的下标)。</summary>
        public const int GunnerJob = 2;

        /// <summary>女枪手的职业号。</summary>
        public const int FemaleGunnerJob = 5;

        private JobCombatProfile(int job, string chrPath, string jobTag, string equipRoot, string starterWeapon, HoldFramePolicy holdFramePolicy, JobVoice voice,
            bool combatEnabled)
        {
            Job = job;
            ChrPath = chrPath;
            JobTag = jobTag;
            EquipRoot = equipRoot;
            StarterWeapon = starterWeapon;
            HoldFramePolicy = holdFramePolicy;
            Voice = voice;
            CombatEnabled = combatEnabled;
        }

        /// <summary>职业号。</summary>
        public int Job { get; }

        /// <summary>角色脚本路径(<see cref="DnfCharacterTitles.ChrPathOf"/>)。</summary>
        public string ChrPath { get; }

        /// <summary>换装布局的职业标签(<see cref="EquipRules.JobTag"/>)。</summary>
        public string JobTag { get; }

        /// <summary>装备根目录(<see cref="JobOutfits.EquipRootOf"/>)。</summary>
        public string EquipRoot { get; }

        /// <summary>起手武器(装备脚本路径,相对 <see cref="EquipRoot"/>);没有起手武器(基础外观空手)是 null:没穿武器时<b>不</b>去换演示武器。</summary>
        public string StarterWeapon { get; }

        /// <summary>
        /// 占位武器(G-1c):档案没有起手武器(<see cref="StarterWeapon"/> 为 null,即枪手系)时,是鬼剑士起手武器的完整装备脚本路径(<see cref="JobCombatPanel.PlaceholderWeaponPath"/>),
        /// 副本里没穿武器的这个职业的攻击面板拿它的四项装备数值当占位(<see cref="JobCombatPanel"/>);有起手武器的档案(鬼剑士)是 null。只读,由 <see cref="StarterWeapon"/> 算出,不是构造参数。
        /// </summary>
        public string PlaceholderWeapon => StarterWeapon == null ? JobCombatPanel.PlaceholderWeaponPath : null;

        /// <summary>攻击动画定住帧的放行策略;null 是不覆盖(老行为)。</summary>
        public HoldFramePolicy HoldFramePolicy { get; }

        /// <summary>语音表(缺项 = null = 静音)。</summary>
        public JobVoice Voice { get; }

        /// <summary>这个职业的档案能不能进新的战斗路径(目前给出的档案都是 true;留作以后某个职业"只有外观、战斗没做完"时的关口)。</summary>
        public bool CombatEnabled { get; }

        /// <summary>是不是枪手系(职业 2、5):新战斗路径目前只给它们。</summary>
        public static bool IsGunner(int job)
        {
            return job == GunnerJob || job == FemaleGunnerJob;
        }

        /// <summary>
        /// 职业号对应的档案:0 是鬼剑士(值取自 <see cref="DemoHero"/> 的常量,逐项字面相等),2 与 5 是枪手档案(值取自 <see cref="JobLook.For"/>),
        /// 其余(含越界的职业号)返回 null。每次调用造一个新对象(不可变,只有一个 <see cref="HoldFramePolicy"/> 是共用的占位常量)。
        /// </summary>
        public static JobCombatProfile For(int job)
        {
            if (job == EquipRules.SwordmanJob)
            {
                return new JobCombatProfile(job, DemoHero.SwordmanChrPath, DemoHero.SwordmanJobTag, DemoHero.SwordmanEquipRoot, DemoHero.StarterWeapon, null,
                    JobVoice.Swordman, true);
            }
            if (!IsGunner(job))
            {
                return null;
            }
            JobLook look = JobLook.For(job);
            if (look == null)
            {
                return null;
            }
            return new JobCombatProfile(job, look.ChrPath, look.JobTag, look.EquipRoot, null, HoldFramePolicy.Placeholder, JobVoice.Gunner, true);
        }

        /// <summary>
        /// 同 <see cref="For"/>,但没有档案(或档案没开战斗)时抛 <see cref="ArgumentOutOfRangeException"/>:进新战斗路径的入口(<see cref="RoomCombatSession.Create"/>、
        /// <see cref="DemoCombat.CreateJobSession"/>、<see cref="HostedRoomCombat.CreateJobSession"/>)用它,不让一个没有档案的职业悄悄走成别的路径。
        /// </summary>
        internal static JobCombatProfile Require(int job, string paramName)
        {
            JobCombatProfile profile = For(job);
            if (profile == null || !profile.CombatEnabled)
            {
                throw new ArgumentOutOfRangeException(paramName, job, "这个职业没有战斗档案");
            }
            return profile;
        }

        /// <summary>
        /// 造这个职业进副本时主角的外观:枪手是它的基础形象(<see cref="JobOutfits.CreateBase"/>:默认的头发、上衣、裤子等,不穿武器;装备栏里穿着的武器由战斗会话在需要时换上)。
        /// 职业 0 沿用 <see cref="JobOutfits.CreateBase"/> 的约定(鬼剑士的演示外观,带起手武器),只用来对照,宿主从不为它走新路径。
        /// 读不出任何图层(<see cref="DnfFormatException"/>)返回 null,调用方据此退回老路径,不让一个半成品形象进副本。
        /// </summary>
        public AvatarOutfit CreateBaseOutfit(DnfAssets assets)
        {
            if (assets == null)
            {
                throw new ArgumentNullException(nameof(assets));
            }
            try
            {
                return JobOutfits.CreateBase(assets, Job);
            }
            catch (DnfFormatException)
            {
                return null;
            }
        }
    }
}
