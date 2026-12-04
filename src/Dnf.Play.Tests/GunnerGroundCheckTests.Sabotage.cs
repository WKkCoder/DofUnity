using Dnf.Cli.Analysis;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// <c>gunner-check ground</c> 的判据自己的守卫(M3a 变异测试补出来的)。核对命令最怕的毛病是"该报的没报"——全绿看不出来,所以每一项核对都要有一个"弄坏它就必须变红"的测试:
/// <list type="bullet">
/// <item>拿一份好的观察(<see cref="GunnerGround.Play"/> 在合成枪手世界里的真实结果,先确认它全过),只弄坏其中一处,看对应的那条核对报出来(<see cref="GunnerGroundCheckTests.EachBrokenPartOfAHoldObservationIsReportedByItsOwnCheck"/>、
/// <see cref="GunnerGroundCheckTests.EachBrokenPartOfATapObservationIsReportedByItsOwnCheck"/>);时间容差的边界单独核对;</item>
/// <item>探测里单拎出来的小判据(挪位、飞行步、子弹是否都没了、是否超时、数字是否新鲜、命中日志是否一一对应)逐条给真值表;</item>
/// <item>探测里要会话"出点事"才走得到的分支:链被重起、主角被转身或瞬移、多出一颗子弹、放行与进入同一步、点一下之后再按一次、松开时链还在走而场上已没有子弹。</item>
/// </list>
/// 世界、数据与手算同 <see cref="GunnerGroundCheckTests"/>(合成数据,不含任何原版数值)。
/// </summary>
public partial class GunnerGroundCheckTests
{
    // ------------------------------------------------------------------ 逐项弄坏一份好的观察

    private delegate void Sabotage(GunnerGround.ChainReport r, GunnerGround.Expect e);

    /// <summary>男 0 号枪(连发长度 5 → 3 发普通发)在合成世界里按住/点一下的观察与对应的期望(都是真跑出来的)。</summary>
    private static (GunnerGround.ChainReport R, GunnerGround.Expect E) Observe(GunnerLookWorld w, bool hold)
    {
        RoomCombatSession s = Gunner(w, 0);
        GunnerGround.Expect e = ExpectOf(w, s, 0, 2, GroundStance.Up, false);
        return (GunnerGround.Play(s, e.Template, hold, false, false), e);
    }

    /// <summary>同一颗子弹的位置、枪种不变,只换地面标记或朝向(造"配方不对"的放行)。</summary>
    private static HeroProjectile Rebuilt(HeroProjectile b, bool? ground = null, bool? facingLeft = null)
    {
        return new HeroProjectile(b.Template, b.Gun, b.X, b.Y, b.Z, facingLeft ?? b.FacingLeft, 0.0, ground ?? b.Ground);
    }

    // 按住:一轮是 8 段(挥击 1、连发 × 3、挥击 2、终结弹、换弹、下一轮挥击 1),4 次放行(下标 0 到 2 是连发,3 是终结弹)。
    private static readonly (string Name, Sabotage Apply, string Message)[] HoldBreaks =
    {
        ("没等到下一轮(超时)", (r, e) => r.TimedOut = true, "毫秒内没等到下一轮"),
        ("多出一段", (r, e) => r.Spans.Add(new GunnerGround.SpanObs { Step = GroundShotStep.Burst, Counter = 2 }), "的步序列是"),
        ("少一段", (r, e) => r.Spans.RemoveAt(7), "的步序列是"),
        ("某段的计数器不对", (r, e) => r.Spans[2].Counter = 9, "的步序列是"),
        ("某段的步种类不对", (r, e) => r.Spans[1].Step = GroundShotStep.Swing2, "的步序列是"),
        ("挥击 1 的动画读不出", (r, e) => r.Spans[0].Ani = null, "动画读不出"),
        ("挥击 2 的动画读不出", (r, e) => r.Spans[4].Ani = null, "动画读不出"),
        ("换弹的动画读不出", (r, e) => r.Spans[6].Ani = null, "动画读不出"),
        ("放行少一次", (r, e) => r.Releases.RemoveAt(1), "一轮放行了 3 次,该是 4"),
        ("某次放行的种类不对", (r, e) => r.Releases[1].Kind = GroundShotStep.Finisher, "放行种类或计数器不对"),
        ("某次放行的计数器不对", (r, e) => r.Releases[1].Number = 9, "放行种类或计数器不对"),
        ("放行时刻晚了", (r, e) => r.Releases[0].Step += 5, "放行时刻与 tA(40 毫秒)对不上"),
        ("某次放行出了两颗", (r, e) => r.Releases[2].NewBullets = 2, "不是一颗"),
        ("出生点 x 不对", (r, e) => r.Releases[3].BulletX += 1, "子弹出生点"),
        ("出生点 y 不对", (r, e) => r.Releases[0].BulletY += 1, "子弹出生点"),
        ("出生点 z 不对", (r, e) => r.Releases[1].BulletZ += 1, "子弹出生点"),
        ("出生时的年龄不对", (r, e) => r.Releases[2].BulletAgeMs += 1, "子弹出生点"),
        ("枪种对不上", (r, e) => e.Gun = 3, "子弹配方、枪种、地面标记或朝向不对"),
        ("不是地面子弹", (r, e) => r.Releases[0].Bullet = Rebuilt(r.Releases[0].Bullet, ground: false), "子弹配方、枪种、地面标记或朝向不对"),
        ("子弹朝向反了", (r, e) => r.Releases[0].Bullet = Rebuilt(r.Releases[0].Bullet, facingLeft: true), "子弹配方、枪种、地面标记或朝向不对"),
        ("放行时主角朝向反了", (r, e) => r.Releases[1].HeroFacingLeft = true, "子弹配方、枪种、地面标记或朝向不对"),
        ("终结弹没放枪声", (r, e) => r.Releases[3].Sounds.Clear(), "没有放对枪声"),
        ("多出一颗不是放行出的子弹", (r, e) => r.StrayBullets = 1, "有 1 颗子弹不是放行那一步出现的"),
        ("开枪计数多了", (r, e) => r.Shots = 5, "开枪计数增加了 5,放行了 4 次"),
        ("链里挪过位置或转过身", (r, e) => r.MovedOrTurned = true, "链里主角挪过位置或转过身"),
        ("子弹飞行与配方不一致", (r, e) => { r.Consistent = false; r.FirstMismatchStep = 7; }, "子弹飞行与配方不一致(第 7 步)"),
    };

