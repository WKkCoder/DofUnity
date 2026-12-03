using Dnf.Data;
using Dnf.Script;

namespace Dnf.Game.Tests;

/// <summary>
/// 女性枪手的两个节奏系数(G-2b,data/skill/gunner.sd 的 [float] 块):按键查;读不到的一律 1.0,不抛异常。数据全是合成的(取值是编的,与原版无关)。
/// </summary>
public class GunnerRatesTests
{
    private static ScriptValue S(string text) => new(ScriptValueKind.String, 0, text);

    private static ScriptValue I(int v) => new(ScriptValueKind.Int, v, null);

    private static ScriptValue F(float v) => new(ScriptValueKind.Float, BitConverter.SingleToInt32Bits(v), null);

    private static ScriptLine Block(string tag, params ScriptValue[] values) => new(tag, values);

    private static GunnerRates Of(params ScriptLine[] lines) => GunnerRates.Parse(lines);

    // ------------------------------------------------------------------ 按键取值

    [Fact]
    public void BothCoefficientsAreReadByKeyWhateverTheirOrderAndNeighbours()
    {
        // 两个键之间、前后都夹着别的键;取值用二进制能精确表示的数(0.75、1.25),期望值可以手算
        GunnerRates rates = Of(Block("[float]", S("sl start size rate"), I(2), S(GunnerRates.DrawSpeedKey), F(1.25f), S("gp size rate"), F(1.5f),
            S(GunnerRates.ShootDelayKey), F(0.75f), S("lfs volume rate"), I(0)));

        Assert.Equal(0.75, rates.FemaleShootDelay);
        Assert.Equal(1.25, rates.FemaleDrawSpeed);
    }

    [Fact]
    public void TheKeysAreTheFileSpellingsAndAreCaseInsensitive()
    {
        Assert.Equal("data/skill/gunner.sd", GunnerRates.Path);
        Assert.Equal("at gun shoot delay rate", GunnerRates.ShootDelayKey);
        Assert.Equal("at gun draw speed rate", GunnerRates.DrawSpeedKey);

        GunnerRates rates = Of(Block("[FLOAT]", S("AT GUN SHOOT DELAY RATE"), F(0.5f), S("At Gun Draw Speed Rate"), F(2.0f)));

        Assert.Equal(0.5, rates.FemaleShootDelay);
        Assert.Equal(2.0, rates.FemaleDrawSpeed);
    }

    [Fact]
    public void ANumberWrittenAsAnIntegerCountsToo()
    {
        GunnerRates rates = Of(Block("[float]", S(GunnerRates.ShootDelayKey), I(2), S(GunnerRates.DrawSpeedKey), new ScriptValue(ScriptValueKind.Hex, 3, null)));

        Assert.Equal(2.0, rates.FemaleShootDelay);
        Assert.Equal(3.0, rates.FemaleDrawSpeed);
    }

    [Fact]
    public void AMissingKeyIsNeutralAndTheOtherOneStillCounts()
    {
        GunnerRates onlyDelay = Of(Block("[float]", S(GunnerRates.ShootDelayKey), F(0.5f)));
        GunnerRates onlyDraw = Of(Block("[float]", S(GunnerRates.DrawSpeedKey), F(1.5f)));

        Assert.Equal((0.5, 1.0), (onlyDelay.FemaleShootDelay, onlyDelay.FemaleDrawSpeed));
        Assert.Equal((1.0, 1.5), (onlyDraw.FemaleShootDelay, onlyDraw.FemaleDrawSpeed));
    }

    [Fact]
    public void AKeyWrittenTwiceTakesTheFirstValue()
    {
        GunnerRates rates = Of(Block("[float]", S(GunnerRates.ShootDelayKey), F(0.5f), S(GunnerRates.DrawSpeedKey), F(1.5f),
            S(GunnerRates.ShootDelayKey), F(0.25f), S(GunnerRates.DrawSpeedKey), F(2.5f)));

        Assert.Equal((0.5, 1.5), (rates.FemaleShootDelay, rates.FemaleDrawSpeed));
    }

    [Fact]
    public void OnlyTheFirstFloatBlockCounts()
    {
        GunnerRates rates = Of(Block("[float]", S(GunnerRates.ShootDelayKey), F(0.5f)), Block("[float]", S(GunnerRates.DrawSpeedKey), F(1.5f), S(GunnerRates.ShootDelayKey), F(0.25f)));

        Assert.Equal((0.5, 1.0), (rates.FemaleShootDelay, rates.FemaleDrawSpeed));
    }

