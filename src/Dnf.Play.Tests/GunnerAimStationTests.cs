using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 自动瞄准接线(M3b-2b)的主角一侧:地面开枪链在哪几个"站点"向玩法层要"姿势 + 两个整数修正"、怎样存、放行时怎样记进快照
/// (台账 E-539 (4)(5):原版在进连发步与进终结弹步的那一刻选并存,开火读存值;挥击步与换弹步不选)。
/// 这里直接驱动一个站着的主角(<see cref="GunnerShapedFixture.CreateHero"/>)与手工给的方案(连发长度 5、tA = 40、间隔 = 60、挥击与换弹速度 1.0),不经过会话、不经过枪资料表;
/// 每步 10 毫秒,步号全是手算的字面数(底稿同 <see cref="GroundShotSequenceTests"/>):第 0 步起手(挥击 1),第 19 步进第一发(计数器 2)、第 23 步放行,
/// 第 29 步 tB 续发(计数器 3)、第 33 步放行,第 39 步再续发(计数器 4)、第 43 步放行,第 49 步 tB 进挥击 2,第 99 步进终结弹(计数器 6)、第 103 步放行,
/// 第 119 步进换弹,第 141 步回站立,键还按着,第 142 步从挥击 1 起新一轮(全新进入),新一轮的第一发在第 161 步进入。
/// 提供者(<see cref="GroundShotStanceProvider"/>)是测试自己写的假实现,每次被问返回事先写好的一组值,所以"哪一次问到的值落在哪一发上"一眼可对。
/// </summary>
public class GunnerAimStationTests : IDisposable
{
    private readonly GunnerLookWorld _w = new GunnerLookWorld(GunShotSpec.WithGroundChain, 2);

    public void Dispose()
    {
        _w.Dispose();
    }

    private static GroundShotPlan Plan() => new GroundShotPlan(5, 40, 60, 1000, 1000);

    /// <summary>一次提供者被问到的现场:第几步、当时链所处的步、方向键、终结弹标志。</summary>
    private readonly record struct Ask(int Step, GroundShotStep ChainStep, int DirX, int DirY, bool Finisher);

    /// <summary>每一步结束后的快照:存值(选姿势存下的)与放行快照(放行时记下的)分开记。</summary>
    private readonly record struct Snap(int Step, GroundShotStep Gs, long Releases, int AimYaw, int AimPitch, int ReleaseYaw, int ReleasePitch, GroundStance ReleaseStance, GroundShotStep ReleaseStep);

    private sealed class Rig
    {
        public readonly TownHero Hero;
        public readonly List<Ask> Asks = new List<Ask>();
        public readonly List<Snap> Log = new List<Snap>();
        public GroundStanceChoice[] Answers = Array.Empty<GroundStanceChoice>();
        private int _step = -1;
        private bool _held;

        public Rig(GunnerLookWorld w, bool attachPlan = true, bool attachProvider = true, bool facingLeft = false)
        {
            Hero = w.Fx.CreateHero(500, 100, facingLeft, HoldFramePolicy.Placeholder);
            if (attachPlan)
            {
                Hero.GroundShotPlanSource = _ => Plan();
                Hero.GroundShotAttackHeld = () => _held;
            }
            if (attachProvider)
            {
                Hero.GroundShotStanceSource = (hero, dx, dy, finisher) =>
                {
                    Asks.Add(new Ask(_step, hero.GroundShotStep, dx, dy, finisher));
                    int n = Asks.Count - 1;
                    return n < Answers.Length ? Answers[n] : new GroundStanceChoice(GroundStance.Up, 0, 0);
                };
            }
        }

        /// <summary>按住攻击键(第 0 步是按下的边沿)跑 <paramref name="steps"/> 步;方向键由 <paramref name="dirX"/>、<paramref name="dirY"/> 按步号给(缺省都没按)。</summary>
        public void Run(int steps, Func<int, int> dirX = null, Func<int, int> dirY = null, bool hold = true)
        {
            int start = _step + 1;
            for (int i = start; i < start + steps; i++)
            {
                _step = i;
                _held = hold;
                Hero.Update(10, dirX?.Invoke(i) ?? 0, dirY?.Invoke(i) ?? 0, i == 0, false);
                Log.Add(new Snap(i, Hero.GroundShotStep, Hero.GroundShotReleases, Hero.GroundShotAimYaw, Hero.GroundShotAimPitch,
                    Hero.GroundShotReleaseYaw, Hero.GroundShotReleasePitch, Hero.GroundShotReleaseStance, Hero.GroundShotReleaseStep));
            }
        }
    }

