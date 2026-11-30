using Dnf.Data;
using Dnf.Data.Tests;

namespace Dnf.Render.Tests;

/// <summary>
/// 神枪手线 G-1 第 1 步:攻击动画"定住帧"的放行策略(<see cref="HoldFramePolicy"/>)与带策略的时间轴构造函数。
/// 全部用合成动画(帧延时是手算的字面数),不含任何原版素材或数值。
/// </summary>
public class HoldFramePolicyTests
{
    private static AniFile Ani(params int[] delays)
    {
        var frames = new List<TestData.AniFrameSpec>();
        foreach (int d in delays)
        {
            var f = new TestData.AniFrameSpec { ImageIndex = 0, FrameIndex = frames.Count };
            if (d >= 0)
            {
                f.Props.Add((12, TestData.LE32(d)));
            }
            frames.Add(f);
        }
        return AniFile.Parse(TestData.BuildAni(new[] { "A.img" }, Array.Empty<(ushort, byte[])>(), frames));
    }

    /// <summary>带循环标志(全局属性 0,首字节非 0)的动画。</summary>
    private static AniFile LoopingAni(params int[] delays)
    {
        var frames = new List<TestData.AniFrameSpec>();
        foreach (int d in delays)
        {
            var f = new TestData.AniFrameSpec { ImageIndex = 0, FrameIndex = frames.Count };
            f.Props.Add((12, TestData.LE32(d)));
            frames.Add(f);
        }
        return AniFile.Parse(TestData.BuildAni(new[] { "A.img" }, new (ushort, byte[])[] { (0, new byte[] { 1 }) }, frames));
    }

    [Fact]
    public void ThePlaceholderPolicyUsesTheSharedHoldDelayAndTheSwordmanLastFrameValue()
    {
        Assert.Equal(5000, TownHero.HoldDelayMs);
        Assert.Equal(150, HoldFramePolicy.PlaceholderReleaseMs);
        Assert.Equal(5000, HoldFramePolicy.Placeholder.ThresholdMs);
        Assert.Equal(150, HoldFramePolicy.Placeholder.ReleaseMs);
    }

    [Fact]
    public void ApplyReplacesOnlyDelaysAtOrAboveTheThreshold()
    {
        var policy = new HoldFramePolicy(5000, 150);
        Assert.Equal(new[] { 0, 1, 80, 4999, 150, 150, 150 }, new[] { policy.Apply(0), policy.Apply(1), policy.Apply(80), policy.Apply(4999), policy.Apply(5000), policy.Apply(5001), policy.Apply(10000) });
        var zero = new HoldFramePolicy(300, 0);
        Assert.Equal(new[] { 299, 0 }, new[] { zero.Apply(299), zero.Apply(300) });
    }

