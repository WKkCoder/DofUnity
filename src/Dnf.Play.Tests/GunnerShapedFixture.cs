using System.Text;
using Dnf.Data;
using Dnf.Data.Tests;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 G-1 的"枪手形态"合成数据(临时目录里的小 PVF 与 NPK;不含任何原版素材、路径、数值或职业名,职业只用编号):
/// 一个有两段近身普攻的角色脚本——普攻动画的最后一帧写着 10000 毫秒的"定住"延时,并且攻击框(类型 15)就在这一帧的基础动画里
/// (与武器图层无关,没有武器),攻击信息是击倒型;外加冲刺攻击(带攻击框)、空中攻击(一帧、没有攻击框)、受击、倒地、冲刺、跳跃动作;
/// 基础外观只有皮肤、头发、上衣(没有武器);一只迷你怪物(monster.lst 编号 <see cref="MonsterCode"/>)。
/// 角色脚本路径、职业标签与装备根目录由构造函数给出(缺省是合成名;端到端测试传"档案给出的名字"进来,好让数据放在生产代码会去读的位置上,而测试源码里不出现这些真名)。
/// 动画帧的时长全是手算的字面数,见 <see cref="Attack1Delays"/>、<see cref="Attack2Delays"/>。
/// </summary>
internal sealed class GunnerShapedFixture : IDisposable
{
    /// <summary>角色目录(character.lst)里登记的职业编号:合成数据里"职业 2"。</summary>
    public const int Job = 2;

    public const string DefaultChrPath = "character/gtest/gchr.chr";
    public const string DefaultJobTag = "[gtester]";
    public const string DefaultEquipRoot = "equipment/character/gtest";

    /// <summary>怪物目录里的合成编号(能造出来)。</summary>
    public const int MonsterCode = 1;

    /// <summary>
    /// 合成的单间房地图(<see cref="DemoCombat.CreateJobSession"/> 按路径造房间用):出生区中心 (330, <see cref="MapMonsterY"/>)(在可走带里,出生不会被挪动),
    /// 地图自己摆了一只 <see cref="MonsterCode"/> 在 (<see cref="MapMonsterX"/>, <see cref="MapMonsterY"/>)。
    /// </summary>
    public const string RoomMapDir = "map/gtest/";

    public const string RoomMapPath = RoomMapDir + "room.map";

    /// <summary>
    /// 房间地图在 map/map.lst 里登记的编号(与联网假服默认房间的地图编号相同,按编号能对上),与按"目录与副本同名"约定找房间的合成副本定义路径
    /// (<see cref="DungeonPath"/>:副本定义脚本本身不存在,房间候选只靠地图目录 <see cref="RoomMapDir"/> 找到;联网副本房间的生产路径 <c>OnlineDungeonRoomBuilder.Build</c> 用)。
    /// </summary>
    public const int RoomMapId = 905;

    public const string DungeonPath = "dungeon/gtest/gtest.dgn";

    /// <summary>
    /// 带迷宫的合成副本定义(2 × 1 的迷宫,起点 (0, 0),首领格 (1, 0)),登记在 dungeon/dungeon.lst 的 <see cref="MultiDungeonId"/> 号上,房间地图用 [dungeon] 指向它:
    /// 联网副本房间的生产路径会先试"多房间"(迷宫对得上、起始房间由多房间工厂造),合成数据里没有出口物件的美术,起始房间造出来没有出口、退回单房间——
    /// 但多房间工厂那一条路(包括"按档案造房间")确实走过,日志里有 <c>align status=NoExitGate</c> 为证。
    /// </summary>
    public const string MultiDungeonPath = "dungeon/gtest/multi.dgn";

    public const int MultiDungeonId = 7;

    /// <summary>
    /// 带出口物件的合成副本定义(迷宫同 <see cref="MultiDungeonPath"/>:2 × 1,起点 (0, 0),首领格 (1, 0)),登记在 <see cref="GatedDungeonId"/> 号上,
    /// 配一张写了左、右两侧 [pathgate pos] 的房间地图 <see cref="GatedMapPath"/>(<see cref="GatedMapId"/> 号;放在单独的目录里,免得混进 <see cref="DungeonPath"/> 按目录找房间的候选)。
    /// 出口物件是十个编号共用的一个空壳(没有部件,不用图):多房间工厂在这份数据上造起始房间,左侧是墙、右侧是通向首领格的出口——
    /// 房间里有出口,"宿主把出口交给战斗会话"才看得见。整局测试不用它(整局会走多房间的换房流程,假服没有);只给直接调多房间工厂(<c>OnlineMultiRoomSetup.CreateRoom</c>)的白盒测试用。
    /// </summary>
    public const string GatedDungeonPath = "dungeon/gtest/gated.dgn";

    public const int GatedDungeonId = 8;

    public const string GatedMapDir = "map/gtestgate/";

