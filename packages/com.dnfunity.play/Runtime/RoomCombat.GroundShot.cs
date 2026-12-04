using System;
using System.Collections.Generic;
using Dnf.Game;
using Dnf.Render;

// 本项目自己的设计(M3a,神枪手线):联网枪手在副本里的"地面普攻 5 步链"与攻速属性 S 的会话一侧。
// 攻速 S(本文件第一部分):枪手档案的会话(开关开着)按"角色脚本底数 × (1.0 + 装备合计 + 附加物)"算出 S(AttackSpeedStat,float32 截断),
// S 变了、且不在出招时,把 TownHero.AttackAnimationRate 落实成 S / 1000(ApplyHeroStatRates 末尾的一行挂接);别的会话(剑魂、没开关、没有子弹数据)什么也不做,倍率与以前一字不差。
namespace Dnf.Play
{
    public sealed partial class RoomCombatSession
    {
        // ---- 攻速属性 S(M3a A)
        private bool _gunnerSpeedOn;
        private int _gunnerSpeedBase;
        private int _gunnerSpeed;                 // 缓存的 S(0 = 还没算)
        private int _gunnerEquipSeen = -1;
        private int _gunnerAppendageSeen = -1;
        private int _gunnerSpeedApplied = AttackSpeedStat.DefaultBase;     // 已经落实到主角倍率上的 S(新造的主角倍率是 1.0 = 底数缺省 1000)

        /// <summary>
        /// 这个会话里主角的攻速属性 S(千分;1000 = 1.0 倍)。只有联网枪手(档案是枪手、装了子弹数据)的会话在用,别的会话是 0(主角的攻击动画倍率不归它管)。
        /// 装备栏(<see cref="HeroProgress.EquipVersion"/>)或属性附加物表(<see cref="Dnf.Game.Act.StatAppendageSet.Version"/>)变了才重算。
        /// </summary>
        public int HeroAttackSpeed => _gunnerSpeedOn ? GunnerSpeedNow() : 0;

        /// <summary>装上子弹数据时(<see cref="UseHeroShots"/>)读角色脚本的底数 I:读不出就用重置缺省 1000。</summary>
        private void UseGunnerAttackSpeed(GameData data)
        {
            CharacterDef chr = data.GetCharacter(_profile.Job);
            int b = chr == null ? 0 : chr.AttackSpeedBase;
            _gunnerSpeedBase = b > 0 ? b : AttackSpeedStat.DefaultBase;
            _gunnerSpeed = 0;
            _gunnerSpeedOn = true;
        }

        private int GunnerSpeedNow()
        {
            int equipVersion = Progress == null ? 0 : Progress.EquipVersion;
            int appendageVersion = _heroStatAppendages.Version;
            if (_gunnerSpeed == 0 || equipVersion != _gunnerEquipSeen || appendageVersion != _gunnerAppendageSeen)
            {
                double equipPermille = Progress == null ? 0.0 : Progress.WornStats[EquipStat.AttackSpeed];
                _gunnerSpeed = AttackSpeedStat.Compute(_gunnerSpeedBase, equipPermille, _heroStatAppendages.Items);
                _gunnerEquipSeen = equipVersion;
                _gunnerAppendageSeen = appendageVersion;
            }
            return _gunnerSpeed;
        }

        /// <summary>
        /// <see cref="ApplyHeroStatRates"/> 的最后一步:枪手的攻击动画倍率取 S / 1000(装备与附加物都在 S 里相加,折一次;旧的"附加物倍率相乘"对枪手整段不走,见那里的 <c>!_gunnerSpeedOn</c>)。
        /// 只在 S 变了(穿脱、附加物挂上与到期)时换成新值,没变就不碰主角的倍率;出招中也不换,等出招结束的下一小步再换(动画进行到一半换倍率会让帧号跳变)。
        /// </summary>
        private void ApplyGunnerAttackSpeed(TownHero hero)
        {
            if (!_gunnerSpeedOn || hero.IsAttacking)
            {
                return;
            }
            int s = GunnerSpeedNow();
            if (s == _gunnerSpeedApplied)
            {
                return;
            }
            _gunnerSpeedApplied = s;
            hero.AttackAnimationRate = AttackSpeedStat.SpeedRate(s);
        }
    }
}
