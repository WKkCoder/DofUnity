using Dnf.Data;
using Dnf.Data.Tests;

namespace Dnf.Render.Tests;

/// <summary>
/// <see cref="DnfAssets.FrameCountOf"/>(G-1b):只看帧表、不解码像素的"这张 IMG 一共几帧"。副本换装的动作覆盖检查靠它判断一件装备的图层够不够每个动作用到的帧号。
/// 数据全是合成的(临时目录里的小 PVF 与 NPK):一张三帧的 IMG、一个名字在图包里但内容不是合法 IMG 的条目。
/// </summary>
public sealed class DnfAssetsFrameCountTests : IDisposable
{
    private const string ThreeFrames = "sprite/test/three.img";
    private const string NotAnImg = "sprite/test/broken.img";

    private readonly string _root;
    private readonly DnfAssets _assets;

    public DnfAssetsFrameCountTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "dnf-framecount-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "ImagePacks2"));
        var files = new List<TestData.PvfFileSpec> { new("stringtable.bin", TestData.BuildStringTable(new List<byte[]>()), 0) };
        (byte[] pvf, int _) = TestData.BuildPvf(files, validChecksums: true);
        File.WriteAllBytes(Path.Combine(_root, "Script.pvf"), pvf);

        var frames = new List<TestData.ImgFrameSpec>();
        for (int k = 0; k < 3; k++)
        {
            TestData.ImgFrameSpec f = TestData.ImgFrameSpec.Raw(ImgPixelFormat.Argb8888, 2, 2, new byte[16]);
            f.FrameWidth = 2;
            f.FrameHeight = 2;
            frames.Add(f);
        }
        File.WriteAllBytes(Path.Combine(_root, "ImagePacks2", "a_frames.npk"), TestData.BuildNpk(new (string, byte[])[]
        {
            (ThreeFrames, TestData.BuildImg(frames)),
            (NotAnImg, new byte[] { 0x01, 0x02, 0x03, 0x04 }),
        }));
        _assets = DnfAssets.Open(_root);
    }

    public void Dispose()
    {
        _assets.Dispose();
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结论
        }
    }

    [Fact]
    public void ReportsTheFrameCountOfAnImgAndIgnoresCase()
    {
        Assert.Equal(3, _assets.FrameCountOf(ThreeFrames));
        Assert.Equal(3, _assets.FrameCountOf("SPRITE/Test/Three.IMG"));
    }

    [Fact]
    public void MissingNotAnImgAndNullNamesAreMinusOne()
    {
        Assert.Equal(-1, _assets.FrameCountOf("sprite/test/nope.img"));
        Assert.Equal(-1, _assets.FrameCountOf(NotAnImg));
        Assert.Equal(-1, _assets.FrameCountOf(null));
    }

    [Fact]
    public void AFrameExistsExactlyBelowTheCountAndThatAgreesWithTryGetFrame()
    {
        int count = _assets.FrameCountOf(ThreeFrames);
        for (int frame = -1; frame <= 4; frame++)
        {
            bool expected = frame >= 0 && frame < count;
            Assert.Equal(expected, _assets.TryGetFrame(ThreeFrames, frame, out _));
        }
        Assert.False(_assets.TryGetFrame(NotAnImg, 0, out _));        // 内容不是合法 IMG:取不到帧,帧数也是 -1,两边一致
        Assert.Equal(-1, _assets.FrameCountOf(NotAnImg));
    }
}