    public const string GatedMapPath = GatedMapDir + "gated.map";

    public const int GatedMapId = 906;

    /// <summary>出口物件的十个编号(<c>[pathgate object]</c>):从这个数起连续十个,都指向同一个空壳物件。</summary>
    private const int GateObjectIdBase = 811;

    public const int MapMonsterX = 360;

    public const int MapMonsterY = 60;

    public const string BlobMobPath = "monster/blob/blob.mob";
    public const string BlobAnimationDir = "monster/blob/animation_blob";
    public const string BlobImage = "sprite/monster/blob/blob.img";

    /// <summary>第 0 段普攻的帧延时:100、100,最后一帧 10000(定住;攻击框在这一帧)。</summary>
    public static readonly int[] Attack1Delays = { 100, 100, 10000 };

    /// <summary>第 1 段普攻的帧延时:100、200、50 × 4,最后一帧 10000(定住;攻击框 <see cref="WideStrikeBox"/> 在这一帧)。</summary>
    public static readonly int[] Attack2Delays = { 100, 200, 50, 50, 50, 50, 10000 };

    /// <summary>第 0 段、第 1 段普攻攻击信息的水平击退像素([push aside]),两段不同,好看出"第几段用第几份攻击信息"。</summary>
    public const int Attack1PushAside = 70;

    public const int Attack2PushAside = 120;

    /// <summary>第 0 段、第 1 段的 [damage bonus](百分数)。</summary>
    public const int Attack1Bonus = 10;

    public const int Attack2Bonus = 20;

    /// <summary>冲刺攻击的帧延时(三帧各 100 毫秒,第 1 帧带攻击框)。</summary>
    public const int DashAttackFrameMs = 100;

    /// <summary>空中攻击:一帧 100 毫秒,没有攻击框。</summary>
    public const int JumpAttackFrameMs = 100;

    /// <summary><c>holdTails</c> 时冲刺攻击与空中攻击最后一帧的延时(定住帧)。</summary>
    public const int HoldTailMs = 10000;

    /// <summary>主角受击框(类型 14,站立高度;每个动作的每一帧都带)。</summary>
    public static readonly (ushort Type, int[] Values) HeroHurtBox = ((ushort)14, new[] { -12, -6, 0, 24, 12, 80 });

    /// <summary>普攻攻击框(类型 15):x 从 +20 起宽 60,y 从 −10 起深 20,z 从 0 起高 50。</summary>
    public static readonly (ushort Type, int[] Values) StrikeBox = ((ushort)15, new[] { 20, -10, 0, 60, 20, 50 });

    /// <summary>第 1 段普攻的攻击框(类型 15):比第 0 段的伸得远——x 从 +20 起宽 140,y 从 −10 起深 20,z 从 0 起高 50(够得着第 0 段够不着的远处怪物)。</summary>
    public static readonly (ushort Type, int[] Values) WideStrikeBox = ((ushort)15, new[] { 20, -10, 0, 140, 20, 50 });

    /// <summary>怪物受击框(类型 14):x 从 −10 起宽 40,y 从 −6 起深 12,z 从 0 起高 60。</summary>
    public static readonly (ushort Type, int[] Values) BlobHurtBox = ((ushort)14, new[] { -10, -6, 0, 40, 12, 60 });

    /// <summary><c>damageModel</c> 时两段普攻的 [critical hit]:压到必不暴击(暴击率 = 3 + 这个 + 装备暴击 − 抗性,远小于 0),伤害与种子无关。</summary>
    public const float NeverCritical = -1000f;

    /// <summary>
    /// <c>damageModel</c> 时 <c>[damage fomula constant]</c> 的 26 个浮点(按文件顺序):物理伤害常量 100(第 1 项)、物理减伤常量 20(第 3 项)、魔法伤害常量 100(第 7 项)、
    /// 魔法减伤常量 20(第 9 项)、元素折算的底 100(第 13 项);随机幅度的底与系数(第 5、6、11、12 项)是 0,其余项伤害公式不用,取 0。
    /// 于是一次物理普攻(没有基础伤害、带武器攻击力、必不暴击、怪物零防御):(0 + 武器物攻) × (p × 0.01 + 1) × (面板物攻 / 100 + 1),p 是 [damage bonus];
    /// 怪物被这个主角第一次打中时再乘 1.1(额外命中,<c>HitDamage.BonusHitApplies</c>:怪物等级低于 50 且上一个攻击者不是主角)。
    /// </summary>
    public static readonly float[] DamageConstantFloats = BuildDamageConstantFloats();

    private static float[] BuildDamageConstantFloats()
    {
        var values = new float[26];
        values[0] = 100f;
        values[2] = 20f;
        values[6] = 100f;
        values[8] = 20f;
        values[12] = 100f;
        return values;
    }

