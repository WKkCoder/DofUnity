using Dnf.Game;

namespace Dnf.Play
{
    /// <summary>
    /// 一个职业在房间战斗里放的角色语音与固定音效的声音标签表:<see cref="RoomCombatSession"/> 的十一个发声点(跳起、落地、跳跃喊声、后跳、普攻、突刺、空中攻击、上挑、
    /// 没魔法、冷却中、受击、死亡)各读这里的一项。<b>缺项是 null,发声点收到 null 就是静音</b>(<see cref="SoundCueQueue.Add"/> 忽略空标签),不会抛异常。
    /// <list type="bullet">
    /// <item><see cref="Swordman"/>:鬼剑士的那一套,逐项就是 <see cref="SwordmanVoice"/> 的常量(没有档案的会话就用它,所以鬼剑士的声音与以前逐字相同)。</item>
    /// <item><see cref="Gunner"/>:枪手系(职业 2、5)。只填了两类:起跳与落地的音效(<c>JUMP_START</c>、<c>JUMP_END</c> 是通用音效,不属于哪个职业,与鬼剑士共用),
    /// 受击与死亡一对(<see cref="GunnerHurt"/>、<see cref="GunnerDie"/>);其余(喊招、后跳、没魔法、冷却……)没有读过原生的语音表,一律是 null、静音,
    /// 而不是拿鬼剑士的声音冒充。这些标签与 audio.xml 里的条目是否对得上,由 <c>dnf gunner-check profile</c> 在用户的数据上核对。</item>
    /// </list>
    /// </summary>
    public sealed class JobVoice
    {
        /// <summary>枪手的受击声音标签(命名规则与鬼剑士的 <see cref="SwordmanVoice.Hurt"/> 一致;本线给定,不是读原生得来的)。</summary>
        public const string GunnerHurt = "R_GN_DMG";

        /// <summary>枪手的死亡声音标签(同上)。</summary>
        public const string GunnerDie = "R_GN_DIE";

        /// <summary>鬼剑士的语音表:十二项逐个等于 <see cref="SwordmanVoice"/> 的常量。</summary>
        public static readonly JobVoice Swordman = new JobVoice(
            jumpStart: SwordmanVoice.JumpStart,
            jumpEnd: SwordmanVoice.JumpEnd,
            jump: SwordmanVoice.Jump,
            backstep: SwordmanVoice.Backstep,
            attack: SwordmanVoice.Attack,
            thrust: SwordmanVoice.Thrust,
            jumpAttack: SwordmanVoice.JumpAttack,
            upperSlash: SwordmanVoice.UpperSlash,
            noMana: SwordmanVoice.NoMana,
            coolTime: SwordmanVoice.CoolTime,
            hurt: SwordmanVoice.Hurt,
            die: SwordmanVoice.Die);

        /// <summary>枪手系的语音表:只有通用的起跳与落地音效、受击与死亡;其余是 null(静音)。</summary>
        public static readonly JobVoice Gunner = new JobVoice(
            jumpStart: SwordmanVoice.JumpStart,
            jumpEnd: SwordmanVoice.JumpEnd,
            hurt: GunnerHurt,
            die: GunnerDie);

        public JobVoice(
            string jumpStart = null,
            string jumpEnd = null,
            string jump = null,
            string backstep = null,
            string attack = null,
            string thrust = null,
            string jumpAttack = null,
            string upperSlash = null,
            string noMana = null,
            string coolTime = null,
            string hurt = null,
            string die = null)
        {
            JumpStart = Clean(jumpStart);
            JumpEnd = Clean(jumpEnd);
            Jump = Clean(jump);
            Backstep = Clean(backstep);
            Attack = Clean(attack);
            Thrust = Clean(thrust);
            JumpAttack = Clean(jumpAttack);
            UpperSlash = Clean(upperSlash);
            NoMana = Clean(noMana);
            CoolTime = Clean(coolTime);
            Hurt = Clean(hurt);
            Die = Clean(die);
        }

        /// <summary>起跳那一刻的音效(跳跃状态开始)。</summary>
        public string JumpStart { get; }

        /// <summary>落地那一刻的音效。</summary>
        public string JumpEnd { get; }

        /// <summary>起跳时的喊声(原地跳;后跳用 <see cref="Backstep"/>)。</summary>
        public string Jump { get; }

        /// <summary>后跳的喊声。</summary>
        public string Backstep { get; }

        /// <summary>普攻的喊声。</summary>
        public string Attack { get; }

        /// <summary>突刺(奔跑攻击)的喊声。</summary>
        public string Thrust { get; }

        /// <summary>空中攻击的喊声。</summary>
        public string JumpAttack { get; }

        /// <summary>上挑状态开始时的音效。</summary>
        public string UpperSlash { get; }

        /// <summary>魔法不够时的提示声。</summary>
        public string NoMana { get; }

        /// <summary>技能冷却中的提示声。</summary>
        public string CoolTime { get; }

        /// <summary>受击的喊声。</summary>
        public string Hurt { get; }

        /// <summary>死亡的喊声。</summary>
        public string Die { get; }

        /// <summary>十二项里有几项有标签(其余静音)。</summary>
        public int FilledCount
        {
            get
            {
                int n = 0;
                foreach (string tag in All())
                {
                    if (tag != null)
                    {
                        n++;
                    }
                }
                return n;
            }
        }

        /// <summary>十二项按固定顺序(与构造参数一致),缺项为 null。</summary>
        public string[] All()
        {
            return new[] { JumpStart, JumpEnd, Jump, Backstep, Attack, Thrust, JumpAttack, UpperSlash, NoMana, CoolTime, Hurt, Die };
        }

        private static string Clean(string tag)
        {
            return string.IsNullOrWhiteSpace(tag) ? null : tag;
        }
    }
}
