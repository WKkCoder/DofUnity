using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 自动瞄准接线(M3b-2b):控制器把"位置"变成整数的方式——地面链用主角中心、跳射用出生点,每个坐标各自向下取整(指挥官定,【占位】),不是四舍五入、也不是向上取整。
/// <para>
/// 变异自检翻出的缺口:会话级测试里主角与出生点的 X、Y 都是整数,取整方式怎么变答案都一样。这里把查询点放在 k + 0.75(小数位 .75:四舍五入与向上取整都得 k + 1)上,
/// 并且只挑"向下取整(k)与向上取整(k + 1)给出不同答案"的 k——挑的时候用纯函数 <see cref="GunnerAutoAim"/> 在整数查询点上逐个核对,
/// 所以这个测试不依赖任何手算的数:取整方式一变,控制器的答案就变成 k + 1 的那个,与 k 的不同。每个坐标轴单独扫(另两个坐标取整数),一次只检验一轴。
/// 世界是合成的(<see cref="GunShotSpec.WithAimMonsters"/>):主角朝右;怪物都悬在半空(受击框顶 60、瞄准点 = 脚底 + 40),让修正落在夹取范围之内、对位置敏感。
/// </para>
/// </summary>
public class GunnerAimQueryPointTests : IDisposable
{
    /// <summary>几只悬在不同高度、深度与距离上的怪物(都在 x ≥ 430:链刚起步的头几步里挥击 1 的近战框够不到它们)。</summary>
    private const string Room = "430,100,50;450,106,80;470,94,20;500,100,60;520,112,40;560,100,90;480,75,45;540,135,70";

    private readonly GunnerAimKit.Worlds _worlds = new GunnerAimKit.Worlds();

    public void Dispose()
    {
        _worlds.Dispose();
    }

    /// <summary>每个轴上至少要有几个"取整方式不同答案不同"的位置,测试才算有对象(少了说明摆的世界不够敏感,不是产品的问题)。</summary>
    private const int MinSensitive = 3;

    // ------------------------------------------------------------------ 地面链:主角中心的 X 与 Y

    private RoomCombatSession ReadyGround(int job, int gun)
    {
        RoomCombatSession s = _worlds.Build(job, gun, Room);
        s.SkillsHeld = SkillKeys.Attack;
        s.Update(10, 0, 0, true, false);                       // 按下攻击键:地面链的方案落下,上/下射的基准俯仰就绪
        s.Update(10, 0, 0, false, false);
        Assert.NotNull(s.GroundUpBasePitch);                   // 前提
        Assert.NotNull(s.GroundDownBasePitch);
        Assert.All(s.Monsters, m => Assert.True(m.IsAlive));   // 前提:头两步里没有怪物被打死(表还是摆好的那张)
        return s;
    }

    private static (GroundStance Stance, int Yaw, int Pitch) GroundAnswer(RoomCombatSession s, TownHero hero, int x, int y, int z, int dirX, int dirY, bool finisher)
    {
        var table = new List<GunnerAimTarget>();
        s.FillAimTargets(table);
        GunnerAimPick p = GunnerAutoAim.Pick(table, x, y, z, hero.FacingLeft, s.AimFemale, dirX, dirY, finisher, s.GroundUpBasePitch, s.GroundDownBasePitch);
        return (p.Pose == GunnerAimPose.Down ? GroundStance.Down : GroundStance.Up, p.Yaw, p.Pitch);
    }

    [Theory]
    [InlineData(2, 0, 0, 0, false)]                            // 男、第 0 把枪、不按方向键(上下都试)
    [InlineData(2, 0, 1, 0, false)]                            // 朝向方向键(只试上)
    [InlineData(2, 0, 0, 0, true)]                             // 终结弹步的选择
    [InlineData(5, 2, 0, 0, false)]                            // 女、第 2 把枪
    public void TheGroundQueryPointFloorsTheHeroXOnItsOwn(int job, int gun, int dirX, int dirY, bool finisher)
    {
        RoomCombatSession s = ReadyGround(job, gun);
        TownHero hero = s.Hero;
        var controller = (GunnerAimController)s.GroundShotAim;
        hero.Place(300, 100, false, HeroMotion.Rest, 0);          // 把链中止、站稳朝右;下面的扫描只改"问的坐标",不挪主角
        var sensitive = new List<int>();
        for (int k = -120; k < 430; k++)                          // 含负坐标:向下取整与向零截断只在负数上不同
        {
            if (!GroundAnswer(s, hero, k, 100, 0, dirX, dirY, finisher).Equals(GroundAnswer(s, hero, k + 1, 100, 0, dirX, dirY, finisher)))
            {
                sensitive.Add(k);
            }
        }
        Assert.True(sensitive.Count >= MinSensitive, "取整方式敏感的 X 位置只有 " + sensitive.Count + " 个");
        Assert.True(sensitive.Any(k => k < 0), "负坐标上没有敏感位置");

        foreach (int k in sensitive)
        {
            hero.Place(k + 0.75, 100, false, HeroMotion.Rest, 0);
            GroundStanceChoice got = controller.ChooseStance(hero, dirX, dirY, finisher);

            Assert.Equal(GroundAnswer(s, hero, k, 100, 0, dirX, dirY, finisher), (got.Stance, got.YawCorrection, got.PitchCorrection));      // 向下取整 = k
            Assert.NotEqual(GroundAnswer(s, hero, k + 1, 100, 0, dirX, dirY, finisher), (got.Stance, got.YawCorrection, got.PitchCorrection)); // 不是四舍五入或向上取整的 k + 1
        }
    }

