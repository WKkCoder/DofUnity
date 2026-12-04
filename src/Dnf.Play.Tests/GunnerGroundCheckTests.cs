using Dnf.Cli.Analysis;
using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check ground</c>(M3a)里与数据来源无关的探测函数:<see cref="GunnerGround.Play"/>(空房间里按住或点一下攻击键,观察 5 步链的步序列、放行与子弹)、
/// <see cref="GunnerGround.CheckHold"/>、<see cref="GunnerGround.CheckTap"/>(把观察与节奏方案对一遍)、<see cref="GunnerGround.Hit"/>(怪物在前方时打一段)与 <see cref="GunnerGround.CheckRates"/>,
/// 拿合成的枪手世界(<see cref="GunShotSpec.WithGroundChain"/>:五把标准枪,数据与手算见 <see cref="GroundShotSessionTests"/>)跑,保证这个命令的判据本身站得住:
/// 该过的过、该报的报(换一份节奏方案、换姿势、换性别、缺动作都会逐项报)。真数据那一面(挑武器、造会话、挑怪物)只能在本机跑,见 M3a 的报告。
/// <para>
/// 手算的时间轴(每 10 毫秒一步,进入一步的时刻估计 = 第一次观察到它的那一步的结束;第 0 步按下):
/// 男 0 号枪(连发长度 5 → 3 发普通发,tA 40、tB 100,挥击 1 200 毫秒、挥击 2 500 毫秒,终结弹的 tEnd 200,换弹动画 220 毫秒):
/// 挥击 1 0 → 连发 200 → 连发 300 → 连发 400 → 挥击 2 500 → 终结弹 1000 → 换弹 1200 → 下一轮挥击 1 1430(换弹在第 141 步结束、回站立,第 142 步起新一轮),放行在 240、340、440、1040;
/// 女 0 号枪(开火延迟 × 0.75 → tA 30、间隔 × 0.75 → 45 即 tB 75,挥击速度 × 1.25 → 挥击 1 160、挥击 2 400,终结弹的 tEnd 175):
/// 0 → 160 → 240 → 310 → 390 → 790 → 960 → 1190,放行在 190、270、340、820。
/// </para>
/// <para>
/// 这个类分两个文件:本文件是"该过的过、该报的报"的主路径;<c>GunnerGroundCheckTests.Sabotage.cs</c> 是变异守卫(逐项弄坏一份好的观察、单拎出来的小判据、探测里要会话出点事才走得到的分支)。
/// </para>
/// </summary>
public partial class GunnerGroundCheckTests
{
    private static readonly HeroStrikeInfo Fallback = new HeroStrikeInfo(-9, 0, false);

    private static GameData DataOf(DnfAssets assets) => new GameData(new PvfScriptSource(assets.Pvf));

    private static RoomCombatSession Gunner(GunnerLookWorld w, int k, params int[] monsterXs)
    {
        return w.CreateSession(w.NewHeroWearing(w.Fx.ShotGuns[k]), false, monsterXs);
    }

    private static HeroProjectileTemplate TemplateAt(GunnerLookWorld w, string ptl)
    {
        HeroProjectileTemplate t = HeroProjectileTemplate.Load(w.Assets, DataOf(w.Assets), ptl, Fallback);
        Assert.NotNull(t);
        return t;
    }

    private static HeroProjectileTemplate TemplateOf(GunnerLookWorld w, int k, GroundStance stance)
    {
        return TemplateAt(w, stance == GroundStance.Down ? GunShots.DownPtl(k) : GunShots.UpPtl(k));
    }

    /// <summary>核对要对照的东西:方案由资料表那一行、性别与这个会话的攻速属性算出(与会话里的门控同一个入口)。</summary>
    private static GunnerGround.Expect ExpectOf(GunnerLookWorld w, RoomCombatSession s, int k, int job, GroundStance stance, bool left)
    {
        GameData data = DataOf(w.Assets);
        GunInfoRow row = data.GunInfo.Rows.First(r => r.SubType == k);
        GroundShotPlan plan = GunnerGroundShot.PlanFor(row, job == JobCombatProfile.FemaleGunnerJob, s.HeroAttackSpeed, data.GunnerRates);
        Assert.NotNull(plan);
        return new GunnerGround.Expect
        {
            Plan = plan, Female = job == JobCombatProfile.FemaleGunnerJob, Stance = stance, FacingLeft = left, Template = TemplateOf(w, k, stance), Gun = k, Job = job,
            SoundA = row.FireSoundA, SoundB = row.FireSoundB,
        };
    }

