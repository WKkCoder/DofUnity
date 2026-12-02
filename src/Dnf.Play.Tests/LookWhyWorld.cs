using System.Text;
using Dnf.Data;
using Dnf.Data.Tests;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// 外观"跳过原因"诊断(S-4)测试的合成世界:在 <see cref="LookFixture"/> 的全部素材(装扮夹具的迷你职业 <c>[tester]</c>、十几件可穿与穿不出来的装扮、武器、损坏与被截断的脚本)之上,
/// 再加几样原有夹具表达不了的东西:
/// ① 多个 <c>[animation job]</c> 块的脚本(本职业没有块、别的职业有:验证"哪些职业有 [variation]"的列表,含职业号上下界、带空格的职业名、有块没变体、没有角色脚本的职业);
/// ② 三个图层缺两个的上衣与武器(验证缺图数是"全部缺的"而不是"第一个");
/// ③ 枪手职业的衣柜(基础形象只读脚本;枪手没有任何图片,所以枪手的皮肤图、图层图都读不出来:用来验证"没有变体"排在"皮肤图读不出"之前)。
/// 编号、颜色、路径全是编的,与原版数据无关;图片都是纯色矩形。
/// </summary>
internal sealed class LookWhyWorld : IDisposable
{
    // ------------------------------------------------------------------ 多块脚本的数据

    /// <summary>装备脚本里一个 <c>[animation job]</c> 块。</summary>
    public sealed class JobBlock
    {
        public string Job { get; init; }
        public bool HasVariation { get; init; } = true;
        public int A { get; init; }
        public int B { get; init; }
        public (int Key, string Name)[] Layers { get; init; } = Array.Empty<(int, string)>();
    }

    /// <summary>一件由若干 <c>[animation job]</c> 块组成的装备脚本(相对装扮夹具的装备根目录)。</summary>
    public sealed class RawEqu
    {
        public string Path { get; init; }
        public string Type { get; init; }
        public JobBlock[] Blocks { get; init; }

        public string FullPath => WardrobeFixture.EquipRoot + "/" + Path;
    }

    private static JobBlock Has(string job, int a, int b, params (int, string)[] layers) => new() { Job = job, A = a, B = b, Layers = layers };

    private static JobBlock NoVar(string job, params (int, string)[] layers) => new() { Job = job, HasVariation = false, Layers = layers };

    /// <summary>
    /// 上衣:没有 [tester] 块;[swordman](职业 0)、[gunner](2)、[at gunner](5)、[mage](3,没有角色脚本)、[creator mage](10)有变体,[priest](4)有块没变体。
    /// 迷你职业读它是"没有变体",有变体的职业列表是 0、2、5、10(3 号没有角色脚本,读不出它的外观类,不算;4 号没有变体,不算)。
    /// 枪手的块里有两个图层(枪手没有图片:读不出)。
    /// </summary>
    public static readonly RawEqu MultiCoat = new()
    {
        Path = "avatar/coat/wcoat_multi.equ", Type = "[coat avatar]",
        Blocks = new[]
        {
            Has("[swordman]", 1, 1),
            NoVar("[priest]"),
            Has("[gunner]", 2, 2, (1111, "coat_a"), (1112, "coat_b")),
            Has("[at gunner]", 3, 3),
            Has("[mage]", 4, 4),
            Has("[creator mage]", 5, 5),
        },
    };

    /// <summary>帽子:只有 [priest] 块(职业 4)有变体。</summary>
    public static readonly RawEqu PriestOnlyHat = new()
    {
        Path = "avatar/cap/wcap_priest.equ", Type = "[hat avatar]",
        Blocks = new[] { Has("[priest]", 1, 2, (2410, "cap_a")) },
    };

    /// <summary>上衣:[tester] 块有图层但没有变体(图层因此读不出),[gunner] 块有变体。</summary>
    public static readonly RawEqu TesterNoVariationCoat = new()
    {
        Path = "avatar/coat/wcoat_testernovar.equ", Type = "[coat avatar]",
        Blocks = new[] { NoVar("[tester]", (1110, "coat_a")), Has("[gunner]", 2, 3) },
    };

    /// <summary>上衣:三个图层只有第一个在图包里(wd_coat0105a 在,0105c、0105d 不在):缺两个。</summary>
    public static readonly RawEqu CoatThreeLayersTwoGone = new()
    {
        Path = "avatar/coat/wcoat_threelayers.equ", Type = "[coat avatar]",
        Blocks = new[] { Has(WardrobeFixture.JobTag, 1, 5, (1110, "coat_a"), (1115, "coat_c"), (1120, "coat_d")) },
    };

