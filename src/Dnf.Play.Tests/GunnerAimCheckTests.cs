using Dnf.Cli.Analysis;
using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check aim</c>(M3b-2b)里与数据来源无关的探测与判据:<see cref="GunnerAimCheck.RunGround"/> / <see cref="GunnerAimCheck.CheckChain"/> / <see cref="GunnerAimCheck.CheckDepth"/>(地面链)、
/// <see cref="GunnerAimCheck.RunAir"/> / <see cref="GunnerAimCheck.CheckAir"/> / <see cref="GunnerAimCheck.PitchRule"/>(跳射)、<see cref="GunnerAimCheck.MappingProblems"/> / <see cref="GunnerAimCheck.SweepMapping"/>(映射健康),
/// 拿合成的枪手世界(<see cref="GunShotSpec.WithAimMonsters"/>:五把标准枪、三种迷你怪物,数据见 <see cref="GunnerAimKit"/>)跑,保证这个命令的判据本身站得住:
/// 该过的过(接对了的会话每一项都过,且不是空转——有修正不为零的选择、有找到目标的放行)、该报的报(逐项弄坏一份好的观察,对应那一项必须变成不通过;换错基准俯仰或性别,与重算对不上)。
/// 真数据那一面(挑武器、造会话、挑怪物)只能在本机跑,见 M3b-2b 的报告。
/// </summary>
public class GunnerAimCheckTests : IDisposable
{
    private static readonly HeroStrikeInfo Fallback = new HeroStrikeInfo(-9, 0, false);

    private readonly GunnerAimKit.Worlds _worlds = new GunnerAimKit.Worlds();

    public void Dispose()
    {
        _worlds.Dispose();
    }

    private static GameData DataOf(DnfAssets assets) => new GameData(new PvfScriptSource(assets.Pvf));

    private static HeroProjectileTemplate Template(GunnerLookWorld w, GameData data, string ptl)
    {
        HeroProjectileTemplate t = HeroProjectileTemplate.Load(w.Assets, data, ptl, Fallback);
        Assert.NotNull(t);
        return t;
    }

    /// <summary>核对要用的上下文:这个世界的数据、职业、第 <paramref name="gun"/> 把标准枪的三份配方。</summary>
    private GunnerAimCheck.Ctx CtxOf(int job, int gun)
    {
        GunnerLookWorld w = _worlds.World(job);
        GameData data = DataOf(w.Assets);
        return new GunnerAimCheck.Ctx
        {
            Data = data, Job = job, Gun = gun,
            Up = Template(w, data, GunShots.UpPtl(gun)), Down = Template(w, data, GunShots.DownPtl(gun)), Jump = Template(w, data, GunShots.JumpPtl(gun)),
        };
    }

    private GunnerAimCheck.GroundRun Ground(GunnerAimCheck.Ctx ctx, string monsters, GunnerAimCheck.Keys keys = null, bool aimed = true)
    {
        RoomCombatSession s = _worlds.Build(ctx.Job, ctx.Gun, monsters);
        return GunnerAimCheck.RunGround(s, ctx, keys ?? GunnerAimCheck.NoKeys, aimed);
    }

    private GunnerAimCheck.AirRun Air(GunnerAimCheck.Ctx ctx, string monsters, int wait = 0)
    {
        RoomCombatSession s = _worlds.Build(ctx.Job, ctx.Gun, monsters);
        return GunnerAimCheck.RunAir(s, ctx, wait);
    }

    private static void AssertAllPass(IEnumerable<(bool Ok, string What)> checks)
    {
        foreach ((bool ok, string what) in checks)
        {
            Assert.True(ok, what);
        }
    }

    private static List<string> Failed(IEnumerable<(bool Ok, string What)> checks) => checks.Where(c => !c.Ok).Select(c => c.What).ToList();

    /// <summary>照着一颗子弹重造一颗,只换指定的那一项(俯仰修正、偏航修正、地面标记);别的原样,散布不带。</summary>
    private static HeroProjectile Rebullet(HeroProjectile b, double? yaw = null, double? pitch = null, bool? ground = null)
    {
        return new HeroProjectile(b.Template, b.Gun, b.X, b.Y, b.Z, b.FacingLeft, pitch ?? b.PitchCorrectionDegrees, ground ?? b.Ground, yawCorrectionDegrees: yaw ?? b.YawCorrectionDegrees);
    }

    // ------------------------------------------------------------------ 地面链:该过的过

    [Theory]
    [InlineData(2, 0, "450,100,0")]                      // 男枪 0:下姿势、深度同线、距离够远 → 俯仰修正 −4
    [InlineData(2, 0, "400,125,0")]                      // 近处、深度偏移 25:偏航夹到 +4
    [InlineData(5, 0, "450,102,90")]
    [InlineData(2, 1, "450,100,0")]
    [InlineData(5, 2, "450,100,40")]
    [InlineData(2, 3, "450,100,0")]
    [InlineData(5, 4, "500,100,0")]
    public void AGroundChainAgainstAReachableTargetPassesEveryJudgementAndIsNotVacuous(int job, int gun, string monsters)
    {
        GunnerAimCheck.Ctx ctx = CtxOf(job, gun);

        GunnerAimCheck.GroundRun r = Ground(ctx, monsters);

        AssertAllPass(GunnerAimCheck.CheckChain(r, "探测"));
        Assert.True(r.FinisherReleased);
        Assert.True(r.Selections.Count >= 2);
        Assert.True(GunnerAimCheck.Aimed(r) > 0, "没有一次选择的修正不为零:这一组是空转的");
        Assert.Contains(r.Selections, s => s.Live > 0);
    }