    private static void AssertAllPass(IEnumerable<(bool Ok, string What)> checks)
    {
        foreach ((bool ok, string what) in checks)
        {
            Assert.True(ok, what);
        }
    }

    private static List<string> Failed(IEnumerable<(bool Ok, string What)> checks) => checks.Where(c => !c.Ok).Select(c => c.What).ToList();

    // ------------------------------------------------------------------ Play + CheckHold:按住攻击键

    [Fact]
    public void HoldingTheKeyOnTheMaleGunObservesTheWholeRoundWithTheHandComputedTimeline()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, 0);
        GunnerGround.Expect e = ExpectOf(w, s, 0, 2, GroundStance.Up, false);

        GunnerGround.ChainReport r = GunnerGround.Play(s, e.Template, true, false, false);

        Assert.True(r.Started);
        Assert.False(r.TimedOut);
        Assert.Equal(new[] { GroundShotStep.Swing1, GroundShotStep.Burst, GroundShotStep.Burst, GroundShotStep.Burst, GroundShotStep.Swing2, GroundShotStep.Finisher, GroundShotStep.Reload, GroundShotStep.Swing1 },
            r.Spans.Select(x => x.Step));
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7, 1 }, r.Spans.Select(x => x.Counter));
        Assert.Equal(new long[] { 0, 200, 300, 400, 500, 1000, 1200, 1430 }, r.Spans.Select(x => x.EntryMs));
        Assert.Equal(new[] { 23, 33, 43, 103 }, r.Releases.Select(x => x.Step));
        Assert.Equal(new[] { GroundShotStep.Burst, GroundShotStep.Burst, GroundShotStep.Burst, GroundShotStep.Finisher }, r.Releases.Select(x => x.Kind));
        Assert.Equal(new[] { 2, 3, 4, 6 }, r.Releases.Select(x => x.Number));                  // 连发 k 的计数器 = k + 1,终结弹 = N + 3
        Assert.All(r.Releases, x => Assert.Equal(1, x.NewBullets));
        Assert.Equal(4, r.Shots);
        Assert.Equal(0, r.StrayBullets);
        Assert.Equal(1000, r.AttackSpeed);
        Assert.False(r.MovedOrTurned);
        Assert.True(r.Consistent);
        Assert.Equal(142, r.Spans[^1].FirstStep);
        Assert.Equal(3, e.Plan.NormalShots);                                        // 连发长度 5:3 发普通发(手算底稿的前提)
        AssertAllPass(GunnerGround.CheckHold(r, e, "男 0"));
    }

    [Fact]
    public void HoldingTheKeyOnTheFemaleGunObservesTheFemaleTimeline()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 5);
        RoomCombatSession s = Gunner(w, 0);
        GunnerGround.Expect e = ExpectOf(w, s, 0, 5, GroundStance.Up, false);

        GunnerGround.ChainReport r = GunnerGround.Play(s, e.Template, true, false, false);

        Assert.Equal(new long[] { 0, 160, 240, 310, 390, 790, 960, 1190 }, r.Spans.Select(x => x.EntryMs));
        Assert.Equal(new[] { 18, 26, 33, 81 }, r.Releases.Select(x => x.Step));
        Assert.True(e.Female);
        AssertAllPass(GunnerGround.CheckHold(r, e, "女 0"));
    }

    [Theory]
    [InlineData(0, 2, false, false)]
    [InlineData(0, 2, true, false)]
    [InlineData(0, 2, false, true)]
    [InlineData(1, 2, false, false)]
    [InlineData(1, 5, true, false)]
    [InlineData(2, 2, false, true)]
    [InlineData(2, 5, false, false)]
    [InlineData(3, 2, true, false)]
    [InlineData(3, 5, false, true)]
    [InlineData(4, 2, false, false)]
    [InlineData(4, 5, true, true)]
    public void EveryGunPassesTheWholeHoldCheckInBothGendersStancesAndFacings(int k, int job, bool down, bool left)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, job);
        RoomCombatSession s = Gunner(w, k);
        GroundStance stance = down ? GroundStance.Down : GroundStance.Up;
        GunnerGround.Expect e = ExpectOf(w, s, k, job, stance, left);

        GunnerGround.ChainReport r = GunnerGround.Play(s, e.Template, true, down, left);
        List<(bool Ok, string What)> checks = GunnerGround.CheckHold(r, e, "枪 " + k);

        Assert.Equal(e.Plan.NormalShots + 1, r.Releases.Count);
        Assert.All(r.Releases, x => Assert.Equal(stance, x.Stance));
        Assert.All(r.Releases, x => Assert.Equal(left, x.HeroFacingLeft));
        Assert.True(checks.Count >= 18);
        AssertAllPass(checks);
    }

    [Fact]
    public void AReplacedPlanIsReportedAtTheStepsItChanges()
    {
        // 换弹基数 500 的方案(实际会话用的是 1000):终结弹的 tEnd 变成 100 + 100000 ÷ 500 = 300(实测 200)、换弹的速度 0.5(换弹该 440 毫秒,实测 220);
        // 前面的挥击、连发、放行都不受影响
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, 0);
        GunnerGround.Expect e = ExpectOf(w, s, 0, 2, GroundStance.Up, false);
        GunnerGround.ChainReport r = GunnerGround.Play(s, e.Template, true, false, false);
        e.Plan = new GroundShotPlan(e.Plan.BurstLength, e.Plan.DelayMs, e.Plan.GapMs, e.Plan.SwingPermille, 500);

        List<string> failed = Failed(GunnerGround.CheckHold(r, e, "枪 0"));

        Assert.Equal(2, failed.Count);
        Assert.Contains(failed, f => f.Contains("终结弹用了 200 毫秒,该是 300"));
        Assert.Contains(failed, f => f.Contains("换弹用了 230 毫秒,该是 440"));
    }

    [Fact]
    public void AReplacedDelayOrGapOrSwingSpeedIsReportedToo()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, 0);
        GunnerGround.Expect e = ExpectOf(w, s, 0, 2, GroundStance.Up, false);
        GunnerGround.ChainReport r = GunnerGround.Play(s, e.Template, true, false, false);

        int burstLength = e.Plan.BurstLength;
        int swingPermille = e.Plan.SwingPermille;
        int reloadPermille = e.Plan.ReloadPermille;

        e.Plan = new GroundShotPlan(burstLength, 90, 60, swingPermille, reloadPermille);               // tA 90(实测 40)
        List<string> delay = Failed(GunnerGround.CheckHold(r, e, "枪 0"));
        e.Plan = new GroundShotPlan(burstLength, 40, 20, swingPermille, reloadPermille);               // tA 40、间隔 20 → tB 60(实测 100)
        List<string> gap = Failed(GunnerGround.CheckHold(r, e, "枪 0"));
        e.Plan = new GroundShotPlan(burstLength, 40, 60, 2000, reloadPermille);                         // 挥击速度 2000:挥击 1 该 100、挥击 2 该 250(实测 200、500)
        List<string> swing = Failed(GunnerGround.CheckHold(r, e, "枪 0"));

        Assert.Contains(delay, f => f.Contains("放行时刻与 tA(90 毫秒)对不上"));
        Assert.Contains(gap, f => f.Contains("有 3 发连发的间隔不是 tB(60 毫秒)"));
        Assert.DoesNotContain(gap, f => f.Contains("放行时刻"));                                         // tA 没变,放行时刻仍对
        Assert.Contains(swing, f => f.Contains("挥击 1 用了 200 毫秒,该是 100"));
        Assert.Contains(swing, f => f.Contains("挥击 2 用了 500 毫秒,该是 250"));
    }

    [Fact]
    public void AWrongNumberOfNormalShotsIsReportedAsABrokenStepSequence()
    {
        // 连发长度 4 的方案该有 2 发普通发,实测 3 发:步序列对不上,后面的时间核对不再做
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, 0);
        GunnerGround.Expect e = ExpectOf(w, s, 0, 2, GroundStance.Up, false);
        GunnerGround.ChainReport r = GunnerGround.Play(s, e.Template, true, false, false);
        e.Plan = new GroundShotPlan(4, e.Plan.DelayMs, e.Plan.GapMs, e.Plan.SwingPermille, e.Plan.ReloadPermille);

        List<string> failed = Failed(GunnerGround.CheckHold(r, e, "枪 0"));

        string only = Assert.Single(failed);
        Assert.Contains("的步序列是 挥击1>连发>连发>连发>挥击2>终结弹>换弹>挥击1", only);
        Assert.Contains("该是 挥击1>连发 × 2>挥击2", only);
    }

    [Fact]
    public void ExpectingTheWrongStanceGenderOrRecipeIsReportedAsTheMuzzleRecipeOrStance()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, 0);
        GunnerGround.Expect up = ExpectOf(w, s, 0, 2, GroundStance.Up, false);
        GunnerGround.ChainReport r = GunnerGround.Play(s, up.Template, true, false, false);

        // 姿势:按上射跑的观察,当成下射来对
        GunnerGround.Expect asDown = ExpectOf(w, s, 0, 2, GroundStance.Down, false);
        List<string> stance = Failed(GunnerGround.CheckHold(r, asDown, "枪 0"));
        Assert.Contains(stance, f => f.Contains("放行姿势不是 下射"));
        Assert.Contains(stance, f => f.Contains("子弹出生点"));
        Assert.Contains(stance, f => f.Contains("子弹配方、枪种、地面标记或朝向不对"));

        // 性别:男性的观察当成女性来对,只有出生点对不上(时间轴用的方案是同一份)
        GunnerGround.Expect asFemale = ExpectOf(w, s, 0, 2, GroundStance.Up, false);
        asFemale.Female = true;
        List<string> gender = Failed(GunnerGround.CheckHold(r, asFemale, "枪 0"));
        Assert.Single(gender);
        Assert.Contains("子弹出生点", gender[0]);

        // 朝向:朝右的观察当成朝左来对
        GunnerGround.Expect asLeft = ExpectOf(w, s, 0, 2, GroundStance.Up, true);
        List<string> facing = Failed(GunnerGround.CheckHold(r, asLeft, "枪 0"));
        Assert.Contains(facing, f => f.Contains("子弹出生点"));
        Assert.Contains(facing, f => f.Contains("朝向不对"));

        // 别的枪的配方:出生点与配方都不对(第 1 把枪的上射速度、.ptl 都不同)
        GunnerGround.Expect otherGun = ExpectOf(w, s, 0, 2, GroundStance.Up, false);
        otherGun.Template = TemplateOf(w, 1, GroundStance.Up);
        List<string> recipe = Failed(GunnerGround.CheckHold(r, otherGun, "枪 0"));
        Assert.Contains(recipe, f => f.Contains("子弹配方、枪种、地面标记或朝向不对"));
        Assert.Contains(recipe, f => f.Contains("子弹出生点"));
        Assert.DoesNotContain(recipe, f => f.Contains("子弹飞行与配方不一致"));      // 飞行一致性是 Play 按它拿到的配方比的,与这里换的期望无关

        // 飞行:Play 拿着别的枪的配方去比这把枪的子弹,位移对不上
        GunnerGround.ChainReport wrongFlight = GunnerGround.Play(Gunner(w, 0), TemplateOf(w, 1, GroundStance.Up), true, false, false);
        Assert.False(wrongFlight.Consistent);
        Assert.True(wrongFlight.FirstMismatchStep > 0);
        Assert.Contains(Failed(GunnerGround.CheckHold(wrongFlight, up, "枪 0")), f => f.Contains("子弹飞行与配方不一致(第 " + wrongFlight.FirstMismatchStep + " 步)"));
    }

    [Fact]
    public void AWrongSoundTagIsReportedOnlyWhenTheRowHasOne()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, 0);
        GunnerGround.Expect e = ExpectOf(w, s, 0, 2, GroundStance.Up, false);
        GunnerGround.ChainReport r = GunnerGround.Play(s, e.Template, true, false, false);

        Assert.All(r.Releases, x => Assert.Contains(x.Kind == GroundShotStep.Finisher ? GunShots.FireSoundB(0) : GunShots.FireSoundA(0), x.Sounds));
        e.SoundB = "gs_fire_wrong";
        Assert.Contains(Failed(GunnerGround.CheckHold(r, e, "枪 0")), f => f.Contains("没有放对枪声"));
        e.SoundA = "gs_fire_wrong";
        e.SoundB = null;
        Assert.Contains(Failed(GunnerGround.CheckHold(r, e, "枪 0")), f => f.Contains("没有放对枪声"));
        e.SoundA = null;
        Assert.DoesNotContain(Failed(GunnerGround.CheckHold(r, e, "枪 0")), f => f.Contains("没有放对枪声"));          // 行里没有标签就不要求
    }

    [Fact]
    public void TheShootingAnimationLeavesTheFirstFrameAtTheReleaseStep()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, 0);
        GunnerGround.Expect e = ExpectOf(w, s, 0, 2, GroundStance.Up, false);

        GunnerGround.ChainReport r = GunnerGround.Play(s, e.Template, true, false, false);

        Assert.All(r.Releases, x => Assert.Equal(0, x.FrameBefore));                // 放行前一步还定在第 0 帧
        Assert.All(r.Releases, x => Assert.Equal(1, x.FrameAt));                    // 放行那一步起是第 1 帧(子弹与枪声同一帧)
        r.Releases[0].FrameAt = 0;
        Assert.Contains(Failed(GunnerGround.CheckHold(r, e, "枪 0")), f => f.Contains("没有离开第 0 帧"));
        r.Releases[0].FrameAt = 1;
        r.Releases[1].FrameBefore = 2;
        Assert.Contains(Failed(GunnerGround.CheckHold(r, e, "枪 0")), f => f.Contains("没有离开第 0 帧"));
    }

    [Fact]
    public void AHeroThatNeverStartsTheChainIsReportedAndStopsAtTheStepCap()
    {
        // 缺换弹动作:主角根本不来问方案,仍是近战普攻——观察里没有链,按住 30 秒也等不到下一轮
        using var w = new GunnerLookWorld(GunShotSpec.WithoutGroundMotion(4), 2);
        RoomCombatSession s = Gunner(w, 0);
        Assert.Equal(new[] { "reload" }, s.Hero.MissingGroundShotMotions());
        HeroProjectileTemplate up = TemplateOf(w, 0, GroundStance.Up);

        GunnerGround.ChainReport r = GunnerGround.Play(s, up, true, false, false);

        Assert.False(r.Started);
        Assert.True(r.TimedOut);
        Assert.Empty(r.Spans);
        Assert.Empty(r.Releases);
        Assert.Equal(3000, r.Steps);
        GunnerGround.Expect e = ExpectOf(w, Gunner(w, 0), 0, 2, GroundStance.Up, false);
        List<(bool Ok, string What)> checks = GunnerGround.CheckHold(r, e, "枪 0");
        (bool ok, string what) = Assert.Single(checks);
        Assert.False(ok);
        Assert.Contains("地面开枪链没有起来", what);
        GunnerGround.ChainReport tap = GunnerGround.Play(Gunner(w, 0), up, false, false, false);
        (bool tapOk, string tapWhat) = Assert.Single(GunnerGround.CheckTap(tap, e, "枪 0 点一下"));
        Assert.False(tapOk);
        Assert.Contains("地面开枪链没有起来", tapWhat);
    }

    // ------------------------------------------------------------------ Play + CheckTap:只点一下

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 2)]
    [InlineData(2, 5)]
    [InlineData(3, 5)]
    [InlineData(4, 2)]
    public void ASingleTapFiresOneShotWaitsForTheBurstEndAndTheBulletExpires(int k, int job)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, job);
        RoomCombatSession s = Gunner(w, k);
        GunnerGround.Expect e = ExpectOf(w, s, k, job, GroundStance.Up, false);

        GunnerGround.ChainReport r = GunnerGround.Play(s, e.Template, false, false, false);

        Assert.True(r.Started);
        Assert.False(r.TimedOut);
        Assert.Equal(new[] { GroundShotStep.Swing1, GroundShotStep.Burst }, r.Spans.Select(x => x.Step));
        Assert.Equal(1, r.Shots);
        Assert.Single(r.Releases);
        Assert.True(r.Vanished);
        Assert.Equal("寿命", r.Cause);
        Assert.Equal(GunShots.GroundLifeMs, r.EndAgeMs);                            // 地面子弹的寿命都是 600 毫秒:到寿命的那一步消失
        Assert.Equal(new[] { RoomCombatSession.GunShotLogLine(job, k, false, false) }, r.Log);
        AssertAllPass(GunnerGround.CheckTap(r, e, "枪 " + k + " 点一下"));
    }

    [Fact]
    public void TheMaleGunZeroTapEndsTheChainAtTheBurstEndTail()
    {
        // 男 0 号:挥击 1 200 毫秒,连发的 tEnd = tB 100 + max(250000 ÷ 1000, 125) = 350 毫秒,第 549 毫秒内回站立:进入连发 200 + 350 = 550,回站立在第 54 步(前面手算过:第 53 步还在连发)
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, 0);
        GunnerGround.Expect e = ExpectOf(w, s, 0, 2, GroundStance.Up, false);

        GunnerGround.ChainReport r = GunnerGround.Play(s, e.Template, false, false, false);

        Assert.Equal(new long[] { 0, 200 }, r.Spans.Select(x => x.EntryMs));
        Assert.Equal(54, r.EndStep);
        Assert.Equal(new[] { 23 }, r.Releases.Select(x => x.Step));
        Assert.Equal(350, e.Plan.BurstEndMs);
    }

    [Fact]
    public void AReplacedBurstEndOrRowIsReportedForTheTap()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, 0);
        GunnerGround.Expect e = ExpectOf(w, s, 0, 2, GroundStance.Up, false);
        GunnerGround.ChainReport r = GunnerGround.Play(s, e.Template, false, false, false);

        e.Plan = new GroundShotPlan(e.Plan.BurstLength, e.Plan.DelayMs, e.Plan.GapMs, e.Plan.SwingPermille, 100);             // 换弹基数 100:连发的 tEnd = 100 + 2500 = 2600
        List<string> failed = Failed(GunnerGround.CheckTap(r, e, "枪 0 点一下"));
        Assert.Single(failed);
        Assert.Contains("连发步撑了 350 毫秒才回站立,该是 2600", failed[0]);

        GunnerGround.Expect log = ExpectOf(w, s, 0, 2, GroundStance.Up, false);
        log.Job = 5;                                                                                                          // 日志行的职业字段对不上
        Assert.Contains(Failed(GunnerGround.CheckTap(r, log, "枪 0 点一下")), f => f.Contains("开枪日志行不对"));
    }

    // ------------------------------------------------------------------ Hit:怪物在前方

    [Fact]
    public void AMonsterAheadIsHitByTheFirstBulletAndTheLogCountsTheHitOnce()
    {
        // 怪物站在 (420, 100)(见 GroundShotSessionTests 的手算):第一发在第 26 步打中,打中的子弹同一步消失;按住 2 秒、松开、等链与子弹结束
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, 0, 420);

        GunnerShoot.HitReport r = GunnerGround.Hit(s, false);

        Assert.True(r.Fired);
        Assert.True(r.Hit);
        Assert.True(r.Hurt);
        Assert.True(r.Damage > 0);
        Assert.True(r.Gone);
        Assert.True(r.Once);
        Assert.True(r.ShotHits >= 1);
        Assert.Equal(r.Shots, r.Log.Count);
        Assert.Equal(r.ShotHits, r.Log.Count(line => line == RoomCombatSession.GunShotLogLine(2, 0, true, false)));
        Assert.All(r.Log, line => Assert.EndsWith(" air=0", line));
    }

    [Fact]
    public void WithoutAMonsterTheBulletsHitNothing()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, 0);

        GunnerShoot.HitReport r = GunnerGround.Hit(s, true);

        Assert.True(r.Fired);
        Assert.False(r.Hit);
        Assert.False(r.Once);
        Assert.Equal(0, r.ShotHits);
        Assert.Equal(new[] { RoomCombatSession.GunShotLogLine(2, 0, false, false) }, r.Log.Distinct());
        Assert.Equal(r.Shots, r.Log.Count);
    }

    // ------------------------------------------------------------------ CheckRates

    [Fact]
    public void BothFemaleRatesMustBePositiveAndNotNeutral()
    {
        var ok = new GunnerShoot.Tally();
        GunnerGround.CheckRates(new GunnerRates(0.75, 1.25), ok);
        Assert.Equal((2, 0), (ok.Checks, ok.Failures));

        var neutral = new GunnerShoot.Tally();
        GunnerGround.CheckRates(GunnerRates.Neutral, neutral);
        Assert.Equal((2, 2), (neutral.Checks, neutral.Failures));

        var delayOnly = new GunnerShoot.Tally();
        GunnerGround.CheckRates(new GunnerRates(1.0, 1.25), delayOnly);
        Assert.Equal((2, 1), (delayOnly.Checks, delayOnly.Failures));

        var drawOnly = new GunnerShoot.Tally();
        GunnerGround.CheckRates(new GunnerRates(0.75, 0.0), drawOnly);                     // 0 不是正数:读成 1.0
        Assert.Equal((2, 1), (drawOnly.Checks, drawOnly.Failures));
    }

    [Fact]
    public void TheFictionalWorldsRatesFileGivesBothFemaleRates()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 5);
        var tally = new GunnerShoot.Tally();

        GunnerGround.CheckRates(DataOf(w.Assets).GunnerRates, tally);

        Assert.Equal((2, 0), (tally.Checks, tally.Failures));
    }
}
