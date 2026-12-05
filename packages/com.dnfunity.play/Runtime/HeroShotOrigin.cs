// 神枪手线 M4W(增益九条接进射击链):一颗子弹的"出身"——放行那一刻记下的四样东西,命中时折成 GunnerShotContext 交给 GunnerBuffRules。
// 只是一个值类型,不含任何 PVF 数值;怎么写、怎么读、怎么折,都在 RoomCombat.Gunner.cs。
namespace Dnf.Play
{
    /// <summary>
    /// 一颗枪手子弹放出来时的"出身"(M4W):是不是跳跃射击(空中序列放的)、哪种枪、放出它的技能号(0 是普攻)、
    /// 以及它从哪个技能效果持有物(<see cref="GunnerHolding"/>)里扣了那一发弹药(没扣是 <c>null</c>)。
    /// 会话在子弹放进场之后写到 <see cref="HeroProjectile.Origin"/> 上,命中结算时再读;不参与飞行、寿命、散布与角度。
    /// <para>
    /// 持有物这一项存的是<b>对象引用</b>,不是布尔:命中时拿它与会话此刻的持有物比(<see cref="HeroBuffs.Holding"/>)——换成了新的弹药制增益(新对象)就不再吃加成,
    /// 淡出窗口里还是同一个对象所以在飞的子弹照吃,淡出结束(失效)或被摘掉之后不再吃(见 <see cref="RoomCombatSession"/> 的 <c>ShotContextOf</c>)。
    /// </para>
    /// <para>
    /// 缺省值(<c>default</c>)是"不是跳射、枪种没给、普攻、没有持有物"——近战挥击与被动对象命中就用它(命中时枪种另按身上穿的枪补,见 <c>ShotContextOf</c>)。
    /// </para>
    /// </summary>
    public readonly struct HeroShotOrigin
    {
        // 内部存"枪种 + 1":default 里整数是 0,正好对应"没给枪种"(GunKinds.Unknown = -1),写法同 GunnerShotContext
        private readonly int _gunKindPlusOne;

        public HeroShotOrigin(bool isJumpShot, int gunKind, int skillId, GunnerHolding holding)
        {
            IsJumpShot = isJumpShot;
            _gunKindPlusOne = gunKind + 1;
            SkillId = skillId;
            Holding = holding;
        }

        /// <summary>是跳跃射击放的(空中序列,<see cref="HeroProjectile.Ground"/> 为假);地面开枪链放的是 false。</summary>
        public bool IsJumpShot { get; }

        /// <summary>放出这颗子弹的枪的种类(枪资料表那一行的 <c>SubType</c>,<see cref="GunKinds"/>);没给是 <see cref="GunKinds.Unknown"/>。</summary>
        public int GunKind => _gunKindPlusOne - 1;

        /// <summary>放出这颗子弹的技能号;0 是普攻。现在所有子弹都是普攻放的(技能放的子弹由将来的 M5 接)。</summary>
        public int SkillId { get; }

        /// <summary>这一发弹药从哪个持有物里扣的;没扣(没有持有物、已失效或打光了)是 <c>null</c>。</summary>
        public GunnerHolding Holding { get; }
    }
}