    [Fact]
    public void TheConstructorRejectsNonPositiveThresholdsAndNegativeReleases()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new HoldFramePolicy(0, 150));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HoldFramePolicy(-1, 150));
        Assert.Throws<ArgumentOutOfRangeException>(() => new HoldFramePolicy(5000, -1));
        var edge = new HoldFramePolicy(1, 0);
        Assert.Equal((1, 0), (edge.ThresholdMs, edge.ReleaseMs));
    }

    [Fact]
    public void PoliciesCompareByValue()
    {
        var a = new HoldFramePolicy(5000, 150);
        var b = new HoldFramePolicy(5000, 150);
        Assert.True(a.Equals(b));
        Assert.True(a.Equals((object)b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.False(a.Equals(new HoldFramePolicy(5000, 151)));
        Assert.False(a.Equals(new HoldFramePolicy(4999, 150)));
        Assert.False(a.Equals((HoldFramePolicy)null));
        Assert.False(a.Equals("5000/150"));
        Assert.True(HoldFramePolicy.Placeholder.Equals(a));
    }

    [Fact]
    public void TheTimelineOverloadShortensOnlyHoldFramesAndKeepsTheRest()
    {
        // 帧 0、1 各 100,最后一帧 10000:不带策略 10200,带策略 100 + 100 + 150 = 350
        AniFile ani = Ani(100, 100, 10000);
        var plain = new AniTimeline(ani);
        var held = new AniTimeline(ani, 5000, 150);
        Assert.Equal(10200, plain.TotalMilliseconds);
        Assert.Equal(350, held.TotalMilliseconds);
        Assert.Equal(new[] { 0, 0, 1, 1, 2, 2, 2 }, new[] { held.FrameAt(0), held.FrameAt(99), held.FrameAt(100), held.FrameAt(199), held.FrameAt(200), held.FrameAt(349), held.FrameAt(5000) });
        Assert.Equal(new long[] { 0, 100, 200 }, Enumerable.Range(0, 3).Select(held.StartMs).ToArray());
        Assert.Equal(new long[] { 100, 100, 150 }, Enumerable.Range(0, 3).Select(held.FrameLengthMs).ToArray());
        Assert.Equal(new long[] { 100, 100, 10000 }, Enumerable.Range(0, 3).Select(plain.FrameLengthMs).ToArray());
    }

    [Fact]
    public void ThresholdBoundaryAndMidFrameHoldsAreHandledPerFrame()
    {
        // 4999 不到阈值原样;5000 正好算定住帧;中间的定住帧也换(不只最后一帧);没写延时的帧仍是 0
        AniFile ani = Ani(4999, 5000, 70, 9000, -1, 30);
        var held = new AniTimeline(ani, 5000, 150);
        Assert.Equal(new long[] { 4999, 150, 70, 150, 0, 30 }, Enumerable.Range(0, 6).Select(held.FrameLengthMs).ToArray());
        Assert.Equal(4999 + 150 + 70 + 150 + 30, held.TotalMilliseconds);
    }

    [Fact]
    public void AZeroReleaseMakesTheHoldFrameTakeNoTime()
    {
        AniFile ani = Ani(100, 10000);
        var held = new AniTimeline(ani, 5000, 0);
        Assert.Equal(100, held.TotalMilliseconds);
        Assert.Equal(0, held.FrameLengthMs(1));
        Assert.Equal(0, held.FrameAt(50));
    }

    [Fact]
    public void WithoutAnyHoldFrameTheOverloadEqualsThePlainTimeline()
    {
        AniFile ani = Ani(100, 200, 300);
        var plain = new AniTimeline(ani);
        var held = new AniTimeline(ani, 5000, 150);
        Assert.Equal(plain.TotalMilliseconds, held.TotalMilliseconds);
        for (long t = 0; t <= 700; t += 25)
        {
            Assert.Equal(plain.FrameAt(t), held.FrameAt(t));
        }
        Assert.Equal(plain.Loops, held.Loops);
    }

    [Fact]
    public void TheTimelineOverloadKeepsTheLoopFlagAndWrapsAtTheShortenedTotal()
    {
        // 循环动画:帧 100、100、10000;带策略后一圈 100 + 100 + 150 = 350 毫秒,350 毫秒处回到第 0 帧(没有循环标志的话会停在最后一帧)
        AniFile ani = LoopingAni(100, 100, 10000);
        var plain = new AniTimeline(ani);
        var held = new AniTimeline(ani, 5000, 150);
        Assert.True(plain.Loops);
        Assert.True(held.Loops);
        Assert.Equal(350, held.TotalMilliseconds);
        Assert.Equal(new[] { 0, 1, 2, 0, 1, 2 }, new[] { held.FrameAt(0), held.FrameAt(100), held.FrameAt(200), held.FrameAt(350), held.FrameAt(450), held.FrameAt(550) });
        Assert.Equal(0, held.FrameAt(350 * 1000L));
    }

    [Fact]
    public void TheTimelineOverloadValidatesItsArguments()
    {
        AniFile ani = Ani(100);
        Assert.Throws<ArgumentNullException>(() => new AniTimeline(null, 5000, 150));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AniTimeline(ani, 0, 150));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AniTimeline(ani, -5, 150));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AniTimeline(ani, 5000, -1));
    }
}
