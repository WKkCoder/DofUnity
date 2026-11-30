using System.Text;
using Dnf.Data;
using Dnf.Data.Tests;

namespace Dnf.Render.Tests;

/// <summary>
/// 武器图文件名规则的合成夹具(T-E):一个"带前缀"的迷你职业([ptester],部件文件名前缀 pt_),
/// 几件武器脚本分别覆盖:原名在图包里、只有带前缀的名字在、两个名字都在、层名带 at_ 前缀、层名末尾带数字、两个名字都不在;
/// 另有一件换装部件与一件层名带下划线却不以 at_ 开头的武器,用来钉住"换装部件的路径规则没变"。
/// 图片都是 1×1 的纯色占位,只为了"图包里有这个名字"。所有路径、编号都是随手取的合成数,与原版数据无关。
/// </summary>
internal sealed class WeaponNamingFixture : IDisposable
{
    public const string ChrPath = "character/ptest/ptest.chr";
    public const string JobTag = "[ptester]";
    public const string EquipRoot = "equipment/character/ptest";
    public const string AvatarImageRoot = "sprite/character/ptest/equipment/avatar";
    public const string WeaponImageRoot = "sprite/character/ptest/equipment/weapon";

    /// <summary>图片的路径(小写)。</summary>
    public static string Staff(string file) => WeaponImageRoot + "/staff/" + file;

    /// <summary>一件装备脚本:路径(相对职业目录)、类型、变体两个数、层(顺序键与层名)。</summary>
    public sealed record Equ(string Path, string Type, int A, int B, params (int Key, string Name)[] Layers)
    {
        public string FullPath => EquipRoot + "/" + Path;
    }

    // 原名在图包里(staff0003b/c.img)
    public static readonly Equ PlainWeapon = new("weapon/staff/plain.equ", "[weapon]", 0, 3, (100, "staffb"), (200, "staffc"));

    // 只有带前缀的名字在(pt_staff0004b/c.img)
    public static readonly Equ PrefixedWeapon = new("weapon/staff/prefixed.equ", "[weapon]", 0, 4, (100, "staffb"), (200, "staffc"));

    // 两个名字都在(staff0005c.img 与 pt_staff0005c.img):原名优先
    public static readonly Equ BothWeapon = new("weapon/staff/both.equ", "[weapon]", 0, 5, (100, "staffc"));

    // 层名带 at_ 前缀,图包里只有带职业前缀的名字(pt_staff0006b/c.img)
    public static readonly Equ AtPrefixedWeapon = new("weapon/staff/atprefixed.equ", "[weapon]", 0, 6, (100, "at_staffb"), (200, "at_staffc"));

    // 层名带 at_ 前缀,图包里是不带前缀的原名(staff0007c.img)
    public static readonly Equ AtPlainWeapon = new("weapon/staff/atplain.equ", "[weapon]", 0, 7, (100, "at_staffc"));

    // 两个名字都不在
    public static readonly Equ MissingWeapon = new("weapon/staff/missing.equ", "[weapon]", 0, 8, (100, "staffc"));

    // 层名末尾带数字:数字留在字母后面(pt_staff0009b1.img)
    public static readonly Equ DigitWeapon = new("weapon/staff/digit.equ", "[weapon]", 0, 9, (100, "staffb1"));

    // 层名带下划线但不以 at_ 开头的武器:仍按换装部件的路径规则走(旧行为)
    public static readonly Equ OddWeapon = new("weapon/staff/odd.equ", "[weapon]", 0, 3, (100, "odd_c"));

    // 换装部件:层名 coat_a → 换装目录下 coat/ 里的 pt_coat0105a.img
    public static readonly Equ Coat = new("avatar/coat/coat.equ", "[coat avatar]", 1, 5, (500, "coat_a"));

    // 换装部件,层名恰好以 at_ 开头:不是武器,at_ 不是要取掉的前缀,"at" 就是部件名(换装目录下 at/ 里的 pt_at0105coat_a.img)
    public static readonly Equ AtNamedPart = new("avatar/coat/atcoat.equ", "[coat avatar]", 1, 5, (500, "at_coat_a"));

