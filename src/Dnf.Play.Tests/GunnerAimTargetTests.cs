using Dnf.Data;
using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 自动瞄准接线(M3b-2b)的会话一侧:目标表怎么组装、怪物怎么映射成候选目标(<see cref="RoomCombatSession.ToAimTarget"/> 是全仓库唯一读怪物这些字段的地方,字段来源是【占位】)。
/// 这里钉住每个字段各自的来源与取整规则:X/Y/Z 各自向下取整(不四舍五入、不向零截断)、高度 h = 头顶高度 − 脚底高度(浮空时不含浮空高度)、半宽 = [width] 第一个数 ÷ 2、半深 = 第二个数 ÷ 2(向零)、
/// 敌对 = 队号不同于主角、已死 = 没血了(或倒下/消失阶段),以及"只放怪物、顺序 = 会话怪物表顺序、每次现建、被动对象不进"。
/// 世界是合成的(<see cref="GunShotSpec.WithAimMonsters"/>):迷你怪物受击框顶 60、缺省 [width] 40 与 20(半宽 20、半深 10);第二种怪物 [width] 71 与 33(半宽 35、半深 16);
/// 第三种怪物站立动画没有框(头顶高度读不到)。
/// </summary>
public class GunnerAimTargetTests : IDisposable
{
    private readonly GunnerLookWorld _w = new GunnerLookWorld(GunShotSpec.WithAimMonsters, GunnerAimKit.MaleJob);

    public void Dispose()
    {
        _w.Dispose();
    }

    private RoomCombatSession Session(params RoomMonsterSpawn[] spawns) => _w.CreateSessionSpawning(_w.NewHeroWearing(_w.Fx.ShotGuns[0]), spawns);

    private static RoomMonsterSpawn Blob(int x, int y = 100) => GunnerAimKit.Spawn(GunnerShapedFixture.MonsterCode, x, y);

    private static List<GunnerAimTarget> Targets(RoomCombatSession s)
    {
        var list = new List<GunnerAimTarget>();
        s.FillAimTargets(list);
        return list;
    }

    private static ScriptValue I(int value) => new ScriptValue(ScriptValueKind.Int, value, null);

    /// <summary>只有 [width] 一行的 .mob 定义(其余标签都缺省)。</summary>
    private static MonsterDef WidthDef(params int[] width)
    {
        return new MonsterDef(9, "monster/test/width.mob", new[] { new ScriptLine("[width]", width.Select(I).ToArray()) });
    }

    // ------------------------------------------------------------------ 每个字段的来源

    [Fact]
    public void AStandingHostileBlobMapsEveryFieldFromItsOwnSource()
    {
        RoomCombatSession s = Session(Blob(450));
        MonsterActor m = s.Monsters[0];

        GunnerAimTarget t = Assert.Single(Targets(s));

        // 编号 = 会话里的怪物下标;位置 = 出生点 (450, 100)、脚在地上 Z = 0;高度 60 = 站立动画第 0 帧受击框(z 从 0 起高 60)的顶;
        // 缺省 [width] 40 与 20 → 半宽 20、半深 10;队号 100 不同于主角的 0 → 敌对;活着
        Assert.Equal((m.Index, 450, 100, 0, 60, 20, 10, true, false), GunnerAimKit.Fields(t));
    }

    [Theory]
    // 世界位置 (x, y) → 取整后的 (X, Y):各自向下取整。.5 与 .75 的小数、负数各有一行,四舍五入、向上取整、向零截断算出来都不一样
    [InlineData(450.0, 100.0, 450, 100)]
    [InlineData(449.5, 101.5, 449, 101)]                 // 四舍五入会得 450 与 102(银行家舍入 449.5 → 450,101.5 → 102)、向上取整也是 450 与 102
    [InlineData(449.25, 100.75, 449, 100)]               // 四舍五入会得 449 与 101
    [InlineData(0.0, 0.0, 0, 0)]
    [InlineData(-0.5, -1.5, -1, -2)]                     // 向零截断会得 0 与 −1;四舍五入 −0.5 → 0、−1.5 → −2
    [InlineData(-1.0, -2.0, -1, -2)]                     // 负整数本身不变
    [InlineData(100.25, -0.25, 100, -1)]                 // 向零截断会得 100 与 0
    public void HorizontalAndDepthPositionsAreFlooredEachOnTheirOwn(double x, double y, int expectedX, int expectedY)
    {
        RoomCombatSession s = Session(Blob(450));
        MonsterActor m = s.Monsters[0];
        GunnerAimKit.Place(m, x, y);
        Assert.Equal((x, y), (m.X, m.Y));                    // 前提:怪物确实停在这个小数位置(.0 .25 .5 .75 都是单精度能精确表示的数)

        GunnerAimTarget t = Assert.Single(Targets(s));

        Assert.Equal((expectedX, expectedY), (t.X, t.Y));
        Assert.Equal(0, t.Z);
    }

