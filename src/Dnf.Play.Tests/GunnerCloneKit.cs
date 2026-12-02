using System.Text;
using Dnf.Data;
using Dnf.Data.Tests;
using Dnf.Game;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// S-7:枪手形合成世界里的"克隆容器"夹具(副本一侧与联网整局的测试共用;只依赖 <see cref="GunnerShapedFixture"/> 与 <see cref="TestData"/>,所以 Client.Tests 也链接了它)。
/// 克隆容器 = 只有 <c>[equipment type]</c>、没有任何 <c>[animation job]</c> 块的装备脚本(真服进城时十件时装里有九件就是这种透明底座,本职业读它是"没有变体"):
/// 按 <see cref="GunnerGear"/> 放进夹具的素材(<see cref="Gear"/>),再登记进合成物品目录(<see cref="BuildGameData"/>:夹具原有的 <see cref="GunnerShapedFixture.LookItems"/> 加上这几件)。
/// 被指向的那件时装用夹具里原有的:<see cref="GunnerShapedFixture.CapA"/> 与 <see cref="GunnerShapedFixture.CoatA"/>(城镇与副本都画得出来)、
/// <see cref="GunnerShapedFixture.WaistShort"/>(城镇画得出来、副本动作覆盖规则放不全)、<see cref="GunnerShapedFixture.BreastNoImage"/>(图片不在图包里)、
/// <see cref="GunnerShapedFixture.CapTruncated"/>(脚本被截断,读它抛格式错误)。编号、路径全是编的,与原版数据无关。
/// </summary>
internal static class GunnerCloneKit
{
    private const byte TagType = (byte)TokenType.Tag;
    private const byte IntType = (byte)TokenType.Int;
    private const byte StrType = (byte)TokenType.String;

    /// <summary>容器的物品编号从这个数起(夹具原有物品的编号是 <see cref="GunnerShapedFixture.LookCodeBase"/> 起的前三十个以内)。</summary>
    public const int CodeBase = GunnerShapedFixture.LookCodeBase + 500;

    /// <summary>一个目录里没有的物品编号(大而明显是编的)。</summary>
    public const uint UnknownCode = 4242424;

    /// <summary>一个克隆容器:物品编号、部位、装备类型与脚本相对装备根目录的路径。</summary>
    internal readonly struct Box
    {
        public Box(int code, int part, string type, string relativePath)
        {
            Code = code;
            Part = part;
            Type = type;
            RelativePath = relativePath;
        }

        public int Code { get; }

        public int Part { get; }

        public string Type { get; }

        public string RelativePath { get; }
    }

    public static readonly Box Cap = new Box(CodeBase + 1, 0, "[hat avatar]", "avatar/cap/g1b_clone_cap.equ");
    public static readonly Box Coat = new Box(CodeBase + 2, 3, "[coat avatar]", "avatar/coat/g1b_clone_coat.equ");
    public static readonly Box Breast = new Box(CodeBase + 3, 6, "[breast avatar]", "avatar/breast/g1b_clone_breast.equ");
    public static readonly Box Waist = new Box(CodeBase + 4, 7, "[waist avatar]", "avatar/waist/g1b_clone_waist.equ");

    /// <summary>四个容器:帽子(部位 0)、上衣(3)、胸饰(6)、腰饰(7)。</summary>
    public static readonly IReadOnlyList<Box> All = new[] { Cap, Coat, Breast, Waist };

    /// <summary>容器脚本的完整 PVF 路径(小写斜杠;<paramref name="equipRoot"/> 是职业档案的装备根目录)。</summary>
    public static string PathOf(string equipRoot, Box box)
    {
        return equipRoot.TrimEnd('/') + "/" + box.RelativePath;
    }

    /// <summary>四个容器的装备脚本(交给 <see cref="GunnerShapedFixture"/> 构造函数的 gear 参数):只有 <c>[equipment type]</c>,没有动画职业块,数值全为零。</summary>
    public static IReadOnlyList<GunnerGear> Gear(string equipRoot)
    {
        return All.Select(b => new GunnerGear(PathOf(equipRoot, b), b.Type)).ToArray();
    }

