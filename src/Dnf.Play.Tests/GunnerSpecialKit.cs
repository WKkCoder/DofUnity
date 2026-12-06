using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5c-1 地面链"特殊射击"的主角一侧测试台:直接驱动一个站着的主角(<see cref="GunnerShapedFixture.CreateHero"/>)、手工给的开枪方案(<see cref="GroundShotPlan"/>)
/// 与手工写的特殊射击方案(<see cref="SpecialShotPlan"/>),不经过会话、技能簿与枪资料表。每步默认 10 毫秒;期望的步号全是手算的字面数(见各测试的注释)。
/// 世界里的两段普攻动画(<see cref="GunnerShapedFixture.Attack1Delays"/>、<see cref="GunnerShapedFixture.Attack2Delays"/>):挥击 1 三帧(起点 0、100、200 毫秒),
/// 挥击 2 七帧(起点 0、100、300、350、400、450、500 毫秒,最后一帧是第 6 帧);换弹两帧共 90 + 130 = 220 毫秒。
/// </summary>
internal sealed class SpecialChainRig
{
    /// <summary>随手写的特殊射击技能号(链只认编号,不认技能表)。</summary>
    public const int Skill = 77;

    public const int OtherSkill = 78;

    /// <summary>
    /// 一步的观测:<c>Step</c> 是接着起手之后数的步号(第一次 <see cref="Step"/> 是 0);<c>Gs</c> 链此刻所处的步;<c>Active</c> 链在走;<c>Special</c> 是特殊链;
    /// <c>Releases</c> 累计放行次数、<c>ReleaseSkill</c> 最近一次放行记下的特殊技能号;<c>Count</c> 计数器;<c>Frame</c> 动画帧号;<c>Swing</c> 挥击号;<c>StrikeFrom</c> 近战判定起算帧。
    /// </summary>
    public readonly record struct Snap(int Step, GroundShotStep Gs, bool Active, bool Special, long Releases, int ReleaseSkill, GroundShotStep ReleaseStep, int ReleaseNumber, int Count,
        int Buffer, HeroMotion Motion, int Frame, long Swing, int StrikeFrom, double X, bool FacingLeft, string File);

    public readonly TownHero Hero;

    public GroundShotPlan Plan;

    public bool Held;

    /// <summary>方案委托被问了几次。</summary>
    public int PlanAsked;

    public readonly List<Snap> Log = new List<Snap>();

    public readonly List<int> GateAsked = new List<int>();

    public Func<int, bool> GateAnswer = _ => true;

    public readonly List<(int DirX, int DirY, bool Finisher)> StanceAsked = new List<(int, int, bool)>();

    /// <summary>选姿势委托回的偏航修正(整数度;缺省 0,改了以后下一次选择才读到)。</summary>
    public int StanceYaw;

    /// <summary>选姿势委托回的俯仰修正(整数度;缺省 0)。</summary>
    public int StancePitch;

    private int _step = -1;

    /// <param name="attachGate">为假时不挂取消闸门(缺省:链里什么都不放行)。</param>
    /// <param name="attackChr">非空:普攻两段换成那份角色脚本的 [attack motion](动画沿用夹具里的几份);空:主角色脚本的两段。</param>
    public SpecialChainRig(GunnerLookWorld w, GroundShotPlan plan, bool facingLeft = false, bool attachGate = true, string attackChr = null, bool attachPlan = true)
    {
        Plan = plan;
        Hero = w.Fx.CreateHero(500, 100, facingLeft, HoldFramePolicy.Placeholder);
        if (attackChr != null)
        {
            Hero.LoadAttackMotions(w.Assets, attackChr);
        }
        if (attachPlan)
        {
            Hero.GroundShotPlanSource = _ =>
            {
                PlanAsked++;
                return Plan;
            };
        }
        Hero.GroundShotAttackHeld = () => Held;
        if (attachGate)
        {
            Hero.ShotCancelGate = id =>
            {
                GateAsked.Add(id);
                return GateAnswer(id);
            };
        }
        Hero.GroundShotStanceSource = (hero, dirX, dirY, finisher) =>
        {
            StanceAsked.Add((dirX, dirY, finisher));
            return new GroundStanceChoice(GroundStance.Up, StanceYaw, StancePitch);
        };
    }

    /// <summary>走一步(缺省 10 毫秒),记一条观测。</summary>
    public Snap Step(int dirX = 0, int dirY = 0, bool attack = false, bool jump = false, double deltaMs = 10)
    {
        _step++;
        Hero.Update(deltaMs, dirX, dirY, attack, jump);
        var snap = new Snap(_step, Hero.GroundShotStep, Hero.GroundShotActive, Hero.GroundShotSpecialActive, Hero.GroundShotReleases, Hero.GroundShotReleaseSpecialSkillId,
            Hero.GroundShotReleaseStep, Hero.GroundShotReleaseNumber, Hero.GroundShotCount, Hero.GroundShotBuffered, Hero.Motion, Hero.CurrentFrame, Hero.SwingNumber,
            Hero.StrikeFirstFrame, Hero.X, Hero.FacingLeft, Hero.AttackMotionFile);
        Log.Add(snap);
        return snap;
    }

    /// <summary>接着已经走过的步数,再走 <paramref name="steps"/> 步(没有任何输入;<see cref="Held"/> 是攻击键的电平)。</summary>
    public void Run(int steps, bool held = false)
    {
        Held = held;
        for (int i = 0; i < steps; i++)
        {
            Step();
        }
    }

    /// <summary>按 <paramref name="press"/>(步号 → 这一步是否按下攻击键)走 <paramref name="steps"/> 步。</summary>
    public void RunWithPresses(int steps, Func<int, bool> press, bool held = false)
    {
        Held = held;
        int start = _step + 1;
        for (int i = start; i < start + steps; i++)
        {
            Step(attack: press(i));
        }
    }

    /// <summary>此刻之后(包括下一步)的步号。</summary>
    public int NextStep => _step + 1;

    /// <summary>起一轮普通链:站立时按一下攻击键(会话里的"普攻起手")并走一步,返回那一步的观测;之后用 <see cref="Run"/> 接着走。</summary>
    public Snap StartNormalChain(bool held = true)
    {
        Held = held;
        Snap s = Step(attack: true);
        Assert.True(Hero.GroundShotActive);
        Assert.False(Hero.GroundShotSpecialActive);
        return s;
    }

    /// <summary>已经走过的观测里,链第一次进入 <paramref name="step"/> 的步号;没进过返回 -1。</summary>
    public int FirstStepIn(GroundShotStep step, int from = 0)
    {
        foreach (Snap s in Log)
        {
            if (s.Step >= from && s.Gs == step)
            {
                return s.Step;
            }
        }
        return -1;
    }

    /// <summary>放行发生的步号(累计放行次数在这一步增加)。</summary>
    public List<int> ReleaseSteps()
    {
        var steps = new List<int>();
        long previous = 0;
        foreach (Snap s in Log)
        {
            if (s.Releases > previous)
            {
                steps.Add(s.Step);
            }
            previous = s.Releases;
        }
        return steps;
    }

    /// <summary>链第一次从"在走"变成"没在走"的步号(回站立);一直在走返回 -1。</summary>
    public int StandStep()
    {
        bool seenActive = false;
        foreach (Snap s in Log)
        {
            if (s.Active)
            {
                seenActive = true;
            }
            else if (seenActive)
            {
                return s.Step;
            }
        }
        return -1;
    }
}
