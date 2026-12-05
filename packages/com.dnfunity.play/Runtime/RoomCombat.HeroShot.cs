using System;
using System.Collections.Generic;
using System.Globalization;
using Dnf.Data;
using Dnf.Game;
using Dnf.Render;

// 本项目自己的设计(G-2 起、G-2b 校准,神枪手线):联网枪手在副本里"跳跃射击"(最小子弹)的会话一侧。
// 空中按攻击键(空中攻击的新一击开始)时,主角(TownHero)问会话要不要走开枪序列:会话按穿着的武器的 [sub type] 在枪手资料表(GunInfoTable,etc/gunnerdefaultguninfo.etc)里取这把枪的行,
// 行里六个整数 + 性别 + 主角的攻速倍率算出一份节奏方案(GunnerJumpShot.PlanFor,G-2b:tA/tB、发数上限、起手与收枪速度、冲量),主角按它走"起手 → 准备 → 放行 → 再来一发 → 收枪"
// (TownHero.AirShot.cs,规则来自台账 E-517 第 (6) 条);每次"放行"会话在主角此刻的位置加上性别 × 相位的枪口偏移(GunnerJumpShot.MuzzleOffset,E-517 第 (5) 条)处,
// 用行里"跳跃"那条粒子脚本(.ptl)配出一颗子弹(HeroProjectile):速度、俯仰角、寿命都来自它;飞行、寿命、落地与命中后消失走 HeroProjectile 现成的逻辑;
// 打中怪物走和普攻同一条结算(Strike:伤害数字、受击、命中声、击杀与掉落),打中可破坏物件走 StrikeBreakable;每发放一声枪声 A;每颗子弹消失时记一行脱敏日志(宿主取走,见 TownDemo.GunShot.cs)。
// 整个文件只在"联网枪手的会话(职业档案是枪手)+ 穿着资料表里有行的枪 + 空中攻击"时才有作用:没开关、鬼剑士、离线、没武器、没行、没资料表、读不出子弹配方时,
// 方案是 null、主角不挂委托、子弹表恒为空,每一步的开销是几个空循环,会话与以前一字不差。
// 不做(调研报告 S-10 的 M1b 以后):地面上下射击、换弹与弹药、技能、爆头、散布、枪手的真实成长;命中后的消失、穿透、伤害、击退仍是 G-2 的占位(原版在服务端结算)。
namespace Dnf.Play
{
    public sealed partial class RoomCombatSession
    {
        /// <summary>主角的子弹同时最多的颗数:保险值(占位;一次跳跃最多 L 发、子弹寿命不到一秒,下一跳起跳之前它们大多已经消失,正常到不了)。</summary>
        public const int MaxHeroShots = 16;

        /// <summary>开枪日志没人取走时最多留几行,满了丢最旧的(保险值)。</summary>
        public const int MaxGunShotLogLines = 64;

        private readonly List<HeroProjectile> _heroShots = new List<HeroProjectile>();
        private readonly Dictionary<string, HeroProjectileTemplate> _shotTemplates = new Dictionary<string, HeroProjectileTemplate>(StringComparer.Ordinal);
        private readonly List<string> _gunShotLog = new List<string>();
        private GameData _shotData;
        private long _releasesSeen;                 // 已经处理过的放行次数(与 TownHero.AirShotReleases 比较)
        private GunInfoRow _airRow;                 // 这一击空中攻击的枪行与子弹配方(PlanAirShot 摆下,放行时用)
        private HeroProjectileTemplate _airTemplate;

        /// <summary>主角打出来、还在飞的子弹(G-2)。</summary>
        public IReadOnlyList<HeroProjectile> HeroShots => _heroShots;

        /// <summary>从开始玩起主角一共开过多少枪(含已经消失的)。</summary>
        public int HeroShotsFired { get; private set; }

        /// <summary>其中打中了怪物或物件的颗数(一颗子弹只打一次,打中就消失)。</summary>
        public int HeroShotHits { get; private set; }

        /// <summary>
        /// 装上子弹要用的数据(<see cref="Create"/> 在造好会话后调用):枪手资料表与每把枪的子弹配方都从它读。没有它(缺省、测试里直接 new 出来的会话)就不射击。
        /// 联网枪手的会话(职业档案是枪手)还把"问方案"与"攻击键按着吗"两个委托挂到主角上(<see cref="TownHero.AirShotPlanSource"/>、<see cref="TownHero.AirShotAttackHeld"/>);
        /// 别的会话什么也不挂,主角的空中攻击与以前一字不差。
        /// </summary>
        internal void UseHeroShots(GameData data)
        {
            _shotData = data;
            TownHero hero = _room.Hero;
            _releasesSeen = hero.AirShotReleases;
            if (data != null && _profile != null && JobCombatProfile.IsGunner(_profile.Job))
            {
                hero.AirShotPlanSource = PlanAirShot;
                hero.AirShotAttackHeld = AttackKeyHeld;
                UseGunnerAttackSpeed(data);          // M3a A:枪手的攻击动画倍率改取攻速属性 S / 1000(RoomCombat.GroundShot.cs)
                UseGroundShot(hero);                 // M3a B:地面开枪链的方案、攻击键、姿势三个委托(RoomCombat.GroundShot.cs)
                UseGunnerAim();                      // M3b-2b:缺省装配自动瞄准(地面链与跳射共用一个实现;RoomCombat.GunnerAim.cs);可被 GroundShotAim / AirShotAim 的 setter 换掉
            }
        }