    [Theory]
    [InlineData(2, 0, 0, 0, false)]
    [InlineData(2, 0, 1, 0, false)]
    [InlineData(2, 0, 0, 0, true)]
    [InlineData(5, 2, 0, 0, false)]
    public void TheGroundQueryPointFloorsTheHeroYOnItsOwn(int job, int gun, int dirX, int dirY, bool finisher)
    {
        RoomCombatSession s = ReadyGround(job, gun);
        TownHero hero = s.Hero;
        var controller = (GunnerAimController)s.GroundShotAim;
        hero.Place(300, 100, false, HeroMotion.Rest, 0);
        var sensitive = new List<int>();
        for (int k = 50; k < 160; k++)                            // 深度窗口只有目标深度上下约 18 像素,负深度上不会有敏感位置(也到不了)
        {
            if (!GroundAnswer(s, hero, 300, k, 0, dirX, dirY, finisher).Equals(GroundAnswer(s, hero, 300, k + 1, 0, dirX, dirY, finisher)))
            {
                sensitive.Add(k);
            }
        }
        Assert.True(sensitive.Count >= MinSensitive, "取整方式敏感的 Y 位置只有 " + sensitive.Count + " 个");

        foreach (int k in sensitive)
        {
            hero.Place(300, k + 0.75, false, HeroMotion.Rest, 0);
            GroundStanceChoice got = controller.ChooseStance(hero, dirX, dirY, finisher);

            Assert.Equal(GroundAnswer(s, hero, 300, k, 0, dirX, dirY, finisher), (got.Stance, got.YawCorrection, got.PitchCorrection));
            Assert.NotEqual(GroundAnswer(s, hero, 300, k + 1, 0, dirX, dirY, finisher), (got.Stance, got.YawCorrection, got.PitchCorrection));
        }
    }

    [Theory]
    [InlineData(2, 0, 0, 0, false)]
    [InlineData(2, 0, 1, 0, false)]
    [InlineData(5, 2, 0, 0, true)]
    public void TheGroundQueryPointFloorsTheHeroZOnItsOwn(int job, int gun, int dirX, int dirY, bool finisher)
    {
        // 地面链里主角总站在地上(Z 恰好是 0),控制器对 Z 的取整只有"直接问它、主角在空中"时才看得出来:让主角起跳,在空中每一步直接问一次
        RoomCombatSession s = ReadyGround(job, gun);
        TownHero hero = s.Hero;
        var controller = (GunnerAimController)s.GroundShotAim;
        hero.Place(300, 100, false, HeroMotion.Rest, 0);          // 把链中止、站稳
        s.SkillsHeld = SkillKeys.None;
        s.Update(10, 0, 0, false, true);                          // 起跳

        int airborne = 0;
        int sensitiveRound = 0;                                   // 小数位 ≥ .5 且向上取整的答案与向下取整的不同:四舍五入与向上取整都会答错
        int sensitiveCeil = 0;                                    // 小数位 > 0 且向上取整的答案与向下取整的不同:向上取整会答错
        for (int i = 0; i < 1500; i++)
        {
            s.Update(1, 0, 0, false, false);                      // 一毫秒一步:跳起来的 Z 每步只变不到一个像素,小数位采得足够密
            double z = hero.Z;
            if (z <= 0)
            {
                continue;
            }
            airborne++;

            int fz = (int)Math.Floor(z);
            var want = GroundAnswer(s, hero, 300, 100, fz, dirX, dirY, finisher);
            GroundStanceChoice got = controller.ChooseStance(hero, dirX, dirY, finisher);
            Assert.Equal(want, (got.Stance, got.YawCorrection, got.PitchCorrection));

            if (z != fz && !GroundAnswer(s, hero, 300, 100, fz + 1, dirX, dirY, finisher).Equals(want))
            {
                sensitiveCeil++;
                if (z - fz >= 0.5)
                {
                    sensitiveRound++;
                }
            }
        }

        Assert.True(airborne >= 200, "主角在空中的步数只有 " + airborne);                  // 前提:真的跳起来了
        Assert.True(sensitiveRound >= 3, "四舍五入会答错的步数只有 " + sensitiveRound);
        Assert.True(sensitiveCeil >= 3, "向上取整会答错的步数只有 " + sensitiveCeil);
    }

    // ------------------------------------------------------------------ 跳射:出生点的 X、Y、Z

