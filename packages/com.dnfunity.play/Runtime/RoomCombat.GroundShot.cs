using System;
using System.Collections.Generic;
using Dnf.Game;
using Dnf.Render;

// 本项目自己的设计(M3a,神枪手线):联网枪手在副本里的"地面普攻 5 步链"与攻速属性 S 的会话一侧。
// 攻速 S(本文件第一部分):枪手档案的会话(开关开着)按"角色脚本底数 × (1.0 + 装备合计 + 附加物)"算出 S(AttackSpeedStat,float32 截断),
// S 变了、且不在出招时,把 TownHero.AttackAnimationRate 落实成 S / 1000(ApplyHeroStatRates 末尾的一行挂接);别的会话(剑魂、没开关、没有子弹数据)什么也不做,倍率与以前一字不差。
// 地面开枪链(本文件第二部分,规则见 TownHero.GroundShot.cs 与台账 E-517 第 (3)(4)(5) 条):站立或行走时按攻击键,主角问会话要不要走 5 步链(门控 PlanGroundShot:
// 子弹数据装了、枪手档案、穿着资料表里有行的枪、上射与下射两份 .ptl 都读得出子弹配方、行里五个整数读得出方案;缺一个就返回 null,主角仍打近战普攻,一字不变);
// 主角每"放行"一次(GroundShotReleases 加一)会话就开一枪:出生点 = 主角位置 + 性别 × 姿势的枪口偏移(终结弹再加一份,GunnerGroundShot.MuzzleOffset),
// 子弹配方取行里上射或下射的 .ptl(速度、俯仰角、寿命、落地方式都来自它),一次放行一颗子弹;连发放枪声 A、终结弹放枪声 B(行里的两条标签);
// 自动瞄准(M3b-2b 接线,RoomCombat.GunnerAim.cs):IGroundShotAim 两个小口子——进连发/终结弹步时"选并存"(姿势 + 偏航与俯仰两个整数修正)、开火后回调;
// 放行时主角把存值记进放行快照,FireGroundShots 只读快照里的整数(不在开火时重算)。缺省是"全无目标"(DefaultGroundShotAim:缺省姿势规则、修正 0);
// 枪口火光与枪种附加特效在 RoomCombat.MuzzleFlash.cs(M3b-1)。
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

        // ---- 地面开枪链(M3a B、C、E)
        private long _groundReleasesSeen;               // 已经处理过的放行次数(与 TownHero.GroundShotReleases 比较)
        private GunInfoRow _groundRow;                  // 这一轮链的枪行与上/下射子弹配方(PlanGroundShot 摆下,放行时用)
        private HeroProjectileTemplate _groundUp;
        private HeroProjectileTemplate _groundDown;
        private IGroundShotAim _groundAim = DefaultGroundShotAim.Instance;

        /// <summary>
        /// 地面开枪链的瞄准与开火后回调(换件口;枪手档案 + 装了子弹数据的会话缺省装配自动瞄准 <see cref="GunnerAimController"/>,见 <see cref="UseHeroShots"/>;
        /// 没装过的会话是 <see cref="DefaultGroundShotAim"/>:姿势按方向键选、两个修正都是 0、开火后什么也不做)。设成 null 回到 <see cref="DefaultGroundShotAim"/>。
        /// </summary>
        public IGroundShotAim GroundShotAim
        {
            get { return _groundAim; }
            set { _groundAim = value ?? DefaultGroundShotAim.Instance; }
        }

        /// <summary>
        /// 装上子弹数据时(<see cref="UseHeroShots"/>,只对枪手档案)把地面链的三个委托挂到主角上:方案、攻击键按着吗、上/下姿势;
        /// 再挂两个神枪手线 M5a 的口子:链里"无条件取消"的闸门(<see cref="TownHero.ShotCancelGate"/>:技能槽登记的取消类是无条件取消才放行)、
        /// 技能簿的开枪方案探针(<see cref="HeroSkills.ShotPlanProbe"/>:无副作用,算技能的挥击速度与收枪速度千分)。别的会话(剑魂等非枪手档案、没有游戏数据)不走这里,两个口子都是空的。
        /// </summary>
        private void UseGroundShot(TownHero hero)
        {
            _groundReleasesSeen = hero.GroundShotReleases;
            hero.GroundShotPlanSource = PlanGroundShot;
            hero.GroundShotAttackHeld = AttackKeyHeld;
            hero.GroundShotStanceSource = ChooseGroundStance;
            hero.ShotCancelGate = ShotCancelAllows;
            Skills.ShotPlanProbe = ProbeShotPlan;
        }

        /// <summary>开枪链里按了技能 <paramref name="skillId"/>:这个技能槽登记的取消类放不放行(见 <see cref="GunnerShotCancel.Allows"/>);不在技能簿里就不放行。</summary>
        private bool ShotCancelAllows(int skillId)
        {
            HeroSkillSlot slot = Skills.SlotOfSkill(skillId);
            return GunnerShotCancel.Allows(slot == null ? GunnerShotCancelClass.None : slot.ShotCancel);
        }

        /// <summary>
        /// 此刻的开枪方案(无副作用的探针,给技能簿算挥击速度与收枪速度千分):条件与 <see cref="PlanGroundShot"/> 的方案那一步一致
        /// (装了子弹数据、枪手档案、穿着资料表里有行的枪、行里五个整数读得出方案),但不碰链的姿势记录(<c>_groundRow</c> 等)、也不要求上/下射 .ptl 读得出。没有方案返回 null。
        /// </summary>
        private GroundShotPlan ProbeShotPlan(TownHero hero)
        {
            if (_shotData == null || _profile == null || !JobCombatProfile.IsGunner(_profile.Job))
            {
                return null;
            }
            GunInfoRow row = GunRowOf(_shotData.GunInfo, hero);
            return row == null ? null : GunnerGroundShot.PlanFor(row, _profile.Job == JobCombatProfile.FemaleGunnerJob, GunnerSpeedNow(), _shotData.GunnerRates);
        }

        private GroundStanceChoice ChooseGroundStance(TownHero hero, int dirX, int dirY, bool finisher)
        {
            return _groundAim.ChooseStance(hero, dirX, dirY, finisher);
        }

        /// <summary>
        /// 一轮普攻起手时主角来问:要不要走地面开枪链(门控 B0)。条件缺一个就返回 null(主角打近战普攻,与没有这个功能时一字不差):
        /// 子弹数据没装、不是枪手档案(<see cref="JobCombatProfile.IsGunner"/>)、没穿武器、武器的 [sub type] 在资料表里没有行、上射或下射的 .ptl 读不出子弹配方、
        /// 行里的整数读不出方案(<see cref="GunnerGroundShot.PlanFor"/>)。主角一侧还要五个动作(挥击 1、2 与 [etc motion] 的 0 到 4)都读得到,否则它根本不来问。
        /// 方案按攻速属性 S(<see cref="HeroAttackSpeed"/>)算;一轮链里 S 不再变(与 G-2b 的空中方案同口径)。
        /// </summary>
        private GroundShotPlan PlanGroundShot(TownHero hero)
        {
            _groundRow = null;
            _groundUp = null;
            _groundDown = null;
            if (_shotData == null || _profile == null || !JobCombatProfile.IsGunner(_profile.Job))
            {
                return null;
            }
            GunInfoRow row = GunRowOf(_shotData.GunInfo, hero);
            if (row == null)
            {
                return null;
            }
            HeroProjectileTemplate up = GroundTemplateAt(row.UpParticle);
            HeroProjectileTemplate down = GroundTemplateAt(row.DownParticle);
            if (up == null || down == null)
            {
                return null;
            }
            GroundShotPlan plan = GunnerGroundShot.PlanFor(row, _profile.Job == JobCombatProfile.FemaleGunnerJob, GunnerSpeedNow(), _shotData.GunnerRates);
            if (plan == null)
            {
                return null;
            }
            _groundRow = row;
            _groundUp = up;
            _groundDown = down;
            return plan;
        }

        /// <summary>
        /// 上射或下射 .ptl 的子弹配方(与跳射共用 <c>_shotTemplates</c> 缓存,按路径;读不出也缓存成 null)。路径为空(行里这一格是空串)返回 null。
        /// 子弹的攻击信息读不到时的后备沿用空中攻击自己的(与 G-2b 同口径,占位)。
        /// </summary>
        private HeroProjectileTemplate GroundTemplateAt(string path)
        {
            if (string.IsNullOrEmpty(path))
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
        /// 主角每"放行"一次(<see cref="TownHero.GroundShotReleases"/> 加一)就开一枪(<see cref="StepHeroShots"/> 每步开头调用):子弹出生在主角此刻的位置加上性别 × 姿势的枪口偏移
        /// (终结弹再加一份,<see cref="GunnerGroundShot.MuzzleOffset"/>),面朝主角面朝的方向,配方取这一发姿势的上射或下射 .ptl,
        /// 发射角加上放行快照里的两个整数修正(<see cref="GroundShotRelease.YawCorrection"/>、<see cref="GroundShotRelease.PitchCorrection"/>:进这一发的射击步时选下来的存值,开火不重算);
        /// 一次放行一颗子弹;连发放枪声 A、终结弹放枪声 B(行里的两条标签),另放枪口火光与枪种附加特效(<see cref="AddGroundMuzzleEffects"/>)。子弹已满时这一枪不开(也不放声音、不放火光、不回调、不扣弹药);
        /// 放进场的每一颗扣一发技能效果持有物的弹药,并把出身记在子弹上(M4W,<see cref="StampShotOrigin"/>)。
        /// </summary>
        private void FireGroundShots()
        {
            TownHero hero = _room.Hero;
            long total = hero.GroundShotReleases;
            if (total == _groundReleasesSeen)
            {
                return;
            }
            _groundReleasesSeen = total;
            if (_groundRow == null || _groundUp == null || _groundDown == null || _profile == null)
            {
                return;
            }
            // 放行快照:姿势与两个整数修正都是主角选姿势那一刻存下、放行时记下的值;这里一律读快照,不回头问自动瞄准(原版:开火读存值,E-539 (5))
            GroundShotRelease release = new GroundShotRelease(hero.GroundShotReleaseStep, hero.GroundShotReleaseStance, hero.GroundShotReleaseNumber, _groundRow.SubType,
                hero.GroundShotReleaseYaw, hero.GroundShotReleasePitch, hero.GroundShotReleaseSpecialSkillId);
            bool down = release.Stance == GroundStance.Down;
            GunnerGroundShot.MuzzleOffset(_profile.Job == JobCombatProfile.FemaleGunnerJob, down, release.IsFinisher, hero.FacingLeft, out double dx, out double dy, out double dz);
            HeroProjectileTemplate template = down ? _groundDown : _groundUp;
            ScatterOffset scatter = HeroShotRoom ? DrawScatter(template) : default;    // M3b-1:一颗子弹抽一次;放不下(子弹已满)就不开枪、也不抽
            // 发射角 = .ptl 基准角 + 放行快照里的修正 + 散布(HeroProjectile.ComposeAngles 唯一的合成处;偏航加 a0、俯仰加 a1,修正整数度不再夹)
            var shot = new HeroProjectile(template, _groundRow.SubType, hero.X + dx, hero.Y + dy, hero.Z + dz, hero.FacingLeft, release.PitchCorrection, ground: true,
                yawCorrectionDegrees: release.YawCorrection, scatter: scatter);
            if (AddHeroShot(shot))
            {
                ApplySpecialShotDamage(shot, release, template);     // M5c-1:单发特殊射击放出的那一发换技能伤害(其余放行不动)
                StampShotOrigin(shot, false, _groundRow.SubType);   // M4W:扣一发持有物弹药、记下这颗子弹的出身(RoomCombat.Gunner.cs);不抽随机数、不碰声音与回调
                AddGroundMuzzleEffects(hero, release);       // M3b-1:枪口火光与枪种附加特效(RoomCombat.MuzzleFlash.cs)
                _sounds.Add(release.IsFinisher ? _groundRow.FireSoundB : _groundRow.FireSoundA, SoundCueKind.Effect);
                _groundAim.AfterFire(hero, release, shot);
            }
        }

        /// <summary>
        /// 单发特殊射击(M5c-1)放出的那一发换技能伤害:放行快照里的技能号(<see cref="GroundShotRelease.SpecialSkillId"/>)不为 0、技能簿里有那一槽、槽有射击规格而且规格有伤害列时,
        /// 子弹的攻击信息 = 模板的攻击信息只换伤害数(<see cref="HeroStrikeInfo.WithSkillDamage"/>,取槽上建槽时折好的 <see cref="HeroSkillSlot.ShotRatePercent"/> 与 <see cref="HeroSkillSlot.ShotFixed"/>)。
        /// 技能号为 0(普通链)、槽或规格找不到、规格没有伤害列时什么也不做,子弹沿用模板的攻击信息,与以前逐位一致。
        /// </summary>
        private void ApplySpecialShotDamage(HeroProjectile shot, GroundShotRelease release, HeroProjectileTemplate template)
        {
            if (release.SpecialSkillId == 0)
            {
                return;
            }
            HeroSkillSlot special = Skills?.SlotOfSkill(release.SpecialSkillId);
            if (special == null || special.Shot == null || !special.Shot.HasDamage)
            {
                return;
            }
            shot.StrikeOverride = template.Strike.WithSkillDamage(special.ShotRatePercent, special.ShotFixed);
        }

        // ---- 圆形散布的随机源(M3b-1 A)
        private uint _scatterSeed;
        private Func<int, int> _scatterRandom;
        private Func<int, int> _scatterDefault;

        /// <summary>
        /// 圆形散布的随机源(M3b-1):<c>rand(n)</c> 返回 [0, n) 的整数。缺省 null = 会话自己的一路(客户端同款线性同余 <see cref="ClientRandom"/>,种子由会话种子派生,与别的随机数分开,
        /// 所以散布不扰动怪物、伤害与掉落的随机序列);测试与核对工具注入固定序列。.ptl 没有圆形项的枪(<see cref="HeroProjectileTemplate.Scatters"/> 为假)一次也不抽。
        /// </summary>
        public Func<int, int> ScatterRandom
        {
            get { return _scatterRandom; }
            set { _scatterRandom = value; }
        }

        private int NextScatterRandom(int bound)
        {
            int r = ClientRandom.Next(ref _scatterSeed);
            return bound > 0 ? r % bound : 0;
        }

        /// <summary>这一颗子弹的圆形散布:配方没有圆形项(<see cref="HeroProjectileTemplate.Scatters"/> 为假)是 <c>default</c>,不抽随机数;否则按 <see cref="GunnerScatter.Sample"/> 抽一次。</summary>
        private ScatterOffset DrawScatter(HeroProjectileTemplate template)
        {
            if (template == null || !template.Scatters)
            {
                return default;
            }
            if (_scatterDefault == null)
            {
                _scatterDefault = NextScatterRandom;
            }
            return GunnerScatter.Sample(template.ScatterDiameterDegrees, _scatterRandom ?? _scatterDefault);
        }
    }
}