    // ------------------------------------------------------------------ 站点表:哪几步问、finisher 标志

    [Fact]
    public void TheProviderIsAskedExactlyWhenABurstOrTheFinisherIsEnteredAndOnlyTheFinisherEntryIsFlagged()
    {
        var rig = new Rig(_w);

        rig.Run(150);

        // 进入连发(第 19 步,从挥击 1 进)、tB 续发进入连发(第 29、39 步)都不是终结弹;第 99 步进终结弹才为真。
        // 第 0 步(挥击 1)、第 49 步(挥击 2)、第 119 步(换弹)、第 142 步(新一轮的挥击 1)都不问:选姿势只有这两种射击步的进入处(E-539 (4))
        Assert.Equal(new[] { (19, false), (29, false), (39, false), (99, true) }, rig.Asks.Select(a => (a.Step, a.Finisher)).ToArray());
        Assert.All(rig.Asks, a => Assert.Equal(a.Finisher ? GroundShotStep.Finisher : GroundShotStep.Burst, a.ChainStep));      // 被问的那一刻链已经在这一步里:连发或终结弹
    }

    [Theory]
    [InlineData(GroundShotStep.Swing1, false)]
    [InlineData(GroundShotStep.Burst, true)]
    [InlineData(GroundShotStep.Swing2, false)]
    [InlineData(GroundShotStep.Finisher, true)]
    [InlineData(GroundShotStep.Reload, false)]
    public void OnlyTheTwoShootingStepKindsAskTheProvider(GroundShotStep kind, bool asks)
    {
        var rig = new Rig(_w);

        rig.Run(150);

        // 一整轮里每一种步各进入过:按"被问过的步种类"汇总,射击步(连发、终结弹)被问,挥击与换弹不被问
        Assert.Contains(rig.Log, s => s.Gs == kind);                                                    // 这一种步确实走到过(不是没走到所以没问)
        Assert.Equal(asks, rig.Asks.Any(a => a.ChainStep == kind));
    }

    [Fact]
    public void TheDirectionKeysOfTheEntryStepAreWhatTheProviderGetsNotTheKeysOfTheChainStart()
    {
        var rig = new Rig(_w);

        // ↓ 从第 25 步才按下、←(朝右时的后退键)只在第 99 步那一步按着:第 19 步进第一发时两个键都没按,第 29 步起 ↓ 按着,第 99 步进终结弹时两个键都在
        rig.Run(110, dirX: i => i == 99 ? -1 : 0, dirY: i => i >= 25 ? 1 : 0);

        Assert.Equal(new[] { (19, 0, 0), (29, 0, 1), (39, 0, 1), (99, -1, 1) }, rig.Asks.Select(a => (a.Step, a.DirX, a.DirY)).ToArray());
    }

    [Fact]
    public void AHeroWithoutAPlanIsAPlainMeleeAndNeverAsksTheProvider()
    {
        var rig = new Rig(_w, attachPlan: false);

        rig.Run(150);

        Assert.Empty(rig.Asks);
        Assert.All(rig.Log, s => Assert.Equal(GroundShotStep.None, s.Gs));
    }

    // ------------------------------------------------------------------ 存、快照、清零

