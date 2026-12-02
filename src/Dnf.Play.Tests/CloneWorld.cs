using System.Text;
using Dnf.Data;
using Dnf.Data.Tests;
using Dnf.Game;
using Dnf.Game.Tests;
using Dnf.Render;
using Dnf.Render.Tests;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// "克隆时装"(S-7)测试的合成世界:装扮夹具(<see cref="WardrobeFixture"/>:迷你职业 <c>[tester]</c>、默认外观、十几件可穿与穿不出来的装扮)之上,
/// 再加两样原有夹具里没有的东西:
/// ① 克隆容器——脚本里带 <c>[clear avatar]</c>、只有 <c>[equipment type]</c>、<b>没有任何 <c>[animation job]</c> 块</b>的透明底座(真服进城时 10 件时装里有 9 件就是这种,
///   读它是"没有变体",画不出来);按部位各给几件(帽子 0、上衣 3、裤子 4、鞋 5、腰饰 7、皮肤 8);
/// ② 两件"被指向的那件时装读不出来"的物品:脚本损坏(不是合法标记流)与脚本被截断(读它时解析器真的抛格式错误),目录里查得到、磁盘上读不出。
/// 另有枪手职业(职业号 2)的角色脚本与默认外观件(只有脚本,没有图片),用来在测试里把衣柜换成枪手的底座、造出"衣柜拒绝"。
/// 物品编号 <see cref="FirstCode"/> 起,先是 <see cref="WardrobeFixture.AllEqu"/>(同序),再是容器、再是读不出的两件;路径就是脚本在素材里的路径。
/// 编号、颜色、路径全是编的小数,与原版数据无关;图片都是纯色矩形。
/// </summary>
internal sealed class CloneWorld : IDisposable
{
    public const int FirstCode = 963001;

    /// <summary>克隆容器:只有 [equipment type](与 [clear avatar]),没有 [animation job] 块,所以本职业读不到变体。</summary>
    private static WardrobeFixture.Equ Container(string path, string type) =>
        new() { Path = path, Type = type, Block = WardrobeFixture.JobBlock.None, HasVariation = false };

    public static readonly WardrobeFixture.Equ ContainerHat = Container("avatar/cap/wcap_clone.equ", "[hat avatar]");
    public static readonly WardrobeFixture.Equ ContainerCoat = Container("avatar/coat/wcoat_clone.equ", "[coat avatar]");
    public static readonly WardrobeFixture.Equ ContainerPants = Container("avatar/pants/wpants_clone.equ", "[pants avatar]");
    public static readonly WardrobeFixture.Equ ContainerShoes = Container("avatar/shoes/wshoes_clone.equ", "[shoes avatar]");
    public static readonly WardrobeFixture.Equ ContainerBelt = Container("avatar/belt/wbelt_clone.equ", "[waist avatar]");
    public static readonly WardrobeFixture.Equ ContainerSkin = Container("avatar/skin/wskin_clone.equ", "[skin avatar]");

    public static readonly WardrobeFixture.Equ[] Containers = { ContainerHat, ContainerCoat, ContainerPants, ContainerShoes, ContainerBelt, ContainerSkin };

    /// <summary>目录里查得到(帽子,部位 0)、磁盘上读不出的两件:脚本损坏;脚本被截断(读它时解析器抛格式错误)。</summary>
    public static readonly WardrobeFixture.Equ DonorGarbage = Container("avatar/cap/wcap_garbage.equ", "[hat avatar]");

    public static readonly WardrobeFixture.Equ DonorTruncated = Container("avatar/cap/wcap_truncated.equ", "[hat avatar]");

    /// <summary>目录里的全部装备:装扮夹具原有的、容器、读不出的两件(编号按这个顺序从 <see cref="FirstCode"/> 起)。</summary>
    public static readonly IReadOnlyList<WardrobeFixture.Equ> All =
        WardrobeFixture.AllEqu.Concat(Containers).Concat(new[] { DonorGarbage, DonorTruncated }).ToArray();

    /// <summary>一个目录里没有的物品编号(大而明显是编的)。</summary>
    public const uint UnknownCode = 4242424;

    // ---------------------------------------------------------------- 造数据

    private const byte TagType = (byte)TokenType.Tag;
    private const byte IntType = (byte)TokenType.Int;
    private const byte StrType = (byte)TokenType.String;

    private readonly List<string> _pool = new();
    private readonly string _root;
    private readonly ItemCatalog _catalog;

    private sealed class Script
    {
        private readonly CloneWorld _owner;
        private readonly List<(byte Type, int Value)> _tokens = new();

        public Script(CloneWorld owner)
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

        public byte[] Build() => TestData.BuildTokenScript(_tokens);
    }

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

    private static bool IsRaw(WardrobeFixture.Equ equ) => ReferenceEquals(equ, DonorGarbage) || ReferenceEquals(equ, DonorTruncated);

    private static bool IsContainer(WardrobeFixture.Equ equ) => Array.IndexOf(Containers, equ) >= 0;

