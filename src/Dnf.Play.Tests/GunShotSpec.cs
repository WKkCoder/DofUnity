namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 G-2(跳跃射击)的合成数据开关:交给 <see cref="GunnerShapedFixture.WithShots"/> 就在夹具里多放一整套枪手子弹数据——
/// <c>etc/gunnerdefaultguninfo.etc</c>(五把枪各一行,外加三行特殊的)、每把枪的跳射 .ptl、被动对象 .obj 与攻击信息 .atk、子弹的动画与图、八件合成武器。
/// 不给(<c>null</c>,夹具原来的用法)时夹具的数据与追加之前逐字节相同。全部是合成的:路径、编号、标签都是编的,与真实数据无关。
/// </summary>
internal sealed class GunShotSpec
{
    private GunShotSpec(bool etcFile)
    {
        EtcFile = etcFile;
    }

    /// <summary>标准的一套:有 <c>etc/gunnerdefaultguninfo.etc</c>。</summary>
    public static GunShotSpec Standard { get; } = new GunShotSpec(true);

    /// <summary>子弹数据都在,只是没有 <c>etc/gunnerdefaultguninfo.etc</c>(枪手资料表读不到:没有一把枪能射击)。</summary>
    public static GunShotSpec WithoutEtcFile { get; } = new GunShotSpec(false);

    /// <summary>是否放 <c>etc/gunnerdefaultguninfo.etc</c>。</summary>
    public bool EtcFile { get; }
}

/// <summary>
/// 合成枪的子弹参数(手算期望值用的字面数)。五把标准枪,武器 <c>[sub type]</c> 0 到 4 各一把,每把的速度、俯仰角、寿命与伤害加成都不同,
/// 看得出"取的是哪一行":
/// <list type="table">
/// <item><description>0:速度 1000、俯仰 0、.ptl 寿命 500、落地消失、加成 10;</description></item>
/// <item><description>1:速度 800、俯仰 −30、寿命 400、落地消失、加成 20;</description></item>
/// <item><description>2:速度 600、俯仰 +30、寿命 600、没写落地方式(按穿透)、加成 30;</description></item>
/// <item><description>3:速度 500、俯仰 −45、.ptl 寿命 1000 但 .obj 的时限 700(取较短的)、没写落地方式、加成 40;</description></item>
/// <item><description>4:速度 400、俯仰 0、寿命 800、落地消失、加成 50。</description></item>
/// </list>
/// 子弹的攻击框是一块很高的板(x ∈ ±8、y ∈ ±8、z 从 −120 起高 400),不管主角发射时离地多高都够得着站在地上的怪物——命中测试不依赖跳跃的高度曲线。
/// </summary>
internal static class GunShots
{
    /// <summary>标准枪的武器 [sub type](0 到 4)。</summary>
    public static readonly int[] SubTypes = { 0, 1, 2, 3, 4 };

    public static readonly int[] Speed = { 1000, 800, 600, 500, 400 };

    public static readonly int[] PitchDegrees = { 0, -30, 30, -45, 0 };

    /// <summary>.ptl 的 [life time]。</summary>
    public static readonly int[] PtlLifeMs = { 500, 400, 600, 1000, 800 };

    /// <summary>.obj 的 [time limite];0 表示没写。</summary>
    public static readonly int[] ObjectLimitMs = { 0, 0, 0, 700, 0 };

    /// <summary>实际寿命(.ptl 与 .obj 取较短的)。</summary>
    public static readonly int[] LifeMs = { 500, 400, 600, 700, 800 };

    /// <summary>.ptl 写了 [landing type] [vanish]。</summary>
    public static readonly bool[] VanishOnGround = { true, true, false, false, true };

    /// <summary>子弹攻击信息(.atk)的 [damage bonus]。</summary>
    public static readonly int[] Bonus = { 10, 20, 30, 40, 50 };

    /// <summary>被动对象编号(passiveobject.lst);第 k 把枪是 <c>ObjectIdBase + k</c>。</summary>
    public const int ObjectIdBase = 6100;

    /// <summary>"后备"枪(<see cref="FallbackSubType"/>)的被动对象没有 [attack info],用空中攻击自己的。</summary>
    public const int FallbackObjectId = 6126;

    /// <summary>行里写着 .ptl 路径、可是这个 .ptl 文件不存在的枪的 [sub type]:不射击。</summary>
    public const int MissingFileSubType = 20;

