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
/// 联网主角按服务端职业显示外观(T-E)测试的合成素材:装扮衣柜的夹具(<see cref="WardrobeFixture"/>:一个"迷你职业"、默认外观、两把武器、十来件装扮、几件穿不出来的)
/// 再加几把"穿得出来 / 穿不出来"的武器(两层、缺一层图、整把缺图、只有别的职业的块、没有图层、脚本损坏),一件损坏的装扮脚本,
/// 以及真实目录形状的枪手布局(角色脚本 <c>character/gunner/gunner.chr</c> 与枪手的默认外观件,只有脚本,基础形象只读脚本不读图;牧师有角色脚本但没有任何装备)。
/// 全部由合成数据构造,编号、颜色、位置都是编的,与原版数据无关;图片都是纯色矩形。
/// </summary>
internal sealed class LookFixture : IDisposable
{
    /// <summary>枪手的角色脚本(职业号 2,与真实目录形状一致)与它默认外观的两件装备的头部。</summary>
    public const string GunnerChr = "character/gunner/gunner.chr";
    public const string PriestChr = "character/priest/priest.chr";

    /// <summary>损坏的脚本(不是合法的标记流):读它要么报格式错误、要么当没有,外观读取都得当"画不出来"。</summary>
    public const string GarbageWeaponPath = WardrobeFixture.EquipRoot + "/weapon/sword/sw_garbage.equ";
    public const string GarbageAvatarPath = WardrobeFixture.EquipRoot + "/avatar/cap/wcap_garbage.equ";

    /// <summary>
    /// 被截断的脚本:有标记流的头(两个魔数字节),正文却不是 5 的倍数,读它时解析器**真的抛格式错误**
    /// (上面的"损坏脚本"开头不是魔数,读起来只是"当没有",走不到外观读取里 catch 的那一支)。
    /// </summary>
    public const string TruncatedWeaponPath = WardrobeFixture.EquipRoot + "/weapon/sword/sw_truncated.equ";
    public const string TruncatedAvatarPath = WardrobeFixture.EquipRoot + "/avatar/cap/wcap_truncated.equ";

    private static WardrobeFixture.Layer L(int key, string name, WardrobeFixture.Art art) => new(key, name, art);

    private static WardrobeFixture.Art Blade(string file, int x, int y, int w, int h, (int, int, int) color, bool inNpk = true)
    {
        return new WardrobeFixture.Art(WardrobeFixture.WeaponImageRoot + "/blade/" + file, x, y, w, h, color, inNpk);
    }

    // 两层都在包里的武器(变体 B = 4)
    public static readonly WardrobeFixture.Art TwoBackArt = Blade("sword0004b.img", 14, -42, 6, 38, (220, 120, 120));
    public static readonly WardrobeFixture.Art TwoFrontArt = Blade("sword0004c.img", 18, -36, 4, 30, (120, 220, 120));

    // 三层里缺一层的武器(B = 5:b 层在包里,c 层故意不放)
    public static readonly WardrobeFixture.Art HalfBackArt = Blade("sword0005b.img", 14, -40, 6, 36, (200, 200, 50));
    public static readonly WardrobeFixture.Art HalfFrontGoneArt = Blade("sword0005c.img", 18, -34, 4, 28, (9, 9, 9), inNpk: false);

    // 整把缺图的武器(B = 6)
    public static readonly WardrobeFixture.Art GoneArt = Blade("sword0006b.img", 14, -40, 6, 36, (8, 8, 8), inNpk: false);

    public static readonly WardrobeFixture.Equ WeaponTwoLayer = new()
    {
        Path = "weapon/sword/sw_two.equ", Type = "[weapon]", A = 3, B = 4,
        Layers = new[] { L(3000, "swordb", TwoBackArt), L(3100, "swordc", TwoFrontArt) },
    };

    public static readonly WardrobeFixture.Equ WeaponHalfImage = new()
    {
        Path = "weapon/sword/sw_half.equ", Type = "[weapon]", A = 3, B = 5,
        Layers = new[] { L(3000, "swordb", HalfBackArt), L(3100, "swordc", HalfFrontGoneArt) },
    };

    public static readonly WardrobeFixture.Equ WeaponNoImage = new()
    {
        Path = "weapon/sword/sw_noimg.equ", Type = "[weapon]", A = 3, B = 6,
        Layers = new[] { L(3000, "swordb", GoneArt) },
    };

    /// <summary>只有别的职业的 [animation job] 块:本职业读不到 [variation],没有图层。</summary>
    public static readonly WardrobeFixture.Equ WeaponOtherJob = new()
    {
        Path = "weapon/sword/sw_otherjob.equ", Type = "[weapon]", Block = WardrobeFixture.JobBlock.Other, A = 3, B = 2,
        Layers = new[] { L(3000, "swordb", WardrobeFixture.BladeStartArt) },
    };

    /// <summary>有本职业的块与 [variation],但没有 [layer variation]。</summary>
    public static readonly WardrobeFixture.Equ WeaponNoLayers = new() { Path = "weapon/sword/sw_nolayer.equ", Type = "[weapon]", A = 3, B = 2 };

