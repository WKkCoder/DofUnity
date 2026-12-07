using System.Globalization;
using System.Text.RegularExpressions;
using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render;
using static Dnf.Cli.Analysis.GunnerAttackCheck;
using static Dnf.Play.Tests.GunnerRecipeVariants;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check attack</c> 里 M5b-1 的那一半(<see cref="GunnerAttackCheck.CheckWorldM5b1"/>:S30 前冲、S31 借表、出身、保持阶段与交接缝、互斥、回归)在测试的合成世界里整条跑通:
/// 同一套采样代码(命令行里用本机数据造会话)这里用 <see cref="AttackRig"/> 的合成世界造会话(S30 与 S31 都学会、房间是可走的 <see cref="GunnerLookWorld.WalkableMap"/>)。
/// 三件事:
/// (1)没有故障时两个职业整套 0 失败、判据数与逐组的结果行数都钉死;
/// (2)往会话里塞一个故意做错的改动(换一条做错的配方、让世界不照请求造会话、给技能槽加冷却……),对应那一组判据必须红、<b>别的组一项都不红</b>(红的集合逐项点名),
///      红的原因必须是该组判据自己的话、不能是"探测没跑成"——采样器真的把错误带到了判据面前,不是只在纯函数层面对称(AGENTS 第 11 条(2):编排函数要有"接线"的行为测试);
/// (3)采样器向世界提的请求(哪个采样用哪种会话:有没有生命魔法、怪物摆在哪些距离、少学哪个技能)逐类钉死。
/// <para>
/// 放在 <see cref="GlobalStateCollection"/>:失败项经 <c>GunnerShoot.Tally.Check</c> 写到控制台("[失败]" 行),这里用 <see cref="Console.SetOut"/> 截下来核对失败原因;
/// 别的测试类里也有会截控制台的,所以不与任何别的测试并行。
/// </para>
/// </summary>
[Collection(GlobalStateCollection.Name)]
public sealed partial class GunnerAttackCheckM5b1WorldTests : IDisposable
{
    private const int Gunner = JobCombatProfile.GunnerJob;

    // 逐组结果行里的条目名("组名|条目"):红的集合按它们点名
    private const string LungeFacing = "S30 前冲|朝向";
    private const string LungeForward = "S30 前冲|顺按";
    private const string LungeSwings = "S30 前冲|换击重判";
    private const string S31Still = "S31 前冲|五种按法都不位移";
    private const string BorrowValues = "S31 借表|动画与伤害取 S30 的";
    private const string BorrowMissing = "S31 借表|S30 槽缺失时放不出";
    private const string BorrowZero = "S31 借表|S30 零级时放不出";
    private const string Origin = "出身|带自己出身号的 S31、其余缺省";
    private const string HoldAlive = "S31 保持|命中后按时交接、没接手就结束";
    private const string HoldTaken = "S31 保持|接手后技能不结束";
    private const string HoldDead = "S31 保持|目标死了如实告知";
    private const string HoldInterrupted = "S31 保持|被打断不交接";
    private const string HoldNoHit = "S31 保持|没命中不保持";
    private const string HoldLender = "S31 保持|S30 不保持";
    private const string Busy = "互斥|S30 与 S31 进行中按任何键被挡(同键是冷却)";
    private const string HoldBusy = "互斥|S31 保持中按任何键被挡";
    private const string States = "互斥|腾空、受伤、倒地时不放宽";
    private const string RegS58 = "回归|学了 S31 之后 S58";
    private const string RegS33 = "回归|S33";
    private const string RegS30 = "回归|S30";

    /// <summary>无故障世界里的全部条目(七行、23 项),按输出的次序。</summary>
    private static readonly string[] AllItems =
    {
        LungeForward, "S30 前冲|不按", "S30 前冲|反按", "S30 前冲|只按上", "S30 前冲|只按下", LungeSwings,
        S31Still,
        BorrowValues, BorrowMissing, BorrowZero,
        Origin,
        HoldAlive, HoldTaken, HoldDead, HoldInterrupted, HoldNoHit, HoldLender,
        Busy, HoldBusy, States,
        RegS58, RegS33, RegS30,
    };

    /// <summary>无故障的合成世界里整条核对的判据数(逐组累加:前冲 + 借表 + 出身 + 保持 + 互斥 + 回归)。</summary>
    private const int HealthyChecks = 325;

    private readonly List<AttackRig> _rigs = new();

    public void Dispose()
    {
        foreach (AttackRig rig in _rigs)
        {
            rig.Dispose();
        }
    }

    /// <summary>
    /// 合成世界:S58、S33、S30、S31 与限时增益 S21 各占一个快捷格,房间是可走的合成房(S30 顺按才冲得动),怪物按出生点(300)加偏移摆在朝右的一侧,范围之外取 260;
    /// 被借的 S30 取 2 级、S31 取 3 级(两个等级不同:S31 若读自己的等级会和 S30 的伤害不同)。
    /// <paramref name="tweak"/> 在每个新会话造好之后改它(塞故障);<paramref name="cutOf"/> 把请求里"少学哪个"换成别的(世界不照请求造);
    /// <paramref name="levels"/> 给 S58、S33、S30 的等级(缺省都是 2,"S30 零级"那一刀是 0);<paramref name="record"/> 记下每次请求;<paramref name="refuse"/> 对返回真的请求造不出会话;
    /// <paramref name="damageModel"/> 为真(缺省)时战斗会话走原版伤害公式(<see cref="RoomCombatSession.UsesFormulaDamage"/>:有攻击面板与公式常量时生产路径就是它,伤害数字随"等级列"变);
    /// 为假时是占位伤害(旧测试台的缺省):表读错了伤害也不变,只剩动画时长看得出;
    /// <paramref name="gun"/> 是主角穿的合成枪的下标(缺省 0:命中不停顿;1 号枪的武器命中表一项带 44 毫秒停顿,命中时主角被定住,与本机数据里每把枪的样子一致)。
    /// </summary>
    private AttackWorld World(int job, Action<AttackRig, AttackSessionRequest> tweak = null, IReadOnlyDictionary<string, int> ids = null, RoomMap map = null,
        Func<SessionCut, SessionCut> cutOf = null, Func<AttackSessionRequest, (int L58, int L33, int L30)> levels = null, List<AttackSessionRequest> record = null,
        Func<AttackSessionRequest, bool> refuse = null, bool damageModel = true, int gun = 0)
    {
        return new AttackWorld
        {
            Job = job,
            Name = "合成 " + job,
            Ids = ids ?? new Dictionary<string, int>
            {
                ["S58"] = AttackSkillData.S58Id,
                ["S33"] = AttackSkillData.S33Id,
                ["S30"] = AttackSkillData.S30Id,
                ["S31"] = AttackSkillData.S31Id,
                ["S21"] = AttackSkillData.S21Id,
            },
            FarDx = 260,
            Make = request =>
            {
                record?.Add(request);
                if (refuse != null && refuse(request))
                {
                    return null;
                }
                SessionCut cut = cutOf == null ? request.Cut : cutOf(request.Cut);
                (int l58, int l33, int l30) = levels != null ? levels(request) : (2, 2, cut == SessionCut.LenderZero ? 0 : 2);
                int[] xs = request.MonsterDx.Select(dx => (int)AttackRig.StartX + dx).ToArray();
                AttackRig rig = AttackRig.Create(
                    job, gun, xs, level58: l58, level33: l33, vitals: request.Vitals, learnBuff: true,
                    learnS30: cut != SessionCut.LenderMissing, level30: l30,
                    learnS31: cut != SessionCut.WithoutS31, level31: 3,
                    map: map ?? GunnerLookWorld.WalkableMap(), damageModel: damageModel);
                _rigs.Add(rig);
                tweak?.Invoke(rig, request);
                return rig.S;
            },
        };
    }