    [Fact]
    public void TheSameKeysInOtherBlocksOrOutsideAnyBlockAreIgnored()
    {
        GunnerRates rates = Of(
            Block(null, S(GunnerRates.ShootDelayKey), F(0.5f)),
            Block("[int]", S(GunnerRates.ShootDelayKey), I(7), S(GunnerRates.DrawSpeedKey), I(9)),
            Block("[/int]"),
            Block("[string]", S(GunnerRates.ShootDelayKey), S("0.25")));

        Assert.Equal((1.0, 1.0), (rates.FemaleShootDelay, rates.FemaleDrawSpeed));
    }

    // ------------------------------------------------------------------ 读不到 → 中性

    [Fact]
    public void NoLinesAndEmptyLinesGiveNeutralRates()
    {
        foreach (GunnerRates rates in new[] { GunnerRates.Parse(null), GunnerRates.Parse(Array.Empty<ScriptLine>()), GunnerRates.Neutral, new GunnerRates(1.0, 1.0), Of(Block("[float]")) })
        {
            Assert.Equal((1.0, 1.0), (rates.FemaleShootDelay, rates.FemaleDrawSpeed));
        }
    }

    [Fact]
    public void NonPositiveOrUnreadableValuesBecomeNeutral()
    {
        // 0、负数、无穷与非数不是能乘进时间里的倍率;值不是数(又是个字符串)也不算
        foreach (float bad in new[] { 0.0f, -0.5f, float.PositiveInfinity, float.NaN })
        {
            GunnerRates rates = Of(Block("[float]", S(GunnerRates.ShootDelayKey), F(bad), S(GunnerRates.DrawSpeedKey), F(1.5f)));

            Assert.Equal((1.0, 1.5), (rates.FemaleShootDelay, rates.FemaleDrawSpeed));
        }
        GunnerRates notANumber = Of(Block("[float]", S(GunnerRates.ShootDelayKey), S("oops"), S(GunnerRates.DrawSpeedKey), F(2.0f)));
        Assert.Equal((1.0, 2.0), (notANumber.FemaleShootDelay, notANumber.FemaleDrawSpeed));

        var direct = new GunnerRates(-3.0, 0.0);
        Assert.Equal((1.0, 1.0), (direct.FemaleShootDelay, direct.FemaleDrawSpeed));
    }

    [Fact]
    public void AValueWithoutItsKeyIsSkippedAndDoesNotShiftTheNextPair()
    {
        // 开头多出一个没有键的数;随后的键值对照样对得上
        GunnerRates rates = Of(Block("[float]", F(9.0f), S(GunnerRates.ShootDelayKey), F(0.5f), F(8.0f), S(GunnerRates.DrawSpeedKey), F(1.5f)));

        Assert.Equal((0.5, 1.5), (rates.FemaleShootDelay, rates.FemaleDrawSpeed));
    }

    // ------------------------------------------------------------------ GameData.GunnerRates

    private static (byte[] Strings, byte[] Script) SdBytes()
    {
        var b = new TokenStreamBuilder();
        b.Tag("[float]").Str("sl start size rate").Float(2.0f).Str(GunnerRates.DrawSpeedKey).Float(1.25f).Str(GunnerRates.ShootDelayKey).Float(0.75f).Tag("[/float]");
        return (b.StringTableBytes(), b.Bytes());
    }

    [Fact]
    public void GameDataReadsTheRatesFromThePathOnceAndKeepsThem()
    {
        (byte[] strings, byte[] script) = SdBytes();
        var data = new GameData(new MemoryScriptSource().AddBytes(GameData.StringTablePath, strings).AddBytes(GunnerRates.Path, script));

        GunnerRates rates = data.GunnerRates;

        Assert.Equal((0.75, 1.25), (rates.FemaleShootDelay, rates.FemaleDrawSpeed));
        Assert.Same(rates, data.GunnerRates);
    }

    [Fact]
    public void GameDataWithoutTheFileOrWithAnUnreadableOneGivesNeutralRatesWithoutThrowing()
    {
        (byte[] strings, byte[] script) = SdBytes();
        var noFile = new GameData(new MemoryScriptSource().AddBytes(GameData.StringTablePath, strings));
        var noStrings = new GameData(new MemoryScriptSource().AddBytes(GunnerRates.Path, script));
        var junk = new GameData(new MemoryScriptSource().AddBytes(GameData.StringTablePath, strings).AddBytes(GunnerRates.Path, new byte[] { 1, 2, 3, 4 }));

        foreach (GameData data in new[] { noFile, noStrings, junk })
        {
            Assert.Equal((1.0, 1.0), (data.GunnerRates.FemaleShootDelay, data.GunnerRates.FemaleDrawSpeed));
        }
    }
}
