using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5a 的会话级测试台:<see cref="GunShotSpec.WithAttackSkills"/> 的合成世界里,联网枪手(职业 2 或 5)穿一把合成枪、经服务端技能树学会两个技能(S58 进键 A、S33 进键 S),
/// 用职业档案的生产路径造副本房间会话(与联网副本宿主同一个入口,技能槽由默认登记表建,所以测的是真登记),主角站在 (300, 100) 朝右。
/// 每一步 10 毫秒;<see cref="Tick"/> 一步的输入:技能键(刚按下)、攻击键(刚按下与按着)、方向键、跳跃键。
/// </summary>
internal sealed class AttackRig : IDisposable
{
    /// <summary>主角出生点(与 <see cref="GunnerLookWorld.CreateSession"/> 一致)。</summary>
    public const double StartX = 300;

    public const double StartY = 100;

    private AttackRig(GunnerLookWorld world, RoomCombatSession session, HeroProgress progress)
    {
        World = world;
        S = session;
        Progress = progress;
    }

    public GunnerLookWorld World { get; }

    public RoomCombatSession S { get; }

    public HeroProgress Progress { get; }

    public TownHero Hero => S.Hero;

    /// <summary>已经走过的步数(0 起;最近一步的步号是 <c>Steps - 1</c>)。</summary>
    public int Steps { get; private set; }

    public HeroSkillSlot Slot58 => S.Skills.SlotOfSkill(AttackSkillData.S58Id);

    public HeroSkillSlot Slot33 => S.Skills.SlotOfSkill(AttackSkillData.S33Id);

    public HeroSkillSlot SlotBuff => S.Skills.SlotOfSkill(AttackSkillData.S21Id);

    public HeroSkillSlot Slot30 => S.Skills.SlotOfSkill(AttackSkillData.S30Id);

    public HeroSkillSlot Slot31 => S.Skills.SlotOfSkill(AttackSkillData.S31Id);