    // 图片的名字在图包里查得到(武器图按文件名找),但包里存的不是合法的 IMG:读不出第 0 帧(B = 7)。
    // inNpk 为假只是不让通常的"放真图"那一步放它,坏数据由 LookFixture 的构造函数单独放进去。
    public static readonly WardrobeFixture.Art BrokenArt = Blade("sword0007b.img", 14, -40, 6, 36, (7, 7, 7), inNpk: false);

    public static readonly WardrobeFixture.Equ WeaponBrokenImage = new()
    {
        Path = "weapon/sword/sw_broken.equ", Type = "[weapon]", A = 3, B = 7,
        Layers = new[] { L(3000, "swordb", BrokenArt) },
    };

    /// <summary>这批新增的武器脚本(顺序固定,物品编号按它们在 <see cref="AllEqu"/> 里的位置排;新的只追加在最后,已有的编号不变)。</summary>
    public static readonly WardrobeFixture.Equ[] Extras = { WeaponTwoLayer, WeaponHalfImage, WeaponNoImage, WeaponOtherJob, WeaponNoLayers, WeaponBrokenImage };

    /// <summary>写进 PVF 的全部装备脚本:装扮夹具原有的加上新增的武器。</summary>
    public static readonly IReadOnlyList<WardrobeFixture.Equ> AllEqu = WardrobeFixture.AllEqu.Concat(Extras).ToArray();

    // ---------------------------------------------------------------- 造数据

    private const byte TagType = (byte)TokenType.Tag;
    private const byte IntType = (byte)TokenType.Int;
    private const byte StrType = (byte)TokenType.String;

    private readonly List<string> _pool = new();

    public string Root { get; }

    private sealed class Script
    {
        private readonly LookFixture _owner;
        private readonly List<(byte Type, int Value)> _tokens = new();

        public Script(LookFixture owner)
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

    private byte[] BuildEqu(WardrobeFixture.Equ e)
    {
        var s = new Script(this).Tag("[equipment type]").Str(e.Type);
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

    // 枪手的默认外观件:本职业([gunner])块里有变体,可选的图层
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

    public LookFixture()
    {
        Root = Path.Combine(Path.GetTempPath(), "dnf-look-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(Root, "ImagePacks2"));

        var scripts = new List<(string Name, byte[] Data)>
        {
            (WardrobeFixture.ChrPath, new Script(this).Tag("[body image path]").Str("Character/Wardtest/Equipment/Avatar/skin/wd_body%04d.img").Build()),
            // 枪手(职业号 2):角色脚本 + 默认外观(皮肤 + 头发 + 上衣);牧师(职业号 4):只有角色脚本
            (GunnerChr, new Script(this).Tag("[body image path]").Str("Character/Gunner/Equipment/Avatar/skin/gu_body%04d.img").Build()),
            ("equipment/character/gunner/avatar/skin/askin_default.equ", GunnerEqu("[skin avatar]", 0, 5)),
            ("equipment/character/gunner/avatar/hair/ahair_default.equ", GunnerEqu("[hair avatar]", 0, 0, (2222, "hair_a"))),
            ("equipment/character/gunner/avatar/coat/acoat_default.equ", GunnerEqu("[coat avatar]", 0, 0, (1111, "coat_a"))),
            (PriestChr, new Script(this).Tag("[body image path]").Str("Character/Priest/Equipment/Avatar/skin/pr_body%04d.img").Build()),
        };
        foreach (WardrobeFixture.Equ e in AllEqu)
        {
            scripts.Add((e.FullPath, BuildEqu(e)));
        }
        // 装备列表:物品编号(LookWorld.FirstCode 起,与 AllEqu 同序)对相对 equipment/ 的路径,物品目录默认从 PVF 里读它(OnlineSlotLook 不给 lookup 时)
        Script list = new(this);
        for (int i = 0; i < AllEqu.Count; i++)
        {
            list.Int(LookWorld.FirstCode + i).Str(AllEqu[i].FullPath.Substring("equipment/".Length));
        }
        scripts.Add((ItemCatalog.EquipmentListPath, list.Build()));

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
        // 损坏的脚本:只写原始字节(不进字符串表)
        byte[] garbage = { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF };
        files.Add(new TestData.PvfFileSpec(GarbageWeaponPath, garbage, 0));
        files.Add(new TestData.PvfFileSpec(GarbageAvatarPath, garbage, 0));
        // 截断的脚本:魔数 B0 D0 之后只有 3 个字节(标记流每个标记 5 个字节),解析时抛 DnfFormatException
        byte[] truncated = { 0xB0, 0xD0, 0x01, 0x02, 0x03 };
        files.Add(new TestData.PvfFileSpec(TruncatedWeaponPath, truncated, 0));
        files.Add(new TestData.PvfFileSpec(TruncatedAvatarPath, truncated, 0));
        (byte[] pvf, int _) = TestData.BuildPvf(files, validChecksums: true);
        File.WriteAllBytes(Path.Combine(Root, "Script.pvf"), pvf);

        // 每张图只放一次(同一张图可以被几件装备引用);缺图的不放
        var images = new List<(string Name, byte[] Data)>();
        var seen = new HashSet<string>();
        foreach (WardrobeFixture.Equ e in AllEqu)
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
        images.Add((BrokenArt.Path, new byte[] { 0x01, 0x02, 0x03, 0x04 }));              // 名字在图包里,内容不是 IMG
        File.WriteAllBytes(Path.Combine(Root, "ImagePacks2", "a_look.npk"), TestData.BuildNpk(images));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, true);
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结论
        }
    }
}

/// <summary>
/// 一次测试用的整套东西:素材(<see cref="LookFixture"/>)、打开的资源、衣柜职业的布局与基础外观、
/// 一份与素材里装备脚本一一对应的合成游戏数据(物品编号 <see cref="FirstCode"/> 起,按 <see cref="LookFixture.AllEqu"/> 的顺序;物品路径就是装备脚本在素材里的路径),
/// 以及造联网主角、造同步数据的小工具。
/// </summary>
internal sealed class LookWorld : IDisposable
{
    public const int FirstCode = 960001;