    /// <summary>一次整套 M5b-1 核对的结果:汇总、逐组的结果行、失败原因(控制台上的 "[失败]" 行)、从结果行里拆出的逐条目的"通过 / 失败"。</summary>
    private sealed class Outcome
    {
        public GunnerShoot.Tally Tally;
        public List<string> Lines = new();
        public List<string> Failures = new();
        public List<(string Key, bool Ok)> Verdicts = new();

        public string[] Reds => Verdicts.Where(v => !v.Ok).Select(v => v.Key).ToArray();

        public string[] Keys => Verdicts.Select(v => v.Key).ToArray();

        public string Dump => string.Join("\n", Lines) + "\n--\n" + string.Join("\n", Failures);
    }

    private static readonly Regex ItemPattern = new(@"(?<item>.+?) (?<verdict>通过|失败)(?:、|;|$)", RegexOptions.Compiled);

    /// <summary>把"组名:条目 通过、条目 失败;……"那样的结果行拆成 (组名|条目, 通过与否)。条目名里可以有顿号(如"命中后按时交接、没接手就结束")。</summary>
    private static List<(string Key, bool Ok)> VerdictsOf(IEnumerable<string> lines)
    {
        var result = new List<(string Key, bool Ok)>();
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            int colon = line.IndexOf(':');
            Assert.True(colon > 0, "结果行里没有冒号:" + line);
            string group = line.Substring(0, colon);
            foreach (Match m in ItemPattern.Matches(line.Substring(colon + 1)))
            {
                result.Add((group + "|" + m.Groups["item"].Value, m.Groups["verdict"].Value == "通过"));
            }
        }
        return result;
    }

    private static Outcome Run(AttackWorld world)
    {
        var outcome = new Outcome { Tally = new GunnerShoot.Tally() };
        TextWriter original = Console.Out;
        var writer = new StringWriter(CultureInfo.InvariantCulture);
        try
        {
            Console.SetOut(writer);
            CheckWorldM5b1(world, outcome.Tally, outcome.Lines.Add);
        }
        finally
        {
            Console.SetOut(original);
        }
        const string prefix = "  [失败] ";
        outcome.Failures = writer.ToString().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
            .Where(l => l.StartsWith(prefix, StringComparison.Ordinal)).Select(l => l.Substring(prefix.Length)).ToList();
        outcome.Verdicts = VerdictsOf(outcome.Lines);
        return outcome;
    }

    /// <summary>红的集合恰为 <paramref name="expected"/>(不多不少),并且红了就有失败原因、失败数不少于红的条目数。</summary>
    private static void AssertReds(Outcome o, params string[] expected)
    {
        Assert.True(
            expected.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(o.Reds.OrderBy(x => x, StringComparer.Ordinal)),
            "红的条目应为 [" + string.Join(" / ", expected) + "],实际为 [" + string.Join(" / ", o.Reds) + "]\n" + o.Dump);
        Assert.Equal(AllItems.Length, o.Verdicts.Count);
        Assert.True(o.Tally.Failures >= expected.Length, "失败数 " + o.Tally.Failures + " 少于红的条目数 " + expected.Length);
        Assert.Equal(o.Tally.Failures, o.Failures.Count);
    }

    /// <summary>每个失败原因都带着 <paramref name="phrases"/> 里的某一句、每一句都至少出现一次(原因是判据自己的话,不是采样没跑成)。</summary>
    private static void AssertReasons(Outcome o, params string[] phrases)
    {
        foreach (string phrase in phrases)
        {
            Assert.True(o.Failures.Any(f => f.Contains(phrase, StringComparison.Ordinal)), "没有哪条失败原因带「" + phrase + "」\n" + o.Dump);
        }
        Assert.All(o.Failures, f => Assert.True(phrases.Any(p => f.Contains(p, StringComparison.Ordinal)), "意料之外的失败原因:" + f + "\n" + o.Dump));
    }

    private static Action<AttackRig, AttackSessionRequest> Slot30Is(SkillRecipe recipe)
    {
        return (rig, request) =>
        {
            if (rig.Slot30 != null)
            {
                rig.Slot30.Recipe = recipe;
            }
        };
    }

    private static Action<AttackRig, AttackSessionRequest> Slot31Is(SkillRecipe recipe)
    {
        return (rig, request) =>
        {
            if (rig.Slot31 != null)
            {
                rig.Slot31.Recipe = recipe;
            }
        };
    }

    /// <summary>取消那类"远处一个怪、主角有生命魔法值"的会话(互斥、借表被截断、状态拒绝共用)。</summary>
    private static bool IsFarVitalSession(AttackSessionRequest r) => r.Vitals && r.MonsterDx.Count == 1 && r.MonsterDx[0] == 260;

    // ------------------------------------------------------------------ (1) 无故障的世界

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void TheWholeM5b1CheckPassesOnTheSyntheticWorldWithEveryItemOfEveryRowReportedGreen(int job)
    {
        Outcome o = Run(World(job));
        Assert.True(o.Tally.Failures == 0, o.Dump);
        Assert.Equal(HealthyChecks, o.Tally.Checks);          // 判据数钉死:少一组、少一个子项(或多一项)都会改它
        Assert.Equal(7, o.Lines.Count);
        Assert.Equal(AllItems, o.Keys);                       // 七行、23 项,次序与措辞都是输出的契约
        Assert.All(o.Verdicts, v => Assert.True(v.Ok, v.Key));
        Assert.All(o.Lines, l => Assert.DoesNotContain("失败", l));
    }

    [Fact]
    public void TheWholeCheckAlsoPassesOnAWorldWithPlaceholderDamage()
    {
        // 伤害公式那条路没打开(旧测试台的缺省)时同样全绿:核对不依赖公式路径,只是借表的伤害项在那里只剩"相等"的意义
        Outcome o = Run(World(Gunner, damageModel: false));
        Assert.True(o.Tally.Failures == 0, o.Dump);
        Assert.Equal(HealthyChecks, o.Tally.Checks);
        Assert.Equal(AllItems, o.Keys);
    }

    [Fact]
    public void TheCheckWritesNothingToTheConsoleOnASuccessfulRunExceptThroughTheLogCallback()
    {
        // 逐组结果行只走 log 回调;控制台上只有失败项(这一跑没有)——命令里 log 为空时才落到控制台
        TextWriter original = Console.Out;
        var writer = new StringWriter(CultureInfo.InvariantCulture);
        try
        {
            Console.SetOut(writer);
            CheckWorldM5b1(World(Gunner), new GunnerShoot.Tally(), _ => { });
        }
        finally
        {
            Console.SetOut(original);
        }
        Assert.Equal(string.Empty, writer.ToString());
    }

    [Fact]
    public void WithoutALogCallbackTheRowsGoToTheConsole()
    {
        TextWriter original = Console.Out;
        var writer = new StringWriter(CultureInfo.InvariantCulture);
        var tally = new GunnerShoot.Tally();
        try
        {
            Console.SetOut(writer);
            CheckWorldM5b1(World(Gunner), tally);
        }
        finally
        {
            Console.SetOut(original);
        }
        string[] rows = writer.ToString().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(0, tally.Failures);
        Assert.Equal(7, rows.Length);
        Assert.StartsWith("    S30 前冲:", rows[0]);
        Assert.StartsWith("    回归:学了 S31 之后", rows[6]);
    }

    // ------------------------------------------------------------------ 做错的配方对照:变体构造器与登记的配方一致

    [Fact]
    public void TheVariantBuilderReproducesTheRegisteredS30AndS31FieldByField()
    {
        SkillRecipe registeredS30 = SkillRecipes.GunnerAttackS30(AttackSkillData.S30Id);
        SkillRecipe builtS30 = RegisteredS30(AttackSkillData.S30Id);
        SkillRecipe registeredS31 = SkillRecipes.GunnerAttackS31(AttackSkillData.S31Id, AttackSkillData.S30Id);
        SkillRecipe builtS31 = RegisteredS31(AttackSkillData.S31Id, AttackSkillData.S30Id);
        foreach ((SkillRecipe expected, SkillRecipe actual) in new[] { (registeredS30, builtS30), (registeredS31, builtS31) })
        {
            Assert.Equal(expected.SkillId, actual.SkillId);
            Assert.Equal(expected.Stages.Count, actual.Stages.Count);
            Assert.Equal(expected.Stages[0].MotionIndex, actual.Stages[0].MotionIndex);
            Assert.Equal(expected.Stages[0].AttackInfoIndex, actual.Stages[0].AttackInfoIndex);
            Assert.Equal(expected.Stages[0].DamageRateColumn, actual.Stages[0].DamageRateColumn);
            Assert.Equal(expected.Stages[0].DamageFixedColumn, actual.Stages[0].DamageFixedColumn);
            Assert.Equal(expected.Stages[0].Slides, actual.Stages[0].Slides);
            Assert.Equal(expected.RateSource.Kind, actual.RateSource.Kind);
            Assert.Equal(expected.RateSource.Column, actual.RateSource.Column);
            Assert.Equal(expected.UnwiredColumns.Count, actual.UnwiredColumns.Count);
            Assert.Equal(expected.TableSkillId, actual.TableSkillId);
            Assert.Equal(expected.OriginSkillId, actual.OriginSkillId);
            Assert.Equal(expected.Hold?.MinHoldMs, actual.Hold?.MinHoldMs);
            Assert.Equal(expected.BodyHit?.FrameLunges.Count, actual.BodyHit?.FrameLunges.Count);
            if (expected.BodyHit != null)
            {
                SkillFrameLunge e = expected.BodyHit.FrameLunges[0];
                SkillFrameLunge a = actual.BodyHit.FrameLunges[0];
                Assert.Equal((e.Stage, e.StartFrame, e.Speed, e.Decel), (a.Stage, a.StartFrame, a.Speed, a.Decel));
            }
        }
        // 对照测试自己要有区分力:S30 有前冲、S31 没有;S31 借表、带出身、带保持,S30 都没有
        Assert.NotNull(builtS30.BodyHit);
        Assert.Null(builtS31.BodyHit);
        Assert.Equal(0, builtS30.TableSkillId);
        Assert.Equal(0, builtS30.OriginSkillId);
        Assert.Null(builtS30.Hold);
        Assert.Equal(AttackSkillData.S30Id, builtS31.TableSkillId);
        Assert.Equal(AttackSkillData.S31Id, builtS31.OriginSkillId);
        Assert.Equal(GunnerAttackRules.S31MinHoldMs, builtS31.Hold.MinHoldMs);
    }

    [Fact]
    public void TheWholeCheckStaysGreenWithBothRecipesReplacedByTheirVariantBuiltTwins()
    {
        Outcome o = Run(World(Gunner, (rig, request) =>
        {
            Slot30Is(RegisteredS30(AttackSkillData.S30Id))(rig, request);
            Slot31Is(RegisteredS31(AttackSkillData.S31Id, AttackSkillData.S30Id))(rig, request);
        }));
        Assert.Equal(0, o.Tally.Failures);
        Assert.Equal(HealthyChecks, o.Tally.Checks);
        Assert.Equal(AllItems, o.Keys);
    }

    // ------------------------------------------------------------------ (2) S30 前冲:每一种做错都只让 S30 的前冲红

    [Fact]
    public void AnS30WithoutItsLungeTurnsExactlyTheForwardSwingsRed()
    {
        Outcome o = Run(World(Gunner, Slot30Is(Shape(AttackSkillData.S30Id))));
        AssertReds(o, LungeForward, LungeSwings);
        AssertReasons(o, "前冲发晚了", "前冲的总位移比配方常量积分出来的小", "一次前冲也没有发出");
        Assert.Equal(3 + 3 + 3, o.Tally.Failures);              // 顺按三项;换击重判的第 1、3 击各三项(第 2 击没按,本来就不动)
    }

    [Theory]
    [InlineData(700, "前冲的总位移比配方常量积分出来的大")]
    [InlineData(500, "前冲的总位移比配方常量积分出来的小")]
    public void AnS30LungeWithAWrongSpeedTurnsTheTotalDisplacementRedOnTheMatchingSide(int speed, string reason)
    {
        Outcome o = Run(World(Gunner, Slot30Is(Shape(AttackSkillData.S30Id, lungeStartFrame: GunnerAttackRules.S30LungeStartFrame, lungeSpeed: speed))));
        AssertReds(o, LungeForward, LungeSwings);
        AssertReasons(o, reason);
    }

    [Fact]
    public void AnS30LungeStartingOneFrameLateIsRedAsLate()
    {
        Outcome o = Run(World(Gunner, Slot30Is(Shape(AttackSkillData.S30Id, lungeStartFrame: GunnerAttackRules.S30LungeStartFrame + 1))));
        AssertReds(o, LungeForward, LungeSwings);
        AssertReasons(o, "前冲发晚了", "前冲的总位移比配方常量积分出来的小");      // 晚起一帧,动作结束前来不及冲满:总位移也小
    }

    [Fact]
    public void AnS30LungeStartingOneFrameEarlyIsRedAsMovingBeforeTheStartFrame()
    {
        Outcome o = Run(World(Gunner, Slot30Is(Shape(AttackSkillData.S30Id, lungeStartFrame: GunnerAttackRules.S30LungeStartFrame - 1))));
        AssertReds(o, LungeForward, LungeSwings);
        AssertReasons(o, "在起始帧之前就已经位移了");
    }

    [Fact]
    public void AnS31ThatLungesIsRedOnlyInTheNoLungeRow()
    {
        Outcome o = Run(World(Gunner, Slot31Is(Shape(AttackSkillData.S31Id, lungeStartFrame: GunnerAttackRules.S30LungeStartFrame,
            tableSkillId: AttackSkillData.S30Id, originSkillId: AttackSkillData.S31Id, holdMs: GunnerAttackRules.S31MinHoldMs))));
        AssertReds(o, S31Still);
        AssertReasons(o, "该原地不动却位移了", "该原地不动却发出了前冲");
    }

    // ------------------------------------------------------------------ 借表

    [Fact]
    public void AnS31ThatReadsItsOwnTableIsRedInAllThreeBorrowItemsAndNowhereElse()
    {
        Outcome o = Run(World(Gunner, Slot31Is(Shape(AttackSkillData.S31Id, originSkillId: AttackSkillData.S31Id, holdMs: GunnerAttackRules.S31MinHoldMs))));
        AssertReds(o, BorrowValues, BorrowMissing, BorrowZero);
        // 槽造好时命中伤害已经按被借的表缓存了,事后换配方只改得动"动画变速"那一列的读法:伤害项不红(伤害两侧另由上面两个缩放用例与纯判据测试钉住)
        AssertReasons(o, "的动画时长比被借的一方短", "被挡住时的结果不是 NotBound", "被挡住了主角却进了技能动作", "被挡住了还扣了魔法值", "被挡住时冷却被动过");
    }

    /// <summary>借表一方(S31)的槽上缓存的命中伤害按 <paramref name="factor"/> 缩放(百分比与固定值一起):槽造好之后才换,所以只有伤害变、动画与别的都不变。</summary>
    private static Action<AttackRig, AttackSessionRequest> ScaleS31Damage(double factor)
    {
        return (rig, request) =>
        {
            HeroSkillSlot slot = rig.Slot31;
            if (slot != null)
            {
                slot.StageStrikes = slot.StageStrikes
                    .Select(s => s.WithSkillDamage((int)Math.Round(s.SkillRatePercent * factor), (int)Math.Round(s.SkillFixed * factor)))
                    .ToList();
            }
        };
    }

    [Fact]
    public void AnS31WhoseStrikeDamageIsDoubledIsRedOnlyInTheBorrowValuesItemAsHigher()
    {
        Outcome o = Run(World(Gunner, ScaleS31Damage(2.0)));
        AssertReds(o, BorrowValues);
        AssertReasons(o, "的伤害比被借的一方高");
    }

    [Fact]
    public void AnS31WhoseStrikeDamageIsHalvedIsRedOnlyInTheBorrowValuesItemAsLower()
    {
        Outcome o = Run(World(Gunner, ScaleS31Damage(0.5)));
        AssertReds(o, BorrowValues);
        AssertReasons(o, "的伤害比被借的一方低");
    }

    [Fact]
    public void AnS31WhoseAnimationReadsAFasterRateColumnIsRedOnlyInTheBorrowValuesItemAsShorter()
    {
        // 第 0 列是伤害百分比(130):拿它当动画变速,整段比 S30 的(第 1 列,20)短
        Outcome o = Run(World(Gunner, Slot31Is(Shape(AttackSkillData.S31Id, tableSkillId: AttackSkillData.S30Id, originSkillId: AttackSkillData.S31Id, holdMs: GunnerAttackRules.S31MinHoldMs, rateColumn: 0))));
        AssertReds(o, BorrowValues);
        AssertReasons(o, "的动画时长比被借的一方短");
    }

    [Fact]
    public void AnS31WhoseAnimationReadsASlowerRateColumnIsRedOnlyInTheBorrowValuesItemAsLonger()
    {
        // 第 2 列是没读通的保留列(6):拿它当动画变速,整段比 S30 的长
        Outcome o = Run(World(Gunner, Slot31Is(Shape(AttackSkillData.S31Id, tableSkillId: AttackSkillData.S30Id, originSkillId: AttackSkillData.S31Id, holdMs: GunnerAttackRules.S31MinHoldMs, rateColumn: 2))));
        AssertReds(o, BorrowValues);
        AssertReasons(o, "的动画时长比被借的一方长");
    }

    [Fact]
    public void AWorldThatKeepsTheLenderWhenAskedToDropItIsRedOnlyInTheMissingItem()
    {
        Outcome o = Run(World(Gunner, cutOf: cut => cut == SessionCut.LenderMissing ? SessionCut.None : cut));
        AssertReds(o, BorrowMissing);
        AssertReasons(o, "被挡住时的结果不是 NotBound", "被挡住了主角却进了技能动作", "被挡住了还扣了魔法值", "被挡住时冷却被动过");      // 放出来了:四项一起红
    }

    [Fact]
    public void AWorldThatKeepsTheLenderAtLevelWhenAskedForLevelZeroIsRedOnlyInTheZeroItem()
    {
        Outcome o = Run(World(Gunner, cutOf: cut => cut == SessionCut.LenderZero ? SessionCut.None : cut));
        AssertReds(o, BorrowZero);
        AssertReasons(o, "被挡住时的结果不是 NotBound", "被挡住了主角却进了技能动作", "被挡住了还扣了魔法值", "被挡住时冷却被动过");
    }

    // ------------------------------------------------------------------ 出身

    [Fact]
    public void AnS31WithoutItsOriginIsRedInTheOriginRowOnly()
    {
        Outcome o = Run(World(Gunner, Slot31Is(Shape(AttackSkillData.S31Id, tableSkillId: AttackSkillData.S30Id, holdMs: GunnerAttackRules.S31MinHoldMs))));
        AssertReds(o, Origin);
        AssertReasons(o, "S31 的出身技能号不是它自己的号");
    }

    [Fact]
    public void AnS31CarryingTheLendersOriginIsRedAsNotItsOwn()
    {
        Outcome o = Run(World(Gunner, Slot31Is(Shape(AttackSkillData.S31Id, tableSkillId: AttackSkillData.S30Id, originSkillId: AttackSkillData.S30Id, holdMs: GunnerAttackRules.S31MinHoldMs))));
        AssertReds(o, Origin);
        AssertReasons(o, "S31 的出身技能号不是它自己的号");
    }

    [Fact]
    public void AnS30CarryingAnOriginIsRedAsNotMeantToCarryOne()
    {
        Outcome o = Run(World(Gunner, Slot30Is(Shape(AttackSkillData.S30Id, lungeStartFrame: GunnerAttackRules.S30LungeStartFrame, originSkillId: AttackSkillData.S30Id))));
        AssertReds(o, Origin);
        AssertReasons(o, "S30 不该带出身技能号却带了");
    }

    [Theory]
    [InlineData("S58")]
    [InlineData("S33")]
    public void AnotherMemberCarryingAnOriginIsRedAsNotMeantToCarryOne(string label)
    {
        Outcome o = Run(World(Gunner, (rig, request) =>
        {
            HeroSkillSlot slot = label == "S58" ? rig.Slot58 : rig.Slot33;
            slot.Recipe = slot.Recipe.WithOriginSkill(slot.Recipe.SkillId);
        }));
        AssertReds(o, Origin);
        AssertReasons(o, label + " 不该带出身技能号却带了");
    }

    // ------------------------------------------------------------------ 保持阶段

    [Fact]
    public void AnS31WithoutAHoldIsRedInFourHoldItemsAndInTheHoldBusyItem()
    {
        Outcome o = Run(World(Gunner, Slot31Is(Shape(AttackSkillData.S31Id, tableSkillId: AttackSkillData.S30Id, originSkillId: AttackSkillData.S31Id))));
        AssertReds(o, HoldAlive, HoldTaken, HoldDead, HoldInterrupted, HoldBusy);
        AssertReasons(o, "打中了仍存活的怪却没有进保持阶段", "没进保持阶段,打断样本无从摆起", "没进保持阶段,保持中按键的样本摆不出");
    }

    [Fact]
    public void AnS30WithAHoldIsRedOnlyInTheLenderNoHoldItem()
    {
        Outcome o = Run(World(Gunner, Slot30Is(Shape(AttackSkillData.S30Id, lungeStartFrame: GunnerAttackRules.S30LungeStartFrame, holdMs: GunnerAttackRules.S31MinHoldMs))));
        AssertReds(o, HoldLender);
        AssertReasons(o, "不该进保持阶段却进了", "不该调交接缝却调了");
    }

    [Fact]
    public void AnS31HoldOneMillisecondTooShortIsRedInTheThreeTimedHoldItemsAsCalledEarly()
    {
        // 配 199:交接缝在差 1 毫秒到点时就被调了(早调一毫秒),收到的保持时间是 199
        Outcome o = Run(World(Gunner, Slot31Is(Shape(AttackSkillData.S31Id, tableSkillId: AttackSkillData.S30Id, originSkillId: AttackSkillData.S31Id, holdMs: 199))));
        AssertReds(o, HoldAlive, HoldTaken, HoldDead);
        AssertReasons(o, "保持没满最短毫秒就调了交接缝", "交接缝收到的保持时间不足最短毫秒");
    }

    [Fact]
    public void AnS31HoldOneMillisecondTooLongIsRedInTheThreeTimedHoldItemsAsNotCalledOnTime()
    {
        // 配 201:到点(200)时还没调;读不到那次调用的上下文,所以保持时间与"是否在场"两项跟着红(活着的两个情景里在场项红、死了的情景里它恰好与默认值相符)
        Outcome o = Run(World(Gunner, Slot31Is(Shape(AttackSkillData.S31Id, tableSkillId: AttackSkillData.S30Id, originSkillId: AttackSkillData.S31Id, holdMs: 201))));
        AssertReds(o, HoldAlive, HoldTaken, HoldDead);
        AssertReasons(o, "保持满了最短毫秒却没有调交接缝", "交接缝收到的保持时间不足最短毫秒", "目标还活着,交接缝却被告知不在场");
    }

    // ------------------------------------------------------------------ 互斥

    [Fact]
    public void AnOutsiderWithACooldownIsRedOnlyInTheBusyItemWhenItIsPressedDuringAnOrdinarySkill()
    {
        Outcome o = Run(World(Gunner, (rig, request) =>
        {
            if (IsFarVitalSession(request))
            {
                rig.SlotBuff.CooldownLeftMs = 600000;
            }
        }));
        AssertReds(o, Busy);
        AssertReasons(o, "被挡住时的结果不是 Busy");
    }

    [Fact]
    public void AnOutsiderWithACooldownIsRedOnlyInTheHoldBusyItemWhenItIsPressedDuringTheHold()
    {
        Outcome o = Run(World(Gunner, (rig, request) =>
        {
            if (!request.Vitals)
            {
                rig.SlotBuff.CooldownLeftMs = 600000;
            }
        }));
        AssertReds(o, HoldBusy);
        AssertReasons(o, "被挡住时的结果不是 Busy");
    }

    [Fact]
    public void TheFarSessionsOfTheMutualExclusionRowsComeAsTenBusyOnesFollowedBySixStateOnes()
    {
        // 状态那一格的接线测试靠这个次序假设(前 10 个是进行中按键、后 6 个是腾空 / 受伤 / 倒地):无故障的一跑先验证它
        var record = new List<AttackSessionRequest>();
        Run(World(Gunner, record: record));
        List<AttackSessionRequest> far = record.Where(r => IsFarVitalSession(r) && r.Cut == SessionCut.None).ToList();
        Assert.Equal(16, far.Count);
    }

    [Fact]
    public void AStateRefusalTurnsExactlyTheStatesItemRedWhenOnlyTheLastSixFarSessionsCarryACooldown()
    {
        int seen = 0;
        Outcome o = Run(World(Gunner, (rig, request) =>
        {
            if (IsFarVitalSession(request) && request.Cut == SessionCut.None && seen++ >= 10)
            {
                rig.Slot30.CooldownLeftMs = 600000;
                rig.Slot31.CooldownLeftMs = 600000;
            }
        }));
        Assert.Equal(16, seen);
        AssertReds(o, States);
        AssertReasons(o, "被挡住时的结果不是 Busy");
        Assert.Equal(6, o.Tally.Failures);                       // 三种状态 × S30 与 S31:每个样本一条
    }

    // ------------------------------------------------------------------ 回归

    [Fact]
    public void AnS58ThatChangesWhenS31IsLearnedIsRedOnlyInItsRegressionItem()
    {
        Outcome o = Run(World(Gunner, levels: r => (r.Cut == SessionCut.WithoutS31 ? 2 : 3, 2, r.Cut == SessionCut.LenderZero ? 0 : 2)));
        AssertReds(o, RegS58);
        AssertReasons(o, "学了 S31 之后总伤害变高了");
    }

    [Fact]
    public void AnS33ThatChangesWhenS31IsLearnedIsRedOnlyInItsRegressionItem()
    {
        Outcome o = Run(World(Gunner, levels: r => (2, r.Cut == SessionCut.WithoutS31 ? 2 : 3, r.Cut == SessionCut.LenderZero ? 0 : 2)));
        AssertReds(o, RegS33);
        AssertReasons(o, "学了 S31 之后总伤害变高了");
    }

    [Fact]
    public void AnS30ThatChangesWhenS31IsLearnedIsRedOnlyInItsRegressionItem()
    {
        Outcome o = Run(World(Gunner, levels: r => (2, 2, r.Cut == SessionCut.LenderZero ? 0 : r.Cut == SessionCut.WithoutS31 ? 2 : 3)));
        AssertReds(o, RegS30);
        AssertReasons(o, "学了 S31 之后总伤害变高了", "学了 S31 之后状态结束得更早");      // 等级高:伤害高、动画变速列也大(结束得早)
    }

    // ------------------------------------------------------------------ 会话造不出来:记成探测没跑成,只影响用到它的那一组

    [Fact]
    public void AWorldThatCannotBuildTheLenderMissingSessionIsRedOnlyInTheMissingItemWithAProbeFailure()
    {
        Outcome o = Run(World(Gunner, refuse: r => r.Cut == SessionCut.LenderMissing));
        AssertReds(o, BorrowMissing);
        AssertReasons(o, "的探测没跑成:带怪物的会话造不出");
        Assert.Equal(1, o.Tally.Failures);
    }

    [Fact]
    public void AWorldThatCannotBuildTheLenderZeroSessionIsRedOnlyInTheZeroItem()
    {
        Outcome o = Run(World(Gunner, refuse: r => r.Cut == SessionCut.LenderZero));
        AssertReds(o, BorrowZero);
        AssertReasons(o, "的探测没跑成:带怪物的会话造不出");
    }

    [Fact]
    public void AWorldThatCannotBuildTheWithoutS31SessionsIsRedInAllThreeRegressionItems()
    {
        Outcome o = Run(World(Gunner, refuse: r => r.Cut == SessionCut.WithoutS31));
        AssertReds(o, RegS58, RegS33, RegS30);
        AssertReasons(o, "的探测没跑成:带怪物的会话造不出");
        Assert.Equal(3, o.Tally.Failures);
    }

    [Fact]
    public void AWorldThatBuildsNoSessionAtAllTurnsEveryRowRedWithoutThrowing()
    {
        Outcome o = Run(World(Gunner, refuse: r => true));
        Assert.True(o.Tally.Failures > 0);
        Assert.All(o.Lines, l => Assert.Contains("失败", l));                   // 每一行都至少有一项红
        Assert.Contains(LungeFacing, o.Reds);                                   // 朝向探测跑不成:五种按法一个也没采
        Assert.DoesNotContain(o.Reds, k => k.StartsWith("S31 前冲", StringComparison.Ordinal));
        Assert.All(o.Failures, f => Assert.True(f.Contains("的探测没跑成:", StringComparison.Ordinal), f));
    }

    // ------------------------------------------------------------------ 朝向:出生朝向走不开就换另一个方向

    [Fact]
    public void WhenTheSpawnFacingIsBlockedTheLungeIsSampledFacingTheOtherWayAndStillPasses()
    {
        // 第 20 列(x 在 320 起)挡路:朝右走不到 40 像素 → 换朝左;整套照样全绿,而且确有前冲发生在朝左的一侧(主角横坐标小于出生点)
        Outcome o = Run(World(Gunner, map: GunnerLookWorld.WalkableMap(blockedColumn: 20)));
        Assert.Equal(0, o.Tally.Failures);
        Assert.Equal(AllItems, o.Keys);
        Assert.Contains(_rigs, r => r.Hero.X < AttackRig.StartX - 20);        // 前冲确实发生在朝左的一侧(第一次探测朝右走到墙边,所以不能反过来断言"没有任何一个会话在右边")
    }

    [Fact]
    public void WhenOnlyTheLeftIsBlockedTheSpawnFacingIsKeptAndTheLungeStillPasses()
    {
        // 第 16 列(x 在 256 到 272)挡路:朝左走不到 40 像素,朝右没事——出生朝向(右)先试、走得开就用它,不换
        Outcome o = Run(World(Gunner, map: GunnerLookWorld.WalkableMap(blockedColumn: 16)));
        Assert.Equal(0, o.Tally.Failures);
        Assert.Equal(AllItems, o.Keys);
        Assert.Contains(_rigs, r => r.Hero.X > AttackRig.StartX + 20);
        Assert.DoesNotContain(_rigs, r => r.Hero.X < AttackRig.StartX - 1);
    }

    [Fact]
    public void AMapWhereTheHeroCannotWalkAtAllTurnsTheFacingItemRedAndSkipsTheSwings()
    {
        // 通行表只有 6 行(世界 y < 72):主角站的 y = 100 在表外,两个方向都走不动
        Outcome o = Run(World(Gunner, map: GunnerLookWorld.WalkableMap(rows: 6)));
        Assert.Contains(LungeFacing, o.Reds);
        Assert.DoesNotContain(o.Keys, k => k == LungeForward);
        Assert.DoesNotContain(o.Keys, k => k.StartsWith("S31 前冲", StringComparison.Ordinal));
        Assert.Contains(o.Failures, f => f.Contains("主角朝两个方向都走不出够前冲的距离", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ 世界里缺技能号:对应的组整组跳过

    private static Dictionary<string, int> IdsWithout(string label)
    {
        var ids = new Dictionary<string, int>
        {
            ["S58"] = AttackSkillData.S58Id,
            ["S33"] = AttackSkillData.S33Id,
            ["S30"] = AttackSkillData.S30Id,
            ["S31"] = AttackSkillData.S31Id,
            ["S21"] = AttackSkillData.S21Id,
        };
        ids.Remove(label);
        return ids;
    }

    [Fact]
    public void ARowWithoutAnS31IdSkipsEveryGroupThatNeedsTheBorrowerAndOnlyTheOriginRowMissesIt()
    {
        // 没有 S31 的技能号:借表、保持、回归、S31 不前冲整组跳过;出身那一组要求 S31 带自己的出身号、采不到 S31 就红(登记表里有它,世界里却没给号)
        Outcome o = Run(World(Gunner, ids: IdsWithout("S31")));
        Assert.Equal(
            new[] { LungeForward, "S30 前冲|不按", "S30 前冲|反按", "S30 前冲|只按上", "S30 前冲|只按下", LungeSwings, Origin, Busy, HoldBusy, States },
            o.Keys);
        Assert.Equal(new[] { Origin }, o.Reds);
        Assert.Equal(1, o.Tally.Failures);
        AssertReasons(o, "S31 没有采到(取不到技能槽的配方)");
        Assert.Equal(3, o.Lines.Count);          // S30 前冲、出身、互斥三行(S31 不前冲、借表、保持、回归都没有)
    }

    [Fact]
    public void ARowWithoutAnS30IdSkipsTheLungeAndBorrowGroupsAndTheLenderItems()
    {
        Outcome o = Run(World(Gunner, ids: IdsWithout("S30")));
        Assert.True(o.Tally.Failures == 0, o.Dump);
        Assert.Equal(
            new[]
            {
                Origin,
                HoldAlive, HoldTaken, HoldDead, HoldInterrupted, HoldNoHit,
                Busy, HoldBusy, States,
                RegS58, RegS33,
            },
            o.Keys);
    }

    [Fact]
    public void ARowWithBothIdsMissingChecksOnlyTheOriginRowAndItIsRedForTheMissingS31()
    {
        Dictionary<string, int> ids = IdsWithout("S30");
        ids.Remove("S31");
        Outcome o = Run(World(Gunner, ids: ids));
        Assert.Equal(new[] { Origin }, o.Keys);
        Assert.Equal(new[] { Origin }, o.Reds);
        AssertReasons(o, "S31 没有采到(取不到技能槽的配方)");
    }

    // ------------------------------------------------------------------ (3) 采样器向世界提的请求

    [Fact]
    public void TheSamplersAskTheWorldForTheCutsAndSessionKindsTheCriteriaNeed()
    {
        var record = new List<AttackSessionRequest>();
        Outcome o = Run(World(Gunner, record: record));
        Assert.Equal(0, o.Tally.Failures);

        // 借表被截断:各一次,主角有生命魔法值、远处一个怪
        AttackSessionRequest missing = Assert.Single(record, r => r.Cut == SessionCut.LenderMissing);
        AttackSessionRequest zero = Assert.Single(record, r => r.Cut == SessionCut.LenderZero);
        foreach (AttackSessionRequest r in new[] { missing, zero })
        {
            Assert.True(r.Vitals);
            Assert.Equal(new[] { 260 }, r.MonsterDx.ToArray());
        }

        // 回归:S58、S33、S30 各一对(学了 S31 / 没学 S31),主角没有生命魔法值、所有候选距离上各摆一个怪;每对里"没学"紧跟在"学了"之后
        int[] gaps = { 40, 80, 120, 170, 230, 300, 380 };
        List<int> without = Enumerable.Range(0, record.Count).Where(i => record[i].Cut == SessionCut.WithoutS31).ToList();
        Assert.Equal(3, without.Count);
        foreach (int i in without)
        {
            Assert.False(record[i].Vitals);
            Assert.Equal(gaps, record[i].MonsterDx.ToArray());
            Assert.True(i > 0);
            Assert.Equal(SessionCut.None, record[i - 1].Cut);
            Assert.False(record[i - 1].Vitals);
            Assert.Equal(gaps, record[i - 1].MonsterDx.ToArray());
        }

        // 除了这五个带截断的请求,别的请求都不截断
        Assert.Equal(record.Count - 5, record.Count(r => r.Cut == SessionCut.None));
        // 进行中与状态那类远处会话共 16 个(10 个进行中按键、6 个状态拒绝)
        Assert.Equal(16, record.Count(r => IsFarVitalSession(r) && r.Cut == SessionCut.None));
    }

    [Fact]
    public void EveryHoldAndBorrowSampleUsesAHeroWithoutVitalsAndOneMonsterInReach()
    {
        // 保持、借表的伤害、回归样本:主角没有生命魔法值(不被怪物打断);保持的怪摆在够得着的距离、没命中的那个摆在范围之外
        var record = new List<AttackSessionRequest>();
        Run(World(Gunner, record: record));
        List<AttackSessionRequest> single = record.Where(r => !r.Vitals && r.MonsterDx.Count == 1).ToList();
        Assert.NotEmpty(single);
        Assert.Contains(single, r => r.MonsterDx[0] == 260);                    // 没命中那一个
        Assert.Contains(single, r => r.MonsterDx[0] != 260 && r.MonsterDx[0] > 0);   // 够得着的
        Assert.All(single, r => Assert.Equal(SessionCut.None, r.Cut));
    }

    // ------------------------------------------------------------------ (4) 本机数据里主角一击打死普通怪:保持阶段的样本要摆挨得住的怪

    /// <summary>
    /// 把合成世界造得像本机数据:主角取等级上限,一击就把房间里的普通怪打死(血压到 1);只有请求里要"挨得住一击"(<see cref="AttackSessionRequest.Tough"/>)的怪保持原来的血。
    /// </summary>
    private static Action<AttackRig, AttackSessionRequest> OrdinaryMonstersDieInOneHit()
    {
        return (rig, request) =>
        {
            if (!request.Tough)
            {
                foreach (MonsterActor m in rig.S.Monsters)
                {
                    m.ActSelf.SetHp(1);
                }
            }
        };
    }

    [Fact]
    public void TheHoldAndHoldBusySamplesAskForToughMonstersAndNoOtherSampleDoes()
    {
        var record = new List<AttackSessionRequest>();
        Outcome o = Run(World(Gunner, record: record));
        Assert.Equal(0, o.Tally.Failures);

        // 保持采样 6 个(S31 的五个情景 + S30 不保持)、保持中按键 5 个(合成世界里四个成员与一个非成员 S21;本机数据里还有 S04):
        // 都没有生命魔法值、只有一个怪、不截断
        List<AttackSessionRequest> tough = record.Where(r => r.Tough).ToList();
        Assert.Equal(6 + 5, tough.Count);
        Assert.All(tough, r =>
        {
            Assert.False(r.Vitals);
            Assert.Single(r.MonsterDx);
            Assert.Equal(SessionCut.None, r.Cut);
        });
        Assert.Single(tough, r => r.MonsterDx[0] == 260);                               // 没命中的那一个摆在范围之外
        Assert.Equal(6 + 5 - 1, tough.Count(r => r.MonsterDx[0] != 260 && r.MonsterDx[0] > 0));   // 其余的摆在够得着的距离
        // 别的采样(命中、借表、前冲、出身、回归、互斥与状态)都不要求怪挨得住:怪物就是房间里原来的怪
        Assert.Equal(record.Count - (6 + 5), record.Count(r => !r.Tough));
        Assert.DoesNotContain(record, r => r.Tough && r.Vitals);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void WhenTheHeroKillsOrdinaryMonstersInOneHitTheHoldSamplesStillRunBecauseTheyAskForToughOnes(int job)
    {
        // 本机数据的样子:普通怪一击就死。保持阶段只对仍存活的目标触发,所以保持类的样本若不要"挨得住的怪"就一项也摆不出来
        Outcome o = Run(World(job, OrdinaryMonstersDieInOneHit()));
        Assert.True(o.Tally.Failures == 0, o.Dump);
        Assert.Equal(HealthyChecks, o.Tally.Checks);
        Assert.Equal(AllItems, o.Keys);
        Assert.All(o.Verdicts, v => Assert.True(v.Ok, v.Key));
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void WhenEveryHitFreezesTheHeroTheHoldBusyItemWaitsOutTheFreezeAndTheWholeCheckStaysGreen(int job)
    {
        // 本机数据里每把枪的命中都有停顿:主角被定住时按下的键存着、停顿结束才生效。合成世界里 1 号枪的武器命中表带 44 毫秒停顿,
        // 保持中按键的样本不等停顿过去,读到的就是上一次放技能的结果(已放出),被挡住的判据白白变红
        Outcome o = Run(World(job, gun: 1));
        Assert.True(o.Tally.Failures == 0, o.Dump);
        Assert.Equal(HealthyChecks, o.Tally.Checks);
        Assert.Equal(AllItems, o.Keys);
        Assert.All(o.Verdicts, v => Assert.True(v.Ok, v.Key));
    }

    [Fact]
    public void WhenEvenTheToughMonstersDieInOneHitEveryHoldItemIsReportedAsNotSampledWithTheOneHitReason()
    {
        // 世界不照"挨得住"造(怪一律一击就死):保持阶段进不去,保持类的各项记成"探测没跑成"并带上原因;没命中不保持这一项本来就不需要活着的目标,仍然绿
        Outcome o = Run(World(Gunner, (rig, request) =>
        {
            foreach (MonsterActor m in rig.S.Monsters)
            {
                m.ActSelf.SetHp(1);
            }
        }));
        AssertReds(o, HoldAlive, HoldTaken, HoldDead, HoldInterrupted, HoldLender, HoldBusy);
        AssertReasons(o, "的探测没跑成:前方的怪被一击打死了", "的探测没跑成:S31 没进保持阶段,保持中按键的样本摆不出");
        Assert.Equal(5 + 5, o.Tally.Failures);                    // 五个保持采样(S31 的四个有活目标的情景 + S30 不保持)+ 五个保持中按键,每个样本一条
    }
}