    // 点一下:两段(挥击 1、连发),1 次放行,一行日志。
    private static readonly (string Name, Sabotage Apply, string Message)[] TapBreaks =
    {
        ("没等到结束(超时)", (r, e) => r.TimedOut = true, "点一下的步序列是"),
        ("挥击 1 用得久了", (r, e) => r.Spans[1].EntryMs = 300, "挥击 1 用了 300 毫秒,该是 200"),
        ("挥击 1 的动画读不出", (r, e) => r.Spans[0].Ani = null, "挥击 1 用了 200 毫秒,该是 -1"),
        ("连发步撑得太久", (r, e) => r.EndStep += 10, "点一下之后连发步撑了"),
        ("开枪计数多了", (r, e) => r.Shots = 2, "点一下该只开一枪(开了 2 枪,放行 1 次)"),
        ("这一次放行出了两颗", (r, e) => r.Releases[0].NewBullets = 2, "点一下该只开一枪"),
        ("放行时刻晚了", (r, e) => r.Releases[0].Step += 5, "这一枪的放行时刻与 tA(40 毫秒)对不上"),
        ("放行姿势不对", (r, e) => r.Releases[0].Stance = GroundStance.Down, "这一枪的姿势、动画帧、出生点、配方或枪声不对"),
        ("射击动画没离开第 0 帧", (r, e) => r.Releases[0].FrameAt = 0, "这一枪的姿势、动画帧、出生点、配方或枪声不对"),
        ("出生点不对", (r, e) => r.Releases[0].BulletX += 1, "这一枪的姿势、动画帧、出生点、配方或枪声不对"),
        ("子弹配方不对", (r, e) => r.Releases[0].Bullet = Rebuilt(r.Releases[0].Bullet, ground: false), "这一枪的姿势、动画帧、出生点、配方或枪声不对"),
        ("没放枪声", (r, e) => r.Releases[0].Sounds.Clear(), "这一枪的姿势、动画帧、出生点、配方或枪声不对"),
        ("多出一颗不是放行出的子弹", (r, e) => r.StrayBullets = 1, "点一下之后出现了多余的子弹,或主角挪过位置、转过身"),
        ("链里挪过位置或转过身", (r, e) => r.MovedOrTurned = true, "点一下之后出现了多余的子弹,或主角挪过位置、转过身"),
        ("子弹飞行与配方不一致", (r, e) => { r.Consistent = false; r.FirstMismatchStep = 7; }, "子弹飞行与配方不一致(第 7 步)"),
        ("子弹没消失", (r, e) => r.Vanished = false, "子弹飞完之后还有没消失的"),
        ("说不出子弹为什么消失", (r, e) => r.Cause = null, "子弹消失的原因对不上"),
        ("子弹超过寿命两步才消失", (r, e) => r.EndAgeMs = e.Template.LifeMs + 20, "子弹消失的原因对不上"),
        ("日志多了一行", (r, e) => r.Log.Add(r.Log[0]), "开枪日志行不对(2 行"),
        ("日志是空的", (r, e) => r.Log.Clear(), "开枪日志行不对(0 行"),
        ("日志记成了命中", (r, e) => r.Log[0] = RoomCombatSession.GunShotLogLine(2, 0, true, false), "开枪日志行不对(1 行"),
    };

    public static IEnumerable<object[]> HoldBreakCases() => HoldBreaks.Select((b, i) => new object[] { i, b.Name });

    public static IEnumerable<object[]> TapBreakCases() => TapBreaks.Select((b, i) => new object[] { i, b.Name });