    [Fact]
    public void EachSelectionIsStoredAtOnceAndTheNextReleaseCopiesItIntoTheSnapshotWhileALaterSelectionNeverChangesAReleasedOne()
    {
        // 四次回答(顺序 = 第 19、29、39、99 步那四次问):各有不同的姿势与两个整数,正负、零都有,一眼分得出
        var rig = new Rig(_w)
        {
            Answers = new[]
            {
                new GroundStanceChoice(GroundStance.Down, 1, 2),
                new GroundStanceChoice(GroundStance.Up, 3, -4),
                new GroundStanceChoice(GroundStance.Down, -2, 0),
                new GroundStanceChoice(GroundStance.Up, 0, 4),
            },
        };

        rig.Run(150);

        // 第 19 步选(回答 1):存值 (1, 2) 立刻可读,还没放行,放行快照仍是 0
        Assert.Equal((1, 2, 0, 0), (rig.Log[19].AimYaw, rig.Log[19].AimPitch, rig.Log[19].ReleaseYaw, rig.Log[19].ReleasePitch));
        Assert.Equal((1, 2, 0, 0), (rig.Log[22].AimYaw, rig.Log[22].AimPitch, rig.Log[22].ReleaseYaw, rig.Log[22].ReleasePitch));
        // 第 23 步放行:快照 = 此刻的存值(回答 1),姿势也是回答 1 的
        Assert.Equal((1L, 1, 2, GroundStance.Down, GroundShotStep.Burst), (rig.Log[23].Releases, rig.Log[23].ReleaseYaw, rig.Log[23].ReleasePitch, rig.Log[23].ReleaseStance, rig.Log[23].ReleaseStep));
        // 第 29 步 tB 续发再选(回答 2):存值换成 (3, −4),可是第 1 发已经放行的快照不变——后来的选择改不了已经放行的那一发
        Assert.Equal((3, -4, 1, 2, GroundStance.Down), (rig.Log[29].AimYaw, rig.Log[29].AimPitch, rig.Log[29].ReleaseYaw, rig.Log[29].ReleasePitch, rig.Log[29].ReleaseStance));
        Assert.Equal((2L, 3, -4, GroundStance.Up), (rig.Log[33].Releases, rig.Log[33].ReleaseYaw, rig.Log[33].ReleasePitch, rig.Log[33].ReleaseStance));      // 第 33 步放行:回答 2
        Assert.Equal((-2, 0, 3, -4), (rig.Log[39].AimYaw, rig.Log[39].AimPitch, rig.Log[39].ReleaseYaw, rig.Log[39].ReleasePitch));                             // 第 39 步选回答 3,第 2 发的快照不动
        Assert.Equal((3L, -2, 0, GroundStance.Down), (rig.Log[43].Releases, rig.Log[43].ReleaseYaw, rig.Log[43].ReleasePitch, rig.Log[43].ReleaseStance));      // 第 43 步放行:回答 3
        // 第 49 步进挥击 2、第 99 步前一直在挥击 2:挥击步不选、不动存值(留着回答 3);放行快照也不动
        Assert.All(Enumerable.Range(49, 50), k => Assert.Equal((GroundShotStep.Swing2, -2, 0, -2, 0), (rig.Log[k].Gs, rig.Log[k].AimYaw, rig.Log[k].AimPitch, rig.Log[k].ReleaseYaw, rig.Log[k].ReleasePitch)));
        // 第 99 步进终结弹选回答 4(finisher 的那一次):存值 (0, 4),上一发的快照仍是回答 3 的;第 103 步放行:快照 = 回答 4,步种类是终结弹
        Assert.Equal((GroundShotStep.Finisher, 0, 4, -2, 0), (rig.Log[99].Gs, rig.Log[99].AimYaw, rig.Log[99].AimPitch, rig.Log[99].ReleaseYaw, rig.Log[99].ReleasePitch));
        Assert.Equal((4L, GroundShotStep.Finisher, 0, 4, GroundStance.Up), (rig.Log[103].Releases, rig.Log[103].ReleaseStep, rig.Log[103].ReleaseYaw, rig.Log[103].ReleasePitch, rig.Log[103].ReleaseStance));
        // 终结弹之后到换弹、回站立:存值与快照都留着回答 4(换弹步不选)
        Assert.All(Enumerable.Range(104, 38), k => Assert.Equal((0, 4, 0, 4), (rig.Log[k].AimYaw, rig.Log[k].AimPitch, rig.Log[k].ReleaseYaw, rig.Log[k].ReleasePitch)));
    }

