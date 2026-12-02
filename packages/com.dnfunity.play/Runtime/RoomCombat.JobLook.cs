using System;
using System.Collections.Generic;
using Dnf.Game;
using Dnf.Render;

// 本项目自己的设计(G-1b,神枪手线):联网枪手进副本也穿服务端下发的武器与时装。外观链在 JobCombatLook.cs(城镇那条链加副本动作覆盖规则),
// 这里只放战斗会话这一侧要做的几件事:收下外观链、装备或服务端外观变了时换外观、按新武器重取跟武器走的常量、按"外观件算 0"重算攻击面板。
// 整个文件的东西只在会话带着外观链(联网枪手)时才有作用;没有外观链(没开关、鬼剑士、离线)时 _look 是 null,全部是空操作,会话与以前一字不差。
namespace Dnf.Play
{
    public sealed partial class RoomCombatSession
    {
        private JobCombatLook _look;

        /// <summary>
        /// 装上副本里的服务端外观(<see cref="Create"/> 在造好会话后调用,外观已经同步过一次、主角已经穿上):之后装备或服务端外观变了(<see cref="SyncProgress"/>),
        /// 由它重新同步。外观链为 null 什么也不做。
        /// </summary>
        internal void UseJobLook(JobCombatLook look)
        {
            if (look == null)
            {
                return;
            }
            _look = look;
        }

        /// <summary>主角是不是穿着服务端外观(有外观链、没出过错)。为假时主角是 G-1 的基础外观、空手。</summary>
        public bool JobLookActive => _look != null && _look.Active;

        /// <summary>服务端外观的对账结果(只有计数);没有外观链(没开关、鬼剑士、离线)时是 null。</summary>
        public OnlineLookReport? JobLookReport => _look?.Report;

        /// <summary>
        /// 服务端外观的一行脱敏日志(<c>DNF_ONLINE stage=dungeon event=joblook job=… weapon=… avatars=… shown=… skipped=…</c>);没有外观链时是 null。
        /// 宿主在联网副本"起始房间"造好时写一次(每次进副本一行)。
        /// </summary>
        public string JobLookLogLine => _look?.LogLine;

        /// <summary>
        /// 服务端外观里每件没画出来的时装与武器的"为什么"日志行(S-4,<c>DNF_ONLINE stage=dungeon event=lookwhy …</c>,只有部位与原因的枚举词与整数,见 <see cref="JobCombatLook.WhyLogLines"/>);
        /// 没有外观链(没开关、鬼剑士、离线)、外观链已失败、或没有跳过时是空表(不是 null)。宿主紧接着 <see cref="JobLookLogLine"/> 逐行写。
        /// </summary>
        public IReadOnlyList<string> JobLookWhyLogLines => _look != null ? _look.WhyLogLines : NoJobLookWhyLines;

        private static readonly IReadOnlyList<string> NoJobLookWhyLines = Array.AsReadOnly(new string[0]);

        /// <summary>
        /// 服务端外观里"克隆时装"的日志行(S-7,<c>DNF_ONLINE stage=dungeon event=lookclone …</c>,只有部位与号码解析结果的枚举词,见 <see cref="JobCombatLook.CloneLogLines"/>):
        /// 容器自己没画出来的每个部位一行。没有外观链(没开关、鬼剑士、离线)、外观链已失败、或没有这样的部位时是空表(不是 null)。宿主紧接着 <see cref="JobLookWhyLogLines"/> 逐行写。
        /// </summary>
        public IReadOnlyList<string> JobLookCloneLogLines => _look != null ? _look.CloneLogLines : NoJobLookCloneLines;

        private static readonly IReadOnlyList<string> NoJobLookCloneLines = Array.AsReadOnly(new string[0]);

        /// <summary>
        /// 装备或服务端外观变了:让外观链重新同步(主角换上新的武器与时装),按新武器重取跟武器走的常量,攻击面板的装备加成按"外观件算 0"重算,
        /// 再按 G-1c 的规则补占位(装备栏武器格空的枪手;这条支路绕开了老路里补占位的那一行,所以要自己补)。
        /// 返回 true 表示外观链接管了这次换装(外观链还在起作用,调用方不要再走老路);返回 false 表示没有外观链、或它在这一次出了错(主角已退回基础外观),
        /// 调用方照老路办——老路按基础外观重取常量与面板,正是 G-1 的老样子。
        /// </summary>
        private bool ApplyJobLookEquipment(HeroProgress progress)
        {
            if (_look == null || !_look.Active)
            {
                return false;
            }
            TownHero hero = _room.Hero;
            _look.Sync(hero);
            bool hasPanel = _heroPanel != null;
            EquipmentStats worn = default;
            if (hasPanel)
            {
                worn = _look.WornStats(_assets, hero, progress);
            }
            if (!_look.Active)
            {
                return false;
            }
            DeriveWeaponConstants(hero);
            if (hasPanel)
            {
                // 这一支不经过老路 ApplyEquipment 里 G-1c 的那一行,占位要在这里自己补(没武器的枪手 = 装备栏武器格空);
                // 外观链活动,"穿着武器"只看装备栏的武器格(与 Create 一致):外观上的枪来自紧凑记录时数值按 0 算,不能挡掉占位。
                // 上面两次取 Active 之后外观链仍在起作用才走到这里;出了错返回 false,由老路照 G-1c 的规则补
                worn = JobCombatPanel.WithPlaceholder(worn, _assets, _profile, hero, progress, outfitWeaponCounts: false);
                _heroPanel = new HeroPanel(_heroPanel.Level, _heroPanel.PhysicalAttack, _heroPanel.MagicalAttack, worn);
                _attacker = _heroPanel.ToAttacker();
            }
            return true;
        }

        /// <summary>
        /// 主角手上的武器换了,重取跟武器走的常量:命中停顿、命中延迟倍率、挥砍与命中声音(与老路 <see cref="ApplyEquipment"/> 里同一段;读不到 [weapon hit info] 或 [weapon wav]
        /// 就是 0、-1、静音,即 G-1 空手时的值)。武器没换(外观里武器路径与上次取常量时相同)什么也不做。
        /// </summary>
        private void DeriveWeaponConstants(TownHero hero)
        {
            string have = HeroLook.WeaponPathOf(hero.Outfit);
            if (HeroLook.SameEquipPath(have, _derivedWeapon))
            {
                return;
            }
            _derivedWeapon = have;
            CharacterDef chr = Character;
            if (chr == null)
            {
                return;
            }
            bool has = TryWeaponHit(chr, hero, out WeaponHitInfo weapon);
            WeaponStunMs = has ? weapon.StunMs : 0;
            WeaponDelayRate = has ? weapon.DelayRate : -1f;
            TryWeaponSound(chr, hero, out WeaponSound sound);
            _weaponSound = sound;
        }
    }
}