        /// <summary>攻击键此刻是不是按着(电平;宿主每步把按键状态放进 <see cref="SkillsHeld"/>)。</summary>
        private bool AttackKeyHeld()
        {
            return (SkillsHeld & SkillKeys.Attack) != SkillKeys.None;
        }

        /// <summary>
        /// 空中攻击的新一击开始时主角来问:这一击要不要走开枪序列。条件缺一个就返回 null(普通的空中攻击,没有子弹):
        /// 子弹数据没装、不是联网枪手的会话(职业档案不是枪手)、没穿武器、武器的 [sub type] 在资料表里没有行、这把枪读不出子弹配方、行里的整数读不出方案(<see cref="GunnerJumpShot.PlanFor"/>)。
        /// 方案按主角此刻的攻速倍率算(序列里攻速倍率不会变:只有不在攻击时才改它);发数上限在枪表 [1] 之上再加"瞄准增益"这一枪种的那一列(<see cref="GunnerBuffRules.JumpShotCapBonus"/>,M4X)。
        /// </summary>
        private AirShotPlan PlanAirShot(TownHero hero)
        {
            _airRow = null;
            _airTemplate = null;
            if (_shotData == null || _profile == null || !JobCombatProfile.IsGunner(_profile.Job))
            {
                return null;
            }
            GunInfoRow row = GunRowOf(_shotData.GunInfo, hero);
            HeroProjectileTemplate template = row == null ? null : ShotTemplateOf(row);
            if (template == null)
            {
                return null;
            }
            AirShotPlan plan = GunnerJumpShot.PlanFor(row, _profile.Job == JobCombatProfile.FemaleGunnerJob, hero.AttackAnimationRate, _shotData.GunnerRates);
            if (plan == null)
            {
                return null;
            }
            // 神枪手线 M4X:"瞄准增益"(S21)生效时,这一轮跳跃射击的发数上限 = 枪表 [1] + 技能表里这把枪的枪种那一列(枪种是这行的 [sub type]);
            // 只在问方案这一刻算一次——序列里增益到期不会缩短、新放的也不会加长。没有增益、枪种没有那一列、列值不大于 0 时 plan 原样不动。
            plan = GunnerJumpShot.WithBonusShots(plan, GunnerBuffRules.JumpShotCapBonus(_buffs, row.SubType));
            _airRow = row;
            _airTemplate = template;
            return plan;
        }

        /// <summary>
        /// 主角每"放行"一次(<see cref="TownHero.AirShotReleases"/> 加一)就开一枪:子弹出生在主角此刻的位置加上性别 × 相位的枪口偏移(<see cref="GunnerJumpShot.MuzzleOffset"/>),
        /// 面朝主角面朝的方向,放枪声 A,另放枪口火光与枪种附加特效(<see cref="AddAirMuzzleEffects"/>)(<see cref="StepHeroShots"/> 每步开头调用;放行在主角更新里、同一步,所以这一步新子弹也飞第一段)。子弹已满时这一枪不开(也不放声音、不放火光、不扣弹药);
        /// 放进场的每一颗扣一发技能效果持有物的弹药,并把出身记在子弹上(M4W,<see cref="StampShotOrigin"/>)。
        /// </summary>
        private void FireReleasedShots()
        {
            TownHero hero = _room.Hero;
            long total = hero.AirShotReleases;
            if (total == _releasesSeen)
            {
                return;
            }
            _releasesSeen = total;
            if (_airRow == null || _airTemplate == null || _profile == null)
            {
                return;
            }
            GunnerJumpShot.MuzzleOffset(_profile.Job == JobCombatProfile.FemaleGunnerJob, hero.AirShotReleaseHand, hero.FacingLeft, out double dx, out double dy, out double dz);
            // 这一发的实际出生点(子弹的初始位置与自动瞄准的查询点是同一组数:跳射在放行时于出生点现算,M3b-2b)
            double spawnX = hero.X + dx;
            double spawnY = hero.Y + dy;
            double spawnZ = hero.Z + dz;
            var release = new AirShotRelease(hero.AirShotReleaseHand, hero.AirShotReleaseNumber, _airRow.SubType, spawnX, spawnY, spawnZ);
            double pitchCorrection = _airAim.PitchCorrectionDegrees(hero, release);
            double yawCorrection = _airAim.YawCorrectionDegrees(hero, release);
            ScatterOffset scatter = HeroShotRoom ? DrawScatter(_airTemplate) : default;    // M3b-1:一颗子弹抽一次;子弹已满就不开枪、也不抽
            // 发射角 = .ptl 基准角 + IAirShotAim 的修正(偏航加 a0、俯仰加 a1)+ 散布(HeroProjectile.ComposeAngles)
            var shot = new HeroProjectile(_airTemplate, _airRow.SubType, spawnX, spawnY, spawnZ, hero.FacingLeft, pitchCorrection, ground: false,
                yawCorrectionDegrees: yawCorrection, scatter: scatter);
            if (AddHeroShot(shot))
            {
                StampShotOrigin(shot, true, _airRow.SubType);              // M4W:扣一发持有物弹药、记下这颗子弹的出身(RoomCombat.Gunner.cs);不抽随机数、不碰声音与回调
                AddAirMuzzleEffects(hero, release);                        // M3b-1:枪口火光与枪种附加特效(RoomCombat.MuzzleFlash.cs)
                _sounds.Add(_airRow.FireSoundA, SoundCueKind.Effect);      // 枪声取行里的第一条(占位:第二条与命中声标签读下来了、这一版不用)
                _airAim.AfterFire(hero, release, shot);
            }
        }

