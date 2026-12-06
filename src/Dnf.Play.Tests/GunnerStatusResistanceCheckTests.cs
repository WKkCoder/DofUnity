using Dnf.Cli.Analysis;
using Dnf.Game;
using static Dnf.Cli.Analysis.GunnerStatusCheck;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check status</c> 里"抗性折算"与"状态等级 0"两组判据(MS-1-F2 R2、R3;全是不依赖游戏数据的纯函数)用合成取样记录直接驱动。
/// 做法与 <see cref="GunnerStatusCheckTests"/> 相同:诚实样本全绿;每一种"读错抗性的方式"(没折、折两次、符号反了、免疫挂上、必中被折、读错了另一种状态的下标)
/// 造出的样本恰好让对应的判据变红;每个比较位置两侧都有失败样例;样本里缺哪一类"有信息量"的掷骰,就恰好那一条覆盖判据红。
/// 数字全是编的(基准几率 50、80 与抗性 0、50、100、−50 只为好算);诚实模型用"基准 × (100 − 抗性) ÷ 10000"另一种写法算,不调判据自己的函数。
/// </summary>
public sealed class GunnerStatusResistanceCheckTests
{
    private const ActiveStatusKind Kind = ActiveStatusKind.Stun;

    private static List<string> Reds(List<(bool Ok, string What)> checks) => checks.Where(c => !c.Ok).Select(c => c.What).ToList();

    private static void Green(List<(bool Ok, string What)> checks)
    {
        List<string> reds = Reds(checks);
        Assert.True(reds.Count == 0, "不该红:" + string.Join(" / ", reds));
    }

    private static void RedWith(List<(bool Ok, string What)> checks, string fragment)
    {
        Assert.True(checks.Any(c => !c.Ok && c.What.Contains(fragment)), "应当有一条含\"" + fragment + "\"的判据变红;实际红的:" + string.Join(" / ", Reds(checks)));
    }

    /// <summary>恰好一条红,且含 <paramref name="fragment"/>(别的判据都是绿的,只有这一条被牵连)。</summary>
    private static void OnlyRed(List<(bool Ok, string What)> checks, string fragment)
    {
        List<string> reds = Reds(checks);
        Assert.True(reds.Count == 1 && reds[0].Contains(fragment), "应当只有一条含\"" + fragment + "\"的判据变红;实际红的:" + string.Join(" / ", reds));
    }

    private static void NotRed(List<(bool Ok, string What)> checks, string fragment)
    {
        Assert.DoesNotContain(Reds(checks), r => r.Contains(fragment));
    }

    /// <summary>诚实模型:成功概率 = 基准 × (100 − 抗性) ÷ 10000,夹在 0 到 1 之间;必中恒挂上。</summary>
    private static bool Honest(bool certain, double basePercent, int resist, double roll)
    {
        return certain || roll < Math.Clamp(basePercent * (100 - resist) / 10000.0, 0.0, 1.0);
    }

    private static ResistTrial T(bool certain, double basePercent, int resist, bool otherImmune, double roll, bool? landed = null)
    {
        return new ResistTrial(Kind, certain, basePercent, resist, otherImmune, roll, landed ?? Honest(certain, basePercent, resist, roll));
    }

    /// <summary>
    /// 手写的样本格子(掷骰值是手算的阈值之下一点 / 之上一点与两个极端):
    /// 50% 的槽 × 抗性 0、50、100、−50;80% 的槽在抗性 −50 时顶到 120%、夹到 100%;必中的槽 × 抗性 0、100、−50;另一种状态免疫、这一种自己抗性 0 或 50 的槽。
    /// </summary>
    private static List<ResistTrial> GoodTrials()
    {
        return new List<ResistTrial>
        {
            T(false, 50, 0, false, 0.0), T(false, 50, 0, false, 0.499999), T(false, 50, 0, false, 0.500001), T(false, 50, 0, false, 0.999999),
            T(false, 50, 50, false, 0.0), T(false, 50, 50, false, 0.249999), T(false, 50, 50, false, 0.250001), T(false, 50, 50, false, 0.999999),
            T(false, 50, 100, false, 0.0), T(false, 50, 100, false, 0.999999),
            T(false, 50, -50, false, 0.0), T(false, 50, -50, false, 0.749999), T(false, 50, -50, false, 0.750001), T(false, 50, -50, false, 0.999999),
            T(false, 80, -50, false, 0.0), T(false, 80, -50, false, 0.999999),
            T(true, 1000, 0, false, 0.0), T(true, 1000, 0, false, 0.999999),
            T(true, 1000, 100, false, 0.0), T(true, 1000, 100, false, 0.999999),
            T(true, 1000, -50, false, 0.999999),
            T(false, 50, 0, true, 0.0), T(false, 50, 0, true, 0.499999), T(false, 50, 0, true, 0.500001),
            T(false, 50, 50, true, 0.249999), T(false, 50, 50, true, 0.250001),
        };
    }

