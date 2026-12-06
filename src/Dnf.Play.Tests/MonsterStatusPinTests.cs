using System.Text;
using Dnf.Game;
using Dnf.Render;
using Kit = Dnf.Play.Tests.MonsterStatusKit;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 MS-1 的新行为钉子(不是基点回归):装了状态表之后,S33 眩晕技能命中、S05 冰冻持有物的子弹命中给怪物挂上受控状态,
/// 受控的怪物停住、到点恢复。每个场景按逐步状态指纹(含怪物的受控标志与剩余毫秒)钉成"可读计数 + 摘要",是现在这版代码的行为:
/// 以后谁改了怪物推进、命中结算或载荷折叠,这里先红,再去看是有意的还是误伤。
/// 与 <see cref="MonsterStatusBaselineTests"/> 的区别:那一类在基点源码上录过、必须一直不变;这一类是本批新行为的当前值,改了要有意识地同步改钉子。
/// 录制办法同那一类:设 <c>MS1_RECORD</c> 为文件路径再跑,追加"键 TAB 记录"。全是合成数据(S33 眩晕列与冰冻持有物的数值都是编的)。
/// </summary>
public sealed class MonsterStatusPinTests
{
    // <PIN-VALUES>
    private static readonly Dictionary<string, string> Pins = new Dictionary<string, string>
    {
        ["N-S05-freeze-job2"] = "hits=20;total=558;kills=0;rolls=16;controlledSteps=563;maxRemaining=800;hp=999442,1000000;fp=c8ca4dfba5cb9aa2",
        ["N-S05-freeze-job5"] = "hits=24;total=669;kills=0;rolls=19;controlledSteps=577;maxRemaining=800;hp=999331,1000000;fp=11f38f9f734a8df9",
        ["N-S33-chance0-job2"] = "hits=1;total=169;kills=0;rolls=0;controlledSteps=0;maxRemaining=0;hp=999831,1000000;fp=0a1dde0dd7bb860e",
        ["N-S33-stun-job2"] = "hits=1;total=169;kills=0;rolls=1;controlledSteps=80;maxRemaining=800;hp=999831,1000000;fp=c743267f7bf4864f",
        ["N-S33-stun-job5"] = "hits=1;total=169;kills=0;rolls=1;controlledSteps=80;maxRemaining=800;hp=999831,1000000;fp=c743267f7bf4864f",
    };
    // </PIN-VALUES>

    private static void Pin(string key, string observed)
    {
        string record = Environment.GetEnvironmentVariable("MS1_RECORD");
        if (!string.IsNullOrEmpty(record))
        {
            File.AppendAllText(record, key + "\t" + observed + "\n");
            return;
        }
        Assert.True(Pins.TryGetValue(key, out string expected), "这个场景没有钉子:" + key);
        Assert.Equal(expected, observed);
    }

    private const int Steps = 600;

    private static string Run(AttackRig rig, Func<int, (SkillKeys Cast, bool Press, bool Held)> input)
    {
        RoomCombatSession s = rig.S;
        var lines = new List<string>();
        int controlledSteps = 0;
        int maxRemaining = 0;
        for (int i = 0; i < Steps; i++)
        {
            (SkillKeys cast, bool press, bool held) = input(i);
            rig.Tick(cast, press, held);
            var b = new StringBuilder(MonsterStatusBaselineTests.Line(s));
            bool any = false;
            foreach (MonsterActor m in s.Monsters)
            {
                b.Append(" | c ").Append(m.ControlLocked ? 1 : 0).Append(' ').Append((int)m.ControlKind).Append(' ').Append(MonsterStatusBaselineTests.F(m.ControlRemainingMs));
                any |= m.ControlLocked;
                maxRemaining = Math.Max(maxRemaining, (int)m.ControlRemainingMs);
            }
            controlledSteps += any ? 1 : 0;
            lines.Add(b.ToString());
        }
        return "hits=" + s.Hits + ";total=" + s.TotalDamage + ";kills=" + s.Kills + ";rolls=" + s.MonsterStatusRolls + ";controlledSteps=" + controlledSteps
            + ";maxRemaining=" + maxRemaining + ";hp=" + string.Join(",", s.Monsters.Select(m => m.Hp)) + ";fp=" + MonsterStatusBaselineTests.Digest(lines);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void TheStunSkillWithACertainChanceStopsTheMonstersItHitsAndTheyResumeOnTime(int job)
    {
        using AttackRig rig = AttackRig.Create(job, 0, new[] { 350, 450 }, spec: GunShotSpec.WithAttackSkillsStun(1000, 0, 800));
        rig.S.UseStatuses(Kit.Table());
        SkillKeys s33 = rig.Slot33.Key;
        Pin("N-S33-stun-job" + job, Run(rig, i => (i == 3 ? s33 : SkillKeys.None, false, false)));
    }

    [Fact]
    public void TheStunSkillWithAZeroChanceNeverRollsAndNeverStopsAnyone()
    {
        using AttackRig rig = AttackRig.Create(2, 0, new[] { 350, 450 }, spec: GunShotSpec.WithAttackSkillsStun(0, 0, 800));
        rig.S.UseStatuses(Kit.Table());
        SkillKeys s33 = rig.Slot33.Key;
        string result = Run(rig, i => (i == 3 ? s33 : SkillKeys.None, false, false));
        Assert.Contains("rolls=0;controlledSteps=0;", result);
        Pin("N-S33-chance0-job2", result);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void TheBulletsOfAFreezingHoldingFreezeTheMonstersTheyHitAndTheyResumeOnTime(int job)
    {
        using AttackRig rig = AttackRig.Create(job, 0, new[] { 400, 520 }, learn: false);
        rig.S.UseStatuses(Kit.Table());
        rig.S.Buffs.LoadHolding(Kit.FreezingHolding(1000, 0, 800, ammo: 50));
        Pin("N-S05-freeze-job" + job, Run(rig, i => (SkillKeys.None, i % 30 == 0, i < 360)));
    }
}