    [Fact]
    public void AFreshChainStartZeroesTheStoredValuesAndTheNextSelectionOverwritesThem()
    {
        var rig = new Rig(_w)
        {
            Answers = new[]
            {
                new GroundStanceChoice(GroundStance.Up, 2, 3), new GroundStanceChoice(GroundStance.Up, 2, 3), new GroundStanceChoice(GroundStance.Up, 2, 3),
                new GroundStanceChoice(GroundStance.Down, -3, -2),                                                    // 第 1 轮的终结弹:存值留到第 141 步回站立
                new GroundStanceChoice(GroundStance.Down, 4, 1),                                                      // 第 2 轮第一发(第 161 步)
            },
        };

        rig.Run(170);                                                                                                   // 到第 169 步:第 171 步的 tB 续发还没到,问过的恰好是 5 次

        Assert.Equal((-3, -2), (rig.Log[141].AimYaw, rig.Log[141].AimPitch));                                         // 第 1 轮收尾:存值还是终结弹那次的(换弹、回站立都不清)
        Assert.Equal((GroundShotStep.Swing1, 0, 0), (rig.Log[142].Gs, rig.Log[142].AimYaw, rig.Log[142].AimPitch));  // 键还按着,第 142 步全新进入:上一轮的存值作废
        Assert.All(Enumerable.Range(142, 19), k => Assert.Equal((0, 0), (rig.Log[k].AimYaw, rig.Log[k].AimPitch)));   // 第 142 到 160 步(挥击 1)读到的是 0
        Assert.Equal((GroundShotStep.Burst, 4, 1), (rig.Log[161].Gs, rig.Log[161].AimYaw, rig.Log[161].AimPitch));    // 第 161 步第 2 轮第一发进入:新的选择盖掉
        Assert.Equal(new[] { 19, 29, 39, 99, 161 }, rig.Asks.Select(a => a.Step).ToArray());
    }

    [Fact]
    public void ABareStanceChoiceStoresTwoZeros()
    {
        var rig = new Rig(_w) { Answers = new[] { new GroundStanceChoice(GroundStance.Down) } };

        rig.Run(24);

        Assert.Equal((GroundStance.Down, 0, 0), (rig.Log[23].ReleaseStance, rig.Log[23].ReleaseYaw, rig.Log[23].ReleasePitch));   // 构造时不给修正:两个整数缺省 0
    }

    // ------------------------------------------------------------------ 没有提供者:缺省姿势规则、两个 0

    [Theory]
    // 朝右(false)或朝左(true)、方向键 (dirX, dirY) → 缺省姿势:按着朝向的方向键 → 上;只按 ↓(或后退键加 ↓)→ 下;其余 → 上(E-517 (4) 去掉自动瞄准的那一半)
    [InlineData(false, 0, 0, GroundStance.Up)]
    [InlineData(false, 1, 0, GroundStance.Up)]
    [InlineData(false, 1, 1, GroundStance.Up)]
    [InlineData(false, 0, 1, GroundStance.Down)]
    [InlineData(false, -1, 1, GroundStance.Down)]
    [InlineData(false, -1, 0, GroundStance.Up)]
    [InlineData(true, 0, 0, GroundStance.Up)]
    [InlineData(true, -1, 1, GroundStance.Up)]
    [InlineData(true, 0, 1, GroundStance.Down)]
    [InlineData(true, 1, 1, GroundStance.Down)]
    public void WithoutAProviderTheStanceFollowsTheDefaultRuleAndBothStoredCorrectionsStayZero(bool facingLeft, int dirX, int dirY, GroundStance expected)
    {
        var rig = new Rig(_w, attachProvider: false, facingLeft: facingLeft);

        rig.Run(140, dirX: i => i == 0 ? 0 : dirX, dirY: i => i == 0 ? 0 : dirY);               // 起手那一步不按方向键,免得转向;之后一直按着。只看第一轮(第 141 步回站立,键还按着会在新一轮起手时转向)

        Assert.Equal(facingLeft, rig.Hero.FacingLeft);                                           // 链中方向键不转身:整轮朝向不变
        Assert.Equal(new[] { 23, 33, 43, 103 }.Select(k => (expected, 0, 0)).ToArray(),
            new[] { 23, 33, 43, 103 }.Select(k => (rig.Log[k].ReleaseStance, rig.Log[k].ReleaseYaw, rig.Log[k].ReleasePitch)).ToArray());
        Assert.All(rig.Log, s => Assert.Equal((0, 0), (s.AimYaw, s.AimPitch)));
        Assert.Equal(expected, TownHero.DefaultGroundStance(facingLeft, dirX, dirY));               // 与主角自己的缺省规则同一个函数的结果
    }
}
