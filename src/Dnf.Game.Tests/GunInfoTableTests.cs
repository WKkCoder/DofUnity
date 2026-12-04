using Dnf.Data;
using Dnf.Script;

namespace Dnf.Game.Tests;

/// <summary>
/// 枪手资料表(G-2,etc/gunnerdefaultguninfo.etc 的解析):每把枪一行(武器的 [sub type]),十个整数原样存着、七个字符串按槽取;
/// 缺文件、缺行、缺块、缺槽都不抛异常,对应的枪只是"读不到"(由调用方当作不射击)。数据全是合成的(路径与标签是编的)。
/// </summary>
public class GunInfoTableTests
{
    private static ScriptValue I(int v) => new(ScriptValueKind.Int, v, null);

    private static ScriptValue S(string text) => new(ScriptValueKind.String, 0, text);

    private static ScriptLine Flag(string tag) => new(tag, Array.Empty<ScriptValue>());

    private static ScriptLine Ints(string tag, params int[] values) => new(tag, values.Select(I).ToArray());

    private static ScriptLine Strs(string tag, params string[] values) => new(tag, values.Select(S).ToArray());

    /// <summary>一整行(与本机数据同样的块结构):[sub type] n、[integer] 一串整数 [/integer]、[string] 一串字符串 [/string]。</summary>
    private static ScriptLine[] Row(int subType, int[] ints, params string[] strings) => new[]
    {
        Ints("[sub type]", subType), Ints("[integer]", ints), Flag("[/integer]"), Strs("[string]", strings), Flag("[/string]"),
    };

    private static string[] Seven(int k) => new[]
    {
        "syn/up" + k + ".ptl", "syn/down" + k + ".ptl", "syn/jump" + k + ".ptl", "fire_a_" + k, "fire_b_" + k, "hit_" + k, "head_" + k,
    };

    private static ScriptLine[] Concat(params ScriptLine[][] parts) => parts.SelectMany(p => p).ToArray();

    // ------------------------------------------------------------------ 行与槽

    [Fact]
    public void EachSubTypeGetsItsOwnRowAndTheTenIntegersAreKeptVerbatimInFileOrder()
    {
        int[] ints0 = { 101, 202, 303, 404, 505, 606, 707, -808, 909, 1010 };
        int[] ints1 = { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        int[] ints2 = { -7, 2147483647, -2147483648, 3, 3, 3, 65535, -32768, 9, -9 };
        // 文件里的顺序是 2、0、1,不是按 [sub type] 升序
        ScriptLine[] lines = Concat(Row(2, ints2, Seven(2)), Row(0, ints0, Seven(0)), Row(1, ints1, Seven(1)));

        GunInfoTable table = GunInfoTable.Parse(lines);

        Assert.Equal(3, table.Count);
        Assert.Equal(new[] { 2, 0, 1 }, table.Rows.Select(r => r.SubType).ToArray());
        Assert.Equal(ints0, table.Row(0).RawInts.ToArray());
        Assert.Equal(ints1, table.Row(1).RawInts.ToArray());
        Assert.Equal(ints2, table.Row(2).RawInts.ToArray());
        Assert.Equal(10, table.Row(2).RawInts.Count);
        Assert.Equal("syn/jump0.ptl", table.Row(0).JumpParticle);
        Assert.Equal("syn/jump1.ptl", table.Row(1).JumpParticle);
        Assert.Equal("syn/jump2.ptl", table.Row(2).JumpParticle);
    }

    [Fact]
    public void IntegersAreNotTruncatedPaddedOrInterpreted()
    {
        GunInfoTable table = GunInfoTable.Parse(Concat(Row(0, new[] { 5, 6, 7 }, Seven(0)), Row(1, new int[0], Seven(1)),
            Row(3, new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 }, Seven(3))));

        Assert.Equal(new[] { 5, 6, 7 }, table.Row(0).RawInts.ToArray());           // 不够十个不补
        Assert.Empty(table.Row(1).RawInts);
        Assert.Equal(12, table.Row(3).RawInts.Count);                                 // 多于十个不截
        Assert.Equal(12, table.Row(3).RawInts[11]);
    }