    /// <summary>被动对象没有 [attack info] 的枪的 [sub type]:能射击,伤害用空中攻击的攻击信息。</summary>
    public const int FallbackSubType = 26;

    /// <summary>
    /// "原地爆发"枪的武器 [sub type]:跳射 .ptl 里没有任何轴的运动(与本机数据里手炮的跳射同形:只有寿命、落地方式与一个被动对象),子弹留在枪口直到寿命到了;
    /// 被动对象用第 0 把标准枪的攻击信息(加成 <c>Bonus[0]</c>)。
    /// </summary>
    public const int StationarySubType = 27;

    public const int StationaryObjectId = 6127;

    public const int StationaryLifeMs = 360;

    public const string StationaryPtl = "particle/gtest/stationary.ptl";

    /// <summary>后备枪的速度、俯仰角、寿命(与第 0 把一样,只差攻击信息)。</summary>
    public const int FallbackSpeed = 1000;

    /// <summary>空中攻击自己的 [damage bonus](角色脚本里的 [jumpattack info]):与标准枪的加成都不同,看得出"用的是哪份攻击信息"。</summary>
    public const int JumpAttackBonus = 77;

    /// <summary>第 k 把标准枪的开枪声 A、B 标签。</summary>
    public static string FireSoundA(int k) => "gs_fire_" + k + "a";

    public static string FireSoundB(int k) => "gs_fire_" + k + "b";

    public static string HitSound(int k) => "gs_hit_" + k;

    public static string HeadHitSound(int k) => "gs_head_" + k;

    /// <summary>第 k 把标准枪的跳射 .ptl(完整的 PVF 路径)。</summary>
    public static string JumpPtl(int k) => "particle/gtest/jump" + k + ".ptl";

    public const string MissingPtl = "particle/gtest/missing.ptl";

    public const string FallbackPtl = "particle/gtest/jumpfallback.ptl";

    /// <summary>
    /// "光杆"跳射 .ptl(缺标签的退化):只有 x 轴直线、速度 <see cref="BareSpeed"/> 与 [object],没写 [rotation angle]、[life time]、[landing type];
    /// [object] 是第 k 把标准枪的被动对象(k = 0 没有时限,k = 3 的时限是 <c>ObjectLimitMs[3]</c>)。只有 k = 0 与 3 两个。
    /// </summary>
    public static string BarePtl(int k) => "particle/gtest/bare" + k + ".ptl";

    public const int BareSpeed = 900;

    // ---- 只给 HeroProjectileTemplate.Load 的单元测试用的"坏" .ptl(不挂任何武器):每一个都读不出子弹

    /// <summary>y 轴也在直线运动:不是"只沿 x 轴飞"。</summary>
    public const string NotHorizontalPtl = "particle/gtest/bad_vertical.ptl";

    /// <summary>x 轴速度是 0。</summary>
    public const string ZeroSpeedPtl = "particle/gtest/bad_zerospeed.ptl";

    /// <summary>[object type] 是动画,不是被动对象。</summary>
    public const string AnimationObjectPtl = "particle/gtest/bad_animation.ptl";

    /// <summary>没有 [object type] 与 [object]。</summary>
    public const string NoObjectPtl = "particle/gtest/bad_noobject.ptl";

    /// <summary>[object] 里写的编号不在 passiveobject.lst 里。</summary>
    public const string UnknownObjectPtl = "particle/gtest/bad_unknownid.ptl";

    /// <summary>被动对象的基础动画读不到。</summary>
    public const string NoAnimationPtl = "particle/gtest/bad_noani.ptl";

    /// <summary>被动对象没有 [basic motion]。</summary>
    public const string NoMotionPtl = "particle/gtest/bad_nomotion.ptl";

    /// <summary>被动对象的 [attack info] 指向的 .atk 不存在(用后备攻击信息)。</summary>
    public const string MissingAtkPtl = "particle/gtest/bad_noatk.ptl";

    /// <summary>[object] 里写了两对:第一对的数是 -1(动画项,不是被动对象编号,跳过),第二对才是被动对象编号(第 2 把标准枪的那个);俯仰角 +20,速度 700,寿命 300。</summary>
    public const string SecondEntryPtl = "particle/gtest/second.ptl";

    public const int SecondEntrySpeed = 700;

    public const int SecondEntryPitch = 20;

    public const int SecondEntryLifeMs = 300;
}