    private const byte TagType = (byte)TokenType.Tag;
    private const byte IntType = (byte)TokenType.Int;
    private const byte StrType = (byte)TokenType.String;

    private readonly List<string> _pool = new();

    public string Root { get; }

    public DnfAssets Assets { get; }

    /// <summary>角色脚本路径(完整的 PVF 路径,小写斜杠)。</summary>
    public string ChrPath { get; }

    public string JobTag { get; }

    public string EquipRoot { get; }

    /// <summary>角色脚本所在目录(以斜杠结尾)。</summary>
    public string ChrDir { get; }

    /// <summary>皮肤 IMG 所在的换装根目录(<c>sprite/…/avatar</c>)。</summary>
    public string AvatarImageRoot { get; }

    /// <param name="chrPath">角色脚本路径,形如 <c>character/&lt;目录&gt;/&lt;名&gt;.chr</c>。</param>
    /// <param name="jobTag">换装布局的职业标签。</param>
    /// <param name="equipRoot">装备根目录。</param>
    /// <param name="holdTails">为真时冲刺攻击与空中攻击的最后一帧也写成 <see cref="HoldTailMs"/>(定住帧),测"策略也管这两类动画";缺省为假(冲刺攻击三帧各 100、空中攻击一帧 100)。</param>
    /// <param name="demoWeaponPath">
    /// 不为 null 时,在这个完整路径上多放一件武器装备脚本(本职业有 [animation job] 块、类型 [weapon]、一个合成图层):用来测"没穿武器时会不会被换上演示武器"——
    /// 生产代码会去 <c>DemoHero.SwordmanEquipRoot + "/" + DemoHero.StarterWeapon</c> 找那把演示武器,测试把路径用这两个常量拼了传进来。缺省没有这件。
    /// </param>
    /// <param name="jobs">在 character.lst 里都登记到这份角色脚本上的职业编号(缺省只有 <see cref="Job"/>)。</param>
    public GunnerShapedFixture(string chrPath = DefaultChrPath, string jobTag = DefaultJobTag, string equipRoot = DefaultEquipRoot, bool holdTails = false,
        string demoWeaponPath = null, params int[] jobs)
        : this(chrPath, jobTag, equipRoot, holdTails, demoWeaponPath, null, false, jobs)
    {
    }