    /// <summary>
    /// 皮肤:只有 [gunner] 块有变体 (0, 5),块里还带一行图层(皮肤过关只看皮肤图,不看图层,但脚本里可以有;用来钉住"皮肤图读不出"这一项也记下读到的图层数)。
    /// 迷你职业读它是"没有变体";枪手职业读它有变体,但皮肤图(枪手没有任何图片)读不出。
    /// </summary>
    public static readonly RawEqu GunnerSkin = new()
    {
        Path = "avatar/skin/wskin_gunner.equ", Type = "[skin avatar]",
        Blocks = new[] { Has("[gunner]", 0, 5, (1111, "skin_a")) },
    };

    /// <summary>皮肤:[gunner] 块没有变体(皮肤编号读成 0,枪手的 0 号皮肤图同样读不出)——"没有变体"与"皮肤图读不出"两关都不过,先报没有变体。</summary>
    public static readonly RawEqu GunnerSkinNoVariation = new()
    {
        Path = "avatar/skin/wskin_gunnernovar.equ", Type = "[skin avatar]",
        Blocks = new[] { NoVar("[gunner]") },
    };

    /// <summary>武器:只有 [gunner] 块有变体。</summary>
    public static readonly RawEqu GunnerWeapon = new()
    {
        Path = "weapon/sword/sw_gunner.equ", Type = "[weapon]",
        Blocks = new[] { Has("[gunner]", 3, 4, (3000, "swordb")) },
    };

    /// <summary>
    /// 武器:[tester] 块三个图层,只有第一个在图包里(sword0005b 在,0005c、0005d 不在):缺两个。
    /// 类型写成 <c>[Weapon]</c>(大小写不同,真数据里有这种写法):过关判据认它是武器(不分大小写),分类也必须认,不能报成"部位不符"。
    /// </summary>
    public static readonly RawEqu WeaponThreeLayersTwoGone = new()
    {
        Path = "weapon/sword/sw_threelayers.equ", Type = "[Weapon]",
        Blocks = new[] { Has(WardrobeFixture.JobTag, 3, 5, (3000, "swordb"), (3100, "swordc"), (3200, "swordd")) },
    };

    /// <summary>多块脚本(追加在最后,已有的不改)。</summary>
    public static readonly RawEqu[] RawItems =
    {
        MultiCoat, PriestOnlyHat, TesterNoVariationCoat, CoatThreeLayersTwoGone, GunnerSkin, GunnerSkinNoVariation, GunnerWeapon, WeaponThreeLayersTwoGone,
    };

    /// <summary>夹具里不存在的装备脚本路径(读不到)。</summary>
    public const string MissingPath = WardrobeFixture.EquipRoot + "/avatar/cap/wcap_nowhere.equ";

    /// <summary>有角色脚本的职业号(迷你职业之外):0 剑魂、2 枪手、4 牧师、5 女枪手(带空格的职业名)、10 创造者(上界);其余职业(1、3、6 到 9)没有角色脚本。</summary>
    public static readonly int[] JobsWithChr = { 0, 2, 4, 5, 10 };

    // ------------------------------------------------------------------ 造数据

    private const byte TagType = (byte)TokenType.Tag;
    private const byte IntType = (byte)TokenType.Int;
    private const byte StrType = (byte)TokenType.String;

    private readonly string _root;
    private readonly List<string> _pool = new();

    private sealed class Script
    {
        private readonly LookWhyWorld _owner;
        private readonly List<(byte Type, int Value)> _tokens = new();

        public Script(LookWhyWorld owner)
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

    // 装扮夹具那一套(单块)装备脚本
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

    private byte[] BuildRaw(RawEqu e)
    {
        var s = new Script(this).Tag("[equipment type]").Str(e.Type);
        foreach (JobBlock block in e.Blocks)
        {
            s.Tag("[animation job]").Str(block.Job);
            if (block.HasVariation)
            {
                s.Tag("[variation]").Int(block.A, block.B);
            }
            if (block.Layers.Length > 0)
            {
                s.Tag("[layer variation]");
                foreach ((int key, string name) in block.Layers)
                {
                    s.Int(key).Str(name);
                }
            }
        }
        return s.Build();
    }

    // 枪手的默认外观件:[gunner] 块有变体,可选的图层(只有脚本,没有图片:基础形象只读脚本不读图)
    private byte[] GunnerDefault(string type, int a, int b, params (int Key, string Name)[] layers)
    {
        return BuildRaw(new RawEqu { Type = type, Blocks = new[] { Has("[gunner]", a, b, layers) } });
    }