    [Fact]
    public void StringSlotsAreUpDownJumpTwoFireSoundsHitAndHeadHit()
    {
        GunInfoRow row = GunInfoTable.Parse(Row(4, new[] { 1 }, "p_up", "p_down", "p_jump", "s_fire_a", "s_fire_b", "s_hit", "s_head")).Row(4);

        Assert.Equal(4, row.SubType);
        Assert.Equal("p_up", row.UpParticle);
        Assert.Equal("p_down", row.DownParticle);
        Assert.Equal("p_jump", row.JumpParticle);
        Assert.Equal("s_fire_a", row.FireSoundA);
        Assert.Equal("s_fire_b", row.FireSoundB);
        Assert.Equal("s_hit", row.HitSound);
        Assert.Equal("s_head", row.HeadHitSound);
        Assert.Equal("p_jump", row.StringAt(GunInfoRow.JumpSlot));
        Assert.Null(row.StringAt(7));
        Assert.Null(row.StringAt(-1));
    }

    [Fact]
    public void EmptyStringsAndMissingSlotsAndMissingBlocksReadAsNull()
    {
        ScriptLine[] shortStrings = Concat(new[] { Ints("[sub type]", 0), Ints("[integer]", 9), Strs("[string]", "p_up", string.Empty, "p_jump") });
        GunInfoRow row = GunInfoTable.Parse(shortStrings).Row(0);
        Assert.Equal("p_up", row.UpParticle);
        Assert.Null(row.DownParticle);                    // 空串
        Assert.Equal("p_jump", row.JumpParticle);
        Assert.Null(row.FireSoundA);                      // 只写了三个,后面的槽缺
        Assert.Null(row.HeadHitSound);

        // 没有 [string] 块:行还在(整数读得到),所有字符串槽都是 null,跳射 .ptl 也是
        GunInfoRow noStrings = GunInfoTable.Parse(new[] { Ints("[sub type]", 1), Ints("[integer]", 3, 4) }).Row(1);
        Assert.NotNull(noStrings);
        Assert.Equal(new[] { 3, 4 }, noStrings.RawInts.ToArray());
        Assert.Null(noStrings.JumpParticle);
        Assert.Null(noStrings.FireSoundA);

        // 没有 [integer] 块:整数表是空的,字符串照读
        GunInfoRow noInts = GunInfoTable.Parse(new[] { Ints("[sub type]", 2), Strs("[string]", "a", "b", "c") }).Row(2);
        Assert.Empty(noInts.RawInts);
        Assert.Equal("c", noInts.JumpParticle);

        // 只有一个 [sub type]:行在,什么都空
        GunInfoRow bare = GunInfoTable.Parse(new[] { Ints("[sub type]", 3) }).Row(3);
        Assert.NotNull(bare);
        Assert.Empty(bare.RawInts);
        Assert.Null(bare.JumpParticle);
    }

    // ------------------------------------------------------------------ 选行

    [Fact]
    public void MissingRowsGiveNullAndDoNotShiftTheOthers()
    {
        GunInfoTable table = GunInfoTable.Parse(Concat(Row(0, new[] { 10 }, Seven(0)), Row(2, new[] { 20 }, Seven(2))));

        Assert.Equal(2, table.Count);
        Assert.Equal(10, table.Row(0).RawInts[0]);
        Assert.Null(table.Row(1));
        Assert.Equal(20, table.Row(2).RawInts[0]);
        Assert.Null(table.Row(3));
        Assert.Null(table.Row(-1));
        Assert.Null(table.Row(int.MaxValue));
    }

    [Fact]
    public void WhenASubTypeIsWrittenTwiceTheFirstRowWins()
    {
        GunInfoTable table = GunInfoTable.Parse(Concat(Row(1, new[] { 11 }, "first_up", "d", "first_jump"), Row(0, new[] { 5 }, Seven(0)),
            Row(1, new[] { 22 }, "second_up", "d", "second_jump")));

        Assert.Equal(2, table.Count);
        Assert.Equal(new[] { 1, 0 }, table.Rows.Select(r => r.SubType).ToArray());
        Assert.Equal("first_jump", table.Row(1).JumpParticle);
        Assert.Equal(11, table.Row(1).RawInts[0]);
    }

