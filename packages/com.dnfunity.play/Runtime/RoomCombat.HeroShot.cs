using System;
using System.Collections.Generic;
using System.Globalization;
using Dnf.Data;
using Dnf.Game;
using Dnf.Render;

// 本项目自己的设计(G-2,神枪手线第 2 件):联网枪手在副本里"跳跃射击"(最小子弹)的会话一侧。
// 空中按攻击键(空中攻击的新一击开始)时,按穿着的武器的 [sub type] 在枪手资料表(GunInfoTable,etc/gunnerdefaultguninfo.etc)里取这把枪的行,
// 用行里"跳跃"那条粒子脚本(.ptl)配出一颗子弹(HeroProjectile):速度、俯仰角、寿命都来自它;飞行、寿命、落地与命中后消失走 HeroProjectile 现成的逻辑;
// 打中怪物走和普攻同一条结算(Strike:伤害数字、受击、命中声、击杀与掉落),打中可破坏物件走 StrikeBreakable;开枪放一声枪声;每颗子弹消失时记一行脱敏日志。
// 整个文件只在"联网枪手的会话(职业档案是枪手)+ 穿着资料表里有行的枪 + 空中攻击"时才有作用:没开关、鬼剑士、离线、没武器、没行、没资料表、读不出子弹配方时,
// 发射是空操作、子弹表恒为空,每一步的开销是几个空循环,会话与以前一字不差。
// 不做(调研报告 S-10 的 M1b 以后):地面上下射击、换弹与弹药、技能、爆头、散布、精确枪口、枪手的真实成长。每个手感参数各自标"占位"。
namespace Dnf.Play
{
    public sealed partial class RoomCombatSession
    {
        /// <summary>主角的子弹同时最多的颗数:保险值(占位;一次跳跃只开一枪,正常到不了)。</summary>
        public const int MaxHeroShots = 16;

        /// <summary>
        /// 枪口离主角脚下的水平距离(像素,朝主角面朝的方向):占位——没有读出原版的枪口位置,取一个大致落在枪前面的距离(精确枪口是 S-10 的 M1b 以后)。
        /// </summary>
        public const double MuzzleForward = 40.0;

        /// <summary>枪口高度占"脚下到头顶"的比例:占位——没有读出原版枪口的高度,取一个大致在胸口的位置;头顶是主角当前帧受击框的最高点。</summary>
        public const double MuzzleHeightRatio = 0.6;

        /// <summary>主角这一帧没有受击框、量不出头顶时,头顶按脚下多高算(像素,占位)。</summary>
        public const int MuzzleFallbackHeadHeight = 100;

        /// <summary>开枪日志没人取走时最多留几行,满了丢最旧的(保险值)。</summary>
        public const int MaxGunShotLogLines = 64;

        private readonly List<HeroProjectile> _heroShots = new List<HeroProjectile>();
        private readonly Dictionary<string, HeroProjectileTemplate> _shotTemplates = new Dictionary<string, HeroProjectileTemplate>(StringComparer.Ordinal);
        private readonly List<string> _gunShotLog = new List<string>();
        private GameData _shotData;

        /// <summary>主角打出来、还在飞的子弹(G-2)。</summary>
        public IReadOnlyList<HeroProjectile> HeroShots => _heroShots;

        /// <summary>从开始玩起主角一共开过多少枪(含已经消失的)。</summary>
        public int HeroShotsFired { get; private set; }

        /// <summary>其中打中了怪物或物件的颗数(一颗子弹只打一次,打中就消失)。</summary>
        public int HeroShotHits { get; private set; }

        /// <summary>
        /// 装上子弹要用的数据(<see cref="Create"/> 在造好会话后调用):枪手资料表与每把枪的子弹配方都从它读。没有它(缺省、测试里直接 new 出来的会话)就不射击。
        /// </summary>
        internal void UseHeroShots(GameData data)
        {
            _shotData = data;
        }

