using System.Reflection;
using Dnf.Play;
using Dnf.Play.Tests;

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
}