    [Fact]
    public void OnlyTheFirstIntegerBlockAndTheFirstStringBlockOfARowCount()
    {
        ScriptLine[] lines =
        {
            Ints("[sub type]", 0), Ints("[integer]", 1, 2), Flag("[/integer]"), Ints("[integer]", 8, 9), Strs("[string]", "a", "b", "first"), Strs("[string]", "x", "y", "second"),
        };

        GunInfoRow row = GunInfoTable.Parse(lines).Row(0);

        Assert.Equal(new[] { 1, 2 }, row.RawInts.ToArray());
        Assert.Equal("first", row.JumpParticle);
    }

    [Fact]
    public void ASubTypeLineWithoutANumberDropsItsBlocksAndDoesNotLeakIntoThePreviousRow()
    {
        ScriptLine[] lines = Concat(Row(0, new[] { 1, 2 }, Seven(0)), new[] { Flag("[sub type]"), Ints("[integer]", 99, 99), Strs("[string]", "zz", "zz", "zz") }, Row(1, new[] { 3 }, Seven(1)));

        GunInfoTable table = GunInfoTable.Parse(lines);

        Assert.Equal(new[] { 0, 1 }, table.Rows.Select(r => r.SubType).ToArray());
        Assert.Equal(new[] { 1, 2 }, table.Row(0).RawInts.ToArray());
        Assert.Equal("syn/jump0.ptl", table.Row(0).JumpParticle);
        Assert.Equal(new[] { 3 }, table.Row(1).RawInts.ToArray());
    }

    [Fact]
    public void BlocksBeforeTheFirstSubTypeAndLinesWithoutATagAreIgnored()
    {
        ScriptLine[] lines =
        {
            new(null, new[] { I(5) }), Ints("[integer]", 7, 7), Strs("[string]", "stray", "stray", "stray"),
            Ints("[sub type]", 2), Ints("[integer]", 1), Strs("[string]", "a", "b", "c"),
        };

        GunInfoTable table = GunInfoTable.Parse(lines);

        Assert.Equal(1, table.Count);
        Assert.Equal(new[] { 1 }, table.Row(2).RawInts.ToArray());
        Assert.Equal("c", table.Row(2).JumpParticle);
    }

    [Fact]
    public void NoLinesGiveAnEmptyTable()
    {
        foreach (GunInfoTable table in new[] { GunInfoTable.Parse(null), GunInfoTable.Parse(Array.Empty<ScriptLine>()), GunInfoTable.Empty, new GunInfoTable(null) })
        {
            Assert.Equal(0, table.Count);
            Assert.Empty(table.Rows);
            Assert.Null(table.Row(0));
            Assert.Null(table.Row(4));
        }
    }

    // ------------------------------------------------------------------ 步 6 补的边界(变异测试暴露)

    [Fact]
    public void NullRowsHandedToTheConstructorAreSkipped()
    {
        var row = new GunInfoRow(1, new[] { 5 }, Seven(1));

        var table = new GunInfoTable(new GunInfoRow[] { null, row, null });

        Assert.Equal(1, table.Count);
        Assert.Same(row, Assert.Single(table.Rows));
        Assert.Same(row, table.Row(1));
        Assert.Null(table.Row(0));
    }

    [Fact]
    public void OnlyTheFirstNumberOnASubTypeLineIsTheSubType()
    {
        ScriptLine[] lines = { Ints("[sub type]", 3, 9), Ints("[integer]", 1), Strs("[string]", "a", "b", "c") };

        GunInfoTable table = GunInfoTable.Parse(lines);

        Assert.Equal(new[] { 3 }, table.Rows.Select(r => r.SubType).ToArray());
        Assert.Equal("c", table.Row(3).JumpParticle);
        Assert.Null(table.Row(9));
    }