    private byte[] ChrOf(string dir, string prefix)
    {
        return new Script(this).Tag("[body image path]").Str("Character/" + dir + "/Equipment/Avatar/skin/" + prefix + "body%04d.img").Build();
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

    public LookWhyWorld()
    {
        _root = Path.Combine(Path.GetTempPath(), "dnf-lookwhy-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "ImagePacks2"));

        var scripts = new List<(string Name, byte[] Data)>
        {
            (WardrobeFixture.ChrPath, ChrOf("Wardtest", "wd_")),
            ("character/swordman/swordman.chr", ChrOf("Swordman", "sm_")),
            (LookFixture.GunnerChr, ChrOf("Gunner", "gu_")),
            (LookFixture.PriestChr, ChrOf("Priest", "pr_")),
            ("character/gunner/atgunner.chr", ChrOf("AtGunner", "ag_")),
            ("character/mage/creatormage.chr", ChrOf("CreatorMage", "cm_")),
            ("equipment/character/gunner/avatar/skin/askin_default.equ", GunnerDefault("[skin avatar]", 0, 5)),
            ("equipment/character/gunner/avatar/hair/ahair_default.equ", GunnerDefault("[hair avatar]", 0, 0, (2222, "hair_a"))),
            ("equipment/character/gunner/avatar/coat/acoat_default.equ", GunnerDefault("[coat avatar]", 0, 0, (1111, "coat_a"))),
        };
        foreach (WardrobeFixture.Equ e in LookFixture.AllEqu)
        {
            scripts.Add((e.FullPath, BuildEqu(e)));
        }
        foreach (RawEqu e in RawItems)
        {
            scripts.Add((e.FullPath, BuildRaw(e)));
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
        // 损坏的脚本(不是合法标记流)与被截断的脚本(读它时解析器真的抛格式错误):只写原始字节
        byte[] garbage = { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF };
        files.Add(new TestData.PvfFileSpec(LookFixture.GarbageWeaponPath, garbage, 0));
        files.Add(new TestData.PvfFileSpec(LookFixture.GarbageAvatarPath, garbage, 0));
        byte[] truncated = { 0xB0, 0xD0, 0x01, 0x02, 0x03 };
        files.Add(new TestData.PvfFileSpec(LookFixture.TruncatedWeaponPath, truncated, 0));
        files.Add(new TestData.PvfFileSpec(LookFixture.TruncatedAvatarPath, truncated, 0));
        (byte[] pvf, int _) = TestData.BuildPvf(files, validChecksums: true);
        File.WriteAllBytes(Path.Combine(_root, "Script.pvf"), pvf);

        // 每张图只放一次(同一张图可以被几件装备引用);缺图的不放;枪手(以及别的职业)没有任何图片
        var images = new List<(string Name, byte[] Data)>();
        var seen = new HashSet<string>();
        foreach (WardrobeFixture.Equ e in LookFixture.AllEqu)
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
        images.Add((LookFixture.BrokenArt.Path, new byte[] { 0x01, 0x02, 0x03, 0x04 }));   // 名字在图包里,内容不是 IMG
        File.WriteAllBytes(Path.Combine(_root, "ImagePacks2", "a_lookwhy.npk"), TestData.BuildNpk(images));

        Assets = DnfAssets.Open(_root);
        Class = AvatarClass.FromChr(Assets, WardrobeFixture.ChrPath, WardrobeFixture.JobTag);
        Base = AvatarOutfit.CreateDefault(Assets, Class, WardrobeFixture.EquipRoot, WardrobeFixture.WeaponStart.Path);
        Wardrobe = new AvatarWardrobe(Assets, Base);
        GunnerWardrobe = new AvatarWardrobe(Assets, JobOutfits.CreateBase(Assets, 2));
    }

    public DnfAssets Assets { get; }

    /// <summary>迷你职业 <c>[tester]</c> 的布局。</summary>
    public AvatarClass Class { get; }

    /// <summary>迷你职业的默认外观(带起手武器)。</summary>
    public AvatarOutfit Base { get; }

    /// <summary>迷你职业的衣柜(底座是 <see cref="Base"/>)。</summary>
    public AvatarWardrobe Wardrobe { get; }

    /// <summary>枪手职业(职业号 2)的衣柜:底座是枪手的基础形象(只读脚本,枪手没有任何图片)。</summary>
    public AvatarWardrobe GunnerWardrobe { get; }

    /// <summary>夹具里每一件装备脚本的路径(装扮夹具原有的、LookFixture 追加的武器、多块脚本),加上损坏与被截断的与读不到的。</summary>
    public IReadOnlyList<string> AllPaths()
    {
        var paths = new List<string>();
        paths.AddRange(LookFixture.AllEqu.Select(e => e.FullPath));
        paths.AddRange(RawItems.Select(e => e.FullPath));
        paths.AddRange(new[]
        {
            LookFixture.GarbageWeaponPath, LookFixture.GarbageAvatarPath, LookFixture.TruncatedWeaponPath, LookFixture.TruncatedAvatarPath, MissingPath,
        });
        return paths;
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