    private byte[] BuildEqu(WardrobeFixture.Equ e)
    {
        var s = new Script(this).Tag("[equipment type]").Str(e.Type);
        if (IsContainer(e))
        {
            return s.Tag("[clear avatar]").Build();
        }
        if (e.Block == WardrobeFixture.JobBlock.None)
        {
            return s.Build();
        }
        s.Tag("[animation job]").Str(e.Block == WardrobeFixture.JobBlock.Own ? WardrobeFixture.JobTag : "[other]");
        if (e.HasVariation)
        {
            s.Tag("[variation]").Int(e.A, e.B);
        }
        if (e.Layers.Length > 0)
        {
            s.Tag("[layer variation]");
            foreach (WardrobeFixture.Layer layer in e.Layers)
            {
                s.Int(layer.Key).Str(layer.Name);
            }
        }
        return s.Build();
    }

    // 枪手的默认外观件:本职业([gunner])块里有变体,可选的图层(只有脚本,没有图片:基础形象只读脚本不读图)
    private byte[] GunnerEqu(string type, int a, int b, params (int Key, string Name)[] layers)
    {
        Script s = new Script(this).Tag("[equipment type]").Str(type).Tag("[animation job]").Str("[gunner]").Tag("[variation]").Int(a, b);
        if (layers.Length > 0)
        {
            s.Tag("[layer variation]");
            foreach ((int key, string name) in layers)
            {
                s.Int(key).Str(name);
            }
        }
        return s.Build();
    }

    /// <summary>一块纯色的 IMG:一帧,不透明,帧头的位置与大小就是 <paramref name="art"/> 的矩形。</summary>
    private static byte[] BuildImg(WardrobeFixture.Art art)
    {
        var bgra = new byte[art.W * art.H * 4];
        for (int i = 0; i < art.W * art.H; i++)
        {
            bgra[i * 4] = (byte)art.Color.B;
            bgra[i * 4 + 1] = (byte)art.Color.G;
            bgra[i * 4 + 2] = (byte)art.Color.R;
            bgra[i * 4 + 3] = 255;
        }
        TestData.ImgFrameSpec f = TestData.ImgFrameSpec.Raw(ImgPixelFormat.Argb8888, art.W, art.H, bgra);
        f.X = art.X;
        f.Y = art.Y;
        f.FrameWidth = art.W;
        f.FrameHeight = art.H;
        return TestData.BuildImg(new[] { f });
    }

    public CloneWorld()
    {
        _root = Path.Combine(Path.GetTempPath(), "dnf-clone-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "ImagePacks2"));

        var scripts = new List<(string Name, byte[] Data)>
        {
            (WardrobeFixture.ChrPath, new Script(this).Tag("[body image path]").Str("Character/Wardtest/Equipment/Avatar/skin/wd_body%04d.img").Build()),
            // 枪手(职业号 2):角色脚本 + 默认外观(皮肤 + 头发 + 上衣)
            (LookFixture.GunnerChr, new Script(this).Tag("[body image path]").Str("Character/Gunner/Equipment/Avatar/skin/gu_body%04d.img").Build()),
            ("equipment/character/gunner/avatar/skin/askin_default.equ", GunnerEqu("[skin avatar]", 0, 5)),
            ("equipment/character/gunner/avatar/hair/ahair_default.equ", GunnerEqu("[hair avatar]", 0, 0, (2222, "hair_a"))),
            ("equipment/character/gunner/avatar/coat/acoat_default.equ", GunnerEqu("[coat avatar]", 0, 0, (1111, "coat_a"))),
        };
        foreach (WardrobeFixture.Equ e in All)
        {
            if (!IsRaw(e))
            {
                scripts.Add((e.FullPath, BuildEqu(e)));
            }
        }

        var files = new List<TestData.PvfFileSpec>();
        // 先把所有脚本里的字符串都登记好,再生成字符串表(标记流里存的是字符串表的序号)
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
        // 损坏的脚本(不是合法标记流)与被截断的脚本(魔数之后只有 3 个字节,读它时解析器真的抛格式错误):只写原始字节
        files.Add(new TestData.PvfFileSpec(DonorGarbage.FullPath, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF }, 0));
        files.Add(new TestData.PvfFileSpec(DonorTruncated.FullPath, new byte[] { 0xB0, 0xD0, 0x01, 0x02, 0x03 }, 0));
        (byte[] pvf, int _) = TestData.BuildPvf(files, validChecksums: true);
        File.WriteAllBytes(Path.Combine(_root, "Script.pvf"), pvf);

        // 每张图只放一次(同一张图可以被几件装备引用);缺图的不放
        var images = new List<(string Name, byte[] Data)>();
        var seen = new HashSet<string>();
        foreach (WardrobeFixture.Equ e in WardrobeFixture.AllEqu)
        {
            foreach (WardrobeFixture.Layer layer in e.Layers)
            {
                if (layer.Art.InNpk && seen.Add(layer.Art.Path))
                {
                    images.Add((layer.Art.Path, BuildImg(layer.Art)));
                }
            }
        }
        foreach (WardrobeFixture.Art skin in new[] { WardrobeFixture.Skin0, WardrobeFixture.Skin1, WardrobeFixture.SkinZero })
        {
            images.Add((skin.Path, BuildImg(skin)));
        }
        File.WriteAllBytes(Path.Combine(_root, "ImagePacks2", "a_clone.npk"), TestData.BuildNpk(images));

        Assets = DnfAssets.Open(_root);
        Class = AvatarClass.FromChr(Assets, WardrobeFixture.ChrPath, WardrobeFixture.JobTag);
        Base = AvatarOutfit.CreateDefault(Assets, Class, WardrobeFixture.EquipRoot, WardrobeFixture.WeaponStart.Path);
        BareBase = Base.WithWeapon(null);
        Data = BuildGameData();
        _catalog = new ItemCatalog(Data);
    }

