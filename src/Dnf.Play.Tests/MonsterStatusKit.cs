using System.Globalization;
using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 MS-1(怪物侧受控状态:冰冻、眩晕)测试共用的零件。全是合成数据:状态表的默认秒数、状态等级与几率都是编的,与原版数据无关。
/// <list type="bullet">
/// <item><see cref="Table"/>:冰冻、眩晕的默认时长来自"威力 1 按等级插值"(<see cref="ActiveStatusFormulas.BaseDurationMs"/>:状态最高等级 11,
/// 冰冻一级 2 秒到满级 4 秒、眩晕一级 3 秒到满级 6 秒;1 级 → 冰冻 2000、眩晕 3000 毫秒,6 级(差 5/10)→ 冰冻 3000、眩晕 4500 毫秒);等级差修正的三个比率缺省全 0(不改概率与时长,期望值干净)。
/// 怪物吃表里的默认时长要减半(<see cref="ActiveStatusFormulas.MonsterObjectType"/>):1 级眩晕 3000 − 1500 = 1500 毫秒、冰冻 2000 − 1000 = 1000 毫秒;6 级眩晕 2250、冰冻 1500。</item>
/// <item><see cref="Arena"/>:<see cref="RoomCombatTests.Arena"/> 的迷你房间(主角站在 (300, 100) 朝右不动、怪物按横坐标摆在同一深度、追击主角),装好状态表;每一步 10 毫秒。</item>
/// <item><see cref="Sig"/>:一个怪物此刻的逐步指纹(位置、阶段与阶段计时、AI 时钟、动画帧与路径、出招序号):受控的怪物这些一个也不该变。</item>
/// </list>
/// </summary>
internal static class MonsterStatusKit
{
    /// <summary>一步的毫秒数(与 <see cref="RoomCombatTests.Arena"/> 的 <c>Steps</c> 一致)。</summary>
    public const int StepMs = 10;

    /// <summary>
    /// 合成状态表:冰冻、眩晕的"威力 1"(默认时长的秒数)一级值与满级值;状态最高等级 11。缺省冰冻 2 → 4 秒、眩晕 3 → 6 秒;
    /// 起止都给 0 就是"表里没有默认时长"(槽里没写时长的状态不生效)。
    /// </summary>
    public static ActiveStatusTable Table(float freezeStart = 2f, float freezeEnd = 4f, float stunStart = 3f, float stunEnd = 6f, float levelRateForProb = 0f,
        float levelRateForPower = 0f, float levelAbsoluteRate = 0f)
    {
        var power1 = new float[ActiveStatusTable.KindCount * 2];
        power1[(int)ActiveStatusKind.Freeze * 2] = freezeStart;
        power1[(int)ActiveStatusKind.Freeze * 2 + 1] = freezeEnd;
        power1[(int)ActiveStatusKind.Stun * 2] = stunStart;
        power1[(int)ActiveStatusKind.Stun * 2 + 1] = stunEnd;
        return ActiveStatusTable.Synthetic(11, new int[ActiveStatusTable.KindCount], power1, new float[ActiveStatusTable.KindCount * 2], null, 1f, 1f, 400,
            levelRateForProb, levelRateForPower, levelAbsoluteRate);
    }

    /// <summary>
    /// 一个状态槽(缺省:必中、状态等级 1、持续 300 毫秒)。缺省等级是 1 而不是 0:状态等级不大于 0 的槽对怪物不生效(MS-1-F2 R3,N-14),
    /// 等级 0 的槽只用在专门钉这条规则的测试里(显式传 <c>level: 0</c>)。合成状态表的等级差比率缺省全 0,所以等级 1 不改几率与时长。
    /// </summary>
    public static ActiveStatusEntry Entry(ActiveStatusKind kind, float chance = ActiveStatusFormulas.CertainProbability, int level = 1, int duration = 300)
    {
        return ActiveStatusEntry.Create(kind, chance, level, duration);
    }

