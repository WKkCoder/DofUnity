using System.Reflection;
using Dnf.Game;
using Dnf.Play;
using Dnf.Play.Tests;
using Dnf.Render;

namespace Dnf.Client.Tests;

/// <summary>
/// 神枪手线 G-1 第 9 步补充:联网副本建房函数里"按档案造一间房"的私有小帮手 <c>OnlineDungeonRoomBuilder.TryJobSession</c>。
/// 读不出基础外观(造房回调返回 null)或造的时候出了意外,各写一行只含职业号与枚举词的 <c>profile=off</c> 日志、返回 null(调用方退回老路径,不让进副本失败);
/// 造出来了就原样返回、不写日志。整局测试(<see cref="OnlineJobCombatLoopbackTests"/>)走得到"读不出基础外观"那一支,
/// 抛异常那一支在合成数据里造不出来,所以用反射直接调这个私有帮手(与本项目里别的白盒测试同一做法)。
/// </summary>
public sealed class OnlineJobCombatBuilderTests
{
    private static RoomCombatSession TryJobSession(Func<RoomCombatSession> create, int combatJob, List<string> lines)
    {
        MethodInfo method = typeof(OnlineDungeonRoomBuilder).GetMethod(
            "TryJobSession", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);
        return (RoomCombatSession)method.Invoke(null, new object[] { create, combatJob, (Action<string>)lines.Add });
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_create_callback_that_returns_null_gives_null_and_one_base_unavailable_line(int job)
    {
        var lines = new List<string>();

        Assert.Null(TryJobSession(() => null, job, lines));

        Assert.Equal(
            new[] { "DNF_ONLINE stage=dungeon event=jobcombat job=" + job + " profile=off reason=base_unavailable" },
            lines);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_create_callback_that_throws_gives_null_and_one_line_with_only_the_exception_type_name(int job)
    {
        var lines = new List<string>();

        // 异常的内容(可能带路径一类)不进日志,只留类型名
        Assert.Null(TryJobSession(() => throw new InvalidOperationException("不能出现在日志里的细节"), job, lines));

        Assert.Equal(
            new[] { "DNF_ONLINE stage=dungeon event=jobcombat job=" + job + " profile=off reason=problem_InvalidOperationException" },
            lines);
    }

    [Fact]
    public void A_session_that_was_built_is_returned_as_is_without_any_line()
    {
        JobCombatProfile profile = JobCombatProfile.For(JobCombatProfile.GunnerJob);
        using var data = new GunnerShapedFixture(profile.ChrPath, profile.JobTag, profile.EquipRoot, false, null, JobCombatProfile.GunnerJob);
        RoomCombatSession built = DemoCombat.CreateJobSession(
            data.Assets, GunnerShapedFixture.RoomMapPath, JobCombatProfile.GunnerJob, heroVitals: false);
        Assert.NotNull(built);
        var lines = new List<string>();

        RoomCombatSession returned = TryJobSession(() => built, JobCombatProfile.GunnerJob, lines);

        Assert.Same(built, returned);
        Assert.Empty(lines);
    }

    [Fact]
    public void A_missing_or_throwing_log_sink_never_breaks_the_fallback()
    {
        MethodInfo method = typeof(OnlineDungeonRoomBuilder).GetMethod(
            "TryJobSession", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);

        // 没有日志出口、日志出口自己抛异常:都照样返回 null(造房失败不能因为日志而变成进副本失败)
        Assert.Null(method.Invoke(null, new object[] { (Func<RoomCombatSession>)(() => null), JobCombatProfile.GunnerJob, null }));
        Assert.Null(method.Invoke(null, new object[]
        {
            (Func<RoomCombatSession>)(() => null), JobCombatProfile.GunnerJob, (Action<string>)(_ => throw new InvalidOperationException("log sink broke")),
        }));
        Assert.Null(method.Invoke(null, new object[]
        {
            (Func<RoomCombatSession>)(() => throw new InvalidOperationException("x")), JobCombatProfile.GunnerJob,
            (Action<string>)(_ => throw new InvalidOperationException("log sink broke")),
        }));
    }

    // ------------------------------------------------------------------ 多房间工厂:起始房间按档案造,出口、等级进度、出生点与朝向原样交过去

    private static HeroProgress SyntheticProgress()
    {
        var expTable = new ExpTable(new[] { 1000, 3000, 6000, 12000, 25000, 50000 });
        var spTable = new SpTable(new[] { 0, 10, 20, 30, 40, 50, 60 });
        return new HeroProgress(expTable, spTable, CharacterGrowth.Parse(null), MobRewardTable.Placeholder(expTable), ExpRates.Neutral, level: 1);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void The_multi_room_factory_builds_the_start_room_from_the_job_profile_and_hands_exits_progress_and_spawn_point_on(int job)
    {
        // 整局测试里多房间的起始房间造出来后没有出口、会被丢掉(合成数据没有出口物件),看不到它的内容;
        // 这里换一份带出口物件的合成副本定义,直接调建房函数给多房间状态机的工厂(OnlineMultiRoomSetup.CreateRoom),看它造出来的起始房间
        JobCombatProfile profile = JobCombatProfile.For(job);
        using var data = new GunnerShapedFixture(profile.ChrPath, profile.JobTag, profile.EquipRoot, false, null, job);
        HeroProgress progress = SyntheticProgress();
        var lines = new List<string>();
        MethodInfo build = typeof(OnlineDungeonRoomBuilder).GetMethod("BuildMultiRoom", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(build);
        DungeonRoomPool pool = DungeonRoomPool.ReadFor(data.Assets, GunnerShapedFixture.GatedDungeonPath);
        var setup = (OnlineMultiRoomSetup)build.Invoke(null, new object[]
        {
            data.Assets, GunnerShapedFixture.GatedDungeonPath, pool, progress, 1, true, DemoHero.StarterWeapon, (Action<string>)lines.Add, job,
        });
        Assert.NotNull(setup);
        DungeonMaze maze = Assert.Single(setup.Mazes);
        var entry = new OnlineRoomEntry(0, 0, 0, GunnerShapedFixture.GatedMapId, null, GateSide.Right, maze, 1);
        RoomMonsterSpawn[] plan = { HostedRoomFixture.Spawn(GunnerShapedFixture.MonsterCode, 360) };

        RoomCombatSession session = setup.CreateRoom(entry, map => plan);

        Assert.NotNull(session);
        Assert.Empty(lines);                                                        // 没有退回老路径(退回会写 profile=off)
        Assert.Equal(job, session.CombatJob);
        Assert.Equal(job, session.Character.Job);
        Assert.Same(progress, session.Progress);
        Assert.NotNull(session.Vitals);                                             // 建房函数的 damageOn 传到了战斗会话
        Assert.Equal(new[] { GateSide.Left, GateSide.Right }, session.Room.Content.Gates.Select(g => g.Side).ToArray());   // 左墙、右边通向首领格的出口
        DemoRoom.DefaultSpawn(RoomMap.Read(data.Assets, GunnerShapedFixture.GatedMapPath), out double x, out double y);
        Assert.NotEqual(x, y);                                                      // 横纵坐标不同,对调了才看得出来
        Assert.Equal((x, y), (session.Hero.X, session.Hero.Y));
        Assert.False(session.Hero.FacingLeft);                                      // 起始房间主角朝右
        Assert.Single(session.Monsters);
    }
}