        /// <summary>
        /// 空中攻击的新一击开始时试着开一枪(<see cref="EmitHeroCues"/> 在挥击开始的那一步调用,一次跳跃只有一击,所以一次跳跃至多一枪)。条件缺一个就什么也不做:
        /// 子弹数据没装、不是联网枪手的会话(职业档案不是枪手)、这一击不是空中攻击、没穿武器、武器的 [sub type] 在资料表里没有行、这把枪读不出子弹配方、子弹已满。
        /// 开枪的时刻、位置都是占位:挥击开始那一步就开(没有等到某一帧),枪口见 <see cref="MuzzleOf"/>。
        /// </summary>
        private void TryFireJumpShot(TownHero hero)
        {
            if (_shotData == null || _profile == null || !JobCombatProfile.IsGunner(_profile.Job) || hero.AttackKind != HeroAttackKind.Jump)
            {
                return;
            }
            GunInfoRow row = GunRowOf(_shotData.GunInfo, hero);
            HeroProjectileTemplate template = row == null ? null : ShotTemplateOf(row);
            if (template == null)
            {
                return;
            }
            MuzzleOf(hero, out double x, out double y, out double z);
            if (AddHeroShot(new HeroProjectile(template, row.SubType, x, y, z, hero.FacingLeft)))
            {
                _sounds.Add(row.FireSoundA, SoundCueKind.Effect);      // 枪声取行里的第一条(占位:第二条与命中声标签读下来了、这一版不用)
            }
        }