    // 武器,层名以 at 开头但后面不是下划线:不是 AT 职业的前缀,整个名字都是种类(atstaff0010b.img)
    public static readonly Equ AtWithoutUnderscoreWeapon = new("weapon/staff/atstaff.equ", "[weapon]", 0, 10, (100, "atstaffb"));

    public static readonly IReadOnlyList<Equ> AllEqu = new[]
    {
        PlainWeapon, PrefixedWeapon, BothWeapon, AtPrefixedWeapon, AtPlainWeapon, MissingWeapon, DigitWeapon, OddWeapon, Coat,
        AtNamedPart, AtWithoutUnderscoreWeapon,
    };

    /// <summary>放进图包的图片路径。</summary>
    public static readonly string[] Images =
    {
        Staff("staff0003b.img"), Staff("staff0003c.img"),
        Staff("pt_staff0004b.img"), Staff("pt_staff0004c.img"),
        Staff("staff0005c.img"), Staff("pt_staff0005c.img"),
        Staff("pt_staff0006b.img"), Staff("pt_staff0006c.img"),
        Staff("staff0007c.img"),
        Staff("pt_staff0009b1.img"),
        Staff("atstaff0010b.img"),
        AvatarImageRoot + "/skin/pt_body0000.img",
        AvatarImageRoot + "/coat/pt_coat0105a.img",
    };

    private const byte TagType = (byte)TokenType.Tag;
    private const byte IntType = (byte)TokenType.Int;
    private const byte StrType = (byte)TokenType.String;

    private readonly List<string> _pool = new();

    public string Root { get; }

    public WeaponNamingFixture()
    {
        Root = Path.Combine(Path.GetTempPath(), "dnf-weaponnaming-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(Root, "ImagePacks2"));

        var scripts = new List<(string Name, byte[] Data)>
        {
            (ChrPath, Tokens(Tag("[body image path]"), Str("Character/Ptest/Equipment/Avatar/skin/pt_body%04d.img"))),
        };
        foreach (Equ equ in AllEqu)
        {
            scripts.Add((equ.FullPath, BuildEqu(equ)));
        }

        // 先把所有脚本里的字符串都登记好,再生成字符串表(标记流里存的是字符串表的序号)
        var strings = new List<byte[]>();
        foreach (string s in _pool)
        {
            strings.Add(Encoding.ASCII.GetBytes(s));
        }
        var files = new List<TestData.PvfFileSpec> { new("stringtable.bin", TestData.BuildStringTable(strings), 0) };
        foreach ((string name, byte[] data) in scripts)
        {
            files.Add(new TestData.PvfFileSpec(name, data, 0));
        }
        (byte[] pvf, int _) = TestData.BuildPvf(files, validChecksums: true);
        File.WriteAllBytes(Path.Combine(Root, "Script.pvf"), pvf);

        var images = new List<(string Name, byte[] Data)>();
        foreach (string path in Images)
        {
            images.Add((path, BuildImg()));
        }
        File.WriteAllBytes(Path.Combine(Root, "ImagePacks2", "a_weaponnaming.npk"), TestData.BuildNpk(images));
    }

    private (byte, int) Tag(string text) => (TagType, Intern(text));

    private (byte, int) Str(string text) => (StrType, Intern(text));

    private static (byte, int) Int(int value) => (IntType, value);

    private static byte[] Tokens(params (byte Type, int Value)[] tokens) => TestData.BuildTokenScript(tokens);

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

    private byte[] BuildEqu(Equ equ)
    {
        var tokens = new List<(byte Type, int Value)>
        {
            Tag("[equipment type]"), Str(equ.Type),
            Tag("[animation job]"), Str(JobTag),
            Tag("[variation]"), Int(equ.A), Int(equ.B),
            Tag("[layer variation]"),
        };
        foreach ((int key, string name) in equ.Layers)
        {
            tokens.Add(Int(key));
            tokens.Add(Str(name));
        }
        return TestData.BuildTokenScript(tokens);
    }

    // 1×1 不透明的 IMG:只要图包里有这个名字
    private static byte[] BuildImg()
    {
        var bgra = new byte[] { 10, 20, 30, 255 };
        TestData.ImgFrameSpec f = TestData.ImgFrameSpec.Raw(ImgPixelFormat.Argb8888, 1, 1, bgra);
        f.FrameWidth = 1;
        f.FrameHeight = 1;
        return TestData.BuildImg(new[] { f });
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
