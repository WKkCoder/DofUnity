using System;
using System.Collections.Generic;
using Dnf.Render;

// 本项目自己的设计(G-1b,神枪手线):联网枪手(职业 2、女枪手 5)走职业自己的副本战斗路径(G-1)时,主角穿服务端下发的武器与时装,与城镇里一样。
// 做法是复用城镇的一整条链(AvatarSession 的按职业模式:读服务端武器与时装、画不出来的整件跳过、版本没变什么也不做),
// 只在城镇那一关之外多加副本这一关(DungeonLookRule:这件装备对副本里每个动作都画得全才穿)。只管外观:命中、手感、技能、生命魔法都不动——
// 攻击面板里穿上的外观件按 0 算(同城镇的装扮件),武器相关的常量(命中停顿、硬直系数、挥动与命中音)才跟着武器走(原版行为,见 RoomCombat.JobLook.cs)。
// 任何一步出错都退回 G-1 的老样子(基础外观、空手),战斗照常,会话照常造出来。
namespace Dnf.Play
{
    /// <summary>
    /// 副本里一个枪手主角的"服务端外观"(G-1b):包一个按职业模式的 <see cref="AvatarSession"/>(城镇那一条链)加副本动作覆盖规则(<see cref="DungeonLookRule"/>)。
    /// 只给联网枪手(<see cref="AppliesTo"/>);别的会话(没开关、鬼剑士、离线、联网鬼剑士副本)一律不造它(<see cref="TryCreate"/> 返回 null),战斗会话据此什么也不做。
    /// </summary>
    public sealed class JobCombatLook
    {
        private static readonly IReadOnlyList<string> NoLines = Array.AsReadOnly(new string[0]);

        private readonly DnfAssets _assets;
        private readonly HeroProgress _progress;
        private readonly int _job;
        private readonly AvatarOutfit _fallback;     // 开始前主角穿的(G-1 的基础外观),出错时退回它
        private readonly AvatarSession _session;     // 造不出来(读不出底座、规则读不出角色脚本)时是 null,等同"已失败"
        private bool _failed;
        private int _equipSeen;
        private int _avatarSeen;
        private string _weaponSeen;
        private OnlineLookReport _failedReport;

        private JobCombatLook(DnfAssets assets, HeroProgress progress, int job, AvatarOutfit fallback, AvatarSession session)
        {
            _assets = assets;
            _progress = progress;
            _job = job;
            _fallback = fallback;
            _session = session;
            if (session == null)
            {
                MarkFailed();
            }
        }

        /// <summary>这份战斗档案在这份进度上要不要走副本换装:枪手系(职业 2、5)的档案、联网主角;其余一律不走(离线、鬼剑士、没有档案)。</summary>
        public static bool AppliesTo(JobCombatProfile profile, HeroProgress progress)
        {
            return profile != null && progress != null && progress.IsOnline && JobCombatProfile.IsGunner(profile.Job);
        }

        /// <summary>
        /// 给房间里的枪手主角 <paramref name="hero"/> 造外观并先同步一次(穿上服务端的武器与时装,主角的外观换成穿好的那套)。<b>永不抛异常</b>:
        /// 不适用(<see cref="AppliesTo"/> 为假)返回 null;适用但中途出错返回"已失败"的对象(主角保持原来的基础外观,<see cref="Active"/> 为假,
        /// <see cref="Report"/> 是"全部跳过")。
        /// </summary>
        public static JobCombatLook TryCreate(DnfAssets assets, HeroProgress progress, JobCombatProfile profile, TownHero hero)
        {
            if (assets == null || hero == null || !AppliesTo(profile, progress))
            {
                return null;
            }
            AvatarOutfit fallback = hero.Outfit;
            JobCombatLook look;
            try
            {
                JobLook jobLook = JobLook.For(profile.Job);
                if (jobLook == null || fallback == null)
                {
                    look = new JobCombatLook(assets, progress, profile.Job, fallback, null);
                }
                else
                {
                    var rule = new DungeonLookRule(assets, fallback.Class, DungeonMotionSet.Read(assets, profile.ChrPath));
                    AvatarSession session = AvatarSession.ForJob(assets, progress, jobLook, () => fallback, rule);
                    look = new JobCombatLook(assets, progress, profile.Job, fallback, session.Ready ? session : null);
                }
            }
            catch (Exception)
            {
                look = new JobCombatLook(assets, progress, profile.Job, fallback, null);
            }
            look.Sync(hero);
            return look;
        }

        /// <summary>外观链还在起作用(没出过错)。为假时主角是 G-1 的基础外观、空手。</summary>
        public bool Active => !_failed;

        /// <summary>里面那条城镇的链(造不出来或已失败后仍可读,可能是 null);测试对照用。</summary>
        public AvatarSession Session => _session;

        /// <summary>
        /// 服务端外观有没有变:装备版本、时装清单版本、穿着的武器路径(只靠角色列表紧凑记录起步的武器不进装备栏,不动装备版本,所以单独比)有一个与上次同步时不同。
        /// 已失败的恒为假(不再重试)。只比几个数与一个引用,不分配。
        /// </summary>
        public bool IsStale()
        {
            return !_failed
                && (_progress.EquipVersion != _equipSeen
                    || _progress.OnlineAvatarVersion != _avatarSeen
                    || !ReferenceEquals(_progress.WornWeaponPath, _weaponSeen));
        }

