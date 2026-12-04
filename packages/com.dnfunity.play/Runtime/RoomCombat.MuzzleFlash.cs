using Dnf.Game;
using Dnf.Render;

// 本项目自己的设计(M3b-1,神枪手线):联网枪手开枪的枪口火光与枪种附加特效(火枪两个烟尘),会话一侧。路径与位置表全在 GunnerMuzzleFlash.cs(规则来源与标记也写在那里)。
// 每开出一发(AddHeroShot 成功)就在放行那一帧放一个火光:地面连发与终结弹各一个、跳射相位 1 与 2 各一个;挥击、换弹、起手、收枪不放(它们不走这里)。
// 火光放在"放行时主角位置 + 火光位置表的偏移(x 随朝向镜像)",创建时一次写入、不跟着主角走(所以不进 _followEffects);速率 = 放行那一刻主角动画的速率(TownHero.*ReleaseRate)。
// 子弹已满(MaxHeroShots)、这一枪没开出时也不放火光与附加特效(与枪声、散布同口径;【推】最小处理:没开枪就没有火光)。
// 火枪(种类 2)另放小烟与大烟两个动画,受 GunExtraEffects(图形选项闸门,缺省开)管;火光本身没有闸门。
// 全部静默降级:动画读不到、会话没有资源(没有特效宿主)、枪种不认识(0 到 4 以外)时少放对应的那个特效,不抛异常、不影响开枪;
// 应放而没放出的个数记在 MuzzleEffectsMissing(动画读不到或没有资源;枪种不认识是设计上的"没有火光",不算),放出的个数记在 MuzzleFlashesPlaced / MuzzleExtrasPlaced,给 gunner-check 与测试数。
namespace Dnf.Play
{
    public sealed partial class RoomCombatSession
    {
        private bool _gunExtraEffects = true;

        /// <summary>
        /// 枪种附加特效(火枪的小烟与大烟)的图形选项闸门,缺省开(原版是一个全局图形选项,选项名没读到,缺省取值【推】:新装机的缺省画质不会关掉它);关掉只少附加特效,火光本身不受影响。
        /// 会话的设置属性:宿主按自己的画质选项在会话创建后写入(没有选项界面的宿主不用管)。
        /// </summary>
        public bool GunExtraEffects
        {
            get { return _gunExtraEffects; }
            set { _gunExtraEffects = value; }
        }

        /// <summary>累计放出的枪口火光个数(每发一个;只给核对工具与测试看)。</summary>
        public long MuzzleFlashesPlaced { get; private set; }

        /// <summary>累计放出的枪种附加特效个数(火枪的小烟、大烟各算一个)。</summary>
        public long MuzzleExtrasPlaced { get; private set; }

        /// <summary>累计"应当放、因动画读不到(或会话没有资源)而没放出"的火光与附加特效个数。</summary>
        public long MuzzleEffectsMissing { get; private set; }

        /// <summary>地面放行一次(子弹开出之后):放这一发的火光,火枪再放两个烟尘。</summary>
        private void AddGroundMuzzleEffects(TownHero hero, GroundShotRelease release)
        {
            bool down = release.Stance == GroundStance.Down;
            if (!GunnerMuzzleFlash.GroundFlashOffset(_profile.Job == JobCombatProfile.FemaleGunnerJob, down, release.Gun, release.IsFinisher, hero.FacingLeft,
                    out double dx, out double dy, out double dz))
            {
                return;
            }
            AddMuzzleEffects(hero, down ? GunnerFlashPose.Down : GunnerFlashPose.Up, release.Gun, hero.X + dx, hero.Y + dy, hero.Z + dz, hero.GroundShotReleaseRate);
        }

        /// <summary>跳射放行一次(子弹开出之后):放这一发的火光,火枪再放两个烟尘。</summary>
        private void AddAirMuzzleEffects(TownHero hero, AirShotRelease release)
        {
            if (!GunnerMuzzleFlash.AirFlashOffset(_profile.Job == JobCombatProfile.FemaleGunnerJob, release.Gun, release.Hand == 1, hero.FacingLeft,
                    out double dx, out double dy, out double dz))
            {
                return;
            }
            AddMuzzleEffects(hero, GunnerFlashPose.Jump, release.Gun, hero.X + dx, hero.Y + dy, hero.Z + dz, hero.AirShotReleaseRate);
        }

        /// <summary>在火光基点 (x, y, z) 放火光(速率 <paramref name="rate"/>);火枪且闸门开着,再放小烟与大烟(基点加偏移,速率按原速 1.0【占位】:原版没读到烟尘的速率)。</summary>
        private void AddMuzzleEffects(TownHero hero, GunnerFlashPose pose, int gun, double x, double y, double z, double rate)
        {
            if (PlaceMuzzleEffect(GunnerMuzzleFlash.FlashPath(pose, gun), x, y, z, hero.FacingLeft, rate))
            {
                MuzzleFlashesPlaced++;
            }
            if (!_gunExtraEffects || !GunnerMuzzleFlash.HasSmoke(gun))
            {
                return;
            }
            AddSmoke(hero, pose, false, x, y, z);
            AddSmoke(hero, pose, true, x, y, z);
        }

        private void AddSmoke(TownHero hero, GunnerFlashPose pose, bool large, double x, double y, double z)
        {
            if (GunnerMuzzleFlash.SmokeOffset(pose, large, hero.FacingLeft, out double dx, out double dy, out double dz)
                && PlaceMuzzleEffect(GunnerMuzzleFlash.SmokePath(pose, large), x + dx, y + dy, z + dz, hero.FacingLeft, 1.0))
            {
                MuzzleExtrasPlaced++;
            }
        }

        /// <summary>放一个特效进 <c>_effects</c>(不进跟随表);读不到动画(或没有资源)记一次 <see cref="MuzzleEffectsMissing"/> 并返回 false。</summary>
        private bool PlaceMuzzleEffect(string path, double x, double y, double z, bool facingLeft, double rate)
        {
            AnimatedEffect effect = AnimatedEffect.Create(_assets, path, x, y, z, facingLeft);
            if (effect == null)
            {
                MuzzleEffectsMissing++;
                return false;
            }
            effect.Rate = rate;
            _effects.Add(effect);
            return true;
        }
    }
}
