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
internal sealed partial class GunnerShapedFixture : IDisposable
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

    /// <summary>
    /// M3b-2b(只有 <see cref="GunShotSpec.WithAimMonsters"/> 的世界才有):第二种怪物的 monster.lst 编号与 .mob 路径。动画、受击框与迷你怪物一样,<c>[width]</c> 写成 71 与 33(两个奇数):
    /// 自动瞄准的半宽 = 71 ÷ 2 = 35、半深 = 33 ÷ 2 = 16(整数除法向零),与迷你怪物缺省 [width] 40 与 20 得到的 20 与 10 分得开。
    /// </summary>
    public const int WideMonsterCode = 2;

    public const string WideMobPath = "monster/blob/wide.mob";

    public const int WideMobWidth = 71;

    public const int WideMobDepth = 33;

    /// <summary>
    /// M3b-2b(同上,只有 <see cref="GunShotSpec.WithAimMonsters"/> 的世界才有):第三种怪物——站立动画没有任何框(没有受击框),[width] 缺省:
    /// 头顶高度读不到受击框,自动瞄准的高度 h 退化成 0(不抛)。
    /// </summary>
    public const int BareMonsterCode = 3;

    public const string BareMobPath = "monster/blob/bare.mob";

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

    /// <summary>
    /// M4W-F1:<see cref="GunShotSpec.WithSeedSensitiveDamage"/> 的世界里 <c>[damage fomula constant]</c> 的 26 个浮点:同 <see cref="DamageConstantFloats"/>,
    /// 再把物理随机幅度的底与系数(第 5、6 项)、魔法随机幅度的底与系数(第 11、12 项)写成非零的虚构数——伤害随种子变。别的世界不用它。
    /// </summary>
    public static readonly float[] SeedSensitiveDamageConstantFloats = BuildSeedSensitiveDamageConstantFloats();

    private static float[] BuildSeedSensitiveDamageConstantFloats()
    {
        float[] values = BuildDamageConstantFloats();
        values[4] = GunShots.SeedPhysicalSpreadBase;
        values[5] = GunShots.SeedPhysicalSpreadRate;
        values[10] = GunShots.SeedMagicalSpreadBase;
        values[11] = GunShots.SeedMagicalSpreadRate;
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
            float[] constants = _pendingShots != null && _pendingShots.SeedSensitive ? SeedSensitiveDamageConstantFloats : DamageConstantFloats;   // M4W-F1:只有种子敏感的规格换那一份
            scripts.Add(("etc/etcparameter.etc", NewScript().Tag("[damage fomula constant]").Float(constants).Tag("[/damage fomula constant]").Build()));
        }

        // G-1b(副本里穿服务端下发的武器与时装)追加的合成数据:只追加,上面的一行没动(见 AddLookData)
        var lookImages = new List<(string Name, byte[] Data)>();
        AddLookData(scripts, lookImages, chrPath, root, jobTag);

        // G-2(跳跃射击)追加的子弹数据:只有 WithShots 造的夹具才有,别的用法这一行什么也不做
        AddShotData(scripts, lookImages, chrPath, root, jobTag);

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
        File.WriteAllBytes(Path.Combine(Root, "ImagePacks2", "b_g1b.npk"), TestData.BuildNpk(lookImages));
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

        /// <summary>分隔符(如逗号):不是字符串值,但 Text 非空——读动作路径时必须按种类跳过它,而不是只看 Text。</summary>
        public Script Sep(string text)
        {
            _tokens.Add(((byte)TokenType.Separator, _owner.Intern(text)));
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

    /// <summary>M3b-2b:没有任何框的站立动画(两帧各 100 毫秒、循环):头顶高度读不到受击框。</summary>
    private static byte[] BuildBareBlobAni()
    {
        var specs = new List<TestData.AniFrameSpec>();
        for (int k = 0; k < 2; k++)
        {
            var f = new TestData.AniFrameSpec { ImageIndex = 0, FrameIndex = k, X = -10, Y = -20 };
            f.Props.Add((12, TestData.LE32(100)));
            specs.Add(f);
        }
        return TestData.BuildAni(new[] { "Monster/Blob/Blob.img" }, new (ushort, byte[])[] { (0, new byte[] { 1 }) }, specs);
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

    // ====================================================================== G-1b:副本里穿服务端下发的武器与时装的合成数据
    // 全部追加在夹具原有数据之外:新的装备脚本(g1b_*.equ)、新的图包(b_g1b.npk)、新的物品编号;角色脚本只在末尾追加了武器命中与武器声音两个标签,
    // 它们下标 0 的那一项与"根本没有这两个标签"时取到的值逐项相同(命中停顿 0、倍率 -1、静音),所以夹具原来的用法(G-1 的整套测试)行为一点没变。
    // 物品登记在 BuildLookGameData 造的合成物品目录里(编号从 LookCodeBase 起),物品路径就是装备脚本在本夹具 PVF 里的路径。

    /// <summary>合成物品目录里的物品编号从这个数起。</summary>
    public const int LookCodeBase = 970000;

    /// <summary>角色脚本 [weapon hit info] 下标 1 那一项的命中停顿毫秒数与命中延迟倍率(下标 0 是"中性"的:停顿 0、倍率 -1)。</summary>
    public const int GunStunMs = 44;

    public const float GunDelayRate = 0.5f;

    /// <summary>角色脚本 [weapon wav] 下标 1 那一块的四个声音标签:挥动 A、挥动 B、命中 A、命中 B(下标 0 那一块是空的)。</summary>
    public static readonly string[] GunSounds = { "sw_a", "sw_b", "hit_a", "hit_b" };

    /// <summary>被截断的装备脚本(有标记流的魔数,正文却不是 5 的倍数):读它时解析器抛格式错误。</summary>
    private static readonly byte[] TruncatedScript = { 0xB0, 0xD0, 0x01, 0x02, 0x03 };

    private string _lookRoot;

    /// <summary>合成物品目录里的一件装备:物品编号、部位(时装 0 到 9、武器 10,也是服务端的槽号)、装备类型标签与脚本路径(完整的 PVF 路径)。</summary>
    public sealed class LookItem
    {
        internal LookItem(int code, int part, string type, string equPath)
        {
            Code = code;
            Part = part;
            Type = type;
            EquPath = equPath;
        }

        public int Code { get; }

        public int Part { get; }

        public string Type { get; }

        public string EquPath { get; }

        /// <summary>M3a(A):物品目录里这件装备的 <c>[attack speed]</c>(千分整数);0 是不写这个标签(绝大多数装备)。</summary>
        public int AttackSpeed { get; internal set; }
    }

    /// <summary>登记进合成物品目录的全部装备(<see cref="BuildLookGameData"/> 用)。</summary>
    public IReadOnlyList<LookItem> LookItems { get; private set; }

    /// <summary>读"副本里用到的全部动作"的小角色脚本(只给动作集合的读取测试用,没有登记进 character.lst):各标签的写法见 <see cref="AddLookData"/>。</summary>
    public string SetChrPath { get; private set; }

    /// <summary>变异补测:同一批小角色动画里的两份:一份读得到、有两帧各 100 毫秒(正对照),一份只有一帧、帧时长 0(读得到但没有时长)。</summary>
    public string TwoFrameAnimationPath { get; private set; }

    public string ZeroLengthAnimationPath { get; private set; }

    // ---- 武器(部位 10)。图片按文件名在武器根目录下找:层名 gunb = 种类 gun + 字母 b,文件 gun<B 四位>b.img

    /// <summary>两层(gunb、gunc)、都是两帧;[sub type] 1(命中表里是停顿 44、倍率 0.5 的那一项,声音四个都有);脚本写了 [equipment physical attack] 777。</summary>
    public LookItem GunA { get; private set; }

    /// <summary>一层、两帧;[sub type] 0(命中表与声音表里都是"中性"项:停顿 0、倍率 -1、静音),所以穿它与空手在战斗里没有区别。</summary>
    public LookItem GunNeutral { get; private set; }

    /// <summary>一层、两帧;[sub type] 5(超出命中表与声音表的下标:武器相关常量读不到,按空手时的值)。</summary>
    public LookItem GunNoConst { get; private set; }

    /// <summary>一层、只有一帧:城镇里画得出来(第 0 帧在),副本里放不全(别的动作要第 1 帧)。</summary>
    public LookItem GunShort { get; private set; }

    /// <summary>图片没放进图包:城镇与副本都画不出来。</summary>
    public LookItem GunNoImage { get; private set; }

    /// <summary>脚本被截断:读它抛格式错误(按"读不出来"处理)。</summary>
    public LookItem GunTruncated { get; private set; }

    /// <summary>图包里的图片是被截断的 IMG(有 IMG 的魔数,内容读不出):读第 0 帧时抛格式错误,不是 <see cref="Dnf.Data.DnfFormatException"/> 以外的异常也一样要被外观链拦住。</summary>
    public LookItem GunCorrupt { get; private set; }

    /// <summary>两层:gunb 两帧、gunc 只有一帧(整件要每一层都齐才算画得全)。</summary>
    public LookItem GunHalf { get; private set; }

    /// <summary>两层,与 <see cref="GunHalf"/> 反过来:gunb 只有一帧、gunc 两帧(缺的是第一层,最后一层齐)。</summary>
    public LookItem GunHalfFirst { get; private set; }

    // ---- 时装

    /// <summary>帽子,两层(cap_a 键 3000、cap_b 键 3100),各两帧。</summary>
    public LookItem CapA { get; private set; }

    /// <summary>头发(与基础外观里的默认头发同部位,穿上后原位替换),一层 hair_a 键 2222。</summary>
    public LookItem HairB { get; private set; }

    /// <summary>脸,一层 face_a 键 1500。</summary>
    public LookItem FaceA { get; private set; }

    /// <summary>上衣,两层(coat_a 键 1111、coat_b 键 1112),各两帧;脚本写了 [equipment physical attack] 50(时装的数值不进攻击面板)。</summary>
    public LookItem CoatA { get; private set; }

    /// <summary>另一件上衣(换上衣用):一层 coat_a 键 1111。</summary>
    public LookItem CoatB { get; private set; }

    /// <summary>裤子,一层 pants_a 键 800。</summary>
    public LookItem PantsA { get; private set; }

    /// <summary>鞋,一层 shoes_a 键 700。</summary>
    public LookItem ShoesA { get; private set; }

    /// <summary>胸饰:图片没放进图包(城镇与副本都画不出来)。</summary>
    public LookItem BreastNoImage { get; private set; }

    /// <summary>腰饰,一层 waist_a 键 900、只有一帧:城镇里画得出来,副本里放不全。</summary>
    public LookItem WaistShort { get; private set; }

    /// <summary>皮肤,换上编号 9 的身体图(两帧)。</summary>
    public LookItem SkinA { get; private set; }

    /// <summary>皮肤,身体图编号 8,只有一帧(副本里放不全)。</summary>
    public LookItem SkinShort { get; private set; }

    /// <summary>皮肤,身体图编号 7,图包里没有这张图。</summary>
    public LookItem SkinNoImage { get; private set; }

    /// <summary>帽子脚本被截断:读它抛格式错误。</summary>
    public LookItem CapTruncated { get; private set; }

    /// <summary>灵气(部位 9),一层 aurora_a,图包里的图片是被截断的 IMG:读它时抛格式错误。</summary>
    public LookItem AuroraCorrupt { get; private set; }

    /// <summary>戒指(装备栏部位 <see cref="Dnf.Game.EquipmentParts.Ring"/>):不是武器也不是时装,脚本写了 [equipment physical attack] 33;只在"装备版本变而外观清单不变"与攻击面板的测试里用。</summary>
    public LookItem RingA { get; private set; }

    /// <summary>"帧数梯度"装备的脚本路径:腰饰,单层,图片恰有 <paramref name="frames"/> 帧(1 到 11);动作覆盖规则的边界测试用,不进物品目录。</summary>
    public string RangeEquPath(int frames)
    {
        return _lookRoot + "/avatar/waist/g1b_range" + frames.ToString("D2") + ".equ";
    }

    private void AddLookData(List<(string Name, byte[] Data)> scripts, List<(string Name, byte[] Data)> images, string chrPath, string root, string jobTag)
    {
        _lookRoot = root;
        string weaponRoot = AvatarImageRoot.Substring(0, AvatarImageRoot.LastIndexOf('/')) + "/weapon/gun";
        var items = new List<LookItem>();

        LookItem Add(int offset, int part, string type, string dir, string file, int a, int b, (int Key, string Name)[] layers,
            int subType = -1, int attack = 0, byte[] raw = null)
        {
            string equPath = root + "/" + dir + "/" + file;
            Script s = NewScript().Tag("[equipment type]").Str(type).Tag("[animation job]").Str(jobTag).Tag("[variation]").Int(a, b);
            if (layers.Length > 0)
            {
                s.Tag("[layer variation]");
                foreach ((int key, string name) in layers)
                {
                    s.Int(key).Str(name);
                }
            }
            if (attack > 0)
            {
                s.Tag("[equipment physical attack]").Int(attack, 0);
            }
            if (subType >= 0)
            {
                s.Tag("[sub type]").Int(subType);
            }
            scripts.Add((equPath, raw ?? s.Build()));
            var item = new LookItem(LookCodeBase + offset, part, type, equPath);
            items.Add(item);
            return item;
        }

        void Img(string path, int frames, int r, int g, int b) => images.Add((path, BuildFramesImg(frames, r, g, b)));
        void Corrupt(string path) => images.Add((path, BuildFramesImg(2, 9, 9, 9).Take(20).ToArray()));
        string Av(string part, string file) => AvatarImageRoot + "/" + part + "/" + file;
        (int, string)[] None = Array.Empty<(int, string)>();

        // 武器
        GunA = Add(1, 10, "[weapon]", "weapon/gun", "g1b_gun_a.equ", 3, 2, new[] { (2000, "gunb"), (2100, "gunc") }, subType: 1, attack: 777);
        Img(weaponRoot + "/gun0002b.img", 2, 200, 100, 100);
        Img(weaponRoot + "/gun0002c.img", 2, 100, 100, 200);
        GunNeutral = Add(2, 10, "[weapon]", "weapon/gun", "g1b_gun_b.equ", 3, 3, new[] { (2000, "gunb") }, subType: 0);
        Img(weaponRoot + "/gun0003b.img", 2, 150, 150, 50);
        GunNoConst = Add(3, 10, "[weapon]", "weapon/gun", "g1b_gun_c.equ", 3, 4, new[] { (2000, "gunb") }, subType: 5);
        Img(weaponRoot + "/gun0004b.img", 2, 50, 150, 150);
        GunShort = Add(4, 10, "[weapon]", "weapon/gun", "g1b_gun_short.equ", 3, 5, new[] { (2000, "gunb") }, subType: 1);
        Img(weaponRoot + "/gun0005b.img", 1, 90, 90, 90);
        GunNoImage = Add(5, 10, "[weapon]", "weapon/gun", "g1b_gun_noimg.equ", 3, 6, new[] { (2000, "gunb") }, subType: 1);
        GunTruncated = Add(6, 10, "[weapon]", "weapon/gun", "g1b_gun_trunc.equ", 3, 7, None, raw: TruncatedScript);
        GunCorrupt = Add(7, 10, "[weapon]", "weapon/gun", "g1b_gun_corrupt.equ", 3, 8, new[] { (2000, "gunb") }, subType: 1);
        Corrupt(weaponRoot + "/gun0008b.img");
        GunHalf = Add(8, 10, "[weapon]", "weapon/gun", "g1b_gun_half.equ", 3, 9, new[] { (2000, "gunb"), (2100, "gunc") }, subType: 0);
        Img(weaponRoot + "/gun0009b.img", 2, 120, 60, 60);
        Img(weaponRoot + "/gun0009c.img", 1, 60, 60, 120);
        // 与 GunHalf 反过来:第一层(gunb)只有一帧、最后一层(gunc)两帧——"并集"与"只看最后一层"在它上面分得开
        GunHalfFirst = Add(26, 10, "[weapon]", "weapon/gun", "g1b_gun_halfb.equ", 3, 10, new[] { (2000, "gunb"), (2100, "gunc") }, subType: 0);
        Img(weaponRoot + "/gun0010b.img", 1, 70, 70, 70);
        Img(weaponRoot + "/gun0010c.img", 2, 70, 70, 140);

        // 时装
        CapA = Add(11, 0, "[hat avatar]", "avatar/cap", "g1b_cap_a.equ", 1, 2, new[] { (3000, "cap_a"), (3100, "cap_b") });
        Img(Av("cap", "gt_cap0102a.img"), 2, 220, 30, 30);
        Img(Av("cap", "gt_cap0102b.img"), 2, 30, 220, 30);
        HairB = Add(12, 1, "[hair avatar]", "avatar/hair", "g1b_hair_b.equ", 0, 4, new[] { (2222, "hair_a") });
        Img(Av("hair", "gt_hair0004a.img"), 2, 30, 30, 220);
        FaceA = Add(13, 2, "[face avatar]", "avatar/face", "g1b_face_a.equ", 0, 3, new[] { (1500, "face_a") });
        Img(Av("face", "gt_face0003a.img"), 2, 220, 220, 30);
        CoatA = Add(14, 3, "[coat avatar]", "avatar/coat", "g1b_coat_a.equ", 1, 6, new[] { (1111, "coat_a"), (1112, "coat_b") }, attack: 50);
        Img(Av("coat", "gt_coat0106a.img"), 2, 30, 220, 220);
        Img(Av("coat", "gt_coat0106b.img"), 2, 220, 30, 220);
        CoatB = Add(15, 3, "[coat avatar]", "avatar/coat", "g1b_coat_b.equ", 1, 7, new[] { (1111, "coat_a") });
        Img(Av("coat", "gt_coat0107a.img"), 2, 120, 220, 120);
        PantsA = Add(16, 4, "[pants avatar]", "avatar/pants", "g1b_pants_a.equ", 2, 1, new[] { (800, "pants_a") });
        Img(Av("pants", "gt_pants0201a.img"), 2, 100, 100, 220);
        ShoesA = Add(17, 5, "[shoes avatar]", "avatar/shoes", "g1b_shoes_a.equ", 2, 2, new[] { (700, "shoes_a") });
        Img(Av("shoes", "gt_shoes0202a.img"), 2, 220, 100, 100);
        BreastNoImage = Add(18, 6, "[breast avatar]", "avatar/breast", "g1b_breast_noimg.equ", 1, 2, new[] { (950, "breast_a") });
        WaistShort = Add(19, 7, "[waist avatar]", "avatar/waist", "g1b_waist_short.equ", 1, 1, new[] { (900, "waist_a") });
        Img(Av("waist", "gt_waist0101a.img"), 1, 180, 180, 60);
        SkinA = Add(20, 8, "[skin avatar]", "avatar/skin", "g1b_skin_a.equ", 0, 9, None);
        Img(Av("skin", "gt_body0009.img"), 2, 230, 170, 120);
        SkinShort = Add(21, 8, "[skin avatar]", "avatar/skin", "g1b_skin_short.equ", 0, 8, None);
        Img(Av("skin", "gt_body0008.img"), 1, 230, 170, 130);
        SkinNoImage = Add(22, 8, "[skin avatar]", "avatar/skin", "g1b_skin_noimg.equ", 0, 7, None);
        CapTruncated = Add(23, 0, "[hat avatar]", "avatar/cap", "g1b_cap_trunc.equ", 1, 3, None, raw: TruncatedScript);
        AuroraCorrupt = Add(24, 9, "[aurora avatar]", "avatar/aurora", "g1b_aurora_corrupt.equ", 0, 5, new[] { (400, "aurora_a") });
        Corrupt(Av("aurora", "gt_aurora0005a.img"));

        // 戒指:装备栏里的非武器装备(装备版本变、武器与时装清单不变的那种变化;攻击面板里它的数值要算)
        RingA = Add(25, Dnf.Game.EquipmentParts.Ring, "[ring]", "ring", "g1b_ring_a.equ", 1, 1, None, attack: 33);
        LookItems = items;

        // 帧数梯度:腰饰、单层,图片恰有 n 帧(n = 1 到 11),变体 (7, n) → gt_waist07<n 两位>a.img
        for (int n = 1; n <= 11; n++)
        {
            scripts.Add((RangeEquPath(n), NewScript().Tag("[equipment type]").Str("[waist avatar]").Tag("[animation job]").Str(jobTag)
                .Tag("[variation]").Int(7, n).Tag("[layer variation]").Int(900).Str("waist_a").Build()));
            Img(Av("waist", "gt_waist07" + n.ToString("D2") + "a.img"), n, 100, 100, 100);
        }

        // 角色脚本末尾追加武器命中表与武器声音表(见上面的说明):下标 0 中性,下标 1 是停顿 GunStunMs、倍率 GunDelayRate、四个声音都有的那一种
        byte[] extra = NewScript()
            .Tag("[weapon hit info]")
            .Str("[cut]", "[no blood]").Int(0).Float(-1f, 0f, 0f)
            .Str("[blow]", "[blood]").Int(GunStunMs).Float(GunDelayRate, 0.25f, 0.75f)
            .Tag("[weapon wav]")
            .Tag("[weapon wav]").Str(GunSounds)
            .Build();
        int chrAt = scripts.FindIndex(t => t.Name == chrPath);
        byte[] chrBytes = scripts[chrAt].Data;
        var merged = new byte[chrBytes.Length + extra.Length - 2];
        Buffer.BlockCopy(chrBytes, 0, merged, 0, chrBytes.Length);
        Buffer.BlockCopy(extra, 2, merged, chrBytes.Length, extra.Length - 2);
        scripts[chrAt] = (chrPath, merged);

        // 小角色脚本:动作集合的读取规则(第一行、第一个非空动画、攻击取全部、读不出或没有帧的当不存在、坐下与技能动作不算)
        string animDir = ChrDir + "animation/";
        string bodyImage = Av("skin", "gt_body0000.img");
        SetChrPath = ChrDir + "g1bset.chr";
        // 每个标签都写了不止一个动画(除 attack 外只该取第一个非空的那个;每个标签的第二个动画与第一个不同,多取一个就会多出一个动作)
        scripts.Add((SetChrPath, NewScript()
            .Tag("[rest motion]").Str("animation/g1b_a.ani", "animation/g1b_c.ani")
            .Tag("[waiting motion]").Str("", "animation/g1b_c.ani", "animation/g1b_a.ani")
            .Tag("[move motion]").Str("animation/g1b_missing.ani", "animation/g1b_a.ani")
            .Tag("[dash motion]").Str("animation/g1b_empty.ani", "animation/g1b_a.ani")
            .Tag("[attack motion]").Str("animation/g1b_a.ani", "animation/g1b_missing.ani", "animation/g1b_c.ani")
            .Tag("[dashattack motion]").Str("animation/g1b_a.ani", "animation/g1b_c.ani")
            .Tag("[jump motion]").Str("animation/g1b_a.ani", "animation/g1b_c.ani")
            .Tag("[jump motion]").Str("animation/g1b_c.ani", "animation/g1b_a.ani")
            .Tag("[jumpattack motion]").Str("animation/g1b_c.ani", "animation/g1b_a.ani")
            .Tag("[buff motion]").Str("animation/g1b_c.ani", "animation/g1b_a.ani")
            .Tag("[damage motion 1]").Str("animation/g1b_a.ani", "animation/g1b_c.ani")
            .Tag("[damage motion 2]").Str("animation/g1b_c.ani", "animation/g1b_a.ani")
            .Tag("[down motion]").Sep(",").Str("animation/g1b_a.ani", "animation/g1b_c.ani")
            .Tag("[sit motion]").Str("animation/g1b_a.ani")
            .Tag("[etc motion]").Str("animation/g1b_c.ani")
            .Build()));
        scripts.Add((animDir + "g1b_a.ani", BuildAni(bodyImage, false, (3, 100, false, null), (2, 100, false, null), (3, 100, false, null))));
        scripts.Add((animDir + "g1b_c.ani", BuildAni(bodyImage, false, (7, 100, false, null), (0, 100, false, null))));
        scripts.Add((animDir + "g1b_empty.ani", BuildAni(bodyImage, false)));
        TwoFrameAnimationPath = animDir + "g1b_c.ani";
        ZeroLengthAnimationPath = animDir + "g1b_zero.ani";
        scripts.Add((ZeroLengthAnimationPath, BuildAni(bodyImage, false, (3, 0, false, null))));
    }

    /// <summary>n 帧的 IMG,每帧 2×2 不透明(帧间只差红色一级,颜色编的)。</summary>
    private static byte[] BuildFramesImg(int frameCount, int r, int g, int b)
    {
        var frames = new List<TestData.ImgFrameSpec>();
        for (int k = 0; k < frameCount; k++)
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

    /// <summary>
    /// 合成物品目录(游戏数据):职业 0 的占位角色脚本、经验表、技能点表(联网进度要它们)与 <see cref="LookItems"/> 里每件装备的类型和可用职业;
    /// 物品路径就是装备脚本在本夹具 PVF 里的路径,所以按物品读出来的外观脚本就是上面造的那些。内存里的脚本集合,不落盘。
    /// </summary>
    public Dnf.Game.GameData BuildLookGameData()
    {
        var pool = new List<string>();
        var source = new Dnf.Script.MemoryScriptSource();

        int Intern2(string text)
        {
            int at = pool.IndexOf(text);
            if (at < 0)
            {
                pool.Add(text);
                at = pool.Count - 1;
            }
            return at;
        }

        (byte Type, int Value) Tag(string text) => (TagType, Intern2(text));
        (byte Type, int Value) Str(string text) => (StrType, Intern2(text));
        (byte Type, int Value) Int(int value) => (IntType, value);
        void Put(string path, params (byte Type, int Value)[] tokens) => source.AddBytes(path, TestData.BuildTokenScript(tokens));

        Put(Dnf.Game.GameData.CharacterListPath, Int(Dnf.Game.EquipRules.SwordmanJob), Str("swordman/test.chr"));
        if (Shots != null && Shots.AttackSkills)
        {
            // M5a:联网主角(退回鬼剑士的角色脚本)的初始值:生命 1000、魔法 HeroMp(没有魔法恢复速度,所以魔法只减不增,"耗蓝一次"看得准)
            Put("character/swordman/test.chr", Tag("[job]"), Str("[swordman]"), Tag("[initial value]"), Tag("[HP MAX]"), Int(1000), Tag("[MP MAX]"), Int(AttackSkillData.HeroMp));
        }
        else
        {
            Put("character/swordman/test.chr", Tag("[job]"), Str("[swordman]"));
        }
        Put(Dnf.Game.ExpTable.Path, Enumerable.Range(1, 99).Select(i => Int(i * 100)).ToArray());
        var spTable = new List<(byte Type, int Value)> { Tag("[sp table]") };
        for (int level = 1; level <= 60; level++)
        {
            spTable.Add(Int(level));
            spTable.Add(Int(3));
        }
        Put(Dnf.Game.SpTable.Path, spTable.ToArray());

        var list = new List<(byte Type, int Value)>();
        foreach (LookItem item in LookItems)
        {
            list.Add(Int(item.Code));
            list.Add(Str(item.EquPath.Substring("equipment/".Length)));
            if (item.AttackSpeed != 0)
            {
                Put(item.EquPath, Tag("[equipment type]"), Str(item.Type), Int(0), Tag("[attack speed]"), Int(item.AttackSpeed), Tag("[usable job]"), Str("[all]"));
            }
            else
            {
                Put(item.EquPath, Tag("[equipment type]"), Str(item.Type), Int(0), Tag("[usable job]"), Str("[all]"));
            }
        }
        Put(Dnf.Game.ItemCatalog.EquipmentListPath, list.ToArray());

        // M5a:枪手主动技能第一批的技能目录(职业 2 与 5 的技能列表与两个 .skl);别的规格不放,这份数据逐字节不变
        if (Shots != null && Shots.AttackSkills)
        {
            AddAttackSkillCatalog(Intern2, Put);
        }

        // 字符串表最后生成(标记流里存的是它的序号)
        source.AddBytes(Dnf.Game.GameData.StringTablePath, TestData.BuildStringTable(pool.Select(s => Encoding.ASCII.GetBytes(s)).ToList()));
        return new Dnf.Game.GameData(source);
    }

    // ====================================================================== G-2:枪手跳跃射击的子弹数据
    // 追加在夹具原有数据之外,只有 WithShots 造的夹具才有(别的用法数据与追加之前逐字节相同):etc 资料表、每把枪的跳射 .ptl、被动对象 .obj 与攻击信息 .atk、
    // 子弹的动画与图、八件合成武器(部位 10,武器 [sub type] 见 GunShots)、角色脚本里空中攻击自己的攻击信息 [jumpattack info]。参数的字面数全在 GunShots 里。

    /// <summary>子弹的图(PVF 里的图包路径;动画里写的是去掉 sprite/ 的写法)。</summary>
    public const string ShotBulletImage = "sprite/gtest/shot/bullet.img";

    [ThreadStatic]
    private static GunShotSpec _pendingShots;

    /// <summary>造夹具时给的子弹数据开关;没给(夹具原来的用法)是 null。</summary>
    public GunShotSpec Shots { get; private set; }

    /// <summary>标准枪的武器,下标 = 武器 [sub type](0 到 4);没有子弹数据时是 null。</summary>
    public IReadOnlyList<LookItem> ShotGuns { get; private set; }

    /// <summary>武器 [sub type] 是 <see cref="GunShots.MissingFileSubType"/>:资料表里有这一行,可是行里写的 .ptl 文件不存在。</summary>
    public LookItem ShotGunMissingFile { get; private set; }

    /// <summary>武器 [sub type] 是 <see cref="GunShots.FallbackSubType"/>:被动对象没有 [attack info],子弹用空中攻击自己的。</summary>
    public LookItem ShotGunFallback { get; private set; }

    /// <summary>武器 [sub type] 是 <see cref="GunShots.StationarySubType"/>:跳射 .ptl 没有任何轴的运动,子弹留在枪口直到寿命到了。</summary>
    public LookItem ShotGunStationary { get; private set; }

    /// <summary>武器 [sub type] 是 <see cref="GunShots.NoJumpSlotSubType"/>:资料表里有这一行,可是跳射 .ptl 的槽是空串。</summary>
    public LookItem ShotGunNoJumpSlot { get; private set; }

    /// <summary>武器 [sub type] 是 <see cref="GunShots.CapitalTypeSubType"/>:脚本里 [equipment type] 写的是大写 <c>[WEAPON]</c>。</summary>
    public LookItem ShotGunCapitalType { get; private set; }

    /// <summary>G-2b 追加:武器 [sub type] 是 <see cref="GunShots.SteepSubType"/>:子弹斜着往下打、寿命很长,在寿命到之前就落地消失。</summary>
    public LookItem ShotGunSteep { get; private set; }

    /// <summary>M3a(A)追加:武器 [sub type] 是 <see cref="GunShots.QuickSubType"/>:装备脚本带 <c>[attack speed]</c>(只有 <see cref="GunShotSpec.WithAttackSpeed"/> 的世界有,否则是 null)。</summary>
    public LookItem ShotGunQuick { get; private set; }

    /// <summary>M3a(B)追加:门控缺一条的枪,键是武器 [sub type](<see cref="GunShots.GroundGateSubTypes"/>);只有地面链的规格有,否则是 null。</summary>
    public IReadOnlyDictionary<int, LookItem> GroundGateGuns { get; private set; }

    /// <summary>M3b-1 追加:散布与水平角的特殊枪,键是武器 [sub type](<see cref="GunShots.ScatterSpecialSubTypes"/>);只有 <see cref="GunShotSpec.WithShootingFeel"/> 的世界有,否则是 null。</summary>
    public IReadOnlyDictionary<int, LookItem> ScatterGuns { get; private set; }

    /// <summary>变异补测:武器 [sub type] 是 <see cref="GunShots.GroundFallbackSubType"/>:上射与下射 .ptl 都是"后备"那份,被动对象没有 [attack info];只有地面链的规格有,否则是 null。</summary>
    public LookItem ShotGunGroundFallback { get; private set; }

    /// <summary>变异补测:与主角色脚本同目录的几个小角色脚本,只在 [attack motion] 上不同(动画路径相对它们所在目录):没有普攻、只有一段、两段对调(先 attack2 后 attack1);只有地面链的规格有。</summary>
    public string NoAttackChrPath { get; private set; }

    public string OneAttackChrPath { get; private set; }

    /// <summary>变异补测:第一段普攻只有一帧(沿用主角色脚本里一帧的受击动画)、第二段是 attack2 的小角色脚本;只有地面链的规格有。</summary>
    public string OneFrameFirstSwingChrPath { get; private set; }

    public string SwappedAttackChrPath { get; private set; }

    /// <summary>变异补测:普攻有三段的小角色脚本(attack1、attack2、再来一遍 attack1;挥击 1、挥击 2 取前两段,第三段起手用不到);只有地面链的规格有。</summary>
    public string ThreeAttackChrPath { get; private set; }

    /// <summary>变异补测:第二段普攻动画只有两帧的小角色脚本(挥击 1 用 attack1,挥击 2 用上面"看护动作集合"夹具里那份两帧的动画);只有地面链的规格有。</summary>
    public string TwoFrameSecondSwingChrPath { get; private set; }

    /// <summary>
    /// 带子弹数据的夹具。构造函数的参数表末尾是 params,没法再追加可选参数,所以经线程内的一次性待用参数把开关交给构造函数(造完立刻清掉,不影响别的线程与别的夹具)。
    /// </summary>
    public static GunnerShapedFixture WithShots(GunShotSpec shots, string chrPath, string jobTag, string equipRoot, bool damageModel, params int[] jobs)
    {
        _pendingShots = shots;
        try
        {
            return new GunnerShapedFixture(chrPath, jobTag, equipRoot, false, null, null, damageModel, jobs);
        }
        finally
        {
            _pendingShots = null;
        }
    }

    /// <summary>把 <paramref name="tail"/> 接在 <paramref name="head"/> 后面(两段都是标记流脚本:各带两字节魔数,后一段的魔数不要)。</summary>
    private static byte[] SpliceScripts(byte[] head, byte[] tail)
    {
        var merged = new byte[head.Length + tail.Length - 2];
        Buffer.BlockCopy(head, 0, merged, 0, head.Length);
        Buffer.BlockCopy(tail, 2, merged, head.Length, tail.Length - 2);
        return merged;
    }

    /// <summary>子弹的 .ani:<paramref name="frames"/> 帧(默认两帧)各 100 毫秒、<paramref name="loop"/> 为真时循环,每帧一块框(子弹的是攻击框类型 15);帧偏移 (-3, -4)。</summary>
    private static byte[] BuildShotAni(string image, (ushort Type, int[] Values) attackBox, bool loop = true, int frames = 2)
    {
        var specs = new List<TestData.AniFrameSpec>();
        for (int k = 0; k < frames; k++)
        {
            var f = new TestData.AniFrameSpec { ImageIndex = 0, FrameIndex = k, X = -3, Y = -4 };
            f.Props.Add((12, TestData.LE32(100)));
            f.Boxes.Add(attackBox);
            specs.Add(f);
        }
        return TestData.BuildAni(new[] { image }, loop ? new (ushort, byte[])[] { (0, new byte[] { 1 }) } : new (ushort, byte[])[0], specs);
    }

    /// <summary>M3b-1(B):火光与烟尘的合成 .ani:一帧、<paramref name="delayMs"/> 毫秒、不循环、没有框;帧偏移 (-3, -4)。</summary>
    private static byte[] BuildEffectAni(string image, int delayMs)
    {
        var frame = new TestData.AniFrameSpec { ImageIndex = 0, FrameIndex = 0, X = -3, Y = -4 };
        frame.Props.Add((12, TestData.LE32(delayMs)));
        return TestData.BuildAni(new[] { image }, new (ushort, byte[])[0], new List<TestData.AniFrameSpec> { frame });
    }

    private void AddShotData(List<(string Name, byte[] Data)> scripts, List<(string Name, byte[] Data)> images, string chrPath, string root, string jobTag)
    {
        GunShotSpec spec = _pendingShots;
        if (spec == null)
        {
            return;
        }
        Shots = spec;
        const string objDir = "passiveobject/gtest/";
        const string aniRel = "animation/shot.ani";
        string weaponRoot = AvatarImageRoot.Substring(0, AvatarImageRoot.LastIndexOf('/')) + "/weapon/gun";
        var items = (List<LookItem>)LookItems;
        var objectList = NewScript();

        // 子弹的动画与图:攻击框是一块很高的板(见 GunShots),命中测试不依赖主角发射时离地多高
        scripts.Add((objDir + aniRel, BuildShotAni("Gtest/Shot/Bullet.img", ((ushort)15, new[] { -8, -8, -120, 16, 16, 400 }))));
        images.Add((ShotBulletImage, BuildFramesImg(2, 240, 200, 20)));

        // M3b-1:下一个 Ptl(...) 要带的"范围类型 + 圆锥直径"与水平角(rotation angle 的 x 分量);用一次就清回缺省(不带),别的 .ptl 的字节不变
        string pendingRange = null;
        int pendingVariable = 0;
        int pendingYaw = 0;

        // 一个跳射 .ptl:x 轴直线、速度、俯仰角(rotation angle 的 y 分量)、寿命、可选的落地方式,[object] 里写被动对象编号
        void Ptl(string path, int speed, int pitch, int life, string landing, string objectType, params (string Path, int Arg)[] objects)
        {
            Script s = NewScript().Tag("[x axis]").Tag("[move type]").Str("[straight line]").Tag("[move variable 1]").Int(speed, speed)
                .Tag("[rotation angle]").Int(pendingYaw, pitch, 0);
            pendingYaw = 0;
            if (pendingRange != null)
            {
                s.Tag("[rotation angle range type]").Str(pendingRange).Tag("[rotation angle variable]").Int(pendingVariable, 0);
                pendingRange = null;
                pendingVariable = 0;
            }
            s.Tag("[life time]").Int(life);
            if (landing != null)
            {
                s.Tag("[landing type]").Str(landing);
            }
            if (objectType != null)
            {
                s.Tag("[object type]").Str(objectType);
            }
            if (objects.Length > 0)
            {
                s.Tag("[object]");
                foreach ((string objectPath, int arg) in objects)
                {
                    s.Str(objectPath).Int(arg);
                }
                s.Tag("[/object]");
            }
            scripts.Add((path, s.Build()));
        }

        // 一个被动对象:基础动画(可以指向不存在的文件、可以不写)、攻击信息(可以不写、可以指向不存在的文件)、时限、"动画播完就消失"
        void Obj(string file, int id, string motion, string attack, int limitMs, bool onEnd = false)
        {
            Script s = NewScript();
            if (motion != null)
            {
                s.Tag("[basic motion]").Str(motion);
            }
            if (attack != null)
            {
                s.Tag("[attack info]").Str(attack);
            }
            if (onEnd)
            {
                s.Tag("[object destroy condition]").Str("[on end of animation]");
            }
            else if (limitMs > 0)
            {
                s.Tag("[object destroy condition]").Str("[time limite]").Int(limitMs);
            }
            scripts.Add((objDir + file, s.Build()));
            objectList.Int(id).Str("gtest/" + file);
        }

        LookItem Gun(int subType, string type = "[weapon]", int attackSpeed = 0)
        {
            int b = 30 + subType;                        // 武器图的编号(与既有的 2 到 10 错开),文件 gun<B 四位>b.img
            string equPath = root + "/weapon/gun/g2_gun_" + subType + ".equ";
            Script equ = NewScript().Tag("[equipment type]").Str(type).Tag("[animation job]").Str(jobTag).Tag("[variation]").Int(3, b)
                .Tag("[layer variation]").Int(2000).Str("gunb").Tag("[sub type]").Int(subType);
            if (spec.FormulaBullets && subType >= 0 && subType < 5)
            {
                equ.Tag("[equipment physical attack]").Int(GunShots.FormulaGunPhysicalAttack, 0);      // M4W:五把标准枪带物理攻击(别的规格不写这一项)
            }
            scripts.Add((equPath, equ.Build()));
            images.Add((weaponRoot + "/gun" + b.ToString("D4") + "b.img", BuildFramesImg(2, 100 + subType, 120, 90)));
            var item = new LookItem(LookCodeBase + 40 + subType, 10, type, equPath);
            item.AttackSpeed = attackSpeed;      // M3a(A):装备自带的攻速(千分整数)只登记进合成物品目录(BuildLookGameData),不写进外观用的 .equ
            items.Add(item);
            return item;
        }

        // 资料表的一行(与本机数据同样的块结构);十个整数见 GunShots.RowInts(跳射用到的六个是合成的节奏,别的是编的、看得出没有被解释)
        Script etc = NewScript();
        void Row(int subType, string jumpPtl, string upPtl = null, string downPtl = null, int integerCount = 10)
        {
            // M3a:upPtl/downPtl 缺省是 "particle/gtest/up|down<子类型>.ptl"(与以前一样);integerCount 小于 10 时整数块截短(造"整数读不全"的行)
            int[] ints = GunShots.RowInts(subType, spec.GroundChain);
            if (integerCount < ints.Length)
            {
                ints = ints.Take(integerCount).ToArray();
            }
            etc.Tag("[sub type]").Int(subType).Tag("[integer]").Int(ints).Tag("[/integer]")
                .Tag("[string]").Str(upPtl ?? "particle/gtest/up" + subType + ".ptl", downPtl ?? "particle/gtest/down" + subType + ".ptl", jumpPtl, GunShots.FireSoundA(subType),
                    GunShots.FireSoundB(subType), GunShots.HitSound(subType), GunShots.HeadHitSound(subType)).Tag("[/string]");
        }

        var guns = new LookItem[5];
        for (int k = 0; k < 5; k++)
        {
            int id = GunShots.ObjectIdBase + k;
            if (spec.Feel && GunShots.ScatterJump[k] > 0)
            {
                pendingRange = "[circle]";
                pendingVariable = GunShots.ScatterJump[k];
            }
            Ptl(GunShots.JumpPtl(k), GunShots.Speed[k], GunShots.PitchDegrees[k], GunShots.PtlLifeMs[k], GunShots.VanishOnGround[k] ? "[vanish]" : null, "[passive object]", ("", id));
            Obj("shot" + k + ".obj", id, aniRel, "attackinfo/shot" + k + ".atk", GunShots.ObjectLimitMs[k]);
            Script shotAtk = NewScript().Tag("[damage bonus]").Int(GunShots.Bonus[k]);
            if (spec.FormulaBullets)
            {
                shotAtk.Tag("[weapon damage apply]").Int(1).Tag("[critical hit]").Float(spec.SeedSensitive ? GunShots.SeedCritical : NeverCritical);   // M4W:带武器攻击力、必不暴击(别的规格不写这两项);M4W-F1:种子敏感的规格取中间值
            }
            scripts.Add((objDir + "attackinfo/shot" + k + ".atk", shotAtk.Tag("[damage reaction]").Tag("[damage]").Tag("[push aside]").Int(25).Build()));
            Row(k, GunShots.JumpPtl(k));
            guns[k] = Gun(k);
            if (spec.GroundChain)
            {
                // M3a:上射与下射的 .ptl(速度、俯仰各不相同,落地方式不写 = 穿透;被动对象与这把枪的跳射是同一个)
                if (spec.Feel && GunShots.ScatterUp[k] > 0)
                {
                    pendingRange = "[circle]";
                    pendingVariable = GunShots.ScatterUp[k];
                }
                Ptl(GunShots.UpPtl(k), GunShots.GroundUpSpeed[k], GunShots.GroundUpPitch[k], GunShots.GroundLifeMs, null, "[passive object]", ("", id));
                if (spec.Feel && GunShots.ScatterDown[k] > 0)
                {
                    pendingRange = "[circle]";
                    pendingVariable = GunShots.ScatterDown[k];
                }
                Ptl(GunShots.DownPtl(k), GunShots.GroundDownSpeed[k], GunShots.GroundDownPitch[k], GunShots.GroundLifeMs, null, "[passive object]", ("", id));
            }
        }
        ShotGuns = guns;

        // 行在、.ptl 文件不存在的枪;被动对象没有 [attack info] 的枪(用空中攻击自己的,见下面的 [jumpattack info])
        Row(GunShots.MissingFileSubType, GunShots.MissingPtl);
        ShotGunMissingFile = Gun(GunShots.MissingFileSubType);
        Ptl(GunShots.FallbackPtl, GunShots.FallbackSpeed, 0, GunShots.PtlLifeMs[0], "[vanish]", "[passive object]", ("", GunShots.FallbackObjectId));
        Obj("shotfallback.obj", GunShots.FallbackObjectId, aniRel, null, 0);
        Row(GunShots.FallbackSubType, GunShots.FallbackPtl);
        ShotGunFallback = Gun(GunShots.FallbackSubType);

        // 原地爆发的枪:.ptl 里没有任何轴的运动(与本机数据里手炮的跳射同形),被动对象用第 0 把标准枪的攻击信息
        scripts.Add((GunShots.StationaryPtl, NewScript().Tag("[life time]").Int(GunShots.StationaryLifeMs).Tag("[landing type]").Str("[vanish]")
            .Tag("[object type]").Str("[passive object]").Tag("[object]").Str("").Int(GunShots.StationaryObjectId).Tag("[/object]").Build()));
        Obj("shotstationary.obj", GunShots.StationaryObjectId, aniRel, "attackinfo/shot0.atk", 0);
        Row(GunShots.StationarySubType, GunShots.StationaryPtl);
        ShotGunStationary = Gun(GunShots.StationarySubType);

        // 只给 HeroProjectileTemplate.Load 的单元测试用的 .ptl(不挂武器):每个都读不出子弹,另有一个"第二对才是被动对象"的
        int firstId = GunShots.ObjectIdBase;
        scripts.Add((GunShots.NotHorizontalPtl, NewScript().Tag("[x axis]").Tag("[move type]").Str("[straight line]").Tag("[move variable 1]").Int(800, 800)
            .Tag("[y axis]").Tag("[move type]").Str("[straight line]").Tag("[move variable 1]").Int(100, 100)
            .Tag("[life time]").Int(500).Tag("[object type]").Str("[passive object]").Tag("[object]").Str("").Int(firstId).Tag("[/object]").Build()));
        Ptl(GunShots.ZeroSpeedPtl, 0, 0, 500, "[vanish]", "[passive object]", ("", firstId));
        Ptl(GunShots.AnimationObjectPtl, 800, 0, 500, "[vanish]", "[animation]", ("", firstId));
        Ptl(GunShots.NoObjectPtl, 800, 0, 500, "[vanish]", "[passive object]");
        Ptl(GunShots.UnknownObjectPtl, 800, 0, 500, "[vanish]", "[passive object]", ("", 6999));
        Ptl(GunShots.NoAnimationPtl, 800, 0, 500, "[vanish]", "[passive object]", ("", 6150));
        Obj("badnoani.obj", 6150, "animation/missing.ani", "attackinfo/shot0.atk", 0);
        Ptl(GunShots.NoMotionPtl, 800, 0, 500, "[vanish]", "[passive object]", ("", 6151));
        Obj("badnomotion.obj", 6151, null, "attackinfo/shot0.atk", 0);
        Ptl(GunShots.MissingAtkPtl, 800, 0, 500, "[vanish]", "[passive object]", ("", 6152));
        Obj("badnoatk.obj", 6152, aniRel, "attackinfo/missing.atk", 0);
        Ptl(GunShots.SecondEntryPtl, GunShots.SecondEntrySpeed, GunShots.SecondEntryPitch, GunShots.SecondEntryLifeMs, "[vanish]", "[passive object]",
            ("gtest/a.ani", -1), ("", GunShots.ObjectIdBase + 2));
        // 缺标签的退化(也不挂武器):x 轴直线与速度、被动对象,没有 [rotation angle]、[life time]、[landing type];第 0 把标准枪的被动对象没有时限,第 3 把的有
        foreach (int k in new[] { 0, 3 })
        {
            scripts.Add((GunShots.BarePtl(k), NewScript().Tag("[x axis]").Tag("[move type]").Str("[straight line]").Tag("[move variable 1]").Int(GunShots.BareSpeed, GunShots.BareSpeed)
                .Tag("[object type]").Str("[passive object]").Tag("[object]").Str("").Int(GunShots.ObjectIdBase + k).Tag("[/object]").Build()));
        }

        // ---- G-2 步 6(变异测试暴露的缺口)追加:全是新增的行、.ptl、被动对象与动画,上面那些枪的数据一个字节没动
        // 行在、跳射槽是空串的枪;[equipment type] 写成大写 [WEAPON] 的枪(行里用第 0 把标准枪的 .ptl)
        Row(GunShots.NoJumpSlotSubType, string.Empty);
        ShotGunNoJumpSlot = Gun(GunShots.NoJumpSlotSubType);
        Row(GunShots.CapitalTypeSubType, GunShots.JumpPtl(0));
        ShotGunCapitalType = Gun(GunShots.CapitalTypeSubType, "[WEAPON]");

        // 飞行只沿 y 轴或只沿 z 轴(x 轴不动):读不出子弹
        foreach ((string path, string axis) in new[] { (GunShots.OnlyYPtl, "[y axis]"), (GunShots.OnlyZPtl, "[z axis]") })
        {
            scripts.Add((path, NewScript().Tag(axis).Tag("[move type]").Str("[straight line]").Tag("[move variable 1]").Int(800, 800)
                .Tag("[life time]").Int(500).Tag("[object type]").Str("[passive object]").Tag("[object]").Str("").Int(firstId).Tag("[/object]").Build()));
        }

        // 落地方式写 [slide]、[stop]、[pierce]:都按穿透
        foreach (string kind in GunShots.OtherLandings)
        {
            Ptl(GunShots.LandingPtl(kind), 500, -45, 500, "[" + kind + "]", "[passive object]", ("", firstId));
        }

        // [object] 里两个有效编号(第 1 把与第 4 把标准枪的):取第一个;编号 0 是有效编号(被动对象用第 0 把标准枪的攻击信息)
        Ptl(GunShots.TwoValidPtl, 800, 0, 500, "[vanish]", "[passive object]", ("", GunShots.ObjectIdBase + 1), ("", GunShots.ObjectIdBase + 4));
        Ptl(GunShots.ZeroIdPtl, 800, 0, 500, "[vanish]", "[passive object]", ("", GunShots.ZeroObjectId));
        Obj("shotzero.obj", GunShots.ZeroObjectId, aniRel, "attackinfo/shot0.atk", 0);

        // 基础动画读得到、可是一帧也没有
        scripts.Add((objDir + "animation/empty.ani", BuildShotAni("Gtest/Shot/Bullet.img", ((ushort)15, new[] { -8, -8, -120, 16, 16, 400 }), frames: 0)));
        Ptl(GunShots.NoFramesPtl, 800, 0, 500, "[vanish]", "[passive object]", ("", GunShots.NoFramesObjectId));
        Obj("badnoframes.obj", GunShots.NoFramesObjectId, "animation/empty.ani", "attackinfo/shot0.atk", 0);

        // "动画播完就消失":不循环的两帧动画(总长 200 毫秒)与 [on end of animation];.ptl 寿命 1000 比动画长。另有一个动画循环的同款
        scripts.Add((objDir + "animation/shotend.ani", BuildShotAni("Gtest/Shot/Bullet.img", ((ushort)15, new[] { -8, -8, -120, 16, 16, 400 }), loop: false)));
        Ptl(GunShots.AnimEndPtl, 500, 0, GunShots.AnimEndPtlLifeMs, null, "[passive object]", ("", GunShots.AnimEndObjectId));
        Obj("shotend.obj", GunShots.AnimEndObjectId, "animation/shotend.ani", "attackinfo/shot0.atk", 0, onEnd: true);
        Ptl(GunShots.AnimEndLoopingPtl, 500, 0, GunShots.AnimEndPtlLifeMs, null, "[passive object]", ("", GunShots.AnimEndLoopingObjectId));
        Obj("shotendloop.obj", GunShots.AnimEndLoopingObjectId, aniRel, "attackinfo/shot0.atk", 0, onEnd: true);

        // 攻击框左右不对称的子弹(看得出朝左时的镜像)
        scripts.Add((objDir + "animation/shotasym.ani", BuildShotAni("Gtest/Shot/Bullet.img", ((ushort)15, new[] { -2, -8, -120, 24, 16, 400 }))));
        Ptl(GunShots.AsymPtl, 500, 0, 500, null, "[passive object]", ("", GunShots.AsymObjectId));
        Obj("shotasym.obj", GunShots.AsymObjectId, "animation/shotasym.ani", "attackinfo/shot0.atk", 0);

        // G-2b 追加:只有一帧的子弹动画(循环、带攻击框)
        scripts.Add((objDir + "animation/shotone.ani", BuildShotAni("Gtest/Shot/Bullet.img", ((ushort)15, new[] { -8, -8, -120, 16, 16, 400 }), frames: 1)));
        Ptl(GunShots.SingleFramePtl, 500, 0, 500, "[vanish]", "[passive object]", ("", GunShots.SingleFrameObjectId));
        Obj("shotone.obj", GunShots.SingleFrameObjectId, "animation/shotone.ani", "attackinfo/shot0.atk", 0);

        // G-2b 追加:陡射枪(速度 500、俯仰 −45°、寿命 1000、落地消失):从枪口斜着打到地上,在寿命之前落地(标准的五把没有一把在寿命里落得了地)。行的节奏与第 0 把一样
        Ptl(GunShots.SteepPtl, GunShots.SteepSpeed, GunShots.SteepPitch, GunShots.SteepLifeMs, "[vanish]", "[passive object]", ("", GunShots.SteepObjectId));
        Obj("shotsteep.obj", GunShots.SteepObjectId, aniRel, "attackinfo/shot0.atk", 0);
        Row(GunShots.SteepSubType, GunShots.SteepPtl);
        ShotGunSteep = Gun(GunShots.SteepSubType);

        // M3a(A)追加:快枪(装备脚本带 [attack speed];行的节奏与第 0 把标准枪一样)。只有 WithAttackSpeed 的规格才放,别的世界的资料表与物品一个字节没动
        if (spec.QuickGun)
        {
            Row(GunShots.QuickSubType, GunShots.JumpPtl(0));
            ShotGunQuick = Gun(GunShots.QuickSubType, attackSpeed: GunShots.QuickAttackSpeed);
        }

        // M3b-1追加:散布与水平角的四把特殊枪(只有 WithShootingFeel 的规格才放;行节奏与第 0 把标准枪一样,被动对象用第 0 把的,上射、下射、跳射三份 .ptl 写法相同,速度、俯仰、寿命取第 0 把上射的)
        if (spec.Feel)
        {
            var feel = new Dictionary<int, LookItem>();
            foreach (int subType in GunShots.ScatterSpecialSubTypes)
            {
                foreach (string slot in new[] { "up", "down", "jump" })
                {
                    pendingRange = subType == GunShots.YawSubType ? null : subType == GunShots.ScatterRectangleSubType ? "[rectangle]" : "[circle]";
                    pendingVariable = subType == GunShots.ScatterRectangleSubType ? 9 : subType == GunShots.ScatterTinySubType ? 1 : 0;
                    pendingYaw = subType == GunShots.YawSubType ? GunShots.YawBaseDegrees : 0;
                    Ptl(GunShots.ScatterSpecialPtl(subType, slot), GunShots.GroundUpSpeed[0], GunShots.GroundUpPitch[0], GunShots.GroundLifeMs, null, "[passive object]",
                        ("", GunShots.ObjectIdBase));
                }
                Row(subType, GunShots.ScatterSpecialPtl(subType, "jump"), upPtl: GunShots.ScatterSpecialPtl(subType, "up"), downPtl: GunShots.ScatterSpecialPtl(subType, "down"));
                feel[subType] = Gun(subType);
            }
            ScatterGuns = feel;
        }

        // M3b-1(B)追加:枪口火光(十二个)与火枪烟尘(四个)的合成动画:单帧、不循环、时长编的,图用子弹的图;只有对应开关的规格才放,别的世界的数据一个字节没动
        if (spec.MuzzleFlash)
        {
            foreach (string file in GunShots.FlashFiles)
            {
                scripts.Add((GunShots.FlashDirectory + file, BuildEffectAni("Gtest/Shot/Bullet.img", GunShots.FlashMs)));
            }
        }
        if (spec.MuzzleSmoke)
        {
            foreach (string file in GunShots.SmokeFiles)
            {
                scripts.Add((GunShots.SmokeDirectory + file, BuildEffectAni("Gtest/Shot/Bullet.img", GunShots.SmokeMs)));
            }
        }

        // M3a(B)追加:门控缺一条的五把枪(只有地面链的规格才放;行与第 0 把标准枪同形,只差那一条:下射或上射 .ptl 读不到、整数块只有九个、上射或下射槽是空串)
        if (spec.GroundChain)
        {
            var gate = new Dictionary<int, LookItem>();
            Row(GunShots.GroundNoDownSubType, GunShots.JumpPtl(0), upPtl: GunShots.UpPtl(0), downPtl: GunShots.MissingPtl);
            Row(GunShots.GroundNoUpSubType, GunShots.JumpPtl(0), upPtl: GunShots.MissingPtl, downPtl: GunShots.DownPtl(0));
            Row(GunShots.GroundShortRowSubType, GunShots.JumpPtl(0), upPtl: GunShots.UpPtl(0), downPtl: GunShots.DownPtl(0), integerCount: 9);
            Row(GunShots.GroundEmptyUpSlotSubType, GunShots.JumpPtl(0), upPtl: string.Empty, downPtl: GunShots.DownPtl(0));
            Row(GunShots.GroundEmptyDownSlotSubType, GunShots.JumpPtl(0), upPtl: GunShots.UpPtl(0), downPtl: string.Empty);
            foreach (int subType in GunShots.GroundGateSubTypes)
            {
                gate[subType] = Gun(subType);
            }
            GroundGateGuns = gate;

            // 变异补测:上射与下射都指向"后备"那份 .ptl 的枪(它的被动对象没有 [attack info],地面子弹要沿用空中攻击自己的)
            Row(GunShots.GroundFallbackSubType, GunShots.JumpPtl(0), upPtl: GunShots.FallbackPtl, downPtl: GunShots.FallbackPtl);
            ShotGunGroundFallback = Gun(GunShots.GroundFallbackSubType);

            // 变异补测:只有 [rest motion](读完普攻是 0 段)、只有一段普攻、两段对调的小角色脚本;动画沿用主角色脚本的 attack1 / attack2
            NoAttackChrPath = ChrDir + "g1bnoatk.chr";
            OneAttackChrPath = ChrDir + "g1bone.chr";
            OneFrameFirstSwingChrPath = ChrDir + "g1bone1frame.chr";
            SwappedAttackChrPath = ChrDir + "g1bswap.chr";
            ThreeAttackChrPath = ChrDir + "g1bthree.chr";
            TwoFrameSecondSwingChrPath = ChrDir + "g1btwoframe.chr";
            scripts.Add((NoAttackChrPath, NewScript().Tag("[rest motion]").Str("animation/g1b_a.ani").Build()));
            scripts.Add((OneAttackChrPath, NewScript().Tag("[attack motion]").Str("animation/attack1.ani").Build()));
            scripts.Add((OneFrameFirstSwingChrPath, NewScript().Tag("[attack motion]").Str("animation/damage1.ani").Str("animation/attack2.ani").Build()));
            scripts.Add((SwappedAttackChrPath, NewScript().Tag("[attack motion]").Str("animation/attack2.ani").Str("animation/attack1.ani").Build()));
            scripts.Add((ThreeAttackChrPath, NewScript().Tag("[attack motion]").Str("animation/attack1.ani").Str("animation/attack2.ani").Str("animation/attack1.ani").Build()));
            scripts.Add((TwoFrameSecondSwingChrPath, NewScript().Tag("[attack motion]").Str("animation/attack1.ani").Str("animation/g1b_c.ani").Build()));
        }

        // 可破坏的木桶(与出口那个空壳物件不同,放在 breakableobject 目录下):打 1 下就碎。基础动画一帧带受击框(类型 14)
        const string crateDir = "passiveobject/mapobject/breakableobject/";
        scripts.Add((crateDir + "gcrate.obj", NewScript()
            .Tag("[width]").Int(20, 20).Tag("[layer]").Str("[normal]").Tag("[pass type]").Str("[do not pass]")
            .Tag("[basic motion]").Str("animation/gstand.ani")
            .Tag("[int data]").Int(1, 1, 1, 0, 0, 30, 1).Tag("[/int data]")
            .Tag("[string data]").Str("", "", "", "", GunShots.CrateHitSound, GunShots.CrateCrashSound).Tag("[/string data]").Build()));
        scripts.Add((crateDir + "animation/gstand.ani", BuildShotAni("Gtest/Shot/Bullet.img", ((ushort)14, new[] { -10, -6, 0, 40, 12, 60 }), frames: 1)));
        objectList.Int(GunShots.CrateObjectId).Str("MapObject/BreakableObject/GCrate.obj");

        // 编号 −1 也有一行(指向第 0 把标准枪的被动对象):−1 是"没写被动对象编号"的哨兵值,读 .ptl 时不能拿它去查表
        objectList.Int(-1).Str("gtest/shot0.obj");

        // 资料表本身(可以不放:读不到资料表的世界)
        if (spec.EtcFile)
        {
            scripts.Add((Dnf.Game.GunInfoTable.Path, etc.Build()));
        }

        // M5a 追加:枪手主动技能第一批的合成数据(只有 WithAttackSkills 一类的规格才放;对象行要在下面的追加之前进 objectList)
        if (spec.AttackSkills)
        {
            string attackBodyImage = "Character/" + ChrDir.Substring("character/".Length).TrimEnd('/') + "/Equipment/Avatar/skin/gt_body0000.img";
            AddAttackSkillData(scripts, objectList, chrPath, attackBodyImage);
        }

        // passiveobject.lst 末尾追加上面的被动对象(出口物件那十行不动)
        int listAt = scripts.FindIndex(t => t.Name == "passiveobject/passiveobject.lst");
        scripts[listAt] = (scripts[listAt].Name, SpliceScripts(scripts[listAt].Data, objectList.Build()));

        // 空中攻击自己的攻击信息:角色脚本末尾追加 [jumpattack info](加成 JumpAttackBonus,与标准枪的都不同)
        scripts.Add((ChrDir + "attackinfo/jump.atk", NewScript().Tag("[damage bonus]").Int(GunShots.JumpAttackBonus).Tag("[damage reaction]").Tag("[damage]")
            .Tag("[push aside]").Int(10).Build()));
        int chrAt = scripts.FindIndex(t => t.Name == chrPath);
        scripts[chrAt] = (chrPath, SpliceScripts(scripts[chrAt].Data, NewScript().Tag("[jumpattack info]").Str("attackinfo/jump.atk").Build()));
        if (spec.AttackSpeedBase > 0)
        {
            // M3a(A)追加:角色脚本的攻速底数 [attack speed](整数);别的规格不写,角色脚本逐字节不变
            chrAt = scripts.FindIndex(t => t.Name == chrPath);
            scripts[chrAt] = (chrPath, SpliceScripts(scripts[chrAt].Data, NewScript().Tag("[attack speed]").Int(spec.AttackSpeedBase).Build()));
        }

        // ---- G-2b 追加:跳射的四个动作(角色脚本的 [etc motion] 下标 5 到 8;下标 0 到 4 是读不到的占位路径)与女性两个系数的小表。动作里都没有攻击框
        if (spec.AirMotions)
        {
            string dirName = ChrDir.Substring("character/".Length).TrimEnd('/');
            string bodyImage = "Character/" + dirName + "/Equipment/Avatar/skin/gt_body0000.img";
            string animDir = ChrDir + "animation/";
            scripts.Add((animDir + "gs_ready.ani", BuildAni(bodyImage, false, (0, GunShots.ReadyHoldMs, true, null))));
            scripts.Add((animDir + "gs_right.ani", BuildAni(bodyImage, false, (0, GunShots.HandFrameMs, true, null), (1, GunShots.HandFrameMs, true, null))));
            scripts.Add((animDir + "gs_left.ani", BuildAni(bodyImage, false, (1, GunShots.HandFrameMs, true, null), (0, GunShots.HandFrameMs, true, null))));
            scripts.Add((animDir + "gs_end.ani", BuildAni(bodyImage, false, (0, GunShots.EndFrameMs, true, null), (1, GunShots.EndFrameMs, true, null))));
            chrAt = scripts.FindIndex(t => t.Name == chrPath);
            // G-2b 变异测试补的缺口:spec.BrokenAirMotion(5 到 8)那一个动作写成读不到的路径,另外三个照常
            string Etc(int index, string path) => spec.BrokenAirMotion == index ? "animation/gs_missing.ani" : path;
            // M3a(B):地面链的规格把下标 0 到 4 换成读得到的五个动作(spec.BrokenGroundMotion 那一个写成读不到的路径);别的规格仍是读不到的占位
            string[] ground = { "animation/gs_pad0.ani", "animation/gs_pad1.ani", "animation/gs_pad2.ani", "animation/gs_pad3.ani", "animation/gs_pad4.ani" };
            if (spec.GroundChain)
            {
                string[] files = { GunShots.ShootAUpAni, GunShots.ShootADownAni, GunShots.ShootBUpAni, GunShots.ShootBDownAni, GunShots.ReloadAni };
                for (int g = 0; g < 4; g++)
                {
                    // 四帧:首帧定住(时长 = 定住 + 1 到 4,分得出是哪一个)、帧 1 与帧 2 是放行之后的动作、末帧定住;
                    // 真数据的射击动作没有攻击框,这里只给"连发 A 上射"的帧 1、帧 2 各放一个宽框(虚构的:比挥击 1 的框伸得远),用来证明射击步里近战判定根本不看动画里的框
                    // (见 TownHero.GroundShotStrikeless:站在宽框里、挥击 1 的框够不着的怪物,只会被子弹打到)
                    (ushort Type, int[] Values)? trap = g == 0 ? WideStrikeBox : ((ushort Type, int[] Values)?)null;
                    int hold = GunShots.GroundHoldMs + 1 + g;
                    scripts.Add((ChrDir + files[g], BuildAni(bodyImage, false, (0, hold, true, null), (1, GunShots.GroundShotFrame1Ms, true, trap),
                        (0, GunShots.GroundShotFrame2Ms, true, trap), (1, hold, true, null))));
                }
                // 第 0 段普攻在帧 1(100 到 200 毫秒)也放一个攻击框:挥击 1 走到最后一帧就换步,最后一帧上的框(基础数据里放的那个)永远等不到,这个中间帧的框才打得到怪
                int attack1At = scripts.FindIndex(t => t.Name == animDir + "attack1.ani");
                scripts[attack1At] = (animDir + "attack1.ani", BuildAni(bodyImage, false, (0, Attack1Delays[0], true, null), (1, Attack1Delays[1], true, StrikeBox),
                    (0, Attack1Delays[2], true, StrikeBox)));
                scripts.Add((ChrDir + files[4], BuildAni(bodyImage, false, (0, GunShots.ReloadFrame0Ms, true, null), (1, GunShots.ReloadFrame1Ms, true, null))));
                for (int g = 0; g < 5; g++)
                {
                    ground[g] = spec.BrokenGroundMotion == g ? "animation/gs_missing.ani" : files[g];
                }
            }
            string[] etcPaths = { ground[0], ground[1], ground[2], ground[3], ground[4],
                Etc(5, GunShots.ReadyAni), Etc(6, GunShots.RightAni), Etc(7, GunShots.LeftAni), Etc(8, GunShots.EndAni) };
            if (spec.AttackSkills)
            {
                etcPaths = AttackSkillEtcMotions(etcPaths);      // M5a:补到 S58 的动作下标(其余规格不走这一行,脚本逐字节不变)
            }
            scripts[chrAt] = (chrPath, SpliceScripts(scripts[chrAt].Data, NewScript().Tag("[etc motion]").Str(etcPaths).Build()));
        }
        // ---- M3b-2b 追加:第二种怪物(编号 WideMonsterCode):动画与迷你怪物共用,只多一个 [width](两个奇数);monster.lst 末尾追加一行,迷你怪物那一行不动
        if (spec.AimMonsters)
        {
            int lstAt = scripts.FindIndex(t => t.Name == "monster/monster.lst");
            scripts[lstAt] = (scripts[lstAt].Name, SpliceScripts(scripts[lstAt].Data,
                NewScript().Int(WideMonsterCode).Str("blob/wide.mob").Int(BareMonsterCode).Str("blob/bare.mob").Build()));
            scripts.Add((WideMobPath, NewScript()
                .Tag("[waiting motion]").Str("Animation_Blob/Stay.ani")
                .Tag("[move motion]").Str("Animation_Blob/Move.ani")
                .Tag("[damage motion 1]").Str("Animation_Blob/Damage1.ani")
                .Tag("[damage motion 2]").Str("Animation_Blob/Damage2.ani")
                .Tag("[down motion]").Str("Animation_Blob/Down.ani")
                .Tag("[attack motion]").Str("Animation_Blob/Attack1.ani")
                .Tag("[attack info]").Str("AttackInfo/Attack1.atk").Str("")
                .Tag("[width]").Int(WideMobWidth, WideMobDepth).Build()));
            // 第三种怪物:站立动画没有框(头顶高度读不到受击框),别的与迷你怪物一样
            scripts.Add((BareMobPath, NewScript()
                .Tag("[waiting motion]").Str("Animation_Blob/StayBare.ani")
                .Tag("[move motion]").Str("Animation_Blob/Move.ani")
                .Tag("[damage motion 1]").Str("Animation_Blob/Damage1.ani")
                .Tag("[damage motion 2]").Str("Animation_Blob/Damage2.ani")
                .Tag("[down motion]").Str("Animation_Blob/Down.ani")
                .Tag("[attack motion]").Str("Animation_Blob/Attack1.ani")
                .Tag("[attack info]").Str("AttackInfo/Attack1.atk").Str("").Build()));
            scripts.Add((BlobAnimationDir + "/staybare.ani", BuildBareBlobAni()));
        }
        if (spec.RatesFile)
        {
            scripts.Add((Dnf.Game.GunnerRates.Path, NewScript().Tag("[float]").Str("sl start size rate").Int(2).Str(Dnf.Game.GunnerRates.DrawSpeedKey).Float(GunShots.FemaleDrawSpeedRate)
                .Str(Dnf.Game.GunnerRates.ShootDelayKey).Float(GunShots.FemaleShootDelayRate).Tag("[/float]").Build()));
        }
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