        private IAirShotAim _airAim = DefaultAirShotAim.Instance;

        /// <summary>
        /// 空中开枪序列的瞄准与开火后回调(换件口,与 <see cref="GroundShotAim"/> 同构;枪手档案 + 装了子弹数据的会话缺省装配自动瞄准 <see cref="GunnerAimController"/>,见 <see cref="UseHeroShots"/>;
        /// 没装过的会话是 <see cref="DefaultAirShotAim"/>:发射角不修正、开火后什么也不做)。设成 null 回到 <see cref="DefaultAirShotAim"/>。
        /// </summary>
        public IAirShotAim AirShotAim
        {
            get { return _airAim; }
            set { _airAim = value ?? DefaultAirShotAim.Instance; }
        }

        /// <summary>还放得下一颗子弹(<see cref="MaxHeroShots"/> 没满);抽散布、创建火光之前先问,满了这一枪就不开(与 <see cref="AddHeroShot"/> 同一个判断)。</summary>
        private bool HeroShotRoom => _heroShots.Count < MaxHeroShots;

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
        /// 把一颗子弹放进场(<see cref="FireReleasedShots"/> 用;测试也用它直接放子弹来测命中结算与上限)。子弹已满(<see cref="MaxHeroShots"/>)或 null 时不放、返回 false;
        /// 放进去了才记一枪(<see cref="HeroShotsFired"/>)。
        /// </summary>
        internal bool AddHeroShot(HeroProjectile shot)
        {
            if (shot == null || !HeroShotRoom)
            {
                return false;
            }
            _heroShots.Add(shot);
            HeroShotsFired++;
            return true;
        }

        /// <summary>
        /// 子弹各走一步(按墙钟,与主角的被动对象一样不受主角的命中停顿冻结)、判命中、收走已经消失的并记日志(<see cref="Step"/> 在主角的被动对象打完怪物之后调用)。
        /// 开枪(放行)那一步也走这一步(占位:子弹出生那一步就飞第一段,没有"出生后静止一步")。
        /// </summary>
        private void StepHeroShots(double deltaMs)
        {
            FireReleasedShots();
            FireGroundShots();               // M3a C:地面开枪链的放行(RoomCombat.GroundShot.cs)
            PlayGunnerFixedSounds();         // M3b-1 C:枪械固定声(挥枪、抓枪、起手、收枪;RoomCombat.GunSound.cs)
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
        /// (<see cref="Strike(TownHero, MonsterActor, Aabb, HeroStrikeInfo, bool, bool, HeroShotOrigin)"/>,把子弹的出身 <see cref="HeroProjectile.Origin"/> 带进去),击退方向取子弹的朝向,不定住主角(与被动对象一样);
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
                        Strike(hero, m, hit, shot.Strike, shot.FacingLeft, false, shot.Origin);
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
        /// 一颗子弹的脱敏日志行:<c>DNF_ONLINE stage=dungeon event=gunshot job=&lt;职业号&gt; gun=&lt;枪的种类&gt; hit=&lt;0|1&gt; air=&lt;0|1&gt;</c>,只有整数与枚举词
        /// (不含路径、编号、名字)。<paramref name="hit"/> 为真是打中了东西才消失的;<paramref name="air"/> 为真是空中序列(G-2b)放的、为假是地面开枪链(M3a)放的
        /// (M3a 起行尾多了 <c>air</c> 字段,前面的字段与以前一字不差)。
        /// </summary>
        public static string GunShotLogLine(int job, int gun, bool hit, bool air)
        {
            return "DNF_ONLINE stage=dungeon event=gunshot job=" + job.ToString(CultureInfo.InvariantCulture)
                + " gun=" + gun.ToString(CultureInfo.InvariantCulture) + " hit=" + (hit ? "1" : "0") + " air=" + (air ? "1" : "0");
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
            _gunShotLog.Add(GunShotLogLine(_profile.Job, shot.Gun, shot.Hit, !shot.Ground));
        }

        /// <summary>
        /// 把攒下的开枪日志行(<see cref="GunShotLogLine"/>,按子弹消失的先后)倒进 <paramref name="into"/> 并清空;没有就什么也不加。
        /// 宿主(联网副本)每步取一次打进日志(G-2b 起 <c>TownDemo.GunShot.cs</c> 接上了)。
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