    /// <summary>
    /// 两件可叠加物品的编号(不在装备清单里,走物品目录的另一张清单):一件普通的药水;
    /// 一件脚本里混进了武器的 <c>[equipment type]</c>,种类仍是可叠加物品、部位号却读成了武器(外观这边不能把它当武器穿)。
    /// </summary>
    public const int PotionCode = 961001;

    public const int OddStackableCode = 961002;

    private readonly LookFixture _fixture = new();
    private readonly ItemCatalog _catalog;

    public LookWorld()
    {
        Assets = DnfAssets.Open(_fixture.Root);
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

    public int CodeOf(WardrobeFixture.Equ equ)
    {
        for (int i = 0; i < LookFixture.AllEqu.Count; i++)
        {
            if (ReferenceEquals(LookFixture.AllEqu[i], equ))
            {
                return FirstCode + i;
            }
        }
        throw new ArgumentException("不是夹具里的装备脚本");
    }

    /// <summary>这件装备脚本对应的物品(从合成游戏数据的物品目录取)。</summary>
    public ItemInfo Info(WardrobeFixture.Equ equ) => _catalog.Get(CodeOf(equ));

    /// <summary>按物品编号取物品(<see cref="OnlineSlotLook"/> 的 lookup 用);查不到是 null。</summary>
    public ItemInfo Lookup(int code) => _catalog.Get(code);

    /// <summary>服务端的一条槽位记录:槽号默认等于这件装备的部位(时装 0 到 9、武器 10)。</summary>
    public OnlineItemSlotEntry Slot(WardrobeFixture.Equ equ, int slot = -1)
    {
        ItemInfo info = Info(equ);
        return new OnlineItemSlotEntry((ushort)(slot < 0 ? info.Part : slot), (uint)info.Code);
    }

    /// <summary>只含装备数据的同步包:身上的装备栏(槽 10 起)与时装(槽 0 到 9)。</summary>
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

    /// <summary>联网主角档案:职业 <paramref name="job"/>。</summary>
    public static OnlineHeroProfile Profile(int job)
    {
        var entry = new OnlineCharacterEntry(9301, Encoding.UTF8.GetBytes("Hero900"), 0, (byte)job, 0, 20, 0, 0, null, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        return OnlineHeroProfile.FromEntry(entry, 0);
    }

    /// <summary>用合成游戏数据造一个联网主角进度(职业 <paramref name="job"/> 只影响档案与 <see cref="HeroProgress.IsJobFallback"/>)。</summary>
    public HeroProgress NewOnlineHero(int job = 2)
    {
        return HeroProgress.CreateOnline(Data, null, Profile(job));
    }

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
        for (int i = 0; i < LookFixture.AllEqu.Count; i++)
        {
            WardrobeFixture.Equ equ = LookFixture.AllEqu[i];
            // 装备列表里的路径相对 equipment/;物品路径就是 "equipment/" + 它(与素材里的 .equ 同一个位置)
            string relative = equ.FullPath.Substring("equipment/".Length);
            list.Add((FirstCode + i, relative));
            fx.Tokens(equ.FullPath, w => w
                .Tag("[equipment type]").Str(equ.Type).Int(0)
                .Tag("[usable job]").Str("[all]"));
        }
        fx.List(ItemCatalog.EquipmentListPath, list.ToArray());
        fx.List(ItemCatalog.StackableListPath, (PotionCode, "test/potion.stk"), (OddStackableCode, "test/odd.stk"));
        fx.Tokens("stackable/test/potion.stk", w => w
            .Tag("[stackable type]").Str("[waste]").Int(0)
            .Tag("[stack limit]").Int(100));
        fx.Tokens("stackable/test/odd.stk", w => w
            .Tag("[stackable type]").Str("[waste]").Int(0)
            .Tag("[stack limit]").Int(100)
            .Tag("[equipment type]").Str("[weapon]").Int(0));
        return new GameData(fx.Build());
    }

    public void Dispose()
    {
        Assets.Dispose();
        _fixture.Dispose();
    }
}