    [Fact]
    public void AnEmptyRoomChainPassesWithEverythingZero()
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);

        GunnerAimCheck.GroundRun r = Ground(ctx, "");

        AssertAllPass(GunnerAimCheck.CheckChain(r, "空房间"));
        Assert.Equal(0, GunnerAimCheck.Aimed(r));
        Assert.All(r.Selections, s => Assert.Equal(0, s.Live));
        Assert.All(r.Selections, s => Assert.Equal((0, 0), (s.StoredYaw, s.StoredPitch)));
    }

    [Fact]
    public void TheUnaimedControlRunChoosesTheDefaultAnswerEvenWithATargetAndStillPassesTheCommonJudgements()
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);

        GunnerAimCheck.GroundRun aimed = Ground(ctx, "400,125,0");
        GunnerAimCheck.GroundRun control = Ground(ctx, "400,125,0", aimed: false);

        Assert.True(GunnerAimCheck.Aimed(aimed) > 0);
        Assert.Equal(0, GunnerAimCheck.Aimed(control));                     // 对照:两个修正恒 0
        Assert.All(control.Spy.Fires, f => Assert.Equal((0, 0), (f.Release.YawCorrection, f.Release.PitchCorrection)));
    }

    [Theory]
    [InlineData(0, 1, GroundStance.Down)]
    [InlineData(1, 0, GroundStance.Up)]
    public void TheStanceJudgementAcceptsTheRightStanceAndReportsTheWrongOne(int dirX, int dirY, GroundStance actual)
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        GroundStance other = actual == GroundStance.Down ? GroundStance.Up : GroundStance.Down;

        GunnerAimCheck.GroundRun r = Ground(ctx, "450,100,0", step => (dirX, dirY));

        AssertAllPass(GunnerAimCheck.CheckChain(r, "按键", actual));
        List<string> failed = Failed(GunnerAimCheck.CheckChain(r, "按键", other));
        Assert.Single(failed);
        Assert.Contains("姿势不是", failed[0]);
    }

    // ------------------------------------------------------------------ 地面链:换错了就与重算对不上

    [Fact]
    public void AWrongDownBasePitchMakesTheSessionAnswerDifferFromTheRecompute()
    {
        GunnerAimCheck.Ctx good = CtxOf(2, 0);
        GunnerAimCheck.Ctx wrong = CtxOf(2, 0);
        wrong.Down = good.Jump;                                               // 跳射配方的俯仰与下射的不同

        GunnerAimCheck.GroundRun r = Ground(wrong, "500,100,0");

        Assert.NotEqual(wrong.Down.PitchDegrees, good.Down.PitchDegrees);
        List<string> failed = Failed(GunnerAimCheck.CheckChain(r, "换错基准俯仰"));
        Assert.Contains(failed, f => f.Contains("重算"));
    }

    [Fact]
    public void AWrongUpBasePitchMakesTheSessionAnswerDifferFromTheRecompute()
    {
        GunnerAimCheck.Ctx good = CtxOf(2, 1);
        GunnerAimCheck.Ctx wrong = CtxOf(2, 1);
        wrong.Up = good.Jump;

        GunnerAimCheck.GroundRun r = Ground(wrong, "450,100,60", step => (1, 0));

        Assert.NotEqual(wrong.Up.PitchDegrees, good.Up.PitchDegrees);
        Assert.Contains(Failed(GunnerAimCheck.CheckChain(r, "换错基准俯仰")), f => f.Contains("重算"));
    }

    [Fact]
    public void AWrongHeroTeamInTheRecomputedTableIsCaughtAsADifference()
    {
        // 本检查自己组装的表里主角队号写死 0(HeroTeam);会话里主角队号取自主角:把一只怪物改成主角这一队,会话与重算同样排除它——一致;
        // 这里只确认表的组装与会话是同一规则:怪物同队时重算与会话一样"没有目标"。
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        RoomCombatSession s = _worlds.Build(2, 0, "450,100,0");
        s.Monsters[0].ActSelf.SetActTeam(GunnerAimCheck.HeroTeam);

        GunnerAimCheck.GroundRun r = GunnerAimCheck.RunGround(s, ctx, GunnerAimCheck.NoKeys);

        AssertAllPass(GunnerAimCheck.CheckChain(r, "同队"));
        Assert.Equal(0, GunnerAimCheck.Aimed(r));
        Assert.All(r.Selections, sel => Assert.Equal(0, sel.Live));
    }

    // ------------------------------------------------------------------ 地面链:逐项弄坏观察

    private static List<(string Name, Action<GunnerAimCheck.GroundRun> Spoil, string Fragment)> ChainSpoils()
    {
        return new List<(string, Action<GunnerAimCheck.GroundRun>, string)>
        {
            ("链没走到终结弹的放行", r => r.FinisherReleased = false, "没有走到终结弹的放行"),
            ("开枪数多一发", r => r.Fired++, "对不上"),
            ("回调少一次", r => r.Spy.Fires.RemoveAt(0), "对不上"),
            ("多一次选择", r => r.Selections.Add(r.Selections[0]), "对不上"),
            ("只有一次选择(开枪数、回调数、选择数都是 1)", r =>
            {
                var first = r.Spy.Fires[0];
                r.Spy.Fires.Clear();
                r.Spy.Fires.Add(first);
                GunnerAimCheck.Selection only = r.Selections[0];
                r.Selections.Clear();
                r.Selections.Add(only);
                r.Fired = 1;
            }, "不足两次"),
            ("最后一次选择的终结弹标志被拿掉", r => r.Selections[^1].Finisher = false, "终结弹标志不对"),
            ("第一次选择被标成终结弹", r => r.Selections[0].Finisher = true, "终结弹标志不对"),
            ("会话的偏航答案偏了 1", r => r.Selections[0].Yaw += 1, "重算的答案不一致"),
            ("会话的俯仰答案偏了 1", r => r.Selections[0].Pitch += 1, "重算的答案不一致"),
            ("会话的姿势答案翻了", r => r.Selections[0].Stance = r.Selections[0].Stance == GroundStance.Down ? GroundStance.Up : GroundStance.Down, "重算的答案不一致"),
            ("偏航修正超出夹取范围", r => r.Selections[0].Yaw = 5, "超出"),
            ("俯仰修正超出夹取范围", r => r.Selections[0].Pitch = -5, "超出"),
            ("存下的偏航与选的不一致", r => r.Selections[0].StoredYaw += 1, "存下的两个整数与选的结果不一致"),
            ("存下的俯仰与选的不一致", r => r.Selections[0].StoredPitch += 1, "存下的两个整数与选的结果不一致"),
        };
    }

    [Fact]
    public void EachChainJudgementTurnsIntoAFailureWhenItsOwnObservationIsSpoiled()
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        Assert.Empty(Failed(GunnerAimCheck.CheckChain(Ground(ctx, "400,125,0"), "好的")));          // 前提:没弄坏时全过

        foreach ((string name, Action<GunnerAimCheck.GroundRun> spoil, string fragment) in ChainSpoils())
        {
            GunnerAimCheck.GroundRun r = Ground(ctx, "400,125,0");
            spoil(r);

            List<string> failed = Failed(GunnerAimCheck.CheckChain(r, "弄坏"));

            bool caught = failed.Any(f => f.Contains(fragment));
            Assert.True(caught, name + " 没有变成含「" + fragment + "」的失败项;失败项:" + string.Join(" | ", failed));
        }
    }

    [Fact]
    public void TheReleaseSnapshotJudgementReportsEachFieldOfTheSnapshotThatDisagreesWithItsOwnSelection()
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        Func<GroundShotRelease, GroundShotRelease>[] spoils =
        {
            x => new GroundShotRelease(x.Step, x.Stance, x.Number, x.Gun, x.YawCorrection + 1, x.PitchCorrection),
            x => new GroundShotRelease(x.Step, x.Stance, x.Number, x.Gun, x.YawCorrection, x.PitchCorrection - 1),
            x => new GroundShotRelease(x.Step, x.Stance == GroundStance.Down ? GroundStance.Up : GroundStance.Down, x.Number, x.Gun, x.YawCorrection, x.PitchCorrection),
            x => new GroundShotRelease(x.Step == GroundShotStep.Finisher ? GroundShotStep.Burst : GroundShotStep.Finisher, x.Stance, x.Number, x.Gun, x.YawCorrection, x.PitchCorrection),
        };

        foreach (Func<GroundShotRelease, GroundShotRelease> spoil in spoils)
        {
            GunnerAimCheck.GroundRun r = Ground(ctx, "400,125,0");
            var fire = r.Spy.Fires[0];
            r.Spy.Fires[0] = (spoil(fire.Release), fire.Shot, fire.SelectionIndex);

            List<string> failed = Failed(GunnerAimCheck.CheckChain(r, "快照"));

            Assert.Contains(failed, f => f.Contains("放行快照"));
        }
    }

    [Fact]
    public void AFireAssociatedWithTheWrongSelectionIsReportedAsABadSnapshot()
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        GunnerAimCheck.GroundRun r = Ground(ctx, "400,125,0");
        Assert.NotEqual((r.Selections[0].Yaw, r.Selections[0].Pitch), (r.Selections[^1].Yaw, r.Selections[^1].Pitch));      // 前提:第一次与最后一次的值不同
        var fire = r.Spy.Fires[0];
        r.Spy.Fires[0] = (fire.Release, fire.Shot, r.Selections.Count - 1);

        List<string> failed = Failed(GunnerAimCheck.CheckChain(r, "串号"));

        Assert.Contains(failed, f => f.Contains("放行快照"));
        Assert.Contains(failed, f => f.Contains("子弹带的修正"));
    }

    [Fact]
    public void TheBulletJudgementReportsABulletThatCarriesAnotherValueOrIsNotAGroundBullet()
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        GunnerAimCheck.GroundRun r = Ground(ctx, "400,125,0");
        Assert.True(r.Spy.Fires[0].Shot.YawCorrectionDegrees != 0);
        var fire = r.Spy.Fires[0];
        r.Spy.Fires[0] = (fire.Release, r.Spy.Fires[^1].Shot, fire.SelectionIndex);     // 最后一发是终结弹,修正与第一发不同

        List<string> failed = Failed(GunnerAimCheck.CheckChain(r, "别的子弹"));

        Assert.Contains(failed, f => f.Contains("子弹带的修正"));
    }

    [Fact]
    public void TheDifferentialFlagTurnsTheRecomputeComparisonOffAndNothingElse()
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        GunnerAimCheck.GroundRun r = Ground(ctx, "400,125,0");
        r.Selections[0].Yaw += 1;
        r.Selections[0].StoredYaw += 1;                                       // 与存值一致,只与重算不一致

        List<string> withDifferential = Failed(GunnerAimCheck.CheckChain(r, "差分", differential: true));
        List<string> without = Failed(GunnerAimCheck.CheckChain(r, "差分", differential: false));

        Assert.Contains(withDifferential, f => f.Contains("重算"));
        Assert.DoesNotContain(without, f => f.Contains("重算"));
    }

    [Fact]
    public void ACountMismatchStopsTheChainJudgementEarlyWithExactlyOneFailure()
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        GunnerAimCheck.GroundRun r = Ground(ctx, "400,125,0");
        r.Fired++;

        List<string> failed = Failed(GunnerAimCheck.CheckChain(r, "数目对不上"));

        Assert.Single(failed);
        Assert.Contains("对不上", failed[0]);
    }

    [Fact]
    public void ACountMismatchThatLeavesTheRestInconsistentStillReportsExactlyOneFailureBecauseTheJudgementStopsEarly()
    {
        // 只把开枪数加一时,后面各项本来就一致,不提前返回也只出一条,分不出提前返回有没有;这里多出一次选择(拷第一次、放在最后):
        // 选择数 ≠ 回调数,而且"最后一次是终结弹"那一项也不成立——不提前返回的话会多出一条杂音
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        GunnerAimCheck.GroundRun r = Ground(ctx, "400,125,0");
        r.Selections.Add(r.Selections[0]);

        List<string> failed = Failed(GunnerAimCheck.CheckChain(r, "多一次选择"));

        Assert.Single(failed);
        Assert.Contains("对不上", failed[0]);
    }

    [Theory]
    [InlineData("yaw")]
    [InlineData("pitch")]
    [InlineData("air")]
    public void TheBulletJudgementReportsEachOfItsThreeConditionsOnItsOwn(string what)
    {
        // 子弹的判据有三个条件(偏航修正、俯仰修正、是地面子弹),各自单独不成立时都要报;一次只弄坏一项,另外两项保持正确
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        GunnerAimCheck.GroundRun r = Ground(ctx, "400,125,0");
        Assert.Empty(Failed(GunnerAimCheck.CheckChain(r, "好的")));
        var fire = r.Spy.Fires[0];
        HeroProjectile good = fire.Shot;
        HeroProjectile spoiled = what switch
        {
            "yaw" => Rebullet(good, yaw: good.YawCorrectionDegrees + 1.0),
            "pitch" => Rebullet(good, pitch: good.PitchCorrectionDegrees + 1.0),
            _ => Rebullet(good, ground: false),
        };
        Assert.Equal((what == "yaw" ? good.YawCorrectionDegrees + 1.0 : good.YawCorrectionDegrees, what == "pitch" ? good.PitchCorrectionDegrees + 1.0 : good.PitchCorrectionDegrees, what != "air"),
            (spoiled.YawCorrectionDegrees, spoiled.PitchCorrectionDegrees, spoiled.Ground));         // 前提:只有那一项变了
        r.Spy.Fires[0] = (fire.Release, spoiled, fire.SelectionIndex);

        List<string> failed = Failed(GunnerAimCheck.CheckChain(r, "单项"));

        Assert.Single(failed);
        Assert.Contains("子弹带的修正", failed[0]);
    }

    [Fact]
    public void TheStanceJudgementReportsASnapshotStanceThatDiffersEvenWhenTheSelectionIsRight()
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        GunnerAimCheck.GroundRun r = Ground(ctx, "450,100,0", step => (0, 1));              // 只按 ↓:每一次都是下射
        AssertAllPass(GunnerAimCheck.CheckChain(r, "按下", GroundStance.Down));
        var fire = r.Spy.Fires[0];
        r.Spy.Fires[0] = (new GroundShotRelease(fire.Release.Step, GroundStance.Up, fire.Release.Number, fire.Release.Gun, fire.Release.YawCorrection, fire.Release.PitchCorrection), fire.Shot, fire.SelectionIndex);

        List<string> failed = Failed(GunnerAimCheck.CheckChain(r, "快照姿势", GroundStance.Down));

        Assert.Contains(failed, f => f.Contains("姿势不是"));
    }

    [Fact]
    public void TheStanceJudgementReportsASelectionStanceThatDiffersEvenWhenTheSnapshotIsRight()
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        GunnerAimCheck.GroundRun r = Ground(ctx, "450,100,0", step => (0, 1));
        r.Selections[0].Stance = GroundStance.Up;

        List<string> failed = Failed(GunnerAimCheck.CheckChain(r, "选择姿势", GroundStance.Down));

        Assert.Contains(failed, f => f.Contains("姿势不是"));
    }

    // ------------------------------------------------------------------ 地面链:深度判据

    [Fact]
    public void TheDepthJudgementsPassForAnOffsetTargetAndCatchAFlippedSignOrAMissingDepthSpeed()
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        GunnerAimCheck.GroundRun r = Ground(ctx, "400,125,0");
        Assert.Contains(r.Selections, s => s.Yaw == 4);
        Assert.Equal(25.0, r.Selections[0].FirstDeltaY);
        AssertAllPass(GunnerAimCheck.CheckDepth(r, "深度", ctx.Up, ctx.Down));

        // 符号翻了
        GunnerAimCheck.GroundRun flipped = Ground(ctx, "400,125,0");
        flipped.Selections[0].Yaw = -flipped.Selections[0].Yaw;
        Assert.Contains(Failed(GunnerAimCheck.CheckDepth(flipped, "深度", ctx.Up, ctx.Down)), f => f.Contains("不同号"));

        // 有偏航修正的放行,子弹却没有深度速度(把一个偏航为 0 的子弹的放行快照改成偏航 3)
        GunnerAimCheck.GroundRun noSpeed = Ground(ctx, "400,125,0");
        int index = noSpeed.Spy.Fires.FindIndex(f => f.Release.YawCorrection == 0);
        Assert.True(index >= 0, "前提:有一发偏航为 0");
        var fire = noSpeed.Spy.Fires[index];
        noSpeed.Spy.Fires[index] = (new GroundShotRelease(fire.Release.Step, fire.Release.Stance, fire.Release.Number, fire.Release.Gun, 3, fire.Release.PitchCorrection), fire.Shot, fire.SelectionIndex);
        Assert.Contains(Failed(GunnerAimCheck.CheckDepth(noSpeed, "深度", ctx.Up, ctx.Down)), f => f.Contains("深度速度"));
    }

    [Fact]
    public void TheDepthSpeedJudgementIsSkippedForATemplateWithoutSpeed()
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        GunnerAimCheck.GroundRun r = Ground(ctx, "400,125,0");
        int index = r.Spy.Fires.FindIndex(f => f.Release.YawCorrection == 0);
        var fire = r.Spy.Fires[index];
        r.Spy.Fires[index] = (new GroundShotRelease(fire.Release.Step, fire.Release.Stance, fire.Release.Number, fire.Release.Gun, 3, fire.Release.PitchCorrection), fire.Shot, fire.SelectionIndex);
        HeroProjectileTemplate still = Template(_worlds.World(2), ctx.Data, GunShots.StationaryPtl);
        Assert.Equal(0.0, still.Speed);

        List<string> failed = Failed(GunnerAimCheck.CheckDepth(r, "无速度", still, still));

        Assert.DoesNotContain(failed, f => f.Contains("深度速度"));
    }

    [Theory]
    [InlineData(4, -25.0, true)]                          // 偏航为正、深度差为负:报
    [InlineData(-4, 25.0, true)]                          // 偏航为负、深度差为正:报(两个方向都要报,各自独立)
    [InlineData(4, 25.0, false)]
    [InlineData(-4, -25.0, false)]
    [InlineData(3, 0.0, true)]                            // 有偏航、深度差为 0:符号 1 ≠ 0,报
    [InlineData(0, 25.0, false)]                          // 没有偏航(不在锥里)的选择不判
    [InlineData(0, -25.0, false)]
    [InlineData(0, 0.0, false)]
    [InlineData(4, double.NaN, false)]                    // 没有怪物就没有深度差:不判(也不能因为 NaN 抛异常)
    public void TheDepthSignJudgementReportsEachDirectionOfADisagreementAndNothingElse(int yaw, double deltaY, bool reported)
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        GunnerAimCheck.GroundRun r = Ground(ctx, "400,125,0");
        Assert.NotEmpty(r.Selections);
        foreach (GunnerAimCheck.Selection s in r.Selections)
        {
            s.Yaw = yaw;
            s.FirstDeltaY = deltaY;
        }

        List<(bool Ok, string What)> checks = GunnerAimCheck.CheckDepth(r, "符号", ctx.Up, ctx.Down);

        Assert.Equal(!reported, checks[0].Ok);
        Assert.Contains("偏航符号", checks[0].What);
        Assert.True(checks[1].Ok);                        // 速度那一项与这里无关,不受影响
    }

    [Theory]
    [InlineData(true)]                                    // 每发都是下射:下射配方没有速度(上射的有)——不要求;反过来下射配方有速度——要求
    [InlineData(false)]                                   // 每发都是上射:同理
    public void TheDepthSpeedJudgementReadsTheTemplateOfTheStanceThatWasFired(bool downStance)
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        GunnerAimCheck.Keys keys = downStance ? step => (0, step > 0 ? 1 : 0) : step => (step > 0 ? 1 : 0, 0);
        GunnerAimCheck.GroundRun r = Ground(ctx, "450,100,0", keys);
        Assert.All(r.Spy.Fires, f => Assert.Equal(downStance ? GroundStance.Down : GroundStance.Up, f.Release.Stance));       // 前提:全是这个姿势
        int index = r.Spy.Fires.FindIndex(f => f.Shot.DepthSpeed == 0.0);
        Assert.True(index >= 0, "前提:有一颗没有深度速度的子弹");
        var fire = r.Spy.Fires[index];
        r.Spy.Fires[index] = (new GroundShotRelease(fire.Release.Step, fire.Release.Stance, fire.Release.Number, fire.Release.Gun, 3, fire.Release.PitchCorrection), fire.Shot, fire.SelectionIndex);
        HeroProjectileTemplate still = Template(_worlds.World(2), ctx.Data, GunShots.StationaryPtl);
        Assert.Equal(0.0, still.Speed);
        Assert.True(ctx.Up.Speed > 0.0 && ctx.Down.Speed > 0.0);

        // 开出去的姿势的配方没有速度:不要求深度速度;另一个姿势的配方有速度也不相干
        List<string> skipped = Failed(GunnerAimCheck.CheckDepth(r, "配方", downStance ? ctx.Up : still, downStance ? still : ctx.Down));
        // 开出去的姿势的配方有速度:要求,没有就报;另一个姿势的配方没有速度也不相干
        List<string> required = Failed(GunnerAimCheck.CheckDepth(r, "配方", downStance ? still : ctx.Up, downStance ? ctx.Down : still));

        Assert.DoesNotContain(skipped, f => f.Contains("深度速度"));
        Assert.Contains(required, f => f.Contains("深度速度"));
    }

    [Fact]
    public void TheDepthSpeedJudgementReportsABulletWhoseDepthSpeedHasTheOppositeSignOfItsYaw()
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        GunnerAimCheck.GroundRun r = Ground(ctx, "400,125,0");
        AssertAllPass(GunnerAimCheck.CheckDepth(r, "好的", ctx.Up, ctx.Down));
        int index = r.Spy.Fires.FindIndex(f => f.Release.YawCorrection != 0 && f.Shot.DepthSpeed != 0.0);
        Assert.True(index >= 0, "前提:有一发偏航修正不为零的子弹");
        var fire = r.Spy.Fires[index];

        // 俯仰修正加 180 度:cos 翻成负,深度速度的符号随之翻过来,而水平角(偏航)没变
        HeroProjectile flipped = Rebullet(fire.Shot, pitch: fire.Shot.PitchCorrectionDegrees + 180.0);
        Assert.NotEqual(0.0, flipped.DepthSpeed);
        Assert.Equal(-Math.Sign(fire.Shot.DepthSpeed), Math.Sign(flipped.DepthSpeed));
        Assert.Equal(Math.Sign(fire.Shot.YawDegrees), Math.Sign(flipped.YawDegrees));
        r.Spy.Fires[index] = (fire.Release, flipped, fire.SelectionIndex);

        Assert.Contains(Failed(GunnerAimCheck.CheckDepth(r, "反号", ctx.Up, ctx.Down)), f => f.Contains("深度速度"));
    }

    // ------------------------------------------------------------------ 跳射

    [Theory]
    [InlineData(2, 0, "390,105,130")]
    [InlineData(2, 1, "400,105,120")]
    [InlineData(5, 0, "450,102,90")]
    [InlineData(2, 3, "400,105,60")]
    public void AJumpRunAgainstAReachableTargetPassesEveryJudgementAndAsksTheRightNumberOfTimes(int job, int gun, string monsters)
    {
        GunnerAimCheck.Ctx ctx = CtxOf(job, gun);

        GunnerAimCheck.AirRun r = Air(ctx, monsters);

        AssertAllPass(GunnerAimCheck.CheckAir(r, "跳射", false));
        Assert.True(r.Airborne);
        Assert.True(r.Spy.Fires.Count > 0);
        Assert.Equal(r.Spy.Fires.Count * 2, r.Spy.Queries.Count);
        Assert.Contains(r.Spy.Queries, q => q.IsPitch && q.ExpectFound);
        (int judged, int bad) = GunnerAimCheck.PitchRule(r, ctx.Jump.PitchDegrees);
        Assert.True(judged > 0);
        Assert.Equal(0, bad);
    }

    [Fact]
    public void AnEmptyRoomJumpRunAsksButEveryAnswerIsZero()
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);

        GunnerAimCheck.AirRun r = Air(ctx, "");

        AssertAllPass(GunnerAimCheck.CheckAir(r, "空房间", true));
        Assert.True(r.Spy.Fires.Count > 0);
        Assert.All(r.Spy.Queries, q => Assert.Equal(0.0, q.Value));
        Assert.All(r.Spy.Fires, f => Assert.Equal((0.0, 0.0), (f.Shot.PitchCorrectionDegrees, f.Shot.YawCorrectionDegrees)));
    }

    [Fact]
    public void AWrongJumpBasePitchMakesTheJumpAnswerDifferFromTheRecompute()
    {
        GunnerAimCheck.Ctx good = CtxOf(2, 1);
        GunnerAimCheck.Ctx wrong = CtxOf(2, 1);
        wrong.Jump = good.Up;                                                 // 地面上射的配方俯仰与跳射的不同

        GunnerAimCheck.AirRun r = Air(wrong, "400,105,120");

        Assert.NotEqual(wrong.Jump.PitchDegrees, good.Jump.PitchDegrees);
        Assert.Contains(Failed(GunnerAimCheck.CheckAir(r, "换错基准俯仰", false)), f => f.Contains("重算"));
    }

    private static List<(string Name, Action<GunnerAimCheck.AirRun> Spoil, string Fragment)> AirSpoils()
    {
        return new List<(string, Action<GunnerAimCheck.AirRun>, string)>
        {
            ("没有离地", r => r.Airborne = false, "没有离地"),
            ("开枪数多一发", r => r.Fired++, "对不上"),
            ("回调少一次", r => r.Spy.Fires.RemoveAt(0), "对不上"),
            ("子弹出生点偏了", r => r.Spy.Fires[0].SpawnX += 1, "出生点"),
            ("子弹出生点(深度)偏了", r => r.Spy.Fires[0].SpawnY += 1, "出生点"),
            ("子弹出生点(高度)偏了", r => r.Spy.Fires[0].SpawnZ += 1, "出生点"),
            ("少问一次修正", r => r.Spy.Queries.RemoveAt(0), "恰好问一次"),
            ("多问一次修正", r => r.Spy.Queries.Add(r.Spy.Queries[0]), "恰好问一次"),
            ("答案与重算不一致", r => r.Spy.Queries[0].Value += 1, "重算的答案不一致"),
            ("没找到目标却给了修正", r => { r.Spy.Queries[0].ExpectFound = false; r.Spy.Queries[0].ExpectValue = 0; }, "重算的答案不一致"),
            ("修正超出夹取范围", r => r.Spy.Queries[0].Value = 5, "超出"),
            ("子弹带的俯仰不是它那次放行问出来的值", r => r.Spy.Queries.First(q => q.Number == r.Spy.Fires[0].Release.Number && q.IsPitch).Value += 0.5, "子弹带的修正"),
            ("子弹带的偏航不是它那次放行问出来的值", r => r.Spy.Queries.First(q => q.Number == r.Spy.Fires[0].Release.Number && !q.IsPitch).Value += 0.5, "子弹带的修正"),
        };
    }

    [Fact]
    public void EachJumpJudgementTurnsIntoAFailureWhenItsOwnObservationIsSpoiled()
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        Assert.Empty(Failed(GunnerAimCheck.CheckAir(Air(ctx, "390,105,130"), "好的", false)));          // 前提:没弄坏时全过

        foreach ((string name, Action<GunnerAimCheck.AirRun> spoil, string fragment) in AirSpoils())
        {
            GunnerAimCheck.AirRun r = Air(ctx, "390,105,130");
            spoil(r);

            List<string> failed = Failed(GunnerAimCheck.CheckAir(r, "弄坏", false));

            bool caught = failed.Any(f => f.Contains(fragment));
            Assert.True(caught, name + " 没有变成含「" + fragment + "」的失败项;失败项:" + string.Join(" | ", failed));
        }
    }

    [Fact]
    public void TheEmptyRoomJudgementReportsAnyFoundTargetOrNonZeroAnswer()
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);

        GunnerAimCheck.AirRun foundOne = Air(ctx, "");
        foundOne.Spy.Queries[0].ExpectFound = true;
        GunnerAimCheck.AirRun nonZero = Air(ctx, "");
        nonZero.Spy.Queries[0].Value = 1;

        Assert.Contains(Failed(GunnerAimCheck.CheckAir(foundOne, "空房间", true)), f => f.Contains("空房间里有"));
        Assert.Contains(Failed(GunnerAimCheck.CheckAir(nonZero, "空房间", true)), f => f.Contains("空房间里有"));
    }

    // ------------------------------------------------------------------ 跳射:提前返回、下限与单项

    [Fact]
    public void AJumpRunThatNeverLeftTheGroundReportsExactlyOneFailureBecauseTheJudgementStopsEarly()
    {
        // 没起跳:提前返回,只出"没有离地"一条;不提前返回的话,"一枪没开""没有恰好问一次"也跟着报,会多出杂音
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        GunnerAimCheck.AirRun r = Air(ctx, "390,105,130");
        r.Airborne = false;
        r.Fired = 0;
        r.Spy.Fires.Clear();
        r.Spy.Queries.Clear();

        List<string> failed = Failed(GunnerAimCheck.CheckAir(r, "没起跳", false));

        Assert.Single(failed);
        Assert.Contains("没有离地", failed[0]);
    }

    [Fact]
    public void AJumpRunWithNoShotAtAllIsReportedAsNoShotAndNeverPassesTheAskedOnceJudgementVacuously()
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        GunnerAimCheck.AirRun r = Air(ctx, "390,105,130");
        Assert.True(r.Airborne);
        r.Fired = 0;
        r.Spy.Fires.Clear();                                // 开枪数 0 = 回调数 0,也不能算过
        r.Spy.Queries.Clear();

        List<string> failed = Failed(GunnerAimCheck.CheckAir(r, "无枪", false));                  // 名字里不带要找的片段,免得每条失败项都含它

        Assert.Contains(failed, f => f.Contains("对不上,或一枪没开"));
        Assert.Contains(failed, f => f.Contains("恰好问一次"));  // 没有放行,"每次放行恰好问一次"也不能空过
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheAskedOnceJudgementReportsARepeatedOrMissingQuestionOnEachOfTheTwoAimPorts(bool pitch)
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        GunnerAimCheck.AirRun repeated = Air(ctx, "390,105,130");
        repeated.Spy.Queries.Add(repeated.Spy.Queries.First(q => q.IsPitch == pitch));              // 这个口多问一次
        GunnerAimCheck.AirRun missing = Air(ctx, "390,105,130");
        missing.Spy.Queries.Remove(missing.Spy.Queries.First(q => q.IsPitch == pitch));            // 这个口少问一次

        Assert.Contains(Failed(GunnerAimCheck.CheckAir(repeated, "多问", false)), f => f.Contains("恰好问一次"));
        Assert.Contains(Failed(GunnerAimCheck.CheckAir(missing, "少问", false)), f => f.Contains("恰好问一次"));
    }

    [Fact]
    public void AnAnswerTheRecomputeSaysIsNotFoundMustBeZeroEvenIfTheExpectedNumberIsNotZero()
    {
        // 重算说"没找到"时,答案必须是 0;期望值字段若还留着(与答案相同),也得报——"没找到"与"期望值"是两条独立的要求
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        GunnerAimCheck.AirRun r = Air(ctx, "390,105,130");
        Assert.Contains(r.Spy.Queries, q => q.Value != 0.0);                                         // 前提:有一个不为零的答案
        GunnerAimCheck.AirQuery query = r.Spy.Queries.First(q => q.Value != 0.0);
        Assert.Equal(query.ExpectValue, query.Value);
        query.ExpectFound = false;

        Assert.Contains(Failed(GunnerAimCheck.CheckAir(r, "没找到", false)), f => f.Contains("重算的答案不一致"));
    }

    [Fact]
    public void AJumpBulletMarkedAsAGroundBulletIsReportedOnItsOwn()
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        GunnerAimCheck.AirRun r = Air(ctx, "390,105,130");
        GunnerAimCheck.AirFire fire = r.Spy.Fires[0];
        Assert.False(fire.Shot.Ground);
        fire.Shot = Rebullet(fire.Shot, ground: true);                                              // 只改地面标记,两个修正原样

        List<string> failed = Failed(GunnerAimCheck.CheckAir(r, "地面标记", false));

        Assert.Single(failed);
        Assert.Contains("子弹带的修正", failed[0]);
    }

    // ------------------------------------------------------------------ 跳射俯仰规则:边界与"找到才判"

    // 仰角恰好在整数边界之下约 5e-11 度:向零取整得 39,四舍五入得 40;规则两侧都接受(边界容差 1e-9 度)
    private const int BoundaryDz = 276193;
    private const int BoundaryDistance = 329154;

    private static GunnerAimCheck.AirQuery PitchQuery(double value, bool found, int dz, int distance)
    {
        return new GunnerAimCheck.AirQuery { Number = 1, IsPitch = true, Value = value, ExpectFound = found, ExpectDz = dz, ExpectDistance = distance };
    }

    private (int Judged, int Bad) Rule(int basePitch, params GunnerAimCheck.AirQuery[] queries)
    {
        GunnerAimCheck.AirRun shell = Air(CtxOf(2, 0), "");                                         // 只借一个现成的 Spy,换上自己编的询问
        shell.Spy.Queries.Clear();
        shell.Spy.Queries.AddRange(queries);
        return GunnerAimCheck.PitchRule(shell, basePitch);
    }

    [Fact]
    public void TheBoundaryElevationReallySitsBetweenItsTwoRoundings()
    {
        double elevation = Math.Atan2(BoundaryDz, BoundaryDistance) * 180.0 / Math.PI;

        Assert.Equal(39.0, Math.Truncate(elevation));
        Assert.Equal(40.0, Math.Round(elevation));
        Assert.InRange(Math.Abs(elevation - 40.0), 1e-14, 1e-9);
    }

    [Theory]
    [InlineData(37, 2, 0)]                                // 向零取整一侧:39 − 37
    [InlineData(37, 3, 0)]                                // 四舍五入一侧:40 − 37
    [InlineData(37, 1, 1)]
    [InlineData(37, 4, 1)]
    [InlineData(34, 4, 0)]                                // 两侧都夹到 +4
    [InlineData(34, 5, 1)]
    [InlineData(34, 6, 1)]                                // 另一侧没夹取的 6 不算数(夹取之后只能是 4)
    public void ThePitchRuleAcceptsBothRoundingsOfAnElevationOnAnIntegerBoundaryAndClampsBoth(int basePitch, int value, int expectedBad)
    {
        (int judged, int bad) = Rule(basePitch, PitchQuery(value, true, BoundaryDz, BoundaryDistance));

        Assert.Equal((1, expectedBad), (judged, bad));
    }

    [Fact]
    public void ThePitchRuleOnlyJudgesQueriesWhereATargetWasFound()
    {
        // 没找到的询问(即使带着正的距离量)不判:判了的话 0 与"夹(26 − 0, ±4)= 4"对不上
        (int judged, int bad) = Rule(0, PitchQuery(0.0, false, 50, 100));

        Assert.Equal((0, 0), (judged, bad));
    }

    [Fact]
    public void ABulletThatHasAlreadyFlownIsNotJudgedAgainstTheReleasePointButAFreshOneIs()
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        GunnerAimCheck.AirRun r = Air(ctx, "390,105,130");
        int index = r.Spy.Fires.FindIndex(f => f.AgeMs == 0.0);
        Assert.True(index >= 0, "前提:至少有一发在开火回调那一刻还没飞过");
        r.Spy.Fires[index].SpawnX += 5;

        Assert.Contains(Failed(GunnerAimCheck.CheckAir(r, "新的", false)), f => f.Contains("出生点"));
        r.Spy.Fires[index].AgeMs = 10;                                       // 飞过了:位置当然不再是出生点

        Assert.DoesNotContain(Failed(GunnerAimCheck.CheckAir(r, "飞过的", false)), f => f.Contains("出生点"));
    }

    [Fact]
    public void ThePitchRuleHoldsForTheRealAnswersAndFlagsAnAnswerThatBreaksTheRule()
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        GunnerAimCheck.AirRun r = Air(ctx, "390,105,130");
        (int judged, int bad) = GunnerAimCheck.PitchRule(r, ctx.Jump.PitchDegrees);
        Assert.True(judged > 0);
        Assert.Equal(0, bad);

        // 基准俯仰报错很多度(夹取吃掉小偏差,所以偏 40):规则按它重算,与会话的真实答案对不上
        int badShifted = GunnerAimCheck.PitchRule(r, ctx.Jump.PitchDegrees + 40).Bad + GunnerAimCheck.PitchRule(r, ctx.Jump.PitchDegrees - 40).Bad;
        Assert.True(badShifted > 0, "基准俯仰报错 40 度却一个都没报");

        // 答案本身偏了 1
        foreach (GunnerAimCheck.AirQuery q in r.Spy.Queries.Where(q => q.IsPitch && q.ExpectFound))
        {
            q.Value += 1;
        }
        (int _, int badValue) = GunnerAimCheck.PitchRule(r, ctx.Jump.PitchDegrees);
        Assert.True(badValue > 0, "答案偏了 1 度却一个都没报");

        // 距离量为 0 的不判(规则里除以它)
        foreach (GunnerAimCheck.AirQuery q in r.Spy.Queries)
        {
            q.ExpectDistance = 0;
        }
        Assert.Equal((0, 0), GunnerAimCheck.PitchRule(r, ctx.Jump.PitchDegrees));
    }

    [Fact]
    public void ThePitchRuleTruncatesTowardZeroAndAcceptsBothNeighboursOnlyAtAnExactIntegerElevation()
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        GunnerAimCheck.AirRun r = Air(ctx, "390,105,130");
        GunnerAimCheck.AirQuery q = r.Spy.Queries.First(x => x.IsPitch && x.ExpectFound);
        foreach (GunnerAimCheck.AirQuery other in r.Spy.Queries.Where(x => x != q))
        {
            other.ExpectFound = false;
        }

        // 非整数边界:atan2(7, 100) 约 4.004 度,截断 4;基准 3 → 答案 1(2 与 0 都不合规)
        q.ExpectDz = 7;
        q.ExpectDistance = 100;
        q.Value = 1;
        Assert.Equal((1, 0), GunnerAimCheck.PitchRule(r, 3));
        q.Value = 2;
        Assert.Equal((1, 1), GunnerAimCheck.PitchRule(r, 3));
        q.Value = 0;
        Assert.Equal((1, 1), GunnerAimCheck.PitchRule(r, 3));

        // 向零截断而不是向下取整:atan2(−7, 100) 约 −4.004 度,截断 −4;基准 −2 → 答案 −2(向下取整会是 −3)
        q.ExpectDz = -7;
        q.Value = -2;
        Assert.Equal((1, 0), GunnerAimCheck.PitchRule(r, -2));
        q.Value = -3;
        Assert.Equal((1, 1), GunnerAimCheck.PitchRule(r, -2));

        // 离整数边界很近但不在边界上:atan2(14, 201) 约 3.98 度,只收截断的一侧(3 − 基准),四舍五入的一侧(4 − 基准)不收
        q.ExpectDz = 14;
        q.ExpectDistance = 201;
        q.Value = 0;
        Assert.Equal((1, 0), GunnerAimCheck.PitchRule(r, 3));
        q.Value = 1;
        Assert.Equal((1, 1), GunnerAimCheck.PitchRule(r, 3));

        // 恰好整数边界:atan2(100, 100) 是 45 度(浮点上与原版的乘法顺序可能差最低位):基准 42 → 答案 3 合规;1 与 4 不合规
        q.ExpectDz = 100;
        q.ExpectDistance = 100;
        q.Value = 3;
        Assert.Equal((1, 0), GunnerAimCheck.PitchRule(r, 42));
        q.Value = 4;
        Assert.Equal((1, 1), GunnerAimCheck.PitchRule(r, 42));
        q.Value = 1;
        Assert.Equal((1, 1), GunnerAimCheck.PitchRule(r, 42));

        // 夹取:仰角 45 度、基准 0 → 夹成 4;距离量为 0 的不判(规则里除以它)
        q.Value = GunnerAutoAim.PitchClamp;
        Assert.Equal((1, 0), GunnerAimCheck.PitchRule(r, 0));
        q.ExpectDistance = 0;
        Assert.Equal((0, 0), GunnerAimCheck.PitchRule(r, 0));
    }

    // ------------------------------------------------------------------ 映射健康

    [Fact]
    public void TheMappingSweepOnTheSyntheticWorldCountsTheThreeMonsterKinds()
    {
        GunnerLookWorld w = _worlds.World(2);

        GunnerAimCheck.MappingReport r = GunnerAimCheck.SweepMapping(w.Assets, DataOf(w.Assets));

        Assert.Equal((3, 3), (r.Listed, r.Constructible));
        Assert.Equal((0, 0, 0, 0, 0), (r.Threw, r.BadSize, r.NegativeHeight, r.Misplaced, r.NotLiveHostile));
        Assert.Equal(1, r.HeightDegraded);                                    // 第三种怪物没有受击框
        Assert.Equal(0, r.ZeroSize);
    }

    [Fact]
    public void TheMappingJudgementPassesTheRealMappingAndReportsEachKindOfProblem()
    {
        GunnerLookWorld w = _worlds.World(2);
        GameData data = DataOf(w.Assets);
        RoomCombatSession s = _worlds.Build(2, 0, "300,100,0;300,100,0");
        MonsterActor m = s.Monsters[0];
        MonsterDef def = data.GetMonster(m.Code);
        GunnerAimTarget t = RoomCombatSession.ToAimTarget(m, def, GunnerAimCheck.HeroTeam);
        Assert.Empty(GunnerAimCheck.MappingProblems(t, def));
        Assert.Equal((def.Width.Min / 2, def.Width.Max / 2), (t.HalfWidth, t.HalfDepth));
        Assert.NotEqual(t.HalfWidth, t.HalfDepth);                            // 前提:两个数不同,读反了才分得出

        GunnerAimTarget With(int? x = null, int? y = null, int? z = null, int? height = null, int? halfWidth = null, int? halfDepth = null, bool? hostile = null, bool? dead = null)
        {
            return new GunnerAimTarget(t.Id, x ?? t.X, y ?? t.Y, z ?? t.Z, height ?? t.Height, halfWidth ?? t.HalfWidth, halfDepth ?? t.HalfDepth, hostile ?? t.Hostile, dead ?? t.Dead);
        }

        Assert.Equal(new[] { "size" }, GunnerAimCheck.MappingProblems(With(halfWidth: t.HalfWidth + 1), def));
        Assert.Equal(new[] { "size" }, GunnerAimCheck.MappingProblems(With(halfDepth: t.HalfDepth + 1), def));
        Assert.Equal(new[] { "size" }, GunnerAimCheck.MappingProblems(With(halfWidth: t.HalfWidth - 1), def));      // 偏小也是问题
        Assert.Equal(new[] { "size" }, GunnerAimCheck.MappingProblems(With(halfDepth: t.HalfDepth - 1), def));
        Assert.Equal(new[] { "size" }, GunnerAimCheck.MappingProblems(With(halfWidth: t.HalfDepth, halfDepth: t.HalfWidth), def));      // 读反
        Assert.Equal(new[] { "size" }, GunnerAimCheck.MappingProblems(With(halfWidth: -t.HalfWidth), def));
        Assert.Equal(new[] { "size" }, GunnerAimCheck.MappingProblems(With(halfDepth: -t.HalfDepth), def));
        Assert.Equal(new[] { "height" }, GunnerAimCheck.MappingProblems(With(height: -1), def));
        Assert.Empty(GunnerAimCheck.MappingProblems(With(height: 0), def));                // 高度退化成 0 不算问题(只计数)
        Assert.Equal(new[] { "place" }, GunnerAimCheck.MappingProblems(With(x: t.X + 1), def));
        Assert.Equal(new[] { "place" }, GunnerAimCheck.MappingProblems(With(y: t.Y + 1), def));
        Assert.Equal(new[] { "place" }, GunnerAimCheck.MappingProblems(With(z: t.Z + 1), def));
        Assert.Equal(new[] { "state" }, GunnerAimCheck.MappingProblems(With(hostile: false), def));
        Assert.Equal(new[] { "state" }, GunnerAimCheck.MappingProblems(With(dead: true), def));
        Assert.Equal(new[] { "size", "height", "place", "state" }, GunnerAimCheck.MappingProblems(With(halfWidth: -1, height: -1, x: 0, hostile: false), def));
    }

    private static ScriptValue I(int value) => new ScriptValue(ScriptValueKind.Int, value, null);

    [Fact]
    public void ADefinitionWhoseWidthIsZeroOrOneGivesAZeroHalfSizeWhichTheMappingJudgementAccepts()
    {
        RoomCombatSession s = _worlds.Build(2, 0, "300,100,0");
        MonsterDef narrow = new MonsterDef(9, "monster/test/width.mob", new[] { new ScriptLine("[width]", new[] { I(1), I(0) }) });

        GunnerAimTarget t = RoomCombatSession.ToAimTarget(s.Monsters[0], narrow, GunnerAimCheck.HeroTeam);

        Assert.Equal((0, 0), (t.HalfWidth, t.HalfDepth));
        Assert.Empty(GunnerAimCheck.MappingProblems(t, narrow));                // 不为负且就是定义的一半:不算问题(个数只打印)
    }

    [Fact]
    public void ADefinitionWithANegativeWidthGivesANegativeHalfSizeWhichTheMappingJudgementReportsEvenThoughItEqualsTheDefinition()
    {
        RoomCombatSession s = _worlds.Build(2, 0, "300,100,0");
        MonsterDef negWidth = new MonsterDef(9, "monster/test/width.mob", new[] { new ScriptLine("[width]", new[] { I(-4), I(6) }) });
        MonsterDef negDepth = new MonsterDef(9, "monster/test/width.mob", new[] { new ScriptLine("[width]", new[] { I(4), I(-6) }) });

        GunnerAimTarget a = RoomCombatSession.ToAimTarget(s.Monsters[0], negWidth, GunnerAimCheck.HeroTeam);
        GunnerAimTarget b = RoomCombatSession.ToAimTarget(s.Monsters[0], negDepth, GunnerAimCheck.HeroTeam);

        Assert.Equal((-2, 3), (a.HalfWidth, a.HalfDepth));                    // 映射不夹取:负数照样除以二
        Assert.Equal((2, -3), (b.HalfWidth, b.HalfDepth));
        Assert.Equal(new[] { "size" }, GunnerAimCheck.MappingProblems(a, negWidth));      // 与定义的一半相等,但为负:仍是问题
        Assert.Equal(new[] { "size" }, GunnerAimCheck.MappingProblems(b, negDepth));
    }

    // ------------------------------------------------------------------ 目标表

    [Fact]
    public void TheCheckTableFollowsTheSessionMonsterListInOrderWithTheHeroTeamAsTheFriendlyOne()
    {
        GunnerLookWorld w = _worlds.World(2);
        GameData data = DataOf(w.Assets);
        RoomCombatSession s = _worlds.Build(2, 0, "310,100,0;420,110,0;530,120,60");

        List<GunnerAimTarget> table = GunnerAimCheck.BuildTable(s, data);

        Assert.Equal(new[] { 0, 1, 2 }, table.Select(t => t.Id));
        Assert.Equal(new[] { (310, 100, 0), (420, 110, 0), (530, 120, 60) }, table.Select(t => (t.X, t.Y, t.Z)));
        Assert.All(table, t => Assert.True(t.Hostile && !t.Dead));
        s.Monsters[1].ActSelf.SetActTeam(GunnerAimCheck.HeroTeam);
        Assert.Equal(new[] { true, false, true }, GunnerAimCheck.BuildTable(s, data).Select(t => t.Hostile));
    }

    // ------------------------------------------------------------------ 取整:核对自己的重算与会话同一个取整

    /// <summary>几只悬在不同高度、深度与距离上的怪物(与 <see cref="GunnerAimQueryPointTests"/> 同一份:都在 x ≥ 430,摆的位置对查询点敏感)。</summary>
    private const string FloorRoom = "430,100,50;450,106,80;470,94,20;500,100,60;520,112,40;560,100,90;480,75,45;540,135,70";

    private const int MinSensitiveFloor = 3;

    /// <summary>
    /// 核对的重算(间谍)与会话用同一个取整(向下):主角站在小数位 .75 的位置上(四舍五入与向上取整都得 k + 1),
    /// 只挑"纯函数在整数点 k 与 k + 1 上答案不同"的 k;重算若换了取整方式,就会与会话的答案对不上,<see cref="GunnerAimCheck.Selection.Matches"/> 变假。
    /// 负坐标上也要有敏感位置(向下取整 ≠ 向零截断)。
    /// </summary>
    [Theory]
    [InlineData(2, 0, 0)]
    [InlineData(2, 0, 1)]
    [InlineData(5, 2, 0)]
    public void TheGroundRecomputeFloorsTheHeroPositionLikeTheSession(int job, int gun, int axis)
    {
        GunnerAimCheck.Ctx ctx = CtxOf(job, gun);
        RoomCombatSession s = _worlds.Build(job, gun, FloorRoom);
        s.SkillsHeld = SkillKeys.Attack;
        s.Update(10, 0, 0, true, false);                          // 地面链起手:上/下射基准俯仰就绪
        s.Update(10, 0, 0, false, false);
        Assert.NotNull(s.GroundUpBasePitch);
        Assert.NotNull(s.GroundDownBasePitch);
        s.SkillsHeld = SkillKeys.None;
        var spy = new GunnerAimCheck.GroundSpy(s, ctx);
        TownHero hero = s.Hero;
        List<GunnerAimTarget> table = GunnerAimCheck.BuildTable(s, ctx.Data);
        (int lo, int hi) = axis == 0 ? (-120, 430) : (50, 160);

        (GunnerAimPose, int, int) Ref(int x, int y)
        {
            GunnerAimPick p = GunnerAutoAim.Pick(table, x, y, 0, false, ctx.Female, 0, 0, false, ctx.Up.PitchDegrees, ctx.Down.PitchDegrees);
            return (p.Pose, p.Yaw, p.Pitch);
        }

        var sensitive = new List<int>();
        for (int k = lo; k < hi; k++)
        {
            if (axis == 0 ? !Ref(k, 100).Equals(Ref(k + 1, 100)) : !Ref(300, k).Equals(Ref(300, k + 1)))
            {
                sensitive.Add(k);
            }
        }
        Assert.True(sensitive.Count >= MinSensitiveFloor, "取整方式敏感的位置只有 " + sensitive.Count + " 个");
        if (axis == 0)
        {
            Assert.Contains(sensitive, k => k < 0);
        }

        foreach (int k in sensitive)
        {
            hero.Place(axis == 0 ? k + 0.75 : 300, axis == 0 ? 100 : k + 0.75, false, HeroMotion.Rest, 0);
            spy.ChooseStance(hero, 0, 0, false);

            GunnerAimCheck.Selection sel = spy.Selections[^1];
            Assert.True(sel.Matches, "k = " + k + ":重算与会话的答案对不上");
            (GunnerAimPose pose, int yaw, int pitch) = axis == 0 ? Ref(k, 100) : Ref(300, k);
            Assert.Equal((pose == GunnerAimPose.Down ? GroundStance.Down : GroundStance.Up, yaw, pitch), (sel.ExpectStance, sel.ExpectYaw, sel.ExpectPitch));    // 重算本身就是向下取整的那个答案
        }
    }

    /// <summary>主角在空中(Z 带小数):间谍对 Z 的取整与会话一致。地面链里 Z 恒为 0,只有这样直接问才看得出来。</summary>
    [Fact]
    public void TheGroundRecomputeFloorsTheAirborneHeroZLikeTheSession()
    {
        GunnerAimCheck.Ctx ctx = CtxOf(2, 0);
        RoomCombatSession s = _worlds.Build(2, 0, FloorRoom);
        s.SkillsHeld = SkillKeys.Attack;
        s.Update(10, 0, 0, true, false);                          // 地面链起手:上/下射基准俯仰就绪
        s.Update(10, 0, 0, false, false);
        TownHero hero = s.Hero;
        hero.Place(300, 100, false, HeroMotion.Rest, 0);          // 把链中止
        s.SkillsHeld = SkillKeys.None;
        var spy = new GunnerAimCheck.GroundSpy(s, ctx);
        s.Update(10, 0, 0, false, true);                          // 起跳

        int airborne = 0;
        int sensitive = 0;
        for (int i = 0; i < 1500; i++)
        {
            s.Update(1, 0, 0, false, false);
            double z = hero.Z;
            if (z <= 0)
            {
                continue;
            }
            airborne++;
            spy.ChooseStance(hero, 0, 0, false);
            GunnerAimCheck.Selection sel = spy.Selections[^1];
            Assert.True(sel.Matches, "Z = " + z + ":重算与会话的答案对不上");

            List<GunnerAimTarget> table = GunnerAimCheck.BuildTable(s, ctx.Data);
            int fz = (int)Math.Floor(z);
            GunnerAimPick a = GunnerAutoAim.Pick(table, 300, 100, fz, false, ctx.Female, 0, 0, false, ctx.Up.PitchDegrees, ctx.Down.PitchDegrees);
            GunnerAimPick b = GunnerAutoAim.Pick(table, 300, 100, fz + 1, false, ctx.Female, 0, 0, false, ctx.Up.PitchDegrees, ctx.Down.PitchDegrees);
            if (z - fz >= 0.5 && (a.Pose, a.Yaw, a.Pitch) != (b.Pose, b.Yaw, b.Pitch))
            {
                sensitive++;
            }
        }

        Assert.True(airborne >= 200, "主角在空中的步数只有 " + airborne);
        Assert.True(sensitive >= 3, "四舍五入与向上取整会答错的步数只有 " + sensitive);
    }

    public enum FloorAxis
    {
        X,
        Y,
        Z,
    }

    /// <summary>
    /// 跳射的重算(间谍)用同一个取整(向下):出生点的每个坐标各自放在小数位 .75 上,只挑"纯函数在整数点 k 与 k + 1 上答案不同"的 k;
    /// 重算换了取整方式,<see cref="GunnerAimCheck.AirQuery.ExpectValue"/> 就与会话的答案对不上;Z 轴上俯仰规则的独立核对也要对得上。
    /// </summary>
    [Theory]
    [InlineData(2, 0, FloorAxis.X)]
    [InlineData(2, 0, FloorAxis.Y)]
    [InlineData(2, 0, FloorAxis.Z)]
    [InlineData(5, 2, FloorAxis.Z)]
    public void TheAirRecomputeFloorsTheMuzzlePositionLikeTheSession(int job, int gun, FloorAxis axis)
    {
        GunnerAimCheck.Ctx ctx = CtxOf(job, gun);
        RoomCombatSession s = _worlds.Build(job, gun, FloorRoom);
        new GunnerAimKit.JumpRig(s).Run(GunnerAimKit.JumpRig.AttackStep + 1);        // 起跳、空中按下攻击键:跳射的方案落下,基准俯仰就绪
        Assert.NotNull(s.JumpBasePitch);
        var spy = new GunnerAimCheck.AirSpy(s, ctx);
        TownHero hero = s.Hero;
        List<GunnerAimTarget> table = GunnerAimCheck.BuildTable(s, ctx.Data);
        int basePitch = ctx.Jump.PitchDegrees;
        int[] fixedXs = { 300, 330, 360 };
        int[] fixedYs = { 94, 100, 106 };
        int[] fixedZs = { 30, 50, 70, 90, 110 };
        (int lo, int hi) = axis switch
        {
            FloorAxis.X => (-120, 430),
            FloorAxis.Y => (50, 160),
            _ => (-60, 160),
        };

        (int, int) Ref(int x, int y, int z)
        {
            GunnerAimFound f = GunnerAutoAim.FindTarget(table, !hero.FacingLeft, x, y, z, basePitch, GunnerAutoAim.NoBest);
            return (f.Pitch, f.Yaw);
        }

        var sensitive = new List<(int X, int Y, int Z)>();
        foreach (int fx in axis == FloorAxis.X ? new[] { 0 } : fixedXs)
        {
            foreach (int fy in axis == FloorAxis.Y ? new[] { 0 } : fixedYs)
            {
                foreach (int fz in axis == FloorAxis.Z ? new[] { 0 } : fixedZs)
                {
                    for (int k = lo; k < hi; k++)
                    {
                        (int ax, int ay, int az) = axis switch { FloorAxis.X => (k, fy, fz), FloorAxis.Y => (fx, k, fz), _ => (fx, fy, k) };
                        (int bx, int by, int bz) = axis switch { FloorAxis.X => (k + 1, fy, fz), FloorAxis.Y => (fx, k + 1, fz), _ => (fx, fy, k + 1) };
                        if (!Ref(ax, ay, az).Equals(Ref(bx, by, bz)))
                        {
                            sensitive.Add((ax, ay, az));
                        }
                    }
                }
            }
        }
        Assert.True(sensitive.Count >= MinSensitiveFloor, "取整方式敏感的位置只有 " + sensitive.Count + " 个");
        if (axis == FloorAxis.X || axis == FloorAxis.Z)
        {
            Assert.Contains(sensitive, p => (axis == FloorAxis.X ? p.X : p.Z) < 0);
        }

        foreach ((int x, int y, int z) in sensitive)
        {
            double mx = axis == FloorAxis.X ? x + 0.75 : x;
            double my = axis == FloorAxis.Y ? y + 0.75 : y;
            double mz = axis == FloorAxis.Z ? z + 0.75 : z;
            var release = new AirShotRelease(1, 1, gun, mx, my, mz);
            spy.PitchCorrectionDegrees(hero, release);
            spy.YawCorrectionDegrees(hero, release);

            GunnerAimCheck.AirQuery pitch = spy.Queries[^2];
            GunnerAimCheck.AirQuery yaw = spy.Queries[^1];
            (int wantPitch, int wantYaw) = Ref(x, y, z);
            Assert.Equal((wantPitch, wantYaw), (pitch.ExpectValue, yaw.ExpectValue));                          // 重算本身就是向下取整的那个答案
            Assert.Equal(((double)wantPitch, (double)wantYaw), (pitch.Value, yaw.Value));                      // 与会话的答案一致
        }

        // 俯仰规则的独立核对(高度差用的也是向下取整的出生点高度):不符 0 个
        var run = new GunnerAimCheck.AirRun { Spy = spy, Airborne = true };
        (int judged, int bad) = GunnerAimCheck.PitchRule(run, basePitch);
        Assert.True(judged > 0);
        Assert.Equal(0, bad);
    }
}
