using System.Collections.Generic;

// 本项目自己的设计(M3b-1,神枪手线):主角的"枪械固定声"事件——TownHero 的 partial,全部新逻辑放在这里,TownHero.cs 只留一行挂接(落地)。
// 原版(私有调研 N-2 Q9-d)在枪手的开枪状态里按固定时刻放四种声音:挥枪(地面链步 0 一进入就放;步 2 在主角动画帧号 ≥ 2 时放;每个步只放一次)、抓枪(进入终结弹步,
// 或链的全新进入,即计数器为 0)、起手(进入空中序列的相位 0)、收枪(空中序列走完或落地、回到跳跃)。
// 主角不认识枪、也不认识声音标签:这里只把"这一步该放哪一种固定声"记成枚举事件,攒在队列里等玩法层(RoomCombatSession)取走;
// 标签字符串(前缀、名字)与"枪的种类 → 标签"的映射整个项目只在玩法层的 GunnerFixedSounds 一个文件里。没挂玩法层(没人取)时队列有上限,满了丢最旧的。
// 站立态的帧事件枪声(原版状态 0 的两组)这一版不做。
namespace Dnf.Render
{
    /// <summary>枪械固定声的种类(主角只给枚举,标签在玩法层)。</summary>
    public enum GunnerFixedSound
    {
        /// <summary>挥枪:地面链步 0 进入时一次;步 2 在动画帧号 ≥ 2 时一次。</summary>
        Swing,

        /// <summary>抓枪:进入终结弹步,或链全新进入(计数器为 0)。</summary>
        Grab,

        /// <summary>起手:进入空中序列的相位 0。</summary>
        Draw,

        /// <summary>收枪:空中序列走完回到跳跃,或落地打断序列。</summary>
        Holster,
    }

    public sealed partial class TownHero
    {
        /// <summary>没人取走时队列最多留几条(保险值;一步里最多几条,正常到不了)。</summary>
        public const int MaxPendingGunSounds = 32;

        private readonly List<GunnerFixedSound> _gunSounds = new List<GunnerFixedSound>();
        private bool _gSwingSounded;            // 当前地面链步的挥枪声已经放过(一次性旗标,每进入一步清零)

        /// <summary>
        /// 把攒下的枪械固定声事件(按发生的先后)倒进 <paramref name="into"/> 并清空;没有就什么也不加。玩法层每步取一次、换成声音标签(Render 不认识标签)。
        /// </summary>
        public void DrainGunSounds(List<GunnerFixedSound> into)
        {
            if (into == null)
            {
                throw new System.ArgumentNullException(nameof(into));
            }
            if (_gunSounds.Count == 0)
            {
                return;
            }
            into.AddRange(_gunSounds);
            _gunSounds.Clear();
        }

        private void QueueGunSound(GunnerFixedSound sound)
        {
            if (_gunSounds.Count >= MaxPendingGunSounds)
            {
                _gunSounds.RemoveAt(0);
            }
            _gunSounds.Add(sound);
        }

        /// <summary>
        /// 腾空的一步落地时调(<c>TownHero.cs</c> 落地分支里 <c>Motion</c> 改回 <c>Jump</c> 之前的一行挂接):落地打断了还在走的空中开枪序列,
        /// 就放一次收枪声(项目里落地是"回到跳跃子模式"的一种写法;序列已经走完或根本没有序列时什么也不放)。【推】
        /// </summary>
        private void AirShotLanding()
        {
            if (AirShotActive)
            {
                QueueGunSound(GunnerFixedSound.Holster);
            }
        }
    }
}
