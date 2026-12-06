using System.Text;
using Dnf.Data;
using Dnf.Render;
using TestData = Dnf.Data.Tests.TestData;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5a-F1:<see cref="TownHero.EtcFrameStartMs"/> 的"夹在 int 上限"那一行。动画毫秒是 long 累加(帧时长是 int,几帧相加会超过 int 上限),
/// 返回值是 int:超过上限必须夹成 <see cref="int.MaxValue"/>,不能绕成负数或一个看似合理的小正数(去掉夹取时,40 亿绕成负数、60 亿绕成约 17 亿)。
/// 钉住夹取的两侧与恰好在边界上的值。动画是本文件自己造的小 PVF(只有一个带 [etc motion] 的角色脚本与两份只有帧时长的 .ani),
/// 数字全是编的;与真实数据无关。
/// </summary>
public sealed class EtcFrameStartMsOverflowTests : IDisposable
{
    private const string ChrPath = "character/etcoverflow/etcoverflow.chr";
    private const string BigPath = "character/etcoverflow/animation/big.ani";
    private const string EdgePath = "character/etcoverflow/animation/edge.ani";

    /// <summary>[etc motion] 里的下标:四帧各 20 亿毫秒,各帧开头 0、20 亿、40 亿、60 亿。</summary>
    private const int Big = 0;

    /// <summary>[etc motion] 里的下标:四帧 21 亿 4748 万 3646(= int 上限减一)、1、1、1 毫秒,各帧开头 0、上限减一、上限、上限加一。</summary>
    private const int Edge = 1;

    private readonly string _root;
    private readonly DnfAssets _assets;
    private readonly GunnerLookWorld _world = new(JobCombatProfile.GunnerJob);

    public EtcFrameStartMsOverflowTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "dnf-etcoverflow-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "ImagePacks2"));

        var pool = new List<string> { "[etc motion]", "animation/big.ani", "animation/edge.ani" };
        byte[] chr = TestData.BuildTokenScript(new (byte Type, int Value)[]
        {
            ((byte)TokenType.Tag, 0), ((byte)TokenType.String, 1), ((byte)TokenType.String, 2),
        });
        var files = new List<TestData.PvfFileSpec>
        {
            new("stringtable.bin", TestData.BuildStringTable(pool.Select(s => Encoding.ASCII.GetBytes(s)).ToList()), 0),
            new(ChrPath, chr, 0),
            new(BigPath, Animation(2_000_000_000, 2_000_000_000, 2_000_000_000, 2_000_000_000), 0),
            new(EdgePath, Animation(int.MaxValue - 1, 1, 1, 1), 0),
        };
        (byte[] pvf, int _) = TestData.BuildPvf(files, validChecksums: true);
        File.WriteAllBytes(Path.Combine(_root, "Script.pvf"), pvf);
        _assets = DnfAssets.Open(_root);
    }

    public void Dispose()
    {
        _assets.Dispose();
        _world.Dispose();
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>只有帧时长的 .ani:每个 <paramref name="delays"/> 一帧(不带图)。</summary>
    private static byte[] Animation(params int[] delays)
    {
        var frames = new List<TestData.AniFrameSpec>();
        foreach (int delay in delays)
        {
            var f = new TestData.AniFrameSpec();
            f.Props.Add((12, TestData.LE32(delay)));
            frames.Add(f);
        }
        return TestData.BuildAni(Array.Empty<string>(), new (ushort, byte[])[0], frames);
    }

    private TownHero Hero()
    {
        TownHero hero = _world.Fx.CreateHero();
        hero.LoadEtcMotions(_assets, ChrPath);
        return hero;
    }

    [Fact]
    public void ThePremiseHolds_TheTwoAnimationsAreLoadedAndTheirFramesAddUpPastTheIntRange()
    {
        TownHero hero = Hero();

        Assert.Equal(2, hero.EtcMotionCount);
        Assert.True(hero.HasEtcMotion(Big));
        Assert.True(hero.HasEtcMotion(Edge));
        Assert.Equal(2_000_000_000, hero.EtcFrameDelayMs(Big, 3));         // 帧自己的时长没被动过:只是前面各帧加起来超了 int
        Assert.Equal(int.MaxValue - 1, hero.EtcFrameDelayMs(Edge, 0));
    }

    [Theory]
    [InlineData(Big, 0, 0)]
    [InlineData(Big, 1, 2_000_000_000)]                // 夹取之下:原样
    [InlineData(Big, 2, int.MaxValue)]                 // 40 亿:去掉夹取会绕成负数
    [InlineData(Big, 3, int.MaxValue)]                 // 60 亿:去掉夹取会绕成约 17 亿的正数(看起来像合法值)
    [InlineData(Big, 99, int.MaxValue)]                // 帧号越界夹在最后一帧,再夹取
    [InlineData(Edge, 1, int.MaxValue - 1)]            // 夹取边界之下一毫秒:原样
    [InlineData(Edge, 2, int.MaxValue)]                // 恰好在上限:原样(也是上限)
    [InlineData(Edge, 3, int.MaxValue)]                // 上限加 1 毫秒:夹成上限,不是 int.MinValue
    public void TheFrameStartIsClampedToTheIntRangeInsteadOfWrappingAround(int index, int frame, int expected)
    {
        TownHero hero = Hero();

        int actual = hero.EtcFrameStartMs(index, frame);

        Assert.Equal(expected, actual);
        Assert.True(actual >= 0, "帧开头不能是负数:" + actual);
    }

    [Fact]
    public void TheClampOnlyAffectsTheReturnValueAndTheNextFrameStartsStillAddUpInLong()
    {
        TownHero hero = Hero();

        // 夹取只在返回处:动画的总时长(long 累加)照旧是各帧之和,不因为夹取而变
        Assert.Equal(8_000_000_000.0, hero.EtcMotionDurationMs(Big));
        Assert.Equal((double)(int.MaxValue - 1 + 3L), hero.EtcMotionDurationMs(Edge));
    }
}