    [Theory]
    // 悬停基准高度、摆放时的实际脚底高度 → 取整后的 Z 与高度 h。悬停怪物的头顶高度 = 受击框顶 60 + 向下取整的脚底高度,减去同样取整的脚底高度,所以 h 恒为 60(浮空高度不算进 h)
    [InlineData(60, 60.0, 60, 60)]
    [InlineData(60, 59.5, 59, 60)]                       // 四舍五入会得 Z = 60(银行家舍入 59.5 → 60),高度 = 119 − 60 = 59
    [InlineData(61, 60.75, 60, 60)]                      // 四舍五入会得 Z = 61
    [InlineData(37, 37.0, 37, 60)]
    [InlineData(1, 1.0, 1, 60)]
    public void FootHeightIsFlooredAndTheHeightHIsTheHurtBoxTopMeasuredFromTheFeet(int hover, double footHeight, int expectedZ, int expectedHeight)
    {
        RoomCombatSession s = Session(Blob(450));
        MonsterActor m = s.Monsters[0];
        m.SetBaseFloatingHeight(hover);
        m.ActSelf.ForcePosition(450f, 100f, (float)footHeight);
        Assert.Equal(footHeight, m.Z);                       // 前提:出生悬停的怪物此刻的脚底高度就是这个数

        GunnerAimTarget t = Assert.Single(Targets(s));

        Assert.Equal((expectedZ, expectedHeight), (t.Z, t.Height));
        Assert.Equal(m.HeadHeight() - expectedZ, t.Height);  // 同一个关系式,另写一遍:h = 头顶高度 − 取整后的脚底高度
    }

    [Fact]
    public void AMonsterWhoseStandingAnimationHasNoHurtBoxGetsHeightZeroAndNeverThrows()
    {
        RoomCombatSession s = Session(GunnerAimKit.Spawn(GunnerShapedFixture.BareMonsterCode, 450), GunnerAimKit.Spawn(GunnerShapedFixture.BareMonsterCode, 480));
        GunnerAimKit.Place(s.Monsters[1], 480, 100, 50);

        List<GunnerAimTarget> targets = Targets(s);

        // 头顶高度读不到受击框时退化成 0 + 脚底高度,减去脚底高度得 h = 0:站在地上与悬在 50 的都是 0(不抛、不是负数)
        Assert.Equal(new[] { (0, 0), (0, 50) }, targets.Select(t => (t.Height, t.Z)).ToArray());
    }

    // ------------------------------------------------------------------ [width]:半宽、半深

    [Theory]
    // [width] 的两个数 → (半宽, 半深) = 各自 ÷ 2(整数除法,向零):第一个数是宽(半宽),第二个数是深(半深)
    [InlineData(new[] { 71, 33 }, 35, 16)]
    [InlineData(new[] { 40, 20 }, 20, 10)]
    [InlineData(new[] { 1, 1 }, 0, 0)]
    [InlineData(new[] { 2, 3 }, 1, 1)]
    [InlineData(new[] { 100, 7 }, 50, 3)]
    [InlineData(new[] { 0, 0 }, 0, 0)]
    [InlineData(new[] { 51 }, 25, 25)]                   // 只写一个数:最大值取最小值,宽与深都是它
    public void HalfWidthAndHalfDepthAreTheTwoWidthNumbersEachHalvedTowardZero(int[] width, int expectedHalfWidth, int expectedHalfDepth)
    {
        RoomCombatSession s = Session(Blob(450));

        GunnerAimTarget t = RoomCombatSession.ToAimTarget(s.Monsters[0], WidthDef(width), 0);

        Assert.Equal((expectedHalfWidth, expectedHalfDepth), (t.HalfWidth, t.HalfDepth));
    }

    [Fact]
    public void WithoutAReadableDefinitionTheDefaultWidthFortyAndTwentyApplies()
    {
        RoomCombatSession s = Session(Blob(450));

        GunnerAimTarget t = RoomCombatSession.ToAimTarget(s.Monsters[0], null, 0);

        Assert.Equal((20, 10), (t.HalfWidth, t.HalfDepth));
    }