    /// <summary>
    /// 房间里按横坐标摆怪(y = 100),主角在 (300, 100) 不动;怪物追击主角(<paramref name="frozen"/> 为假)。血量给得很大,不会被误杀。
    /// <paramref name="table"/> 缺省装 <see cref="Table"/>;传 <c>null</c> 并把 <paramref name="installTable"/> 设为假就不装表。
    /// </summary>
    public static RoomCombatTests.Arena Arena(int[] monsterXs, bool frozen = false, int monsterLevel = 1, bool boss = false, int hp = 100000, ActiveStatusTable table = null,
        bool installTable = true, int seed = 1, HeroStrikeInfo[] strikes = null)
    {
        var spawns = new List<(int X, int Y)>();
        foreach (int x in monsterXs)
        {
            spawns.Add((x, 100));
        }
        var arena = new RoomCombatTests.Arena(spawns, strikes, hp: hp, frozen: frozen, seed: seed, monsterLevel: monsterLevel, monsterBoss: boss);
        if (installTable)
        {
            arena.Session.UseStatuses(table ?? Table());
        }
        return arena;
    }

    private static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>一个怪物此刻的指纹:位置、阶段与阶段计时、AI 时钟、动画帧与路径、出招序号(受控的怪物逐步比对,一个也不该变)。</summary>
    public static string Sig(MonsterActor m)
    {
        return string.Join("|", F(m.X), F(m.Y), F(m.Z), m.Phase, m.PhaseMs, m.AiClockMs, m.CurrentFrame, m.CurrentAnimationPath, m.AttackIndex);
    }

    /// <summary>推进 <paramref name="steps"/> 步(主角不动、不按键)。</summary>
    public static void Run(RoomCombatSession s, int steps)
    {
        for (int i = 0; i < steps; i++)
        {
            s.Update(StepMs, 0, 0, false, false);
        }
    }

    /// <summary>
    /// 带冰冻列表的虚构持有物(弹药制增益,S05 的形状):技能数据的 [level info] 只有一行 { 弹药, 0, 0, <paramref name="level"/>, <paramref name="chance"/>, <paramref name="duration"/> },
    /// 规格里的列表按顺序登记冰冻等级(列 3)、冰冻几率(列 4)、冰冻持续(列 5)——列号是编的,只用来区分三列各取各的。
    /// </summary>
    public static GunnerHolding FreezingHolding(int chance, int level, int duration, int ammo = 5, int skillId = GunnerWireKit.AmmoSkillA)
    {
        var spec = new GunnerHoldingSpec("X1", 0, 0, 1, AdditionalPercentKind.Physical, 2, ConditionalRateTarget.Monster, true, 951, 0,
            list: new[]
            {
                new UnwiredColumn(false, 3, UnwiredCategory.FreezeLevel),
                new UnwiredColumn(false, 4, UnwiredCategory.FreezeChance),
                new UnwiredColumn(false, 5, UnwiredCategory.FreezeDuration),
            });
        SkillDef def = GunnerBuffKit.Def(skillId, 1, new[] { 100 }, new[] { 1 }, new[] { 100 }, new[] { 0 }, new[] { new[] { ammo, 0, 0, level, chance, duration } });
        return GunnerHolding.Create(spec, skillId, 1, def, 0, null);
    }
}

/// <summary>
/// 脚本化的随机源:按给定顺序吐 [0, 1) 的数并计数,吐完之后一直重复最后一个。用来钉"每个槽抽一个数、没有载荷不抽、抽的顺序"这类规则
/// (会话的怪物侧随机线换成它:<see cref="RoomCombatSession.MonsterStatusRandom"/>)。
/// </summary>
internal sealed class ScriptedRandom : Random
{
    private readonly double[] _values;

    public ScriptedRandom(params double[] values)
    {
        _values = values.Length == 0 ? new[] { 0.0 } : values;
    }

    /// <summary>已经抽了几个数。</summary>
    public int Draws { get; private set; }

    public override double NextDouble()
    {
        double value = _values[Math.Min(Draws, _values.Length - 1)];
        Draws++;
        return value;
    }
}