        /// <summary>
        /// 主角手里这把枪在资料表里的行:穿着的武器(<c>[equipment type]</c> 为 <c>[weapon]</c> 的那件)的 <c>[sub type]</c> 就是枪的种类(与 .chr 的 [weapon wav] 查法一致),
        /// 表里有这个种类的行才算。没穿武器、穿的不是武器、没有外观、表里没有行都返回 null。
        /// </summary>
        internal static GunInfoRow GunRowOf(GunInfoTable table, TownHero hero)
        {
            if (table == null || hero?.Outfit == null)
            {
                return null;
            }
            foreach (AvatarItem item in hero.Outfit.Items)
            {
                if (string.Equals(item.EquipmentType, "[weapon]", StringComparison.OrdinalIgnoreCase))
                {
                    GunInfoRow row = table.Row(item.SubType);
                    if (row != null)
                    {
                        return row;
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// 枪口的世界位置(占位):x 是主角的 x 朝面朝的方向挪 <see cref="MuzzleForward"/>,y 同主角,
        /// z 是离地高度加上 <see cref="MuzzleHeightRatio"/> 乘"脚下到头顶"(头顶取主角当前帧受击框的最高点,这一帧没有受击框时按脚下加 <see cref="MuzzleFallbackHeadHeight"/> 算)。
        /// </summary>
        internal static void MuzzleOf(TownHero hero, out double x, out double y, out double z)
        {
            double feet = Math.Round(hero.Z);
            int head = HeroHurtBoxes.HeadHeight(hero, (int)feet + MuzzleFallbackHeadHeight);
            x = hero.X + (hero.FacingLeft ? -MuzzleForward : MuzzleForward);
            y = hero.Y;
            z = hero.Z + MuzzleHeightRatio * (head - feet);
        }

        /// <summary>
        /// 一把枪的子弹配方(按它的跳射 .ptl 路径缓存,读不出也缓存成 null:这把枪这一局不再去读);行里没有跳射 .ptl 返回 null。
        /// 子弹的攻击信息读不到时的后备是空中攻击自己的(<see cref="JumpStrike"/>)。
        /// </summary>
        private HeroProjectileTemplate ShotTemplateOf(GunInfoRow row)
        {
            string path = row.JumpParticle;
            if (path == null)
            {
                return null;
            }
            if (!_shotTemplates.TryGetValue(path, out HeroProjectileTemplate template))
            {
                template = HeroProjectileTemplate.Load(_assets, _shotData, path, _jumpStrike);
                _shotTemplates[path] = template;
            }
            return template;
        }

        /// <summary>
        /// 把一颗子弹放进场(<see cref="TryFireJumpShot"/> 用;测试也用它直接放子弹来测命中结算与上限)。子弹已满(<see cref="MaxHeroShots"/>)或 null 时不放、返回 false;
        /// 放进去了才记一枪(<see cref="HeroShotsFired"/>)。
        /// </summary>
        internal bool AddHeroShot(HeroProjectile shot)
        {
            if (shot == null || _heroShots.Count >= MaxHeroShots)
            {
                return false;
            }
            _heroShots.Add(shot);
            HeroShotsFired++;
            return true;
        }

        /// <summary>
        /// 子弹各走一步(按墙钟,与主角的被动对象一样不受主角的命中停顿冻结)、判命中、收走已经消失的并记日志(<see cref="Step"/> 在主角的被动对象打完怪物之后调用)。
        /// 开枪那一步也走这一步(占位:子弹出生那一步就飞第一段,没有"出生后静止一步")。
        /// </summary>
        private void StepHeroShots(double deltaMs)
        {
            for (int i = 0; i < _heroShots.Count; i++)
            {
                _heroShots[i].Update(deltaMs);
            }
            ResolveHeroShotHits();
            for (int i = 0; i < _heroShots.Count;)
            {
                HeroProjectile shot = _heroShots[i];
                if (!shot.Finished)
                {
                    i++;
                    continue;
                }
                _heroShots.RemoveAt(i);
                LogGunShot(shot);
            }
        }

        /// <summary>
        /// 子弹打怪物与可破坏物件:子弹当前帧的攻击框与怪物的受击框(物件的受击框)相交就算打中,结算走同一条伤害路径
        /// (<see cref="Strike(TownHero, MonsterActor, Aabb, HeroStrikeInfo, bool, bool)"/>),击退方向取子弹的朝向,不定住主角(与被动对象一样);
        /// 一颗子弹只打一次:先按怪物表的顺序找第一个打得到的怪物(死了的、正在死的、脚本里设了打不到的,受击框是空的),没有再找没打碎的物件,打中就消失
        /// (占位:原版子弹的穿透与落地类型这一版不做,落地只认 [vanish])。
        /// </summary>
        private void ResolveHeroShotHits()
        {
            TownHero hero = _room.Hero;
            for (int n = 0; n < _heroShots.Count; n++)
            {
                HeroProjectile shot = _heroShots[n];
                List<Aabb> boxes = shot.AttackBoxes();
                bool struck = false;
                foreach (MonsterActor m in _monsters)
                {
                    if (TryHit(boxes, m.DamageBoxes(), out Aabb hit))
                    {
                        shot.Vanish(true);
                        HeroShotHits++;
                        Strike(hero, m, hit, shot.Strike, shot.FacingLeft, false);
                        struck = true;
                        break;
                    }
                }
                if (struck)
                {
                    continue;
                }
                for (int i = 0; i < _breakables.Count; i++)
                {
                    BreakableObject b = _breakables[i];
                    if (!b.Destroyed && TryHit(boxes, b.HurtBoxes, out _))
                    {
                        shot.Vanish(true);
                        HeroShotHits++;
                        StrikeBreakable(b, shot.Strike, false);
                        break;
                    }
                }
            }
        }

        /// <summary>子弹的精灵(<see cref="Build"/> 在主角的被动对象之后加);没有子弹时什么也不加。</summary>
        private void AddHeroShotSprites(List<SceneSprite> into, TownProjection projection)
        {
            for (int i = 0; i < _heroShots.Count; i++)
            {
                SceneSprite s = _heroShots[i].Sprite(_assets, projection);
                if (s != null)
                {
                    into.Add(s);
                }
            }
        }

        /// <summary>
        /// 一颗子弹的脱敏日志行:<c>DNF_ONLINE stage=dungeon event=gunshot job=&lt;职业号&gt; gun=&lt;枪的种类&gt; hit=&lt;0|1&gt;</c>,只有整数与枚举词
        /// (不含路径、编号、名字)。<paramref name="hit"/> 为真是打中了东西才消失的。
        /// </summary>
        public static string GunShotLogLine(int job, int gun, bool hit)
        {
            return "DNF_ONLINE stage=dungeon event=gunshot job=" + job.ToString(CultureInfo.InvariantCulture)
                + " gun=" + gun.ToString(CultureInfo.InvariantCulture) + " hit=" + (hit ? "1" : "0");
        }

        /// <summary>
        /// 一颗子弹消失了:记一行日志(<see cref="GunShotLogLine"/>),等宿主取走(<see cref="DrainGunShotLog"/>)。没有职业档案的会话不记(没有职业号可写);
        /// 没人取时只留最近的 <see cref="MaxGunShotLogLines"/> 行。
        /// </summary>
        private void LogGunShot(HeroProjectile shot)
        {
            if (_profile == null)
            {
                return;
            }
            if (_gunShotLog.Count >= MaxGunShotLogLines)
            {
                _gunShotLog.RemoveAt(0);
            }
            _gunShotLog.Add(GunShotLogLine(_profile.Job, shot.Gun, shot.Hit));
        }

        /// <summary>
        /// 把攒下的开枪日志行(<see cref="GunShotLogLine"/>,按子弹消失的先后)倒进 <paramref name="into"/> 并清空;没有就什么也不加。
        /// 宿主(联网副本)每隔一会儿取一次写进日志;这一版宿主还没接(见 G-2 的报告)。
        /// </summary>
        public void DrainGunShotLog(List<string> into)
        {
            if (into == null)
            {
                throw new ArgumentNullException(nameof(into));
            }
            into.AddRange(_gunShotLog);
            _gunShotLog.Clear();
        }
    }
}
