using Dnf.Data;

namespace Dnf.Render.Tests;

/// <summary>
/// 世界里的一次性动画特效(证据 E-076)。数据是合成的:350 毫秒——空帧 150、皮肤 IMG 第 0 帧 50、第 1 帧 50、空帧 100(见 <see cref="AvatarFixture.HardAttackEffect1"/>),
/// 皮肤 IMG 的第 k 帧红色通道 = 200 + k,帧头偏移 (-3, -4),宽 2;.ani 帧偏移 (-5, -8)。
/// </summary>
public class AnimatedEffectTests
{
    [Fact]
    public void AnEffectShowsNothingDuringItsLeadingEmptyFrameThenTheImageFramesInOrderAndEndsAfterItsDuration()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        var projection = new TownProjection(0, 200);
        AnimatedEffect e = AnimatedEffect.Create(assets, AvatarFixture.HardAttackEffect1, 100, 50, 0, false);

        Assert.NotNull(e);
        Assert.Equal(AvatarFixture.EffectDurationMs, e.DurationMs);
        Assert.False(e.Finished);
        Assert.Null(e.Sprite(assets, projection));                       // 第 0 帧是空帧(0 到 150 毫秒)
        e.Advance(149);
        Assert.Null(e.Sprite(assets, projection));

        e.Advance(1);                                                    // 150 毫秒:第 1 帧,皮肤 IMG 第 0 帧
        SceneSprite a = e.Sprite(assets, projection);
        Assert.Equal((1, 200), (a.AniFrame, (int)a.Frame.Rgba[0]));
        // 位置 = 世界 − 镜头 + .ani 偏移 + IMG 头偏移:x = 100 − 5 − 3 = 92,y = 50 + 200 − 8 − 4 = 238;排序键比主角的世界 y 大 1,画在主角前面
        Assert.Equal((92, 238, 51), (a.ScreenX, a.ScreenY, a.SortKey));
        Assert.Equal((SpriteBlend.Normal, false, -1), (a.Blend, a.Mirrored, a.NpcId));
        Assert.Equal(AvatarFixture.HardAttackEffect1, a.AnimationPath);

        e.Advance(50);                                                   // 200 毫秒:第 2 帧,皮肤 IMG 第 1 帧
        SceneSprite b = e.Sprite(assets, projection);
        Assert.Equal((2, 201), (b.AniFrame, (int)b.Frame.Rgba[0]));