    [Fact]
    public void TheSessionReadsEachMonstersOwnDefinitionByItsCode()
    {
        RoomCombatSession s = Session(
            GunnerAimKit.Spawn(GunnerShapedFixture.WideMonsterCode, 450),
            Blob(480),
            GunnerAimKit.Spawn(GunnerShapedFixture.BareMonsterCode, 510));

        List<GunnerAimTarget> targets = Targets(s);

        // 第二种怪物 [width] 71 与 33 → (35, 16);迷你怪物与第三种怪物缺省 → (20, 10);受击框的高度各自是 60、60、0
        Assert.Equal(new[] { (35, 16, 60), (20, 10, 60), (20, 10, 0) }, targets.Select(t => (t.HalfWidth, t.HalfDepth, t.Height)).ToArray());
        Assert.Equal(GunnerShapedFixture.WideMobWidth / 2, targets[0].HalfWidth);
        Assert.Equal(GunnerShapedFixture.WideMobDepth / 2, targets[0].HalfDepth);
    }

    // ------------------------------------------------------------------ 敌对、已死

    [Theory]
    // 怪物的队号覆盖([SET TEAM],null = 没改过,怪物缺省 100)、主角的队号 → 是否敌对:队号不同才敌对
    [InlineData(null, 0, true)]
    [InlineData(null, 100, false)]
    [InlineData(0, 0, false)]
    [InlineData(7, 0, true)]
    [InlineData(100, 100, false)]
    [InlineData(0, 100, true)]
    public void AMonsterIsHostileExactlyWhenItsTeamDiffersFromTheHeros(int? teamOverride, int heroTeam, bool expected)
    {
        RoomCombatSession s = Session(Blob(450));
        MonsterActor m = s.Monsters[0];
        if (teamOverride.HasValue)
        {
            m.SetActTeam(teamOverride.Value);
        }

        GunnerAimTarget t = RoomCombatSession.ToAimTarget(m, null, heroTeam);

        Assert.Equal(expected, t.Hostile);
    }

    [Fact]
    public void TheSessionTreatsDefaultMonstersAsHostileAndTeamsThatShareTheHerosTeamAsNot()
    {
        RoomCombatSession s = Session(Blob(450), Blob(480), Blob(510));
        s.Monsters[1].SetActTeam(0);                         // 主角种类的缺省队号 0:同队
        s.Monsters[2].SetActTeam(5);                         // 别的队:敌对

        List<GunnerAimTarget> targets = Targets(s);

        Assert.Equal(new[] { true, false, true }, targets.Select(t => t.Hostile).ToArray());
    }

    [Fact]
    public void ADeadMonsterIsFlaggedDeadInEveryLateStageAndStaysInTheTable()
    {
        RoomCombatSession s = Session(Blob(450), Blob(480));
        MonsterActor dead = s.Monsters[0];
        dead.ActSelf.SetHp(0);
        var phases = new HashSet<MonsterPhase>();
        var flags = new List<bool>();

        for (int i = 0; i < 160; i++)
        {
            s.Update(10, 0, 0, false, false);
            phases.Add(dead.Phase);
            List<GunnerAimTarget> targets = Targets(s);
            Assert.Equal(2, targets.Count);                  // 死了的怪物仍在表里(由 GunnerAutoAim 按标志跳过)
            flags.Add(targets[0].Dead);
            Assert.False(targets[1].Dead);                   // 旁边那只活着的始终不是已死
        }

        Assert.Contains(MonsterPhase.Dying, phases);         // 前提:这一段确实走过倒下阶段与消失阶段
        Assert.Contains(MonsterPhase.Gone, phases);
        Assert.All(flags, f => Assert.True(f));
        Assert.Equal(0, dead.Hp);
    }

    [Fact]
    public void ALivingMonsterIsNeverDeadWhateverItDoes()
    {
        RoomCombatSession s = Session(Blob(450));

        for (int i = 0; i < 100; i++)
        {
            s.Update(10, 0, 0, false, false);
            Assert.False(Assert.Single(Targets(s)).Dead);
        }
    }

    // ------------------------------------------------------------------ 表的组装:只放怪物、顺序、现建、编号

