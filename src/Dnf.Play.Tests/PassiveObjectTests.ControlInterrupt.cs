using Dnf.Game;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 MS-1-F2 R4:自定义动作(住在出招阶段里,<see cref="MonsterActor.InCustomAction"/>)同样被受控打断——
/// 与普通的一招一样:受控的第一步回到站立,不算"自己放完"(<see cref="MonsterActor.CustomActionsFinished"/> 不加)、不进攻击冷却、不加出招次数;
/// 受控期间停在站立的起点,到期之后重新决定。怪物与 .act 是合成的(f_custnow:出招第 1 帧脚本切进自定义动作 A;f_custstay:站立动画第 1 帧脚本切进 A),
/// 主角站在 (300, 100),怪物站在 (340, 100),出招后的冷却是 1500 毫秒,每步 10 毫秒。普通出招的打断见 <see cref="MonsterActorControlledTests"/>。
/// </summary>
public partial class PassiveObjectTests
{
    [Fact]
    public void ACustomActionSwitchedIntoFromAnAttackIsInterruptedByControlAndTheMonsterAttacksAgainWithoutACooldown()
    {
        using var arena = new ActArena("f_custnow", useVitals: false);
        MonsterActor m = arena.Monster;
        Assert.True(arena.Until(() => m.InCustomAction) > 0);                       // 前提:出招第 1 帧脚本把它切进自定义动作 A
        Assert.Equal(MonsterPhase.Attack, m.Phase);
        Assert.Equal(1, m.SwingNumber);
        long ai0 = m.AiClockMs;
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(MonsterStatusKit.Entry(ActiveStatusKind.Stun, duration: 300), MonsterStatusKit.Table(), 0.0));

        arena.Steps(1);                                                             // 受控第一步:自定义动作被打断,回到站立
        Assert.Equal(MonsterPhase.Wait, m.Phase);
        Assert.False(m.InCustomAction);
        Assert.Equal(-1, m.CurrentCustomIndex);
        Assert.Equal(StayAniPath, m.CurrentAnimationPath);
        Assert.Equal(0, m.PhaseMs);
        Assert.Equal(ai0, m.AiClockMs);                                             // 这一步怪物自己的时钟没走
        Assert.Equal(1, m.SwingNumber);                                             // 不算出完招、也不是新的一招
        Assert.Equal((1, 0), (m.CustomActionsStarted, m.CustomActionsFinished));    // 被打断的不算"自己放完"

        arena.Steps(28);                                                            // 第 29 步:仍受控,一动不动
        Assert.True(m.ControlLocked);
        Assert.Equal((MonsterPhase.Wait, 0L, ai0, 1L), (m.Phase, m.PhaseMs, m.AiClockMs, m.SwingNumber));
        arena.Steps(1);                                                             // 第 30 步:到期
        Assert.False(m.ControlLocked);
        Assert.Equal((MonsterPhase.Wait, 0L, ai0), (m.Phase, m.PhaseMs, m.AiClockMs));

        arena.Steps(1);                                                             // 到期之后的第一步:重新决定,马上出新的一招(被打断的没有启动冷却)
        Assert.Equal(MonsterPhase.Attack, m.Phase);
        Assert.Equal(2, m.SwingNumber);
        Assert.Equal(StrikeAniPath, m.CurrentAnimationPath);                        // 新的一招从头放出招动画
        Assert.Equal(0, m.PhaseMs);
        Assert.Equal(ai0 + 10, m.AiClockMs);
    }

    [Fact]
    public void ACustomActionSwitchedIntoFromStandingIsInterruptedByControlToo()
    {
        using var arena = new ActArena("f_custstay", useVitals: false);
        MonsterActor m = arena.Monster;
        Assert.True(arena.Until(() => m.Phase == MonsterPhase.Attack) > 0);         // 先自己出完第 0 招
        Assert.True(arena.Until(() => m.Phase == MonsterPhase.Wait) > 0);
        Assert.True(arena.Until(() => m.InCustomAction) > 0);                       // 前提:站立动画第 1 帧脚本把它切进自定义动作 A
        Assert.Equal(1, m.SwingNumber);
        arena.Steps(3);                                                             // 站立族的运行器在出招的头一步里被换下,之后才被控(紧接着的一步就被控的边角见报告)
        Assert.True(m.InCustomAction);
        int finishedBefore = m.CustomActionsFinished;
        int startedBefore = m.CustomActionsStarted;
        Assert.Equal(ActiveStatusApply.Applied, m.ApplyStatus(MonsterStatusKit.Entry(ActiveStatusKind.Freeze, duration: 300), MonsterStatusKit.Table(), 0.0));

        arena.Steps(1);
        Assert.Equal(MonsterPhase.Wait, m.Phase);                                   // 站立里切进来的自定义动作也是出招阶段:同样被打断
        Assert.False(m.InCustomAction);
        Assert.Equal(StayAniPath, m.CurrentAnimationPath);
        Assert.Equal(finishedBefore, m.CustomActionsFinished);                      // 不算放完
        Assert.Equal(1, m.SwingNumber);
        arena.Steps(29);
        Assert.False(m.ControlLocked);                                              // 30 步:到期
        Assert.False(m.InCustomAction);

        // 到期之后站立从头起:站立动画第 1 帧(100 毫秒)脚本又把它切进自定义动作(与它第一次切进去同样的拍数)
        int again = arena.Until(() => m.InCustomAction);
        Assert.InRange(again, 8, 13);
        Assert.Equal(startedBefore + 1, m.CustomActionsStarted);
        Assert.Equal(1, m.SwingNumber);                                             // 自定义动作不算出招
    }
}
