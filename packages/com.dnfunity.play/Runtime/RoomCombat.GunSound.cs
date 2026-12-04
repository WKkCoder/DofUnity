using System.Collections.Generic;
using Dnf.Game;
using Dnf.Render;

// 本项目自己的设计(M3b-1,神枪手线):枪械固定声的会话一侧。
// 主角(TownHero.GunSound.cs)在地面开枪链与空中开枪序列的固定时刻只记"哪一种固定声"的枚举事件(挥枪、抓枪、起手、收枪;时刻规则见那里),
// 会话每步(StepHeroShots 里、放行之后)把它们取走,按这一轮的枪行(地面链用 _groundRow、空中序列用 _airRow)的种类拼成标签(GunnerFixedSounds,整个项目唯一认识标签字符串的文件),
// 作为 SoundCue 放进现有的声音队列(SoundCueKind.Effect;audio.xml 里的展开由 SoundScheduler 现成的路径做)。
// 没有标签(枪的种类不认识)或这一轮没有枪行 = 静音,不抛异常;不是联网枪手的会话主角从不记事件,所以什么也不放,与以前一字不差。站立态的帧事件枪声这一版不做。
namespace Dnf.Play
{
    public sealed partial class RoomCombatSession
    {
        private readonly List<GunnerFixedSound> _fixedSounds = new List<GunnerFixedSound>();

        /// <summary>取走主角这一步记下的枪械固定声事件,每条按 <see cref="GunnerFixedSounds.Tag"/> 放一条声音(<see cref="StepHeroShots"/> 调用)。</summary>
        private void PlayGunnerFixedSounds()
        {
            _fixedSounds.Clear();
            _room.Hero.DrainGunSounds(_fixedSounds);
            for (int i = 0; i < _fixedSounds.Count; i++)
            {
                GunnerFixedSound sound = _fixedSounds[i];
                GunInfoRow row = GunnerFixedSounds.IsGround(sound) ? _groundRow : _airRow;
                string tag = row == null ? null : GunnerFixedSounds.Tag(row.SubType, sound);
                if (tag != null)
                {
                    _sounds.Add(tag, SoundCueKind.Effect);
                }
            }
            _fixedSounds.Clear();
        }
    }
}