    [Fact]
    public void TheTableHasMonstersOnlyInTheSessionsMonsterOrderNotSortedByPosition()
    {
        RoomCombatSession s = Session(Blob(600), Blob(400), Blob(500));

        List<GunnerAimTarget> targets = Targets(s);

        Assert.Equal(new[] { 600, 400, 500 }, targets.Select(t => t.X).ToArray());           // 会话怪物表的顺序,不按距离排
        Assert.Equal(s.Monsters.Select(m => m.Index).ToArray(), targets.Select(t => t.Id).ToArray());
        Assert.Equal(3, targets.Select(t => t.Id).Distinct().Count());                          // 编号两两不同
        Assert.Equal(targets.Select(t => t.Id).ToArray(), Targets(s).Select(t => t.Id).ToArray());   // 再建一次,编号不变(稳定)
    }

    [Fact]
    public void BreakableObjectsAreNotInTheTableOnlyTheMonstersAre()
    {
        RoomCombatSession s = _w.CreateSessionWithCrates(_w.NewHeroWearing(_w.Fx.ShotGuns[0]), new[] { 350, 400 }, 450, 500);

        List<GunnerAimTarget> targets = Targets(s);

        Assert.Equal(2, s.Breakables.Count);                 // 前提:房里确实摆着两个可破坏的木桶
        Assert.Equal(new[] { 450, 500 }, targets.Select(t => t.X).ToArray());                // 表里只有两只怪物
    }

    [Fact]
    public void ARoomWithoutMonstersGivesAnEmptyTable()
    {
        RoomCombatSession s = Session();

        Assert.Empty(Targets(s));
    }

    [Fact]
    public void FillingClearsWhatWasInTheBufferAndAlwaysReflectsTheMonstersCurrentState()
    {
        RoomCombatSession s = Session(Blob(450), Blob(480));
        var junk = new GunnerAimTarget(99, 1, 2, 3, 4, 5, 6, true, false);
        var buffer = new List<GunnerAimTarget> { junk, junk, junk, junk, junk };

        s.FillAimTargets(buffer);

        Assert.Equal(new[] { 450, 480 }, buffer.Select(t => t.X).ToArray());                 // 旧内容全清掉
        Assert.DoesNotContain(buffer, t => t.Id == 99);
        Assert.Equal(new[] { false, false }, buffer.Select(t => t.Dead).ToArray());
        s.Monsters[0].ActSelf.SetHp(0);
        s.Monsters[1].SetActTeam(0);

        s.FillAimTargets(buffer);                            // 同一个缓冲区再来一次:状态变了就反映变化(不跨次保留内容)

        Assert.Equal(new[] { (true, true), (false, false) }, buffer.Select(t => (t.Dead, t.Hostile)).ToArray());      // 甲死了(仍敌对)、乙改成同队(活着、不敌对)
    }

    [Fact]
    public void AMonsterThatMovedIsReadAgainEachTimeSoTheTableNeverGoesStale()
    {
        RoomCombatSession s = Session(Blob(450));
        MonsterActor m = s.Monsters[0];
        Assert.Equal(450, Assert.Single(Targets(s)).X);
        GunnerAimKit.Place(m, 470, 90);                      // 第一次 Update 之前还可以摆

        GunnerAimTarget t = Assert.Single(Targets(s));

        Assert.Equal((470, 90), (t.X, t.Y));
    }

    [Fact]
    public void WithoutAnActLibraryThereIsNoHeroActEntityYetTheHeroTeamStillComesFromTheDefaultRule()
    {
        // 房间会话平时接着 .act 程序库(主角有自己的 .act 实体);撤掉之后没有这个实体,组装目标表要借一份临时的来读主角队号(默认规则:主角种类 = 0),不能抛
        RoomCombatSession s = Session(Blob(450), Blob(480));
        Assert.NotNull(s.HeroEntity);                         // 前提:平时是接着的
        s.AttachActs(null);
        Assert.Null(s.HeroEntity);
        s.Monsters[1].SetActTeam(0);                          // 乙与主角同队

        List<GunnerAimTarget> first = Targets(s);
        List<GunnerAimTarget> second = Targets(s);            // 第二次:借来的那一份已经有了,答案一样

        Assert.Equal(new[] { true, false }, first.Select(t => t.Hostile).ToArray());
        Assert.Equal(new[] { true, false }, second.Select(t => t.Hostile).ToArray());
    }

    [Fact]
    public void MappingANullMonsterIsAnArgumentError()
    {
        Assert.Throws<ArgumentNullException>(() => RoomCombatSession.ToAimTarget(null, null, 0));
    }
}