    /// <summary>
    /// G-1c 追加的完整构造:在上面那个构造的基础上多两个选项(上面那个原样转发到这里,<paramref name="gear"/> 为 null、<paramref name="damageModel"/> 为假时数据与追加之前逐字节相同)。
    /// </summary>
    /// <param name="gear">
    /// 不为 null 时,按每一项的路径多放一份装备脚本(装备类型、四项装备数值,见 <see cref="GunnerGear"/>);路径不要与 <paramref name="demoWeaponPath"/> 重复。
    /// 用来造"占位武器"(生产代码去 <c>DemoHero.SwordmanEquipRoot + "/" + DemoHero.StarterWeapon</c> 读数值)、枪手自己的真武器、戒指等。
    /// </param>
    /// <param name="damageModel">
    /// 为真时让战斗会话走原版伤害公式并且结果手算得出:多放一份只有 <c>[damage fomula constant]</c> 的 <c>Etc/EtcParameter.etc</c>(常量见 <see cref="DamageConstantFloats"/>,
    /// 随机幅度的底与系数都是 0,结果与种子无关;没有受击硬直表,硬直仍走占位值),并把两段普攻的攻击信息换成"带武器攻击力([weapon damage apply] 1)、必不暴击([critical hit] −1000)"的写法
    /// (两段的 [damage bonus]、击退不变)。不为真时普攻没有武器攻击力这一项、也没有公式常量,伤害走占位值。
    /// </param>
    public GunnerShapedFixture(string chrPath, string jobTag, string equipRoot, bool holdTails, string demoWeaponPath, IReadOnlyList<GunnerGear> gear, bool damageModel,
        params int[] jobs)
    {
        ChrPath = chrPath;
        JobTag = jobTag;
        EquipRoot = equipRoot;
        int slash = chrPath.LastIndexOf('/');
        ChrDir = chrPath.Substring(0, slash + 1);
        string dirName = ChrDir.Substring("character/".Length).TrimEnd('/');
        AvatarImageRoot = "sprite/character/" + dirName + "/equipment/avatar";
        if (jobs == null || jobs.Length == 0)
        {
            jobs = new[] { Job };
        }

        Root = Path.Combine(Path.GetTempPath(), "dnf-gunner-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(Root, "ImagePacks2"));

        string animDir = ChrDir + "animation/";
        string atkDir = ChrDir + "attackinfo/";
        string bodyPattern = "Character/" + dirName + "/Equipment/Avatar/skin/gt_body%04d.img";
        string bodyImage = "Character/" + dirName + "/Equipment/Avatar/skin/gt_body0000.img";
        string root = equipRoot.TrimEnd('/');

        var charList = NewScript();
        foreach (int job in jobs)
        {
            charList.Int(job).Str(chrPath.Substring("character/".Length));
        }

        var scripts = new List<(string Name, byte[] Data)>
        {
            ("character/character.lst", charList.Build()),
            (chrPath, NewScript()
                .Tag("[body image path]").Str(bodyPattern)
                .Tag("[rest motion]").Str("animation/rest.ani")
                .Tag("[waiting motion]").Str("animation/wait.ani")
                .Tag("[move motion]").Str("animation/move.ani")
                .Tag("[move speed]").Float(400f)
                .Tag("[damage motion 1]").Str("animation/damage1.ani")
                .Tag("[damage motion 2]").Str("animation/damage2.ani")
                .Tag("[down motion]").Str("animation/down.ani")
                .Tag("[dash motion]").Str("animation/dash.ani")
                .Tag("[dashattack motion]").Str("animation/dashattack.ani")
                .Tag("[jump motion]").Str("animation/jump.ani")
                .Tag("[jumpattack motion]").Str("animation/jumpattack.ani")
                .Tag("[sit motion]").Str("animation/sit.ani")
                .Tag("[jump power]").Int(400)
                .Tag("[weight]").Int(60000)
                .Tag("[jump speed]").Int(90)
                .Tag("[width]").Int(36, 12)
                .Tag("[attack motion]").Str("animation/attack1.ani").Str("animation/attack2.ani")
                .Tag("[attack info]").Str("attackinfo/atk1.atk").Str("attackinfo/atk2.atk")
                .Tag("[dashattack info]").Str("attackinfo/dash.atk").Build()),
            (atkDir + "atk1.atk", NewScript().Tag("[damage bonus]").Int(Attack1Bonus).Tag("[damage reaction]").Tag("[down]").Tag("[push aside]").Int(Attack1PushAside).Build()),
            (atkDir + "atk2.atk", NewScript().Tag("[damage bonus]").Int(Attack2Bonus).Tag("[damage reaction]").Tag("[down]").Tag("[push aside]").Int(Attack2PushAside).Build()),
            (atkDir + "dash.atk", NewScript().Tag("[damage reaction]").Tag("[damage]").Tag("[push aside]").Int(30).Build()),

            // 基础外观:皮肤、头发、上衣(没有武器)
            (root + "/avatar/skin/askin_default.equ", NewScript()
                .Tag("[equipment type]").Str("[skin avatar]")
                .Tag("[animation job]").Str(jobTag)
                .Tag("[variation]").Int(0, 0).Build()),
            (root + "/avatar/hair/ahair_default.equ", NewScript()
                .Tag("[equipment type]").Str("[hair avatar]")
                .Tag("[animation job]").Str(jobTag)
                .Tag("[variation]").Int(0, 0)
                .Tag("[layer variation]").Int(2222).Str("hair_a").Build()),
            (root + "/avatar/coat/acoat_default.equ", NewScript()
                .Tag("[equipment type]").Str("[coat avatar]")
                .Tag("[animation job]").Str(jobTag)
                .Tag("[variation]").Int(1, 5)
                .Tag("[layer variation]").Int(1111).Str("coat_a").Build()),

            // 动作:站立、战斗站立、行走(循环);受击与倒地各帧都带受击框;受击与倒地的停留帧延时 10000(停多久由游戏逻辑决定)
            (animDir + "rest.ani", BuildAni(bodyImage, true, (0, 100, false, null), (1, 300, false, null))),
            (animDir + "wait.ani", BuildAni(bodyImage, true, (1, 100, false, null), (0, 100, false, null))),
            (animDir + "move.ani", BuildAni(bodyImage, true, (0, 100, true, null), (1, 100, true, null), (0, 100, true, null))),
            (animDir + "damage1.ani", BuildAni(bodyImage, false, (0, 10000, true, null))),
            (animDir + "damage2.ani", BuildAni(bodyImage, false, (1, 10000, true, null))),
            (animDir + "down.ani", BuildAni(bodyImage, false, (0, 80, true, null), (1, 10000, true, null), (0, 10000, true, null), (1, 400, true, null))),
            (animDir + "dash.ani", BuildAni(bodyImage, false, (0, 100, true, null), (1, 100, true, null), (0, 100, true, null), (1, 100, true, null))),
            // 冲刺攻击:三帧各 100 毫秒,第 1 帧(100 到 200 毫秒)带攻击框
            (animDir + "dashattack.ani", BuildAni(bodyImage, false, (0, DashAttackFrameMs, true, null), (1, DashAttackFrameMs, true, StrikeBox),
                (0, holdTails ? HoldTailMs : DashAttackFrameMs, true, null))),
            // 跳跃:两个停留帧(最高点与落地前,各 10000 毫秒),最后一帧 50 毫秒的落地帧
            (animDir + "jump.ani", BuildAni(bodyImage, false, (0, 100, true, null), (1, 100, true, null), (0, 80, true, null), (1, 10000, true, null),
                (0, 100, true, null), (1, 80, true, null), (0, 10000, true, null), (1, 50, true, null))),
            // 空中攻击:一帧 100 毫秒,没有攻击框(只有动画,不造成伤害)
            (animDir + "jumpattack.ani", BuildAni(bodyImage, false, (0, holdTails ? HoldTailMs : JumpAttackFrameMs, true, null))),
            (animDir + "sit.ani", BuildAni(bodyImage, false, (0, 100, false, null), (1, 100, false, null))),
            // 两段近身普攻:最后一帧延时 10000,攻击框在这一帧的基础动画里;每帧带站立高度的受击框
            (animDir + "attack1.ani", BuildAni(bodyImage, false, (0, Attack1Delays[0], true, null), (1, Attack1Delays[1], true, null), (0, Attack1Delays[2], true, StrikeBox))),
            (animDir + "attack2.ani", BuildAni(bodyImage, false, (0, Attack2Delays[0], true, null), (1, Attack2Delays[1], true, null), (0, Attack2Delays[2], true, null),
                (1, Attack2Delays[3], true, null), (0, Attack2Delays[4], true, null), (1, Attack2Delays[5], true, null), (0, Attack2Delays[6], true, WideStrikeBox))),

            // 迷你怪物
            ("monster/monster.lst", NewScript().Int(MonsterCode).Str("blob/blob.mob").Build()),
            (BlobMobPath, NewScript()
                .Tag("[waiting motion]").Str("Animation_Blob/Stay.ani")
                .Tag("[move motion]").Str("Animation_Blob/Move.ani")
                .Tag("[damage motion 1]").Str("Animation_Blob/Damage1.ani")
                .Tag("[damage motion 2]").Str("Animation_Blob/Damage2.ani")
                .Tag("[down motion]").Str("Animation_Blob/Down.ani")
                .Tag("[attack motion]").Str("Animation_Blob/Attack1.ani")
                .Tag("[attack info]").Str("AttackInfo/Attack1.atk").Str("").Build()),
            (BlobAnimationDir + "/stay.ani", BuildBlobAni(true, (0, 100), (1, 100))),
            (BlobAnimationDir + "/move.ani", BuildBlobAni(true, (2, 100), (3, 100))),
            (BlobAnimationDir + "/damage1.ani", BuildBlobAni(false, (4, 10000))),
            (BlobAnimationDir + "/damage2.ani", BuildBlobAni(false, (5, 10000))),
            (BlobAnimationDir + "/down.ani", BuildBlobAni(false, (6, 80), (7, 10000), (8, 500))),
            (BlobAnimationDir + "/attack1.ani", BuildBlobAni(false, (0, 80), (1, 80), (2, 80))),

            // 单间房地图:五块全可走的瓦片、出生区中心 (330, 60)、地图自己的一只怪物 (360, 60)
            (RoomMapPath, NewScript()
                .Tag("[type]").Str("[normal]")
                .Tag("[greed]").Str("BB")
                .Tag("[dungeon]").Int(MultiDungeonId)
                .Tag("[tile]").Str("tile/t0.til", "tile/t0.til", "tile/t0.til", "tile/t0.til", "tile/t0.til")
                .Tag("[dungeon start area]").Int(300, MapMonsterY - 20, 60, 40)
                .Tag("[monster]").Int(MonsterCode, 0, 0, MapMonsterX, MapMonsterY, 0, 1, 0).Str("[fixed]", "[normal]")
                .Build()),
            (RoomMapDir + "tile/t0.til", NewScript().Tag("[pass type]").Int(new int[14 * 6]).Build()),

            // 副本目录与地图目录:副本目录里没有 DungeonPath 这个副本(房间候选改按地图目录与副本同名的老约定找),地图目录登记这间房
            ("dungeon/dungeon.lst", NewScript().Int(99).Str("Other/Other.dgn").Int(MultiDungeonId).Str("gtest/multi.dgn").Int(GatedDungeonId).Str("gtest/gated.dgn").Build()),
            (MultiDungeonPath, NewScript()
                .Tag("[maze info]").Tag("[size]").Int(2, 1).Tag("[greed]").Str("BBEE").Tag("[start map]").Int(0, 0).Tag("[boss map]").Int(1, 0).Tag("[/maze info]")
                .Build()),
            ("map/map.lst", NewScript().Int(RoomMapId).Str("gtest/room.map").Int(GatedMapId).Str("gtestgate/gated.map").Build()),

            // 带出口物件的副本定义与房间地图(见 GatedDungeonPath):十个出口物件编号共用一个空壳物件,地图只写左、右两侧的出口位置
            (GatedDungeonPath, NewScript()
                .Tag("[pathgate object]").Int(GateObjectIdBase, GateObjectIdBase + 1, GateObjectIdBase + 2, GateObjectIdBase + 3, GateObjectIdBase + 4,
                    GateObjectIdBase + 5, GateObjectIdBase + 6, GateObjectIdBase + 7, GateObjectIdBase + 8, GateObjectIdBase + 9)
                .Tag("[maze info]").Tag("[size]").Int(2, 1).Tag("[greed]").Str("BBEE").Tag("[start map]").Int(0, 0).Tag("[boss map]").Int(1, 0).Tag("[/maze info]")
                .Build()),
            (GatedMapPath, NewScript()
                .Tag("[type]").Str("[normal]")
                .Tag("[greed]").Str("BB")
                .Tag("[dungeon]").Int(GatedDungeonId)
                .Tag("[tile]").Str("tile/t0.til", "tile/t0.til", "tile/t0.til", "tile/t0.til", "tile/t0.til")
                .Tag("[pathgate pos]").Int(16, MapMonsterY, 1100, MapMonsterY)
                .Tag("[dungeon start area]").Int(300, MapMonsterY - 20, 60, 40)
                .Tag("[monster]").Int(MonsterCode, 0, 0, MapMonsterX, MapMonsterY, 0, 1, 0).Str("[fixed]", "[normal]")
                .Build()),
            (GatedMapDir + "tile/t0.til", NewScript().Tag("[pass type]").Int(new int[14 * 6]).Build()),
            ("passiveobject/passiveobject.lst", GateObjectCatalog()),
            ("passiveobject/mapobject/pathgate/gtest/gate.obj", NewScript().Tag("[layer]").Str("[normal]").Build()),
        };
        if (demoWeaponPath != null)
        {
            scripts.Add((demoWeaponPath, NewScript()
                .Tag("[equipment type]").Str("[weapon]")
                .Tag("[animation job]").Str(jobTag)
                .Tag("[variation]").Int(3, 2)
                .Tag("[layer variation]").Int(650).Str("wp_a")
                .Tag("[sub type]").Int(0).Build()));
        }
        if (gear != null)
        {
            foreach (GunnerGear g in gear)
            {
                scripts.Add((g.Path, GearScript(g, jobTag)));
            }
        }
        if (damageModel)
        {
            scripts.RemoveAll(s => s.Name == atkDir + "atk1.atk" || s.Name == atkDir + "atk2.atk");
            scripts.Add((atkDir + "atk1.atk", NewScript().Tag("[damage bonus]").Int(Attack1Bonus).Tag("[weapon damage apply]").Int(1).Tag("[critical hit]").Float(NeverCritical)
                .Tag("[damage reaction]").Tag("[down]").Tag("[push aside]").Int(Attack1PushAside).Build()));
            scripts.Add((atkDir + "atk2.atk", NewScript().Tag("[damage bonus]").Int(Attack2Bonus).Tag("[weapon damage apply]").Int(1).Tag("[critical hit]").Float(NeverCritical)
                .Tag("[damage reaction]").Tag("[down]").Tag("[push aside]").Int(Attack2PushAside).Build()));
            scripts.Add(("etc/etcparameter.etc", NewScript().Tag("[damage fomula constant]").Float(DamageConstantFloats).Tag("[/damage fomula constant]").Build()));
        }

        var files = new List<TestData.PvfFileSpec>();
        var strings = new List<byte[]>();
        foreach (string s in _pool)
        {
            strings.Add(Encoding.ASCII.GetBytes(s));
        }
        files.Add(new TestData.PvfFileSpec("stringtable.bin", TestData.BuildStringTable(strings), 0));
        foreach ((string name, byte[] data) in scripts)
        {
            files.Add(new TestData.PvfFileSpec(name, data, 0));
        }
        (byte[] pvf, int _) = TestData.BuildPvf(files, validChecksums: true);
        File.WriteAllBytes(Path.Combine(Root, "Script.pvf"), pvf);

        File.WriteAllBytes(Path.Combine(Root, "ImagePacks2", "a_gunner.npk"), TestData.BuildNpk(new (string, byte[])[]
        {
            (AvatarImageRoot + "/skin/gt_body0000.img", BuildImg(200, 10, 10)),
            (AvatarImageRoot + "/hair/gt_hair0000a.img", BuildImg(200, 200, 10)),
            (AvatarImageRoot + "/coat/gt_coat0105a.img", BuildImg(10, 200, 10)),
            (BlobImage, BuildBlobImg()),
        }));
        Assets = DnfAssets.Open(Root);
    }

    /// <summary>基础外观(皮肤、头发、上衣,没有武器)。</summary>
    public AvatarOutfit CreateOutfit()
    {
        AvatarClass cls = AvatarClass.FromChr(Assets, ChrPath, JobTag);
        return AvatarOutfit.CreateDefault(Assets, cls, EquipRoot, null);
    }

    /// <summary>用本数据的角色脚本造主角(副本站立姿态,没有走区限制)。</summary>
    public TownHero CreateHero(double x = 300, double y = 100, bool facingLeft = false, HoldFramePolicy policy = null)
    {
        TownHero hero = TownHero.Create(Assets, ChrPath, CreateOutfit(), new List<WorldRect>(), x, y, facingLeft, TownHero.DungeonRestTag);
        if (policy != null)
        {
            hero.HoldFramePolicy = policy;
        }
        return hero;
    }

    public void Dispose()
    {
        Assets.Dispose();
        try
        {
            Directory.Delete(Root, true);
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结论
        }
    }

    // ------------------------------------------------------------------ 构造器

    private int Intern(string text)
    {
        int at = _pool.IndexOf(text);
        if (at < 0)
        {
            _pool.Add(text);
            at = _pool.Count - 1;
        }
        return at;
    }

    private Script NewScript()
    {
        return new Script(this);
    }

    /// <summary>
    /// 一件合成装备脚本(G-1c):装备类型;<see cref="GunnerGear.Layers"/> 为真时另带本职业的动画职业块与一个图层(与演示武器同形);
    /// 非零的装备数值各写一个标签([equipment …attack] 后面跟第二个数 0,与原版写法一致),为零的不写(读出来也是 0)。
    /// </summary>
    private byte[] GearScript(GunnerGear gear, string jobTag)
    {
        Script s = NewScript().Tag("[equipment type]").Str(gear.EquipmentType);
        if (gear.Layers)
        {
            s.Tag("[animation job]").Str(jobTag).Tag("[variation]").Int(3, 2).Tag("[layer variation]").Int(650).Str("wp_a").Tag("[sub type]").Int(0);
        }
        if (gear.PhysicalAttack != 0)
        {
            s.Tag("[equipment physical attack]").Int(gear.PhysicalAttack, 0);
        }
        if (gear.MagicalAttack != 0)
        {
            s.Tag("[equipment magical attack]").Int(gear.MagicalAttack, 0);
        }
        if (gear.PhysicalCritical != 0f)
        {
            s.Tag("[physical critical hit]").Float(gear.PhysicalCritical);
        }
        if (gear.MagicalCritical != 0f)
        {
            s.Tag("[magical critical hit]").Float(gear.MagicalCritical);
        }
        return s.Build();
    }

    /// <summary>passiveobject.lst:十个出口物件编号(从 <see cref="GateObjectIdBase"/> 起)都指向同一个空壳物件脚本。</summary>
    private byte[] GateObjectCatalog()
    {
        Script list = NewScript();
        for (int i = 0; i < 10; i++)
        {
            list.Int(GateObjectIdBase + i).Str("MapObject/PathGate/GTest/Gate.obj");
        }
        return list.Build();
    }

    /// <summary>按"标记 / 字符串 / 整数 / 浮点"一个个拼出标记流脚本。</summary>
    private sealed class Script
    {
        private readonly GunnerShapedFixture _owner;
        private readonly List<(byte Type, int Value)> _tokens = new();

        public Script(GunnerShapedFixture owner)
        {
            _owner = owner;
        }

        public Script Tag(string tag)
        {
            _tokens.Add((TagType, _owner.Intern(tag)));
            return this;
        }

        public Script Str(params string[] texts)
        {
            foreach (string text in texts)
            {
                _tokens.Add((StrType, _owner.Intern(text)));
            }
            return this;
        }

        public Script Int(params int[] values)
        {
            foreach (int v in values)
            {
                _tokens.Add((IntType, v));
            }
            return this;
        }

        public Script Float(params float[] values)
        {
            foreach (float v in values)
            {
                _tokens.Add(((byte)TokenType.Float, BitConverter.SingleToInt32Bits(v)));
            }
            return this;
        }

        public byte[] Build()
        {
            return TestData.BuildTokenScript(_tokens);
        }
    }

    /// <summary>角色动作的 .ani:每项 (IMG 帧号, 时长毫秒, 是否带主角受击框, 另一个判定框;null 表示没有);帧偏移 (-5, -8);<paramref name="loop"/> 为真时带循环属性。</summary>
    private static byte[] BuildAni(string image, bool loop, params (int FrameIndex, int DelayMs, bool Hurt, (ushort Type, int[] Values)? Box)[] frames)
    {
        var specs = new List<TestData.AniFrameSpec>();
        foreach ((int frameIndex, int delay, bool hurt, (ushort Type, int[] Values)? box) in frames)
        {
            var f = new TestData.AniFrameSpec { ImageIndex = 0, FrameIndex = frameIndex, X = -5, Y = -8 };
            f.Props.Add((12, TestData.LE32(delay)));
            if (hurt)
            {
                f.Boxes.Add(HeroHurtBox);
            }
            if (box.HasValue)
            {
                f.Boxes.Add(box.Value);
            }
            specs.Add(f);
        }
        var globals = loop ? new (ushort, byte[])[] { (0, new byte[] { 1 }) } : new (ushort, byte[])[0];
        return TestData.BuildAni(new[] { image }, globals, specs);
    }

    /// <summary>迷你怪物的 .ani:每项 (IMG 帧号, 时长毫秒),每帧带怪物受击框,帧偏移 (-10, -20)。</summary>
    private static byte[] BuildBlobAni(bool loop, params (int FrameIndex, int DelayMs)[] frames)
    {
        var specs = new List<TestData.AniFrameSpec>();
        foreach ((int frameIndex, int delay) in frames)
        {
            var f = new TestData.AniFrameSpec { ImageIndex = 0, FrameIndex = frameIndex, X = -10, Y = -20 };
            f.Props.Add((12, TestData.LE32(delay)));
            f.Boxes.Add(BlobHurtBox);
            specs.Add(f);
        }
        var globals = loop ? new (ushort, byte[])[] { (0, new byte[] { 1 }) } : new (ushort, byte[])[0];
        return TestData.BuildAni(new[] { "Monster/Blob/Blob.img" }, globals, specs);
    }

    /// <summary>迷你怪物的 IMG:十帧,每帧 6×8 不透明。</summary>
    private static byte[] BuildBlobImg()
    {
        var frames = new List<TestData.ImgFrameSpec>();
        for (int k = 0; k < 10; k++)
        {
            var bgra = new byte[6 * 8 * 4];
            for (int i = 0; i < 6 * 8; i++)
            {
                bgra[i * 4] = 10;
                bgra[i * 4 + 1] = (byte)k;
                bgra[i * 4 + 2] = (byte)(100 + k);
                bgra[i * 4 + 3] = 255;
            }
            TestData.ImgFrameSpec f = TestData.ImgFrameSpec.Raw(ImgPixelFormat.Argb8888, 6, 8, bgra);
            f.X = -3;
            f.Y = -8;
            f.FrameWidth = 6;
            f.FrameHeight = 8;
            frames.Add(f);
        }
        return TestData.BuildImg(frames);
    }

    /// <summary>两帧的 IMG,每帧 2×2 不透明。</summary>
    private static byte[] BuildImg(int r, int g, int b)
    {
        var frames = new List<TestData.ImgFrameSpec>();
        for (int k = 0; k < 2; k++)
        {
            var bgra = new byte[16];
            for (int i = 0; i < 4; i++)
            {
                bgra[i * 4] = (byte)b;
                bgra[i * 4 + 1] = (byte)g;
                bgra[i * 4 + 2] = (byte)(r + k);
                bgra[i * 4 + 3] = 255;
            }
            TestData.ImgFrameSpec f = TestData.ImgFrameSpec.Raw(ImgPixelFormat.Argb8888, 2, 2, bgra);
            f.X = -3;
            f.Y = -4;
            f.FrameWidth = 20;
            f.FrameHeight = 30;
            frames.Add(f);
        }
        return TestData.BuildImg(frames);
    }
}

/// <summary>
/// 神枪手线 G-1c:一件合成装备脚本的描述(<see cref="GunnerShapedFixture"/> 构造函数的 gear 参数)。
/// 数值是随手写的小数(物理攻击、魔法攻击取整数,两项暴击取浮点);为零的项脚本里不写,读出来也是 0。
/// </summary>
internal readonly struct GunnerGear
{
    public GunnerGear(string path, string equipmentType, int physicalAttack = 0, int magicalAttack = 0, float physicalCritical = 0f, float magicalCritical = 0f,
        bool layers = false)
    {
        Path = path;
        EquipmentType = equipmentType;
        PhysicalAttack = physicalAttack;
        MagicalAttack = magicalAttack;
        PhysicalCritical = physicalCritical;
        MagicalCritical = magicalCritical;
        Layers = layers;
    }

    /// <summary>装备脚本的完整 PVF 路径(小写斜杠)。</summary>
    public string Path { get; }

    /// <summary>[equipment type] 的值,如 <c>[weapon]</c>、<c>[ring]</c>。</summary>
    public string EquipmentType { get; }

    public int PhysicalAttack { get; }

    public int MagicalAttack { get; }

    public float PhysicalCritical { get; }

    public float MagicalCritical { get; }

    /// <summary>
    /// 为真时脚本带本职业的动画职业块与一个图层(装得上外观:<c>HeroLook.TrySwapWeapon</c> 读得出这件武器);
    /// 为假时只有装备类型与数值(装备栏里穿得上、外观上穿不出来:造"装备栏有武器而外观没有"的场面用)。
    /// </summary>
    public bool Layers { get; }
}