    /// <summary>按"错误模型"重新给每个样本定挂上与否(掷骰、几率、抗性都不动),造出一份读错了抗性的观察。</summary>
    private static List<ResistTrial> Reland(Func<ResistTrial, bool> model)
    {
        return GoodTrials().Select(t => t with { Landed = model(t) }).ToList();
    }

    private static bool Clamped(double chance, double roll) => roll < Math.Clamp(chance, 0.0, 1.0);

    // ------------------------------------------------------------------ 字面表与纯函数

    [Fact]
    public void TheResistanceSamplingLiteralsArePinned()
    {
        Assert.Equal(1, FreezeResistanceIndex);                         // 抗性标签顺序:缓慢 0、冰冻 1、中毒 2、眩晕 3
        Assert.Equal(3, StunResistanceIndex);
        Assert.Equal(new[] { 0, 50, 100, -50 }, ResistanceGrid);
        Assert.Equal(new[] { 50.0, 80.0 }, ResistanceBases);
        Assert.Equal(new[] { 0, 50 }, OtherImmuneOwnResistances);
        Assert.Equal(100_000_000, HardenedHp);
    }

    [Theory]
    [InlineData(false, 50.0, 0, 0.5)]
    [InlineData(false, 50.0, 50, 0.25)]
    [InlineData(false, 50.0, 100, 0.0)]
    [InlineData(false, 50.0, -50, 0.75)]
    [InlineData(false, 80.0, -50, 1.0)]         // 120% 夹到 1
    [InlineData(false, 80.0, 50, 0.4)]
    [InlineData(false, 50.0, 200, 0.0)]         // 抗性超过 100:折出负数,夹到 0(永不挂上)
    [InlineData(false, 0.0, 0, 0.0)]
    [InlineData(false, 100.0, 0, 1.0)]
    [InlineData(true, 1000.0, 0, 1.0)]          // 必中恒为 1,抗性与基准都不看
    [InlineData(true, 1000.0, 100, 1.0)]
    [InlineData(true, 1000.0, -50, 1.0)]
    [InlineData(true, 0.0, 200, 1.0)]
    public void TheExpectedChanceIsTheBaseTimesOneMinusTheResistanceClampedToTheUnitIntervalAndCertainIsAlwaysOne(bool certain, double basePercent, int resist, double expected)
    {
        Assert.Equal(expected, ExpectedResisted(certain, basePercent, resist), 12);
    }