    [Theory]
    [MemberData(nameof(HoldBreakCases))]
    public void EachBrokenPartOfAHoldObservationIsReportedByItsOwnCheck(int index, string name)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        (GunnerGround.ChainReport r, GunnerGround.Expect e) = Observe(w, true);
        Assert.Equal(8, r.Spans.Count);
        Assert.Equal(4, r.Releases.Count);
        AssertAllPass(GunnerGround.CheckHold(r, e, "枪 0"));                      // 没弄坏之前全过

        HoldBreaks[index].Apply(r, e);
        List<string> failed = Failed(GunnerGround.CheckHold(r, e, "枪 0"));

        Assert.True(failed.Any(f => f.Contains(HoldBreaks[index].Message)), name + ":该报出 \"" + HoldBreaks[index].Message + "\",实际报了 [" + string.Join(" | ", failed) + "]");
    }

    [Theory]
    [MemberData(nameof(TapBreakCases))]
    public void EachBrokenPartOfATapObservationIsReportedByItsOwnCheck(int index, string name)
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        (GunnerGround.ChainReport r, GunnerGround.Expect e) = Observe(w, false);
        Assert.Equal(2, r.Spans.Count);
        Assert.Single(r.Releases);
        Assert.False(string.IsNullOrEmpty(e.SoundA));                          // 清空枪声才有意义
        AssertAllPass(GunnerGround.CheckTap(r, e, "枪 0 点一下"));

        TapBreaks[index].Apply(r, e);
        List<string> failed = Failed(GunnerGround.CheckTap(r, e, "枪 0 点一下"));

        Assert.True(failed.Any(f => f.Contains(TapBreaks[index].Message)), name + ":该报出 \"" + TapBreaks[index].Message + "\",实际报了 [" + string.Join(" | ", failed) + "]");
    }

    [Fact]
    public void AStructuralBreakOfTheStepSequenceIsTheOnlyThingReportedBecauseTheTimingChecksAreSkipped()
    {
        // 步序列不对时后面的时间核对没有意义(下标会越界):只报这一条
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        for (int i = 0; i < HoldBreaks.Length && i < 5; i++)
        {
            (GunnerGround.ChainReport r, GunnerGround.Expect e) = Observe(w, true);
            HoldBreaks[i].Apply(r, e);
            string only = Assert.Single(Failed(GunnerGround.CheckHold(r, e, "枪 0")));
            Assert.Contains("的步序列是", only);
        }
        (GunnerGround.ChainReport tap, GunnerGround.Expect te) = Observe(w, false);
        tap.TimedOut = true;
        Assert.Contains("点一下的步序列是", Assert.Single(Failed(GunnerGround.CheckTap(tap, te, "枪 0 点一下"))));
    }

    // ------------------------------------------------------------------ 时间容差的边界

    [Fact]
    public void ADeviationOfExactlyTheToleranceIsAcceptedAndOneMillisecondMoreIsReported()
    {
        // 容差是两个 10 毫秒步(进入一步与放行都只能观察到"在哪一步"):把挥击 1 的结束(= 第 1 段的进入)推迟 20 毫秒,
        // 挥击 1 用 220(该 200)、第一发连发的间隔 80(该 100)、第一次放行距进入 20(该 40),三处都差正好 20 毫秒:都过;21 毫秒:三处都报
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        (GunnerGround.ChainReport r, GunnerGround.Expect e) = Observe(w, true);

        r.Spans[1].EntryMs += 20;
        AssertAllPass(GunnerGround.CheckHold(r, e, "枪 0"));

        r.Spans[1].EntryMs += 1;
        List<string> failed = Failed(GunnerGround.CheckHold(r, e, "枪 0"));
        Assert.Contains(failed, f => f.Contains("挥击 1 用了 221 毫秒,该是 200"));
        Assert.Contains(failed, f => f.Contains("有 1 发连发的间隔不是 tB"));
        Assert.Contains(failed, f => f.Contains("放行时刻与 tA(40 毫秒)对不上"));
        Assert.Equal(3, failed.Count);
    }

    [Fact]
    public void TheReloadSpanGetsOneMoreStepOfToleranceThanTheOthers()
    {
        // 换弹结束后回站立、再起下一轮要多走一步:换弹的容差是三个 10 毫秒步。真实的换弹是 230(模型 220):再晚 20 毫秒正好差 30,过;再晚 1 毫秒报
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        (GunnerGround.ChainReport r, GunnerGround.Expect e) = Observe(w, true);
        Assert.Equal(230L, r.Spans[7].EntryMs - r.Spans[6].EntryMs);

        r.Spans[7].EntryMs += 20;
        AssertAllPass(GunnerGround.CheckHold(r, e, "枪 0"));

        r.Spans[7].EntryMs += 1;
        string only = Assert.Single(Failed(GunnerGround.CheckHold(r, e, "枪 0")));
        Assert.Contains("换弹用了 251 毫秒,该是 220", only);
    }

    [Fact]
    public void ABulletThatVanishesOneStepAfterItsLifeIsStillAccepted()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        (GunnerGround.ChainReport r, GunnerGround.Expect e) = Observe(w, false);

        r.EndAgeMs = e.Template.LifeMs + 10;
        AssertAllPass(GunnerGround.CheckTap(r, e, "枪 0 点一下"));

        r.EndAgeMs = e.Template.LifeMs + 11;
        Assert.Contains(Failed(GunnerGround.CheckTap(r, e, "枪 0 点一下")), f => f.Contains("子弹消失的原因对不上"));
    }

    // ------------------------------------------------------------------ 探测里要会话出点事才走得到的分支

    /// <summary>实现 <see cref="IGroundShotAim"/> 的缺省行为,只在"开火后回调"里让测试插一手。</summary>
    private sealed class HookAim : IGroundShotAim
    {
        public Action<TownHero, GroundShotRelease, HeroProjectile> OnFire = (hero, release, shot) => { };

        public GroundStance ChooseStance(TownHero hero, int dirX, int dirY) => TownHero.DefaultGroundStance(hero.FacingLeft, dirX, dirY);

        public double PitchCorrectionDegrees(TownHero hero, GroundShotRelease release) => 0.0;

        public void AfterFire(TownHero hero, GroundShotRelease release, HeroProjectile shot) => OnFire(hero, release, shot);
    }

    /// <summary>在第 <paramref name="nth"/> 次放行之后做一件事(只做一次)。</summary>
    private static void AfterRelease(RoomCombatSession s, int nth, Action<TownHero, HeroProjectile> act)
    {
        int count = 0;
        s.GroundShotAim = new HookAim { OnFire = (hero, release, shot) => { if (++count == nth) { act(hero, shot); } } };
    }

    /// <summary>链第一次来问"攻击键还按着吗"(连发等到 tB 之后问)的那一刻做一件事,之后照常回答。</summary>
    private static void OnTheChainsFirstKeyPoll(RoomCombatSession s, Action act)
    {
        Func<bool> original = s.Hero.GroundShotAttackHeld;
        bool done = false;
        s.Hero.GroundShotAttackHeld = () =>
        {
            if (!done && s.Hero.GroundShotActive)
            {
                done = true;
                act();
            }
            return original();
        };
    }

    /// <summary>链结束、主角回到站立之后,第一次被问到攻击键时回答"按着"(只一次):等于松开之后又点了一下。</summary>
    private static void PressAgainOnceTheChainHasEnded(RoomCombatSession s, Action whenPressed = null)
    {
        Func<bool> original = s.Hero.GroundShotAttackHeld;
        bool seenActive = false;
        bool pressed = false;
        s.Hero.GroundShotAttackHeld = () =>
        {
            if (s.Hero.GroundShotActive)
            {
                seenActive = true;
            }
            else if (seenActive && !pressed && s.Hero.GroundShotStep == GroundShotStep.None)
            {
                pressed = true;
                whenPressed?.Invoke();
                return whenPressed == null;
            }
            return original();
        };
    }

    private static HeroProjectile ExtraBullet(GunnerLookWorld w, TownHero hero)
    {
        return new HeroProjectile(TemplateOf(w, 0, GroundStance.Up), 0, hero.X, hero.Y, 0.0, false, 0.0, true);
    }

    [Fact]
    public void AChainThatIsRestartedMidwayIsObservedThroughTheNextFullRound()
    {
        // 第一次放行之后把主角摆回站立(同位置同朝向):链作废,下一步重起一条新链。观察要把重起的那一条也走完,直到换弹之后的下一轮挥击 1,
        // 而不是在重起的挥击 1 就当成"下一轮"收工(那一步之前根本没换过弹)
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, 0);
        AfterRelease(s, 1, (hero, shot) => hero.Place(hero.X, hero.Y, hero.FacingLeft, HeroMotion.Rest, 0));

        GunnerGround.ChainReport r = GunnerGround.Play(s, TemplateOf(w, 0, GroundStance.Up), true, false, false);

        Assert.False(r.TimedOut);
        Assert.Equal(new[] { GroundShotStep.Swing1, GroundShotStep.Burst, GroundShotStep.Swing1, GroundShotStep.Burst, GroundShotStep.Burst, GroundShotStep.Burst, GroundShotStep.Swing2, GroundShotStep.Finisher, GroundShotStep.Reload, GroundShotStep.Swing1 },
            r.Spans.Select(x => x.Step));
        Assert.Equal(new[] { 1, 2, 1, 2, 3, 4, 5, 6, 7, 1 }, r.Spans.Select(x => x.Counter));
        Assert.Equal(5, r.Releases.Count);                                          // 作废前 1 发 + 重起后一整轮 4 发
        Assert.Equal(23, r.EndStep);                                                // 链第一次回到站立:被摆回去的那一步
        Assert.False(r.MovedOrTurned);                                              // 摆回原位原朝向不算挪位
    }

    [Fact]
    public void TurningMovingOrTeleportingTheHeroInsideTheChainIsFlaggedOnEitherAxisAndFacing()
    {
        foreach (string what in new[] { "转身", "x 瞬移", "y 瞬移" })
        {
            using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
            RoomCombatSession s = Gunner(w, 0);
            AfterRelease(s, 1, (hero, shot) =>
            {
                switch (what)
                {
                    case "转身":
                        hero.Place(hero.X, hero.Y, !hero.FacingLeft, HeroMotion.Rest, 0);
                        break;
                    case "x 瞬移":
                        hero.Teleport(hero.X + 5, hero.Y);
                        break;
                    default:
                        hero.Teleport(hero.X, hero.Y + 5);
                        break;
                }
            });

            GunnerGround.ChainReport r = GunnerGround.Play(s, TemplateOf(w, 0, GroundStance.Up), true, false, false);

            Assert.True(r.MovedOrTurned, what);
            Assert.True(r.Started);
        }
    }

    [Fact]
    public void ABulletThatAppearsOutsideAReleaseStepIsCountedAsStray()
    {
        // 连发等 tB 的时候(不是放行那一步)场上多出一颗:算多余的,不算进任何一次放行
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, 0);
        OnTheChainsFirstKeyPoll(s, () => Assert.True(s.AddHeroShot(ExtraBullet(w, s.Hero))));
        GunnerGround.Expect e = ExpectOf(w, s, 0, 2, GroundStance.Up, false);

        GunnerGround.ChainReport r = GunnerGround.Play(s, e.Template, true, false, false);

        Assert.Equal(1, r.StrayBullets);
        Assert.Equal(5, r.Shots);                                                   // 放出 4 颗 + 多出来的 1 颗
        Assert.Equal(new[] { 1, 1, 1, 1 }, r.Releases.Select(x => x.NewBullets));
        List<string> failed = Failed(GunnerGround.CheckHold(r, e, "枪 0"));
        Assert.Contains(failed, f => f.Contains("有 1 颗子弹不是放行那一步出现的"));
        Assert.Contains(failed, f => f.Contains("开枪计数增加了 5,放行了 4 次"));
    }

    [Fact]
    public void TwoBulletsAtOneReleaseAreCountedAsTwoNewBullets()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, 0);
        AfterRelease(s, 1, (hero, shot) => Assert.True(s.AddHeroShot(ExtraBullet(w, hero))));
        GunnerGround.Expect e = ExpectOf(w, s, 0, 2, GroundStance.Up, false);

        GunnerGround.ChainReport r = GunnerGround.Play(s, e.Template, true, false, false);

        Assert.Equal(new[] { 2, 1, 1, 1 }, r.Releases.Select(x => x.NewBullets));
        Assert.Equal(0, r.StrayBullets);                                            // 都是放行那一步出现的
        Assert.Contains(Failed(GunnerGround.CheckHold(r, e, "枪 0")), f => f.Contains("有一次放行出的子弹不是一颗"));
    }

    [Fact]
    public void AReleaseInTheSameStepAsTheEntryHasNoPreviousShootingFrame()
    {
        // 开火延迟 0 的方案:进入射击步与放行在同一步,"前一步"是挥击段、不是射击动画的上一帧——不能拿它当放行前的帧(−1 表示没有观察到前一步)
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, 0);
        GroundShotPlanProvider original = s.Hero.GroundShotPlanSource;
        s.Hero.GroundShotPlanSource = h =>
        {
            GroundShotPlan p = original(h);
            return p == null ? null : new GroundShotPlan(p.BurstLength, 0, p.GapMs, p.SwingPermille, p.ReloadPermille);
        };

        GunnerGround.ChainReport r = GunnerGround.Play(s, TemplateOf(w, 0, GroundStance.Up), true, false, false);

        Assert.Equal(4, r.Releases.Count);
        Assert.All(r.Releases, x => Assert.Equal(-1, x.FrameBefore));
        Assert.All(r.Releases, x => Assert.Equal(1, x.FrameAt));
        Assert.All(r.Releases, x => Assert.Equal(1, x.NewBullets));
    }

    [Fact]
    public void TheEndStepIsTheFirstTimeTheChainGoesBackToRestEvenIfItIsStartedAgain()
    {
        // 点一下,链结束(第 54 步)之后又按了一次:第二条链也会结束一次,"链结束步"记第一次
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, 0);
        PressAgainOnceTheChainHasEnded(s);

        GunnerGround.ChainReport r = GunnerGround.Play(s, TemplateOf(w, 0, GroundStance.Up), false, false, false);

        Assert.Equal(54, r.EndStep);
        Assert.Equal(new[] { GroundShotStep.Swing1, GroundShotStep.Burst, GroundShotStep.Swing1, GroundShotStep.Burst }, r.Spans.Select(x => x.Step));
        Assert.Equal(2, r.Releases.Count);
        Assert.Equal(2, r.Shots);
        Assert.False(r.TimedOut);
        Assert.True(r.Vanished);
    }

    [Fact]
    public void ATapIsWatchedForTwentyMoreStepsAfterTheChainEndsEvenWhenTheBulletIsAlreadyGone()
    {
        // 怪物挡在前方,子弹打中就消失;链在第 54 步结束,之后还要再看 20 步(确认没有多出来的枪)才收工:一共 74 步
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, 0, 420);

        GunnerGround.ChainReport r = GunnerGround.Play(s, TemplateOf(w, 0, GroundStance.Up), false, false, false);

        Assert.Equal(54, r.EndStep);
        Assert.Equal(74, r.Steps);
        Assert.Single(r.Releases);
        Assert.True(r.Vanished);
        Assert.False(r.TimedOut);
    }

    [Fact]
    public void ALateStrayBulletInTheTailAfterATapIsStillCounted()
    {
        // 链结束之后的尾巴里多出一颗:点一下的核对要报出来(这就是"链结束后再多看几步"的用处)
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, 0, 420);
        GunnerGround.Expect e = ExpectOf(w, s, 0, 2, GroundStance.Up, false);
        PressAgainOnceTheChainHasEnded(s, () => Assert.True(s.AddHeroShot(ExtraBullet(w, s.Hero))));

        GunnerGround.ChainReport r = GunnerGround.Play(s, e.Template, false, false, false);

        Assert.Equal(1, r.StrayBullets);
        Assert.Equal(2, r.Shots);
        Assert.Contains(Failed(GunnerGround.CheckTap(r, e, "枪 0 点一下")), f => f.Contains("多余的子弹"));
    }

    // ------------------------------------------------------------------ Hit:木箱、第二次探测、慢挥击、没有链

    [Fact]
    public void ACrateAheadIsHitButNobodyIsHurtAndNoNumberAppears()
    {
        // 打中的是可打碎物(木箱,一击就碎):子弹消失、计一次命中,但没有怪物挨打、没有总伤害、没有伤害数字
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = w.CreateSessionWithCrates(w.NewHeroWearing(w.Fx.ShotGuns[0]), new[] { 420 });

        GunnerShoot.HitReport r = GunnerGround.Hit(s, false);

        Assert.True(r.Fired);
        Assert.True(r.Hit);
        Assert.False(r.Hurt);
        Assert.Equal(0L, r.Damage);
        Assert.False(r.Popup);
        Assert.True(r.Gone);
        Assert.True(r.Once);
        Assert.Equal(0, s.Hits);
        Assert.Equal(0L, s.TotalDamage);
    }

    [Fact]
    public void TheDamageOfASecondProbeIsThatProbesOwnNotTheRunningTotal()
    {
        // 12 个怪站在同一处:第一次探测打倒 8 个,总伤害是 8 次的和;第二次探测第一次打中那一步的伤害只是一击,远小于已经累计的总数
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, 0, Enumerable.Repeat(420, 12).ToArray());

        GunnerShoot.HitReport first = GunnerGround.Hit(s, false);
        long afterFirst = s.TotalDamage;
        GunnerShoot.HitReport second = GunnerGround.Hit(s, false);

        Assert.True(first.Hit);
        Assert.True(second.Hit);
        Assert.True(second.Damage > 0);
        Assert.True(second.Damage < afterFirst, "第二次探测的伤害 " + second.Damage + " 该是一击,不该含已累计的 " + afterFirst);
        Assert.True(s.TotalDamage > afterFirst);
    }

    [Fact]
    public void AfterTheKeyIsReleasedTheProbeWaitsForTheChainEvenWhenNoBulletIsInTheAir()
    {
        // 挥击速度千分 250(正常 1000)的方案:挥击 1、2 都慢 4 倍。按住 2 秒松开时链还在挥击 2,三发连发的子弹早已飞完、场上没有子弹——
        // 探测不能因为"场上没子弹了"就收工:要等链走完(终结弹还没开)
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        RoomCombatSession s = Gunner(w, 0, 420);
        GroundShotPlanProvider original = s.Hero.GroundShotPlanSource;
        s.Hero.GroundShotPlanSource = h =>
        {
            GroundShotPlan p = original(h);
            return p == null ? null : new GroundShotPlan(p.BurstLength, p.DelayMs, p.GapMs, 250, p.ReloadPermille);
        };

        GunnerShoot.HitReport r = GunnerGround.Hit(s, false);

        Assert.Equal(4, r.Shots);                                                   // 3 发连发 + 松开后才开的终结弹
        Assert.Equal(1, r.ShotHits);
        Assert.False(s.Hero.GroundShotActive);
        Assert.Empty(s.HeroShots);
        Assert.True(r.Once);
    }

    [Fact]
    public void WithoutTheChainNothingIsFiredAndNothingIsHit()
    {
        // 缺换弹动作:主角仍是近战普攻,一枪也没开
        using var w = new GunnerLookWorld(GunShotSpec.WithoutGroundMotion(4), 2);
        RoomCombatSession s = Gunner(w, 0, 420);

        GunnerShoot.HitReport r = GunnerGround.Hit(s, false);

        Assert.False(r.Fired);
        Assert.Equal(0, r.Shots);
        Assert.False(r.Hit);
        Assert.False(r.Once);
        Assert.Empty(r.Log);
    }

    [Fact]
    public void TheTapProbeOfAHeroWithoutTheChainTimesOutBecauseTheChainNeverEnds()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithoutGroundMotion(4), 2);
        RoomCombatSession s = Gunner(w, 0);

        GunnerGround.ChainReport tap = GunnerGround.Play(s, TemplateOf(w, 0, GroundStance.Up), false, false, false);

        Assert.False(tap.Started);
        Assert.True(tap.TimedOut);
        Assert.Equal(1500, tap.Steps);
    }

    // ------------------------------------------------------------------ 探测里的小判据(真值表)

    [Fact]
    public void TheHeroCountsAsMovedWhenAnyOfXYOrTheFacingDiffersFromTheStart()
    {
        Assert.False(GunnerGround.HeroMoved(100, 50, false, 100, 50, false));
        Assert.False(GunnerGround.HeroMoved(100, 50, true, 100, 50, true));
        Assert.True(GunnerGround.HeroMoved(101, 50, false, 100, 50, false));
        Assert.True(GunnerGround.HeroMoved(99, 50, false, 100, 50, false));
        Assert.True(GunnerGround.HeroMoved(100, 51, false, 100, 50, false));
        Assert.True(GunnerGround.HeroMoved(100, 49, false, 100, 50, false));
        Assert.True(GunnerGround.HeroMoved(100, 50, true, 100, 50, false));
        Assert.True(GunnerGround.HeroMoved(100, 50, false, 100, 50, true));
        Assert.False(GunnerGround.HeroMoved(100 + 1e-7, 50 - 1e-7, false, 100, 50, false));      // 浮点误差(容差 1e-6)以内
        Assert.True(GunnerGround.HeroMoved(100 + 1e-5, 50, false, 100, 50, false));
        Assert.True(GunnerGround.HeroMoved(100, 50 - 1e-5, false, 100, 50, false));
    }

    private static (double X, double Y, double Z, double Age) Flight(double x, double y, double z, double age) => (x, y, z, age);

    [Fact]
    public void AFlightStepDiffersWhenAnyOfXZYOrTheAgeIsOffTheRecipe()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        HeroProjectileTemplate t = TemplateOf(w, 1, GroundStance.Up);            // 1 号枪上射:俯仰 10 度,水平、竖直速度都不为 0
        Assert.True(t.HorizontalSpeed > 0.0 && t.VerticalSpeed > 0.0);
        double dx = t.HorizontalSpeed * 10 / 1000.0;
        double dz = t.VerticalSpeed * 10 / 1000.0;
        var before = Flight(100, 50, 20, 40);

        Assert.False(GunnerGround.FlightStepDiffers(t, false, Flight(100 + dx, 50, 20 + dz, 50), before));        // 正好是一步
        Assert.False(GunnerGround.FlightStepDiffers(t, true, Flight(100 - dx, 50, 20 + dz, 50), before));         // 朝左:x 镜像、z 不镜像
        Assert.True(GunnerGround.FlightStepDiffers(t, false, Flight(100 - dx, 50, 20 + dz, 50), before));         // 朝右的子弹往左飞
        Assert.True(GunnerGround.FlightStepDiffers(t, true, Flight(100 + dx, 50, 20 + dz, 50), before));          // 朝左的子弹往右飞
        Assert.True(GunnerGround.FlightStepDiffers(t, false, Flight(100 + dx + 1, 50, 20 + dz, 50), before));     // x 差
        Assert.True(GunnerGround.FlightStepDiffers(t, false, Flight(100 + dx, 50, 20 + dz + 1, 50), before));     // z 差
        Assert.True(GunnerGround.FlightStepDiffers(t, false, Flight(100 + dx, 51, 20 + dz, 50), before));         // y 动了
        Assert.True(GunnerGround.FlightStepDiffers(t, false, Flight(100 + dx, 50, 20 + dz, 51), before));         // 年龄不是正好多一步
        Assert.False(GunnerGround.FlightStepDiffers(t, false, Flight(100 + dx + 1e-7, 50 + 1e-7, 20 + dz - 1e-7, 50 + 1e-7), before));      // 浮点误差内
        Assert.True(GunnerGround.FlightStepDiffers(t, false, Flight(100 + dx, 50, 20 + dz, 50 + 1e-5), before));
    }

    [Fact]
    public void AllBulletsAreGoneOnlyWhenEveryOneIsMarkedFinishedAndNoneIsStillOnTheField()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        HeroProjectileTemplate t = TemplateOf(w, 0, GroundStance.Up);
        HeroProjectile Fresh() => new HeroProjectile(t, 0, 0, 0, 0, false, 0.0, true);
        HeroProjectile a = Fresh();
        HeroProjectile b = Fresh();
        a.Vanish();
        b.Vanish(true);
        HeroProjectile other = Fresh();
        HeroProjectile alive = Fresh();
        var mine = new List<HeroProjectile> { a, b };
        var nothing = new List<HeroProjectile>();

        Assert.True(GunnerGround.AllGone(mine, nothing));
        Assert.True(GunnerGround.AllGone(mine, new List<HeroProjectile> { other }));                  // 场上别人的子弹不算
        Assert.False(GunnerGround.AllGone(mine, new List<HeroProjectile> { b }));                      // 打了消失标记却还留在场上
        Assert.False(GunnerGround.AllGone(mine, new List<HeroProjectile> { other, a }));
        Assert.False(GunnerGround.AllGone(new List<HeroProjectile> { a, alive }, nothing));            // 有一颗没打消失标记
        Assert.False(GunnerGround.AllGone(new List<HeroProjectile> { alive }, new List<HeroProjectile> { alive }));
        Assert.True(GunnerGround.AllGone(new List<HeroProjectile>(), new List<HeroProjectile> { other }));       // 一颗也没开:空真
    }

    [Fact]
    public void TheProbeTimesOutWhenTheAwaitedEndNeverCame()
    {
        // 按住:只看有没有等到下一轮的挥击 1
        Assert.False(GunnerGround.ProbeTimedOut(true, true, -1, false));
        Assert.False(GunnerGround.ProbeTimedOut(true, true, 54, true));
        Assert.True(GunnerGround.ProbeTimedOut(true, false, 54, true));
        Assert.True(GunnerGround.ProbeTimedOut(true, false, -1, false));
        // 点一下:链要结束、子弹要飞完,不看有没有下一轮
        Assert.False(GunnerGround.ProbeTimedOut(false, false, 54, true));
        Assert.False(GunnerGround.ProbeTimedOut(false, true, 54, true));
        Assert.True(GunnerGround.ProbeTimedOut(false, false, -1, true));
        Assert.True(GunnerGround.ProbeTimedOut(false, false, 54, false));
        Assert.True(GunnerGround.ProbeTimedOut(false, false, -1, false));
    }

    [Fact]
    public void ADamageNumberIsFreshWhenItIsAtMostTwoStepsOldAndPositive()
    {
        HitPopup Pop(int value, double age) => new HitPopup(value, 0, 0, 0, 0) { AgeMs = age };

        Assert.True(GunnerGround.FreshPopup(new[] { Pop(28, 0) }));
        Assert.True(GunnerGround.FreshPopup(new[] { Pop(28, 20) }));                                // 正好两步
        Assert.False(GunnerGround.FreshPopup(new[] { Pop(28, 20.5) }));                             // 老的数字不算
        Assert.False(GunnerGround.FreshPopup(new[] { Pop(0, 0) }));                                 // 数值不是正数
        Assert.False(GunnerGround.FreshPopup(new[] { Pop(-5, 0) }));
        Assert.False(GunnerGround.FreshPopup(Array.Empty<HitPopup>()));
        Assert.True(GunnerGround.FreshPopup(new[] { Pop(28, 500), Pop(7, 10) }));                   // 有一个新的就行
    }

    [Fact]
    public void NoHitBulletLeftOnTheFieldMeansNoBulletThatHitIsStillThere()
    {
        using var w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);
        HeroProjectileTemplate t = TemplateOf(w, 0, GroundStance.Up);
        HeroProjectile Fresh() => new HeroProjectile(t, 0, 0, 0, 0, false, 0.0, true);
        HeroProjectile hit = Fresh();
        hit.Vanish(true);
        HeroProjectile expired = Fresh();
        expired.Vanish();

        Assert.True(GunnerGround.NoHitBulletLeft(Array.Empty<HeroProjectile>()));
        Assert.True(GunnerGround.NoHitBulletLeft(new[] { Fresh(), expired }));                      // 没打中过的不算
        Assert.False(GunnerGround.NoHitBulletLeft(new[] { Fresh(), hit }));
    }

    [Fact]
    public void EveryHitBulletMustBeLoggedExactlyOnceAsAGroundHit()
    {
        string hit = RoomCombatSession.GunShotLogLine(2, 0, true, false);
        string miss = RoomCombatSession.GunShotLogLine(2, 0, false, false);
        string airHit = RoomCombatSession.GunShotLogLine(2, 0, true, true);

        Assert.True(GunnerGround.HitsLoggedOnce(new[] { hit, miss, hit }, 2));
        Assert.False(GunnerGround.HitsLoggedOnce(new[] { hit, hit, hit }, 2));                     // 多记了
        Assert.False(GunnerGround.HitsLoggedOnce(new[] { hit, miss }, 2));                         // 漏记了
        Assert.False(GunnerGround.HitsLoggedOnce(new[] { airHit, airHit }, 2));                    // air=1 是空中那条链的日志
        Assert.True(GunnerGround.HitsLoggedOnce(new[] { miss, miss }, 0));
        Assert.False(GunnerGround.HitsLoggedOnce(new[] { hit }, 0));
    }
}