    /// <param name="job">枪手系职业号(2 或 5)。</param>
    /// <param name="gun">合成枪的下标(<see cref="GunnerShapedFixture.ShotGuns"/>,0 到 4);负数不穿枪。</param>
    /// <param name="monsterXs">怪物的横坐标(站在主角同一深度 y = 100)。</param>
    /// <param name="learn">为假时不学这两个技能(技能栏是空的)。</param>
    /// <param name="learnBuff">为真时另学一个 M4 的限时增益 S21(键 D)。</param>
    /// <param name="learnS30">为真时另学 S30(键 F),等级 <paramref name="level30"/>。</param>
    /// <param name="vitals">主角有没有生命魔法(MP 要有才测得出耗蓝);为假时没有。</param>
    /// <param name="spec">合成世界的规格,缺省 <see cref="GunShotSpec.WithAttackSkills"/>。</param>
    /// <param name="quickGun">为真时穿带攻速的快枪(要用 <see cref="GunShotSpec.WithAttackSkillsAndAttackSpeed"/> 的世界)。</param>
    /// <param name="sync">M5c-1:自己给的服务端技能树(<see cref="SpecialShotData.Sync"/>);给了就不用上面的 learn 系列参数摆技能(<paramref name="learn"/> 为假时仍然不学)。</param>
    /// <param name="map">M5b-1:房间地图,缺省是 <see cref="GunnerLookWorld.EmptyMap()"/>(主角站的 y = 100 在通行表外,一步也走不动);测水平位移的给 <see cref="GunnerLookWorld.WalkableMap"/>。</param>
    /// <param name="learnS31">M5b-1:为真时另学 S31(键 G),等级 <paramref name="level31"/>;可以不学 S30 单独学它(测"被借的 S30 没学会")。</param>
    /// <param name="damageModel">M5b-1:为真时战斗会话走原版伤害公式(<see cref="GunnerLookWorld"/> 的同名选项;出身与白名单增益只在公式路径里看得见);缺省为假(占位伤害,数字与以前逐位一致)。</param>
    public static AttackRig Create(int job, int gun = 0, int[] monsterXs = null, int level58 = 2, int level33 = 2, bool learn = true, bool vitals = true,
        GunShotSpec spec = null, bool quickGun = false, bool learnBuff = false, bool learnS30 = false, int level30 = 2, OnlineSkillSyncData sync = null,
        RoomMap map = null, bool learnS31 = false, int level31 = 2, bool damageModel = false)
    {
        var world = new GunnerLookWorld(spec ?? GunShotSpec.WithAttackSkills, job, damageModel: damageModel);
        try
        {
            GunnerShapedFixture.LookItem weapon = quickGun ? world.Fx.ShotGunQuick : gun < 0 ? null : world.Fx.ShotGuns[gun];
            HeroProgress progress = weapon == null ? world.NewHero() : world.NewHeroWearing(weapon);
            if (learn)
            {
                OnlineSkillSyncReport report = progress.ApplyOnlineSkills(sync ?? AttackSkillData.Sync(level58, level33, learnBuff, learnS30, level30, learnS31, level31));
                Assert.True(report.Applied, "合成的技能同步数据没有落下");
            }
            RoomCombatSession session = map == null
                ? world.CreateSession(progress, vitals, monsterXs ?? Array.Empty<int>())
                : world.CreateSessionOn(map, progress, vitals, monsterXs ?? Array.Empty<int>());
            return new AttackRig(world, session, progress);
        }
        catch
        {
            world.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        World.Dispose();
    }

    /// <summary>走一步(10 毫秒)。</summary>
    public void Tick(SkillKeys cast = SkillKeys.None, bool press = false, bool held = false, int dirX = 0, int dirY = 0, bool jump = false)
    {
        S.SkillsHeld = held ? SkillKeys.Attack : SkillKeys.None;
        S.Update(10, dirX, dirY, press, jump, cast);
        Steps++;
    }

    /// <summary>空走 <paramref name="steps"/> 步(没有任何输入;<paramref name="held"/> 为真时攻击键一直按着,但没有刚按下的边沿)。</summary>
    public void Idle(int steps, bool held = false)
    {
        for (int i = 0; i < steps; i++)
        {
            Tick(held: held);
        }
    }

    /// <summary>
    /// 一直走到 <paramref name="done"/> 成立为止(最多 <paramref name="cap"/> 步),返回走了几步;到上限还不成立就让测试失败(防死循环)。
    /// </summary>
    public int RunUntil(Func<bool> done, int cap = 600)
    {
        int n = 0;
        while (!done())
        {
            Assert.True(n < cap, "走了 " + cap + " 步条件还没成立");
            Tick();
            n++;
        }
        return n;
    }

    /// <summary>此刻主角身上的 MP。</summary>
    public int Mp => S.Vitals.Mp;

    /// <summary>
    /// 放一次技能并逐步观测:第 0 步按下 <paramref name="key"/>,共走 <paramref name="steps"/> 步;返回起手那一步算好的结束时刻(没进入技能状态为 -1)、
    /// 技能对象第一次出现的步号(没有为 -1)、主角离开技能状态的步号(没离开为 -1)、以及走完之后的计数。
    /// </summary>
    public SkillTimeline Cast(SkillKeys key, int steps = 120)
    {
        int spawn = -1;
        int end = -1;
        double endMs = -1;
        int firstHit = -1;
        for (int i = 0; i < steps; i++)
        {
            Tick(i == 0 ? key : SkillKeys.None);
            if (i == 0)
            {
                endMs = Hero.SkillStateEndMs;
            }
            if (spawn < 0 && S.HeroObjects.Count > 0)
            {
                spawn = i;
            }
            if (firstHit < 0 && S.Hits > 0)
            {
                firstHit = i;
            }
            if (end < 0 && i > 0 && Hero.Motion != HeroMotion.Skill)
            {
                end = i;
            }
        }
        return new SkillTimeline(endMs, spawn, end, firstHit, S.HeroObjectsSpawned, S.Hits, S.HeroObjectHits);
    }

    /// <summary>此刻的一份"观测签名":主角动作、动画帧、技能对象数、命中数、每个怪物的位置、血量与阶段(用来逐步比对两个世界的行为是否逐位一致)。</summary>
    public string Signature()
    {
        return string.Join("|", Hero.Motion, Hero.CurrentFrame, S.HeroObjects.Count, S.Hits, S.HeroObjectHits, string.Join(",", S.Monsters.Select(m => m.X.ToString("F2") + ":" + m.Hp + ":" + m.Phase)));
    }

    /// <summary>怪物的血量低于上限(挨过打)的横坐标。</summary>
    public int[] HitMonsterXs()
    {
        return S.Monsters.Where(m => m.Hp < AttackSkillData.MonsterHp).Select(m => (int)m.X).OrderBy(x => x).ToArray();
    }

    /// <summary>第一个怪物挨的总伤害(上限 − 现血量)。</summary>
    public int DamageTaken(int monsterIndex = 0)
    {
        return AttackSkillData.MonsterHp - S.Monsters[monsterIndex].Hp;
    }
}

/// <summary>
/// 一次放技能的观测(<see cref="AttackRig.Cast"/>):<c>EndMs</c> 是起手那一步算好的状态结束时刻(<see cref="TownHero.SkillStateEndMs"/>),
/// <c>SpawnStep</c> 技能对象第一次出现的步号(0 起,没有 -1),<c>EndStep</c> 主角离开技能状态的步号,<c>FirstHitStep</c> 第一次命中的步号。
/// </summary>
internal readonly record struct SkillTimeline(double EndMs, int SpawnStep, int EndStep, int FirstHitStep, int Spawned, int Hits, int ObjectHits);