    [Theory]
    [InlineData(false, 50.0, 0, new[] { 0.0, 0.999999, 0.499999, 0.500001 })]
    [InlineData(false, 50.0, 50, new[] { 0.0, 0.999999, 0.249999, 0.250001 })]
    [InlineData(false, 50.0, -50, new[] { 0.0, 0.999999, 0.749999, 0.750001 })]
    [InlineData(false, 80.0, 0, new[] { 0.0, 0.999999, 0.799999, 0.800001 })]
    [InlineData(false, 80.0, 50, new[] { 0.0, 0.999999, 0.399999, 0.400001 })]
    [InlineData(false, 50.0, 100, new[] { 0.0, 0.999999 })]             // 阈值为 0(免疫):没有"阈值附近"
    [InlineData(false, 80.0, -50, new[] { 0.0, 0.999999 })]             // 阈值夹到 1:同样没有
    [InlineData(true, 1000.0, 0, new[] { 0.0, 0.999999 })]
    [InlineData(true, 1000.0, 100, new[] { 0.0, 0.999999 })]
    public void TheResistRollsAreTheTwoExtremesPlusBothSidesOfAnInteriorThreshold(bool certain, double basePercent, int resist, double[] expected)
    {
        List<double> rolls = ResistRolls(certain, basePercent, resist);
        Assert.Equal(expected.Length, rolls.Count);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i], rolls[i], 12);
        }
    }

    [Fact]
    public void TheResistanceArrayPutsTheOwnResistanceOnTheOwnIndexAndImmunityOnTheOtherKindOnly()
    {
        static int[] Expected(params (int Index, int Percent)[] set)
        {
            var all = new int[17];
            foreach ((int index, int percent) in set)
            {
                all[index] = percent;
            }
            return all;
        }

        Assert.Equal(Expected((1, 50)), ResistanceArray(ActiveStatusKind.Freeze, 50, false));
        Assert.Equal(Expected((3, -50)), ResistanceArray(ActiveStatusKind.Stun, -50, false));
        Assert.Equal(Expected((1, 0), (3, 100)), ResistanceArray(ActiveStatusKind.Freeze, 0, true));          // 冰冻自己 0、另一种(眩晕,3)免疫
        Assert.Equal(Expected((3, 50), (1, 100)), ResistanceArray(ActiveStatusKind.Stun, 50, true));
        Assert.Equal(Expected((3, 100)), ResistanceArray(ActiveStatusKind.Stun, 100, false));
        Assert.Equal(Expected(), ResistanceArray(ActiveStatusKind.Stun, 0, false));
        Assert.Equal(17, ResistanceArray(ActiveStatusKind.Freeze, 0, false).Length);
    }

    // ------------------------------------------------------------------ 抗性折算判据

    [Fact]
    public void TheHandBuiltHonestSamplesAreGreenAndEveryClassHasAnInformativeSample()
    {
        List<ResistTrial> good = GoodTrials();
        Assert.Equal(26, good.Count);
        // 手写的"挂上与否"字面序列(与诚实模型无关地钉住):50% × 抗性 0 / 50 / 100 / −50,80% × −50,必中 × 0 / 100 / −50,另一种免疫 × 0 / 50
        Assert.Equal(
            new[]
            {
                true, true, false, false,
                true, true, false, false,
                false, false,
                true, true, false, false,
                true, true,
                true, true, true, true, true,
                true, true, false, true, false,
            },
            good.Select(t => t.Landed).ToArray());
        List<(bool Ok, string What)> checks = CheckResistance(good, "x");
        Green(checks);
        Assert.Equal(11, checks.Count);
        Assert.Equal(0, ResistanceMismatches(good));
    }

    [Fact]
    public void NoSamplesIsRedOnItsOwnAndStopsThere()
    {
        List<(bool Ok, string What)> checks = CheckResistance(new List<ResistTrial>(), "x");
        Assert.Single(checks);
        OnlyRed(checks, "没有样本");
    }

    [Fact]
    public void AnySingleTrialOnItsOwnIsNotNoSamplesAndTheCheckGoesOnToItsOtherLines()
    {
        // "有样本"的边界另一侧:恰好一个样本不算没有(`Count > 1` 的过严写法必须红),也不走"没有样本就停在这里"的短路(各条判据都在)
        foreach (ResistTrial one in GoodTrials())
        {
            List<(bool Ok, string What)> checks = CheckResistance(new List<ResistTrial> { one }, "x");
            NotRed(checks, "没有样本");
            Assert.Equal(11, checks.Count);
        }
    }

    [Fact]
    public void IgnoringTheResistanceIsRedOnTheMismatchAndOnTheImmuneLineButNotOnTheCertainOrCrossLines()
    {
        List<ResistTrial> ignored = Reland(t => t.Certain || Clamped(t.BasePercent / 100.0, t.Roll));
        List<(bool Ok, string What)> checks = CheckResistance(ignored, "x");
        RedWith(checks, "有 5 个样本的结果与");
        RedWith(checks, "抗性 100 的怪物挂上了非必中的状态 1 次");
        NotRed(checks, "必中的槽有");
        NotRed(checks, "另一种状态的抗性波及");
        Assert.Equal(5, ResistanceMismatches(ignored));
    }

    [Fact]
    public void ApplyingTheResistanceTwiceIsRedOnTheMismatchAndNotOnTheImmuneOrCertainLines()
    {
        List<ResistTrial> twice = Reland(t => t.Certain || Clamped(t.BasePercent / 100.0 * Math.Pow((100.0 - t.ResistPercent) / 100.0, 2), t.Roll));
        List<(bool Ok, string What)> checks = CheckResistance(twice, "x");
        RedWith(checks, "有 4 个样本的结果与");
        NotRed(checks, "抗性 100 的怪物挂上了");           // 抗性 100 折两次还是 0,仍然免疫
        NotRed(checks, "必中的槽有");
        Assert.Equal(4, ResistanceMismatches(twice));
    }

    [Fact]
    public void ReadingTheResistanceWithTheOppositeSignIsRedOnTheMismatchAndOnTheImmuneLine()
    {
        List<ResistTrial> flipped = Reland(t => t.Certain || Clamped(t.BasePercent / 100.0 * (100.0 + t.ResistPercent) / 100.0, t.Roll));
        List<(bool Ok, string What)> checks = CheckResistance(flipped, "x");
        RedWith(checks, "有 6 个样本的结果与");
        RedWith(checks, "抗性 100 的怪物挂上了非必中的状态 2 次");          // 抗性 100 读成 −100:折出 100%,两个掷骰都挂上
        NotRed(checks, "必中的槽有");
        Assert.Equal(6, ResistanceMismatches(flipped));
    }

    [Fact]
    public void AnImmuneMonsterThatStillGetsTheStatusIsRedOnTheImmuneLineAndTheMismatch()
    {
        List<ResistTrial> leaky = Reland(t => t.Certain || (t.ResistPercent >= 100 ? Clamped(t.BasePercent / 100.0, t.Roll) : Honest(false, t.BasePercent, t.ResistPercent, t.Roll)));
        List<(bool Ok, string What)> checks = CheckResistance(leaky, "x");
        RedWith(checks, "抗性 100 的怪物挂上了非必中的状态 1 次");
        RedWith(checks, "有 1 个样本的结果与");
        NotRed(checks, "必中的槽有");
        Assert.Equal(1, ResistanceMismatches(leaky));
    }

    [Fact]
    public void FoldingTheCertainSentinelIsRedOnTheCertainLineAndTheMismatchButNotOnTheImmuneLine()
    {
        // 必中的哨兵(1000)当普通几率进抗性折算:抗性 100 时折成 0,必中的槽挂不上
        List<ResistTrial> folded = Reland(t => t.Certain ? Clamped(t.BasePercent / 100.0 * (100.0 - t.ResistPercent) / 100.0, t.Roll) : Honest(false, t.BasePercent, t.ResistPercent, t.Roll));
        List<(bool Ok, string What)> checks = CheckResistance(folded, "x");
        RedWith(checks, "必中的槽有 2 次没挂上");
        RedWith(checks, "有 2 个样本的结果与");
        NotRed(checks, "抗性 100 的怪物挂上了");
        NotRed(checks, "另一种状态的抗性波及");
        Assert.Equal(2, ResistanceMismatches(folded));
    }

    [Fact]
    public void ReadingTheOtherKindsResistanceIndexIsRedOnTheCrossLineAndTheImmuneLine()
    {
        // 产品读成"另一种状态那一项":自己装了 50、100、−50 都读到 0;另一种免疫时读到 100
        List<ResistTrial> crossed = Reland(t => t.Certain || Honest(false, t.BasePercent, t.OtherKindImmune ? 100 : 0, t.Roll));
        List<(bool Ok, string What)> checks = CheckResistance(crossed, "x");
        RedWith(checks, "另一种状态的抗性波及了这一种 3 次");
        RedWith(checks, "抗性 100 的怪物挂上了非必中的状态 1 次");
        RedWith(checks, "有 7 个样本的结果与");
        NotRed(checks, "必中的槽有");
        Assert.Equal(7, ResistanceMismatches(crossed));
    }

    [Fact]
    public void AnySingleSampleThatIsFlippedIsRedOnTheMismatchOnBothSidesOfItsThreshold()
    {
        List<ResistTrial> good = GoodTrials();
        for (int i = 0; i < good.Count; i++)
        {
            List<ResistTrial> flipped = GoodTrials();
            flipped[i] = flipped[i] with { Landed = !flipped[i].Landed };
            RedWith(CheckResistance(flipped, "x"), "有 1 个样本的结果与");
            Assert.Equal(1, ResistanceMismatches(flipped));
        }
    }

    [Fact]
    public void AFlippedImmuneCertainOrCrossSampleIsRedOnItsOwnLine()
    {
        // 抗性 100 的怪物挂上了(翻转抗性 100、掷骰 0 的样本):免疫线红;必中没挂上(翻转必中样本):必中线红;另一种免疫时本该挂上而没挂上(翻转掷骰 0 的样本):交叉线红
        List<ResistTrial> immune = GoodTrials();
        int immuneAt = immune.FindIndex(t => !t.Certain && t.ResistPercent == 100 && t.Roll == 0.0);
        immune[immuneAt] = immune[immuneAt] with { Landed = true };
        RedWith(CheckResistance(immune, "x"), "抗性 100 的怪物挂上了非必中的状态 1 次");

        List<ResistTrial> certain = GoodTrials();
        int certainAt = certain.FindIndex(t => t.Certain && t.ResistPercent == 0 && t.Roll == 0.0);
        certain[certainAt] = certain[certainAt] with { Landed = false };
        RedWith(CheckResistance(certain, "x"), "必中的槽有 1 次没挂上");
        NotRed(CheckResistance(certain, "x"), "抗性 100 的怪物挂上了");

        List<ResistTrial> cross = GoodTrials();
        int crossAt = cross.FindIndex(t => t.OtherKindImmune && t.Roll == 0.0);
        cross[crossAt] = cross[crossAt] with { Landed = false };
        RedWith(CheckResistance(cross, "x"), "另一种状态的抗性波及了这一种 1 次");
        NotRed(CheckResistance(cross, "x"), "必中的槽有");
    }

    // ------------------------------------------------------------------ 覆盖:每一类"有信息量"的样本缺了都红

    [Fact]
    public void WithoutTheNoResistanceControlOnlyThatCoverageLineIsRed()
    {
        List<ResistTrial> list = GoodTrials().Where(t => t.Certain || t.OtherKindImmune || t.ResistPercent != 0).ToList();
        OnlyRed(CheckResistance(list, "x"), "没有\"抗性为 0\"的对照样本");
    }

    [Fact]
    public void WithoutAPartialResistanceSampleOnlyThatCoverageLineIsRed()
    {
        List<ResistTrial> list = GoodTrials().Where(t => t.Certain || t.OtherKindImmune || !(t.ResistPercent > 0 && t.ResistPercent < 100)).ToList();
        OnlyRed(CheckResistance(list, "x"), "没有\"部分抗性\"的有信息量样本");
    }

    [Fact]
    public void WithoutAnImmuneSampleOnlyThatCoverageLineIsRed()
    {
        List<ResistTrial> list = GoodTrials().Where(t => t.Certain || t.OtherKindImmune || t.ResistPercent < 100).ToList();
        OnlyRed(CheckResistance(list, "x"), "没有\"抗性 100\"的有信息量样本");
    }

    [Fact]
    public void WithoutANegativeResistanceSampleOnlyThatCoverageLineIsRed()
    {
        List<ResistTrial> list = GoodTrials().Where(t => t.Certain || t.OtherKindImmune || t.ResistPercent >= 0).ToList();
        OnlyRed(CheckResistance(list, "x"), "没有\"负抗性\"的有信息量样本");
    }

    [Fact]
    public void WithoutACertainSampleUnderFullResistanceOnlyThatCoverageLineIsRed()
    {
        List<ResistTrial> list = GoodTrials().Where(t => !(t.Certain && t.ResistPercent >= 100)).ToList();
        OnlyRed(CheckResistance(list, "x"), "没有\"抗性 100 的必中\"样本");
    }

    [Fact]
    public void WithoutAnOtherKindImmuneSampleOnlyThatCoverageLineIsRed()
    {
        List<ResistTrial> list = GoodTrials().Where(t => !t.OtherKindImmune).ToList();
        OnlyRed(CheckResistance(list, "x"), "没有\"另一种状态免疫而这一种本该挂上\"的样本");
    }

    [Fact]
    public void SamplesThatWouldComeOutTheSameWithAndWithoutTheResistanceDoNotCountAsInformative()
    {
        // 部分抗性:掷骰 0(有无抗性都挂上)与 0.999999(都挂不上)没有信息量
        List<ResistTrial> partial = GoodTrials().Where(t => t.Certain || t.OtherKindImmune || !(t.ResistPercent > 0 && t.ResistPercent < 100) || t.Roll == 0.0 || t.Roll == 0.999999).ToList();
        OnlyRed(CheckResistance(partial, "x"), "没有\"部分抗性\"的有信息量样本");
        // 负抗性:同理(掷骰 0 与 0.999999;80% 的槽在 −50 时 0.999999 有信息量,所以连它一起去掉)
        List<ResistTrial> negative = GoodTrials().Where(t => t.Certain || t.OtherKindImmune || t.ResistPercent >= 0 || t.Roll == 0.0).ToList();
        OnlyRed(CheckResistance(negative, "x"), "没有\"负抗性\"的有信息量样本");
        // 抗性 100:掷骰 0.999999(没抗性也挂不上)没有信息量,掷骰 0(没抗性会挂上)才有
        List<ResistTrial> immuneUseless = GoodTrials().Where(t => t.Certain || t.OtherKindImmune || t.ResistPercent < 100 || t.Roll == 0.999999).ToList();
        OnlyRed(CheckResistance(immuneUseless, "x"), "没有\"抗性 100\"的有信息量样本");
        // 另一种免疫:掷骰 0.500001(本来就挂不上)没有探测意义
        List<ResistTrial> crossUseless = GoodTrials().Where(t => !t.OtherKindImmune || t.Roll == 0.500001 || t.Roll == 0.250001).ToList();
        OnlyRed(CheckResistance(crossUseless, "x"), "没有\"另一种状态免疫而这一种本该挂上\"的样本");
    }

    [Fact]
    public void TheResistanceClassBoundariesAreNinetyNineAndOneHundredAndZeroOnTheNegativeSide()
    {
        // 抗性 99:几乎免疫但不是免疫类——掷骰 0.1(没抗性挂上,抗性 99 的阈值是 0.005 挂不上)进"部分抗性"类,不进"抗性 100"类
        List<ResistTrial> withoutImmune = GoodTrials().Where(t => t.Certain || t.OtherKindImmune || t.ResistPercent < 100).ToList();
        List<ResistTrial> with99 = withoutImmune.Concat(new[] { T(false, 50, 99, false, 0.1) }).ToList();
        OnlyRed(CheckResistance(with99, "x"), "没有\"抗性 100\"的有信息量样本");
        List<ResistTrial> with100 = withoutImmune.Concat(new[] { T(false, 50, 100, false, 0.1) }).ToList();
        Green(CheckResistance(with100, "x"));
        // 抗性 99 挂上了:结果不一致,但不算"抗性 100 的怪物挂上了";抗性 100 挂上了两条都红
        List<ResistTrial> leak99 = GoodTrials().Concat(new[] { T(false, 50, 99, false, 0.1, landed: true) }).ToList();
        RedWith(CheckResistance(leak99, "x"), "有 1 个样本的结果与");
        NotRed(CheckResistance(leak99, "x"), "抗性 100 的怪物挂上了");
        List<ResistTrial> leak100 = GoodTrials().Concat(new[] { T(false, 50, 100, false, 0.1, landed: true) }).ToList();
        RedWith(CheckResistance(leak100, "x"), "抗性 100 的怪物挂上了非必中的状态 1 次");
        // 必中:抗性 99 的必中样本不算"抗性 100 的必中";100 的才算
        List<ResistTrial> certainWithout = GoodTrials().Where(t => !(t.Certain && t.ResistPercent >= 100)).ToList();
        OnlyRed(CheckResistance(certainWithout.Concat(new[] { T(true, 1000, 99, false, 0.0) }).ToList(), "x"), "没有\"抗性 100 的必中\"样本");
        Green(CheckResistance(certainWithout.Concat(new[] { T(true, 1000, 100, false, 0.0) }).ToList(), "x"));
        // 超过 100 也算免疫类(抗性 150:折出负数夹到 0)
        Green(CheckResistance(withoutImmune.Concat(new[] { T(false, 50, 150, false, 0.1) }).ToList(), "x"));
        // 必中的槽同理:抗性 150 的必中样本也算"抗性 100 的必中"(必中不进抗性折算,超过 100 的抗性对它同样没有影响)
        Green(CheckResistance(certainWithout.Concat(new[] { T(true, 1000, 150, false, 0.0) }).ToList(), "x"));
        // 抗性超过 100 挂上了非必中的状态,与抗性恰为 100 一样红在免疫线上
        List<ResistTrial> leak150 = GoodTrials().Concat(new[] { T(false, 50, 150, false, 0.1, landed: true) }).ToList();
        RedWith(CheckResistance(leak150, "x"), "抗性 100 的怪物挂上了非必中的状态 1 次");
    }

    [Fact]
    public void ARollExactlyOnTheNoResistanceThresholdWouldNotHaveLandedWithoutTheResistanceEither()
    {
        // "没有抗性时的结果"也是严格的"掷骰 < 基准几率":掷骰恰为 0.5、基准 50% 时没有抗性也挂不上。
        // 部分抗性 50(抗性之后阈值 0.25):有无抗性都挂不上,不算有信息量;只剩这一个部分抗性样本时,覆盖判据红
        List<ResistTrial> partialOnlyAtTheThreshold = GoodTrials()
            .Where(t => t.Certain || t.OtherKindImmune || !(t.ResistPercent > 0 && t.ResistPercent < 100))
            .Concat(new[] { T(false, 50, 50, false, 0.5) }).ToList();
        OnlyRed(CheckResistance(partialOnlyAtTheThreshold, "x"), "没有\"部分抗性\"的有信息量样本");
        // 负抗性 −50(阈值 0.75):同一个掷骰没有抗性挂不上、有抗性挂得上,有信息量;只剩这一个负抗性样本时,覆盖判据仍绿
        List<ResistTrial> negativeOnlyAtTheThreshold = GoodTrials()
            .Where(t => t.Certain || t.OtherKindImmune || t.ResistPercent >= 0)
            .Concat(new[] { T(false, 50, -50, false, 0.5) }).ToList();
        Green(CheckResistance(negativeOnlyAtTheThreshold, "x"));
    }

    [Fact]
    public void TheNoResistanceThresholdIsTheBaseChanceOverExactlyOneHundred()
    {
        // 基准 50%、抗性 50%(抗性之后阈值 0.25):没有抗性时的阈值是 0.5。掷骰 0.497 在阈值之下一点(无抗性挂上、有抗性挂不上,有信息量);
        // 掷骰 0.503 在阈值之上一点(两边都挂不上,没有信息量)。除数差 1(÷101、÷99)会把这两个样本的类别判反
        List<ResistTrial> noPartial = GoodTrials().Where(t => t.Certain || t.OtherKindImmune || !(t.ResistPercent > 0 && t.ResistPercent < 100)).ToList();
        Green(CheckResistance(noPartial.Concat(new[] { T(false, 50, 50, false, 0.497) }).ToList(), "x"));
        OnlyRed(CheckResistance(noPartial.Concat(new[] { T(false, 50, 50, false, 0.503) }).ToList(), "x"), "没有\"部分抗性\"的有信息量样本");
    }

    [Fact]
    public void AResistanceAboveOneHundredIsTheImmuneClassAndNeverThePartialOne()
    {
        // 没有任何部分抗性样本,只有一个抗性 150 的有信息量样本:免疫类的覆盖有了,部分抗性的覆盖仍缺(上界是"小于 100",不是"不等于 100")
        List<ResistTrial> list = GoodTrials()
            .Where(t => t.Certain || t.OtherKindImmune || t.ResistPercent <= 0)
            .Concat(new[] { T(false, 50, 150, false, 0.1) }).ToList();
        OnlyRed(CheckResistance(list, "x"), "没有\"部分抗性\"的有信息量样本");
    }

    [Fact]
    public void ThePartialClassRunsFromOneToNinetyNineAndTheNegativeClassStartsAtMinusOne()
    {
        List<ResistTrial> noPartial = GoodTrials().Where(t => t.Certain || t.OtherKindImmune || !(t.ResistPercent > 0 && t.ResistPercent < 100)).ToList();
        // 抗性 1(阈值 0.495):掷骰 0.497 无抗性挂上、有抗性挂不上;抗性 99(阈值 0.005):掷骰 0.1 同理——都是部分抗性的有信息量样本
        Green(CheckResistance(noPartial.Concat(new[] { T(false, 50, 1, false, 0.497) }).ToList(), "x"));
        Green(CheckResistance(noPartial.Concat(new[] { T(false, 50, 99, false, 0.1) }).ToList(), "x"));
        // 抗性 −1(阈值 0.505):掷骰 0.502 无抗性挂不上、有抗性挂得上——负抗性的有信息量样本
        List<ResistTrial> noNegative = GoodTrials().Where(t => t.Certain || t.OtherKindImmune || t.ResistPercent >= 0).ToList();
        Green(CheckResistance(noNegative.Concat(new[] { T(false, 50, -1, false, 0.502) }).ToList(), "x"));
    }

    [Fact]
    public void TheResistanceLineSaysHowManySamplesAndHowManyDisagree()
    {
        Assert.Equal("怪物载荷抗性折算:职业 2 S33:取样 26 次,0 处不符", ResistanceLine(2, "S33", GoodTrials()));
        Assert.Equal("怪物载荷抗性折算:职业 5 S05:取样 26 次,5 处不符", ResistanceLine(5, "S05", Reland(t => t.Certain || Clamped(t.BasePercent / 100.0, t.Roll))));
        Assert.Equal("怪物载荷抗性折算:职业 2 S33:取样 0 次,0 处不符", ResistanceLine(2, "S33", new List<ResistTrial>()));
    }

    // ------------------------------------------------------------------ 状态等级 0

    private static LevelZeroObs GoodLevelZero() => new(ActiveStatusApply.Ignored, false, 0, ActiveStatusApply.Applied);

    [Fact]
    public void ALevelZeroSlotThatIsIgnoredWithNoTraceAndNoRollIsGreenAndEachFailureIsRedOnItsOwnLine()
    {
        List<(bool Ok, string What)> checks = CheckLevelZero(GoodLevelZero(), "x");
        Green(checks);
        Assert.Equal(4, checks.Count);

        OnlyRed(CheckLevelZero(GoodLevelZero() with { ResultLevel0 = ActiveStatusApply.Applied }, "x"), "直接施加的结果是 Applied,应是 Ignored");
        OnlyRed(CheckLevelZero(GoodLevelZero() with { ResultLevel0 = ActiveStatusApply.Missed }, "x"), "直接施加的结果是 Missed,应是 Ignored");
        OnlyRed(CheckLevelZero(GoodLevelZero() with { StatusCreatedByLevel0 = true }, "x"), "建了状态集合");
        OnlyRed(CheckLevelZero(GoodLevelZero() with { RollsConsumedByLevel0 = 1 }, "x"), "掷了 1 次骰");
        OnlyRed(CheckLevelZero(GoodLevelZero() with { RollsConsumedByLevel0 = 3 }, "x"), "掷了 3 次骰");
        OnlyRed(CheckLevelZero(GoodLevelZero() with { ResultLevel1 = ActiveStatusApply.Ignored }, "x"), "状态等级为 1 的必中槽直接施加的结果是 Ignored,应是 Applied");
        OnlyRed(CheckLevelZero(GoodLevelZero() with { ResultLevel1 = ActiveStatusApply.Missed }, "x"), "状态等级为 1 的必中槽直接施加的结果是 Missed,应是 Applied");
        // 对照槽要恰好是 Applied:身上已有同种状态的 Refreshed / Kept(取样没有清干净)也不对;掷骰次数为负同样不是 0
        OnlyRed(CheckLevelZero(GoodLevelZero() with { ResultLevel1 = ActiveStatusApply.Refreshed }, "x"), "状态等级为 1 的必中槽直接施加的结果是 Refreshed,应是 Applied");
        OnlyRed(CheckLevelZero(GoodLevelZero() with { ResultLevel1 = ActiveStatusApply.Kept }, "x"), "状态等级为 1 的必中槽直接施加的结果是 Kept,应是 Applied");
        OnlyRed(CheckLevelZero(GoodLevelZero() with { RollsConsumedByLevel0 = -1 }, "x"), "掷了 -1 次骰");
    }

    [Fact]
    public void TheLevelZeroLineSaysTheDirectResultTheStatusSetAndTheRollCountWithoutAnyNumbersFromTheData()
    {
        Assert.Equal("状态等级 0:职业 2:直接施加 Ignored,建状态集合 否,命中里掷骰 0 次;对照等级 1:Applied", LevelZeroLine(2, GoodLevelZero()));
        Assert.Equal("状态等级 0:职业 5:直接施加 Applied,建状态集合 是,命中里掷骰 1 次;对照等级 1:Missed", LevelZeroLine(5, new LevelZeroObs(ActiveStatusApply.Applied, true, 1, ActiveStatusApply.Missed)));
    }
}