        e.Advance(50);                                                   // 250 毫秒:尾部的空帧
        Assert.Null(e.Sprite(assets, projection));
        Assert.False(e.Finished);
        e.Advance(99);
        Assert.False(e.Finished);
        e.Advance(1);                                                    // 350 毫秒:播完
        Assert.True(e.Finished);
        Assert.Null(e.Sprite(assets, projection));
        e.Advance(-10);                                                  // 负的时间不倒带
        Assert.True(e.Finished);
    }

    [Fact]
    public void AnEffectKnowsWhenItsFlaggedKeyFrameStartsAndReportsItReachedFromThenOn()
    {
        // 合成动画(M44,证据 E-137):空帧 50、图 50、图 50(关键帧标志 7)、空帧 100 毫秒,共 250 毫秒;标志帧从 100 毫秒起
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        AnimatedEffect e = AnimatedEffect.Create(assets, AvatarFixture.WaveEffect2, 100, 50, 0, false);

        Assert.Equal(250, e.DurationMs);
        Assert.Equal(AvatarFixture.WaveEffect2FlagMs, e.KeyFrameStartMs(AvatarFixture.WaveEffect2Flag));
        Assert.Equal(-1, e.KeyFrameStartMs(99));
        Assert.False(e.ReachedKeyFrame(AvatarFixture.WaveEffect2Flag));
        e.Advance(99);
        Assert.False(e.ReachedKeyFrame(AvatarFixture.WaveEffect2Flag));
        e.Advance(1);
        Assert.True(e.ReachedKeyFrame(AvatarFixture.WaveEffect2Flag));
        e.Advance(500);                                                  // 播完以后也一直为真
        Assert.True(e.ReachedKeyFrame(AvatarFixture.WaveEffect2Flag));

        // 动画里没有的标志:播完才算到(免得依赖它的状态卡住)
        AnimatedEffect other = AnimatedEffect.Create(assets, AvatarFixture.WaveEffect2, 100, 50, 0, false);
        other.Advance(249);
        Assert.False(other.ReachedKeyFrame(99));
        other.Advance(1);
        Assert.True(other.ReachedKeyFrame(99));

        // 没带标志的普通特效:任何标志都要播完才算到
        AnimatedEffect plain = AnimatedEffect.Create(assets, AvatarFixture.HardAttackEffect1, 100, 50, 0, false);
        Assert.Equal(-1, plain.KeyFrameStartMs(1));
    }

    [Fact]
    public void FacingLeftMirrorsAboutTheWorldXAndTheFramesOwnGraphicEffectDecidesTheBlend()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        var projection = new TownProjection(10, 200);
        AnimatedEffect plain = AnimatedEffect.Create(assets, AvatarFixture.HardAttackEffect1, 100, 50, 0, true, sortBias: 3);
        AnimatedEffect glow = AnimatedEffect.Create(assets, AvatarFixture.HardAttackEffect2, 100, 50, 0, true);
        plain.Advance(160);
        glow.Advance(160);

        SceneSprite p = plain.Sprite(assets, projection);
        SceneSprite g = glow.Sprite(assets, projection);
        Assert.True(p.Mirrored);
        // 翻转后的左边缘 = 世界 x − 镜头 − (.ani x + IMG x + 宽) = 100 − 10 − (−5 − 3 + 2) = 96
        Assert.Equal((96, 238, 53), (p.ScreenX, p.ScreenY, p.SortKey));
        Assert.Equal(SpriteBlend.Normal, p.Blend);
        Assert.Equal(SpriteBlend.Additive, g.Blend);                     // 第二层每帧带图形特效 2
    }

    [Fact]
    public void ALiftedEffectDrawsHigherAndAMissingOrEmptyAnimationMakesNoEffect()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        var projection = new TownProjection(0, 200);
        AnimatedEffect high = AnimatedEffect.Create(assets, AvatarFixture.HardAttackEffect1, 100, 50, 30, false);
        high.Advance(150);
        Assert.Equal(238 - 30, high.Sprite(assets, projection).ScreenY);

        Assert.Null(AnimatedEffect.Create(assets, "character/test/effect/animation/nothing.ani", 0, 0, 0, false));
        Assert.Null(AnimatedEffect.Create(assets, null, 0, 0, 0, false));
        Assert.Null(AnimatedEffect.Create(null, AvatarFixture.HardAttackEffect1, 0, 0, 0, false));
    }

    [Fact]
    public void APersistentEffectNeverFinishesAndHoldsTheLastFrameOfANonLoopingAnimationOrLoopsForever()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        var projection = new TownProjection(0, 200);
        // 木柴:两帧各 100 毫秒、不循环(皮肤 IMG 第 0、1 帧);光晕:同样两帧但循环
        AnimatedEffect once = AnimatedEffect.Create(assets, AvatarFixture.CampBaseAni, 100, 50, 0, false);
        AnimatedEffect held = AnimatedEffect.Create(assets, AvatarFixture.CampBaseAni, 100, 50, 0, false, persistent: true);
        AnimatedEffect loop = AnimatedEffect.Create(assets, AvatarFixture.CampGlowAni, 100, 50, 0, false, persistent: true);
        Assert.False(once.Persistent);
        Assert.True(held.Persistent);

        foreach (AnimatedEffect e in new[] { once, held, loop })
        {
            e.Advance(150);
        }
        Assert.Equal(201, once.Sprite(assets, projection).Frame.Rgba[0]);   // 第 1 帧(红色通道 = 200 + 帧号)
        Assert.Equal(201, held.Sprite(assets, projection).Frame.Rgba[0]);
        Assert.Equal(201, loop.Sprite(assets, projection).Frame.Rgba[0]);

        foreach (AnimatedEffect e in new[] { once, held, loop })
        {
            e.Advance(5000);                                                // 总共 5150 毫秒
        }
        Assert.True(once.Finished);                                         // 一次性的播完就没了
        Assert.Null(once.Sprite(assets, projection));
        Assert.False(held.Finished);                                        // 常驻的不消失,不循环的停在最后一帧
        Assert.Equal(201, held.Sprite(assets, projection).Frame.Rgba[0]);
        Assert.False(loop.Finished);                                        // 循环的继续循环:5150 mod 200 = 150 → 第 1 帧
        Assert.Equal(201, loop.Sprite(assets, projection).Frame.Rgba[0]);
        loop.Advance(50);                                                   // 5200 mod 200 = 0 → 回到第 0 帧
        Assert.False(loop.Finished);
        Assert.Equal(200, loop.Sprite(assets, projection).Frame.Rgba[0]);
    }

    [Fact]
    public void TheRateScalesHowFastTheAnimationAdvancesAndTheDefaultRateIsOne()
    {
        // M3b-1:枪口火光的速率 = 放行时主角动画的速率;缺省 1.0,别处的特效一字不变。350 毫秒的动画:速率 2.0 走 175 毫秒墙钟就播完,速率 0.5 要 700 毫秒
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        var projection = new TownProjection(0, 200);
        AnimatedEffect normal = AnimatedEffect.Create(assets, AvatarFixture.HardAttackEffect1, 100, 50, 0, false);
        AnimatedEffect fast = AnimatedEffect.Create(assets, AvatarFixture.HardAttackEffect1, 100, 50, 0, false);
        AnimatedEffect slow = AnimatedEffect.Create(assets, AvatarFixture.HardAttackEffect1, 100, 50, 0, false);
        fast.Rate = 2.0;
        slow.Rate = 0.5;
        Assert.Equal((1.0, 2.0, 0.5), (normal.Rate, fast.Rate, slow.Rate));

        foreach (AnimatedEffect e in new[] { normal, fast, slow })
        {
            e.Advance(100);
        }
        Assert.Equal((100.0, 200.0, 50.0), (normal.AgeMs, fast.AgeMs, slow.AgeMs));
        Assert.Equal(2, fast.Sprite(assets, projection).AniFrame);          // 年龄 200 毫秒:第 2 帧(皮肤 IMG 第 1 帧);同样的墙钟 100 毫秒原速只到 100(空帧)
        Assert.Null(normal.Sprite(assets, projection));

        fast.Advance(74);                                                   // 墙钟共 174:年龄 348,差 2 毫秒
        Assert.False(fast.Finished);
        fast.Advance(1);                                                    // 175:年龄 350,播完
        Assert.True(fast.Finished);

        slow.Advance(599);                                                  // 墙钟共 699:年龄 50 + 299.5 = 349.5
        Assert.False(slow.Finished);
        slow.Advance(1);                                                    // 700:年龄 350,播完
        Assert.True(slow.Finished);
        Assert.False(normal.Finished);                                      // 原速的还差 250 毫秒
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void ARateThatIsNotAPositiveFiniteNumberFallsBackToOneEvenWhenItWasSetBefore(double bad)
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        AnimatedEffect e = AnimatedEffect.Create(assets, AvatarFixture.HardAttackEffect1, 100, 50, 0, false);
        e.Rate = 3.5;
        Assert.Equal(3.5, e.Rate);

        e.Rate = bad;

        Assert.Equal(1.0, e.Rate);
        e.Advance(40);
        Assert.Equal(40.0, e.AgeMs);
    }

    [Fact]
    public void ANegativeAdvanceNeverRewindsAtAnyRateAndAZeroAdvanceAddsNothing()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        AnimatedEffect e = AnimatedEffect.Create(assets, AvatarFixture.HardAttackEffect1, 100, 50, 0, false);
        e.Rate = 2.0;
        e.Advance(30);

        e.Advance(-10);
        e.Advance(0);

        Assert.Equal(60.0, e.AgeMs);
    }
}