    [Fact]
    public void NumbersInsideAStringBlockAreSkippedAndDoNotTakeASlot()
    {
        // [string] 块里混了一个数:不占槽,字符串槽按字符串出现的先后数
        var mixed = new ScriptLine("[string]", new[] { S("a"), I(7), S("b"), S("c") });

        GunInfoRow row = GunInfoTable.Parse(new[] { Ints("[sub type]", 0), mixed }).Row(0);

        Assert.Equal("a", row.UpParticle);
        Assert.Equal("b", row.DownParticle);
        Assert.Equal("c", row.JumpParticle);
        Assert.Null(row.FireSoundA);
    }

    // ------------------------------------------------------------------ G-2b:跳射用到的六个整数的具名读取

    [Fact]
    public void TheSixNamedIntegersReadTheirOwnPositionsAndNoOtherOnes()
    {
        // 十个整数各不相同(100 + 下标),读错位置一眼看得出
        int[] ints = Enumerable.Range(0, 10).Select(i => 100 + i).ToArray();
        GunInfoRow row = new GunInfoRow(0, ints, Seven(0));

        Assert.Equal((1, 2, 3, 4, 5, 9), (GunInfoRow.MaxJumpShotsIndex, GunInfoRow.JumpImpulseIndex, GunInfoRow.FireDelayIndex, GunInfoRow.FireGapIndex, GunInfoRow.HolsterSpeedIndex, GunInfoRow.SwingSpeedIndex));
        Assert.Equal(101, row.MaxJumpShots);
        Assert.Equal(102, row.JumpImpulse);
        Assert.Equal(103, row.FireDelayMs);
        Assert.Equal(104, row.FireGapMs);
        Assert.Equal(105, row.HolsterSpeedBase);
        Assert.Equal(109, row.SwingSpeedBase);
        Assert.Equal(100, row.IntAt(0));
        Assert.Equal(106, row.IntAt(6));
    }

    [Fact]
    public void ANamedIntegerBeyondTheEndOfAShortIntegerBlockIsNullAndNeverThrows()
    {
        // 整数块长度 n = 0…10:下标 < n 的读得到(100 + 下标),其余是 null
        int[] indexes = { GunInfoRow.MaxJumpShotsIndex, GunInfoRow.JumpImpulseIndex, GunInfoRow.FireDelayIndex, GunInfoRow.FireGapIndex, GunInfoRow.HolsterSpeedIndex, GunInfoRow.SwingSpeedIndex };
        for (int n = 0; n <= 10; n++)
        {
            GunInfoRow row = new GunInfoRow(0, Enumerable.Range(0, n).Select(i => 100 + i).ToArray(), Seven(0));
            int?[] named = { row.MaxJumpShots, row.JumpImpulse, row.FireDelayMs, row.FireGapMs, row.HolsterSpeedBase, row.SwingSpeedBase };
            for (int k = 0; k < indexes.Length; k++)
            {
                Assert.Equal(indexes[k] < n ? 100 + indexes[k] : (int?)null, named[k]);
            }
        }
        GunInfoRow ten = new GunInfoRow(0, new int[10], Seven(0));
        Assert.Null(ten.IntAt(-1));
        Assert.Null(ten.IntAt(10));
        Assert.Null(ten.IntAt(int.MinValue));
        Assert.Null(ten.IntAt(int.MaxValue));
        Assert.Null(new GunInfoRow(0, null, null).MaxJumpShots);
    }

    [Fact]
    public void ANamedIntegerKeepsItsSignAndZero()
    {
        // 负数与 0 原样读出,不被当成"没有"
        GunInfoRow row = new GunInfoRow(0, new[] { 0, 0, -7, 0, int.MaxValue, int.MinValue, 0, 0, 0, 0 }, Seven(0));

        Assert.Equal(0, row.MaxJumpShots);
        Assert.Equal(-7, row.JumpImpulse);
        Assert.Equal(0, row.FireDelayMs);
        Assert.Equal(int.MaxValue, row.FireGapMs);
        Assert.Equal(int.MinValue, row.HolsterSpeedBase);
        Assert.Equal(0, row.SwingSpeedBase);
    }