    private RoomCombatSession ReadyJump(int job, int gun, out GunnerAimController controller)
    {
        RoomCombatSession s = _worlds.Build(job, gun, Room);
        controller = (GunnerAimController)s.AirShotAim;        // 台子会用间谍把换件口包起来:先把缺省装的控制器拿在手里,之后直接问它
        var rig = new GunnerAimKit.JumpRig(s);
        rig.Run(GunnerAimKit.JumpRig.AttackStep + 1);          // 起跳、空中按下攻击键:跳射的方案落下,基准俯仰就绪
        Assert.NotNull(s.JumpBasePitch);                       // 前提
        Assert.All(s.Monsters, m => Assert.True(m.IsAlive));
        return s;
    }

    private static (int Pitch, int Yaw) JumpAnswer(RoomCombatSession s, TownHero hero, int x, int y, int z)
    {
        var table = new List<GunnerAimTarget>();
        s.FillAimTargets(table);
        GunnerAimFound f = GunnerAutoAim.FindTarget(table, !hero.FacingLeft, x, y, z, s.JumpBasePitch.Value, GunnerAutoAim.NoBest);
        return (f.Pitch, f.Yaw);                                // 没找到时两个都是 0
    }

    /// <summary>三个坐标里的哪一个带 .75 小数位(另两个取整数)。</summary>
    public enum Axis
    {
        X,
        Y,
        Z,
    }

    private static (int X, int Y, int Z) Point(Axis axis, int k, int fixedX, int fixedY, int fixedZ)
    {
        return axis switch
        {
            Axis.X => (k, fixedY, fixedZ),
            Axis.Y => (fixedX, k, fixedZ),
            _ => (fixedX, fixedY, k),
        };
    }

    [Theory]
    [InlineData(2, 0, Axis.X)]
    [InlineData(2, 0, Axis.Y)]
    [InlineData(2, 0, Axis.Z)]
    [InlineData(5, 2, Axis.X)]
    [InlineData(5, 2, Axis.Y)]
    [InlineData(5, 2, Axis.Z)]
    public void TheJumpQueryPointFloorsEachMuzzleCoordinateOnItsOwn(int job, int gun, Axis axis)
    {
        RoomCombatSession s = ReadyJump(job, gun, out GunnerAimController air);
        TownHero hero = s.Hero;

        // 另两个坐标的取值:每个轴各扫一遍,另两轴在几组整数里换着取,凑够"取整方式不同答案不同"的位置
        int[] xs = { 300, 330, 360 };
        int[] ys = { 94, 100, 106 };
        int[] zs = { 30, 50, 70, 90, 110 };
        var sensitive = new List<(int X, int Y, int Z)>();                  // 这一点上取 k 与取 k + 1 的答案不同;轴上的值是 k
        (int lo, int hi) = axis switch
        {
            Axis.X => (-120, 430),
            Axis.Y => (50, 160),
            _ => (-60, 160),
        };
        foreach (int fx in axis == Axis.X ? new[] { 0 } : xs)
        {
            foreach (int fy in axis == Axis.Y ? new[] { 0 } : ys)
            {
                foreach (int fz in axis == Axis.Z ? new[] { 0 } : zs)
                {
                    for (int k = lo; k < hi; k++)
                    {
                        (int ax, int ay, int az) = Point(axis, k, fx, fy, fz);
                        (int bx, int by, int bz) = Point(axis, k + 1, fx, fy, fz);
                        if (!JumpAnswer(s, hero, ax, ay, az).Equals(JumpAnswer(s, hero, bx, by, bz)))
                        {
                            sensitive.Add((ax, ay, az));
                        }
                    }
                }
            }
        }
        Assert.True(sensitive.Count >= MinSensitive, "取整方式敏感的位置只有 " + sensitive.Count + " 个");
        if (axis == Axis.Z || (axis == Axis.X && gun == 0))                // 负坐标上也有敏感位置(向下取整 ≠ 向零截断;深度的窗口太窄、第 2 把枪的基准俯仰太陡,那两处摆不出来)
        {
            Assert.Contains(sensitive, p => (axis == Axis.X ? p.X : p.Z) < 0);
        }

        foreach ((int x, int y, int z) in sensitive)
        {
            double mx = axis == Axis.X ? x + 0.75 : x;
            double my = axis == Axis.Y ? y + 0.75 : y;
            double mz = axis == Axis.Z ? z + 0.75 : z;
            var release = new AirShotRelease(1, 1, gun, mx, my, mz);
            (int bx, int by, int bz) = axis switch
            {
                Axis.X => (x + 1, y, z),
                Axis.Y => (x, y + 1, z),
                _ => (x, y, z + 1),
            };

            double pitch = air.PitchCorrectionDegrees(hero, release);
            double yaw = air.YawCorrectionDegrees(hero, release);

            (int wantPitch, int wantYaw) = JumpAnswer(s, hero, x, y, z);
            Assert.Equal(((double)wantPitch, (double)wantYaw), (pitch, yaw));                                  // 向下取整
            (int otherPitch, int otherYaw) = JumpAnswer(s, hero, bx, by, bz);
            Assert.NotEqual(((double)otherPitch, (double)otherYaw), (pitch, yaw));                             // 不是四舍五入或向上取整的那个
        }
    }
}