        /// <summary>
        /// 让主角的外观与服务端的武器、时装一致(经城镇的那条链)。已经一致什么也不做;出错(任何异常)就把主角退回开始前的基础外观、记为已失败、不再重试,
        /// 异常不外传。返回这次有没有换主角的外观。
        /// </summary>
        public bool Sync(TownHero hero)
        {
            if (_failed || hero == null)
            {
                return false;
            }
            AvatarOutfit before = hero.Outfit;
            try
            {
                _session.Sync(hero);
                _equipSeen = _progress.EquipVersion;
                _avatarSeen = _progress.OnlineAvatarVersion;
                _weaponSeen = _progress.WornWeaponPath;
            }
            catch (Exception)
            {
                Fail(hero);
            }
            return !ReferenceEquals(before, hero.Outfit);
        }

        /// <summary>
        /// 对账结果(只有计数):服务端的武器去向、下发的时装件数、真穿上的件数、因副本里画不全(或城镇那一关就画不出)而跳过的件数。
        /// 已失败的:服务端给了武器记为跳过,时装全部记为跳过。
        /// </summary>
        public OnlineLookReport Report
        {
            get
            {
                if (_failed)
                {
                    return _failedReport;
                }
                return _session.LookReport ?? new OnlineLookReport(_job, OnlineWeaponLook.None, 0, 0);
            }
        }

        /// <summary>一行已脱敏的日志:<c>DNF_ONLINE stage=dungeon event=joblook job=… weapon=… avatars=… shown=… skipped=…</c>(只有职业号与计数)。</summary>
        public string LogLine => "DNF_ONLINE stage=dungeon event=joblook " + Report;

        /// <summary>
        /// 每件没画出来的服务端时装与武器各一行脱敏日志(S-4):<c>DNF_ONLINE stage=dungeon event=lookwhy part=&lt;0..9|weapon&gt; reason=&lt;词&gt;</c> 加按原因追加的字段
        /// (<see cref="OnlineTownLog.DungeonLookWhyLines"/>,格式同城镇的 <c>event=lookwhy</c>),按部位号升序、武器最后,至多 11 行。原因里除了城镇那一关的,还有副本动作覆盖规则不让穿的(<c>rule</c>)。
        /// 没有跳过的件、或外观链已失败(主角已退回基础外观,没有逐件原因,<see cref="LogLine"/> 里已经记了全部跳过)时是空表。宿主紧接着 <see cref="LogLine"/> 逐行写。
        /// </summary>
        public IReadOnlyList<string> WhyLogLines => _failed || _session == null ? NoLines : OnlineTownLog.DungeonLookWhyLines(_session.LookWhy);

        /// <summary>
        /// "克隆时装"的日志行(S-7,假设 H 待真服验证):容器自己没画出来的每个部位一行 <c>DNF_ONLINE stage=dungeon event=lookclone part=&lt;0..9&gt; clear=&lt;词&gt;</c>
        /// (<see cref="OnlineTownLog.DungeonLookCloneLines"/>,格式同城镇的 <c>event=lookclone</c>,只有枚举词与整数,不含号码),按部位号升序,至多 10 行。
        /// 被指向的那件在副本里还要过副本动作覆盖规则(<c>skipped why=rule</c> 就是这一关没过)。没有这样的部位、或外观链已失败(<see cref="WhyLogLines"/> 同理)时是空表。
        /// 宿主紧接着 <see cref="LogLine"/> 与 <see cref="WhyLogLines"/> 逐行写。
        /// </summary>
        public IReadOnlyList<string> CloneLogLines => _failed || _session == null ? NoLines : OnlineTownLog.DungeonLookCloneLines(_session.LookClone);

        /// <summary>
        /// 穿着装备的攻击与暴击加总,但外观件(服务端的武器若不在装备栏里、服务端的时装)按 0 算:外观只管画面,不进攻击面板
        /// (城镇的装扮件同样不算,见 <see cref="AvatarSession.WornStats(TownHero)"/>)。出错就按已失败处理、退回基础外观的算法(G-1 的老样子)。
        /// </summary>
        public EquipmentStats WornStats(DnfAssets assets, TownHero hero, HeroProgress progress)
        {
            if (!_failed)
            {
                try
                {
                    // 装备栏里没有武器、外观上的武器来自紧凑记录起步时,面板不能因此多出这把武器的数值。
                    // "装备栏武器格有没有东西"与占位的让位判定共用 JobCombatPanel.SlotWeaponWorn(外观链活动时占位也只看这一格,两边不能各说各话)
                    string lookWeapon = JobCombatPanel.SlotWeaponWorn(progress) ? null : HeroLook.WeaponPathOf(hero.Outfit);
                    return _session.WornStats(path => HeroLook.SameEquipPath(path, lookWeapon) ? default : EquipmentStats.Read(assets, path), hero);
                }
                catch (Exception)
                {
                    Fail(hero);
                }
            }
            return HeroPanel.WornEquipment(assets, hero, progress);
        }

        /// <summary>出错:主角退回开始前的基础外观,记为已失败。</summary>
        private void Fail(TownHero hero)
        {
            MarkFailed();
            if (hero != null)
            {
                hero.Outfit = _fallback;
            }
        }

        /// <summary>记为已失败、算好失败时的对账结果(服务端给了武器记跳过、时装全部记跳过)。不碰主角。</summary>
        private void MarkFailed()
        {
            _failed = true;
            _failedReport = new OnlineLookReport(_job, _progress.WornWeaponPath != null ? OnlineWeaponLook.Skipped : OnlineWeaponLook.None,
                _progress.OnlineAvatarItems.Count, 0);
        }
    }
}