    // ------------------------------------------------------------------ M3a:连发长度参数([0])的具名读取

    [Fact]
    public void TheBurstLengthIsTheFirstIntegerAndNothingElse()
    {
        int[] ints = Enumerable.Range(0, 10).Select(i => 100 + i).ToArray();
        GunInfoRow row = new GunInfoRow(0, ints, Seven(0));

        Assert.Equal(0, GunInfoRow.BurstLengthIndex);
        Assert.Equal(100, row.BurstLength);
        Assert.Equal(row.IntAt(GunInfoRow.BurstLengthIndex), row.BurstLength);
    }

    [Fact]
    public void TheBurstLengthIsNullForAnEmptyBlockAndKeepsItsSignAndZero()
    {
        Assert.Null(new GunInfoRow(0, Array.Empty<int>(), Seven(0)).BurstLength);
        Assert.Null(new GunInfoRow(0, null, null).BurstLength);
        Assert.Equal(-3, new GunInfoRow(0, new[] { -3 }, Seven(0)).BurstLength);
        Assert.Equal(0, new GunInfoRow(0, new[] { 0, 5 }, Seven(0)).BurstLength);
        Assert.Equal(int.MinValue, new GunInfoRow(0, new[] { int.MinValue }, Seven(0)).BurstLength);
    }

    // ------------------------------------------------------------------ GameData.GunInfo

    private static (byte[] Strings, byte[] Script) EtcBytes()
    {
        var b = new TokenStreamBuilder();
        foreach (int k in new[] { 0, 1 })
        {
            b.Tag("[sub type]").Int(k).Tag("[integer]").Ints(k, k + 1, k + 2).Tag("[/integer]").Tag("[string]");
            foreach (string s in Seven(k))
            {
                b.Str(s);
            }
            b.Tag("[/string]");
        }
        return (b.StringTableBytes(), b.Bytes());
    }

    [Fact]
    public void GameDataReadsTheTableFromItsPathOnceAndKeepsIt()
    {
        (byte[] strings, byte[] script) = EtcBytes();
        var data = new GameData(new MemoryScriptSource().AddBytes(GameData.StringTablePath, strings).AddBytes(GunInfoTable.Path, script));

        GunInfoTable table = data.GunInfo;

        Assert.Equal("etc/gunnerdefaultguninfo.etc", GunInfoTable.Path);
        Assert.Equal(2, table.Count);
        Assert.Equal(new[] { 0, 1, 2 }, table.Row(0).RawInts.ToArray());
        Assert.Equal(new[] { 1, 2, 3 }, table.Row(1).RawInts.ToArray());
        Assert.Equal("syn/jump1.ptl", table.Row(1).JumpParticle);
        Assert.Equal("fire_a_0", table.Row(0).FireSoundA);
        Assert.Same(table, data.GunInfo);
    }

    [Fact]
    public void GameDataWithoutTheFileOrWithAnUnreadableOneGivesAnEmptyTableWithoutThrowing()
    {
        (byte[] strings, byte[] script) = EtcBytes();
        var noFile = new GameData(new MemoryScriptSource().AddBytes(GameData.StringTablePath, strings));
        var noStrings = new GameData(new MemoryScriptSource().AddBytes(GunInfoTable.Path, script));
        var truncated = new GameData(new MemoryScriptSource().AddBytes(GameData.StringTablePath, strings)
            .AddBytes(GunInfoTable.Path, new byte[] { TokenScript.Magic0, TokenScript.Magic1, 5, 0 }));
        var junk = new GameData(new MemoryScriptSource().AddBytes(GameData.StringTablePath, strings).AddBytes(GunInfoTable.Path, new byte[] { 1, 2, 3, 4 }));

        foreach (GameData data in new[] { noFile, noStrings, truncated, junk })
        {
            Assert.Equal(0, data.GunInfo.Count);
            Assert.Null(data.GunInfo.Row(0));
        }
    }
}