    public DnfAssets Assets { get; }

    /// <summary>衣柜职业的布局(<see cref="WardrobeFixture"/> 那个迷你职业)。</summary>
    public AvatarClass Class { get; }

    /// <summary>默认外观加起手武器。</summary>
    public AvatarOutfit Base { get; }

    /// <summary>默认外观,不带武器(联网非鬼剑士的基础形象的样子)。</summary>
    public AvatarOutfit BareBase { get; }

    public GameData Data { get; }

    /// <summary>枪手职业(职业号 2)的基础形象:只读脚本,枪手没有任何图片;测试里把衣柜换成它来造"衣柜拒绝"。</summary>
    public AvatarOutfit GunnerBase() => JobOutfits.CreateBase(Assets, 2);

    private static GameData BuildGameData()
    {
        var thresholds = new int[99];
        for (int i = 0; i < thresholds.Length; i++)
        {
            thresholds[i] = (i + 1) * 100;
        }
        var fx = new Fixture();
        fx.List(GameData.CharacterListPath, (EquipRules.SwordmanJob, "swordman/test.chr"))
            .Tokens("character/swordman/test.chr", w => w.Tag("[job]").Str("[swordman]"));
        fx.Tokens(ExpTable.Path, w => w.Ints(thresholds))
            .Tokens(SpTable.Path, w =>
            {
                w.Tag("[sp table]");
                for (int level = 1; level <= 60; level++)
                {
                    w.Int(level).Int(3);
                }
            });
        var list = new List<(int Id, string Path)>();
        for (int i = 0; i < All.Count; i++)
        {
            WardrobeFixture.Equ equ = All[i];
            // 装备列表里的路径相对 equipment/;物品路径就是 "equipment/" + 它(与素材里的 .equ 同一个位置)
            list.Add((FirstCode + i, equ.FullPath.Substring("equipment/".Length)));
            fx.Tokens(equ.FullPath, w => w
                .Tag("[equipment type]").Str(equ.Type).Int(0)
                .Tag("[usable job]").Str("[all]"));
        }
        fx.List(ItemCatalog.EquipmentListPath, list.ToArray());
        fx.List(ItemCatalog.StackableListPath, (LookWorld.PotionCode, "test/potion.stk"));
        fx.Tokens("stackable/test/potion.stk", w => w
            .Tag("[stackable type]").Str("[waste]").Int(0)
            .Tag("[stack limit]").Int(100));
        return new GameData(fx.Build());
    }

    public int CodeOf(WardrobeFixture.Equ equ)
    {
        for (int i = 0; i < All.Count; i++)
        {
            if (ReferenceEquals(All[i], equ))
            {
                return FirstCode + i;
            }
        }
        throw new ArgumentException("不是夹具里的装备脚本");
    }

    /// <summary>这件装备脚本对应的物品(从合成游戏数据的物品目录取)。</summary>
    public ItemInfo Info(WardrobeFixture.Equ equ) => _catalog.Get(CodeOf(equ));

    /// <summary>服务端的一条时装槽记录:槽号默认等于这件装备的部位,带上"清除装扮号" <paramref name="clear"/>(0 是没有)。</summary>
    public OnlineItemSlotEntry Slot(WardrobeFixture.Equ equ, uint clear = 0, int slot = -1)
    {
        ItemInfo info = Info(equ);
        return new OnlineItemSlotEntry((ushort)(slot < 0 ? info.Part : slot), (uint)info.Code, 1, 0, false, true, 0, 0, clear);
    }

    /// <summary>"清除装扮号"指向这件装备时该写的数(就是它的物品编号)。</summary>
    public uint Points(WardrobeFixture.Equ equ) => (uint)CodeOf(equ);

    /// <summary>联网主角进度(职业 <paramref name="job"/> 只影响档案);物品目录是这个世界的。</summary>
    public HeroProgress NewOnlineHero(int job = 2)
    {
        return HeroProgress.CreateOnline(Data, null, LookWorld.Profile(job));
    }

    public void Dispose()
    {
        Assets.Dispose();
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结论
        }
    }
}