    /// <summary>
    /// 合成物品目录(游戏数据):与 <see cref="GunnerShapedFixture.BuildLookGameData"/> 同样的角色脚本、经验表、技能点表,
    /// 登记 <see cref="GunnerShapedFixture.LookItems"/> 里每件装备以及这四个容器(类型 + 可用职业)。路径就是装备脚本在本夹具 PVF 里的路径。
    /// </summary>
    public static GameData BuildGameData(GunnerShapedFixture fx)
    {
        var pool = new List<string>();
        var source = new MemoryScriptSource();

        int Intern(string text)
        {
            int at = pool.IndexOf(text);
            if (at < 0)
            {
                pool.Add(text);
                at = pool.Count - 1;
            }
            return at;
        }

        (byte Type, int Value) Tag(string text) => (TagType, Intern(text));
        (byte Type, int Value) Str(string text) => (StrType, Intern(text));
        (byte Type, int Value) Int(int value) => (IntType, value);
        void Put(string path, params (byte Type, int Value)[] tokens) => source.AddBytes(path, TestData.BuildTokenScript(tokens));

        Put(GameData.CharacterListPath, Int(EquipRules.SwordmanJob), Str("swordman/test.chr"));
        Put("character/swordman/test.chr", Tag("[job]"), Str("[swordman]"));
        Put(ExpTable.Path, Enumerable.Range(1, 99).Select(i => Int(i * 100)).ToArray());
        var spTable = new List<(byte Type, int Value)> { Tag("[sp table]") };
        for (int level = 1; level <= 60; level++)
        {
            spTable.Add(Int(level));
            spTable.Add(Int(3));
        }
        Put(SpTable.Path, spTable.ToArray());

        var list = new List<(byte Type, int Value)>();
        void Register(int code, string equPath, string type)
        {
            list.Add(Int(code));
            list.Add(Str(equPath.Substring("equipment/".Length)));
            Put(equPath, Tag("[equipment type]"), Str(type), Int(0), Tag("[usable job]"), Str("[all]"));
        }

        foreach (GunnerShapedFixture.LookItem item in fx.LookItems)
        {
            Register(item.Code, item.EquPath, item.Type);
        }
        foreach (Box box in All)
        {
            Register(box.Code, PathOf(fx.EquipRoot, box), box.Type);
        }
        Put(ItemCatalog.EquipmentListPath, list.ToArray());

        // 字符串表最后生成(标记流里存的是它的序号)
        source.AddBytes(GameData.StringTablePath, TestData.BuildStringTable(pool.Select(s => Encoding.ASCII.GetBytes(s)).ToList()));
        return new GameData(source);
    }

    // ------------------------------------------------------------------ 联网主角与服务端的装备数据

    /// <summary>联网主角档案:职业 <paramref name="job"/>(等级 20,名字是编的)。</summary>
    public static OnlineHeroProfile OnlineProfile(int job)
    {
        var entry = new OnlineCharacterEntry(9301, Encoding.UTF8.GetBytes("Hero900"), 0, (byte)job, 0, 20, 0, 0, null, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        return OnlineHeroProfile.FromEntry(entry, 0);
    }

    /// <summary>服务端的一条时装槽记录:槽号就是容器的部位,<paramref name="clear"/> 是"清除装扮号"(0 是没有)。</summary>
    public static OnlineItemSlotEntry Entry(Box box, uint clear)
    {
        return new OnlineItemSlotEntry((ushort)box.Part, (uint)box.Code, 1, 0, false, true, 0, 0, clear);
    }

    /// <summary>服务端的一条槽位记录:槽号就是这件装备的部位(时装 0 到 9、武器 10),没有清除装扮号。</summary>
    public static OnlineItemSlotEntry Entry(GunnerShapedFixture.LookItem item)
    {
        return new OnlineItemSlotEntry((ushort)item.Part, (uint)item.Code);
    }

    /// <summary>"清除装扮号"指向这件装备时该写的数(就是它的物品编号)。</summary>
    public static uint Points(GunnerShapedFixture.LookItem item) => (uint)item.Code;

    /// <summary>只含装备数据的同步包:<paramref name="worn"/> 进身上装备栏(部位 10 起),<paramref name="avatars"/> 进时装(槽 0 到 9)。</summary>
    public static OnlineItemSyncData Sync(IEnumerable<OnlineItemSlotEntry> worn, IEnumerable<OnlineItemSlotEntry> avatars)
    {
        return new OnlineItemSyncData(
            hasGold: false,
            gold: 0,
            bagEntries: null,
            quickEntries: null,
            wornEquips: worn,
            hasBagData: false,
            hasEquipData: true,
            wornAvatars: avatars);
    }

    /// <summary>
    /// 一个穿着 <paramref name="avatars"/> 的联网主角进度(物品目录是 <see cref="BuildGameData"/> 造的那份),装了生产路径那样的战斗用武器筛子
    /// (见 <see cref="GunnerLookWorld"/> 的类说明);同步包已经应用。
    /// </summary>
    public static HeroProgress NewHero(GameData data, int job, params OnlineItemSlotEntry[] avatars)
    {
        HeroProgress progress = HeroProgress.CreateOnline(data, null, OnlineProfile(job));
        Assert.NotNull(progress);
        progress.RestrictCombatWeapon(_ => false);
        progress.ApplyOnlineItems(Sync(Array.Empty<OnlineItemSlotEntry>(), avatars));
        return progress;
    }
}
