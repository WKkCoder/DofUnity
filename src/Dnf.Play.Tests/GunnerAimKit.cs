using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 自动瞄准接线(M3b-2b)的会话级测试共用的小工具:摆怪物、包住会话当前瞄准实现的"间谍"(记下每次被问的现场与结果,再原样转交)、站着按住攻击键开火的小台子、读一个目标的字段元组。
/// 世界都是合成的(<see cref="GunShotSpec"/>、<see cref="GunnerShapedFixture"/>:迷你怪物受击框 x 从 −10 起宽 40、y 从 −6 起深 12、z 从 0 起高 60,所以站立时头顶高度 60;
/// 缺省 [width] 40 与 20 → 半宽 20、半深 10;生命值 1,挨一发就死);主角站在 (300, 100) 朝右;每步 10 毫秒。
/// 期望值是手算的,或来自独立的 Python 参考模型(私有,不入库)按同一份规则算出的整数,各用例的注释里写着是怎么得来的。
/// </summary>
internal static class GunnerAimKit
{
    /// <summary>男性枪手的职业号。</summary>
    public const int MaleJob = 2;

    /// <summary>女性枪手的职业号。</summary>
    public const int FemaleJob = 5;

    /// <summary>一个站在 (<paramref name="x"/>, 100) 的缺省迷你怪物的出生点。</summary>
    public static RoomMonsterSpawn Spawn(int code, int x, int y = 100)
    {
        return HostedRoomFixture.Spawn(code, x, y);
    }

    /// <summary>
    /// 把怪物摆到 (<paramref name="x"/>, <paramref name="y"/>),<paramref name="z"/> 大于 0 时悬在那个高度上(出生悬停,<see cref="MonsterActor.SetBaseFloatingHeight"/>)。
    /// 只能在会话第一次 Update 之前摆:之后的位置要过可走区域检查,摆不到可走区之外;没动过的怪物不会自己走开(没有生命值的主角不会被它们盯上)。
    /// </summary>
    public static void Place(MonsterActor m, double x, double y, double z = 0)
    {
        if (z >= 1)
        {
            m.SetBaseFloatingHeight((int)z);
        }
        m.ActSelf.ForcePosition((float)x, (float)y, (float)z);
    }

    /// <summary>一个目标的全部九个字段(顺序同 <see cref="GunnerAimTarget"/> 的构造函数),用来在断言里一眼对表。</summary>
    public static (int Id, int X, int Y, int Z, int Height, int HalfWidth, int HalfDepth, bool Hostile, bool Dead) Fields(GunnerAimTarget t)
    {
        return (t.Id, t.X, t.Y, t.Z, t.Height, t.HalfWidth, t.HalfDepth, t.Hostile, t.Dead);
    }

    /// <summary>
    /// 地面链每次"选并存"被问到的现场:第几步、方向键、终结弹标志,以及自动瞄准给出的结果(姿势 + 两个整数修正)。
    /// </summary>
    public readonly record struct Selection(int Step, int DirX, int DirY, bool Finisher, GroundStance Stance, int Yaw, int Pitch);

    /// <summary>跳射每次被问俯仰修正或水平修正的现场:放行信息里的第几发、出生点,以及返回的修正。</summary>
    public readonly record struct AirQuery(bool IsPitch, int Hand, int Number, double MuzzleX, double MuzzleY, double MuzzleZ, double Value);

    /// <summary>
    /// 包住会话当前的 <see cref="RoomCombatSession.GroundShotAim"/> 与 <see cref="RoomCombatSession.AirShotAim"/>(缺省装配的自动瞄准实现),把每次调用记下来,再原样转交、结果不改。
    /// 同时证明两个换件口的 setter 照常可以换件(换成这个间谍之后会话照样走它)。
    /// </summary>
    public sealed class Spy : IGroundShotAim, IAirShotAim
    {
        private readonly IGroundShotAim _ground;
        private readonly IAirShotAim _air;

        public Spy(RoomCombatSession session)
        {
            _ground = session.GroundShotAim;
            _air = session.AirShotAim;
            session.GroundShotAim = this;
            session.AirShotAim = this;
        }

        /// <summary>台子在每次 Update 之前填的当前步号。</summary>
        public int Step { get; set; }

        public List<Selection> Selections { get; } = new List<Selection>();

        /// <summary>地面一发打出去之后的回调(放行信息、子弹)。</summary>
        public List<(GroundShotRelease Release, HeroProjectile Shot)> GroundFires { get; } = new List<(GroundShotRelease, HeroProjectile)>();

        public List<AirQuery> AirQueries { get; } = new List<AirQuery>();

        public List<(AirShotRelease Release, HeroProjectile Shot)> AirFires { get; } = new List<(AirShotRelease, HeroProjectile)>();

        public GroundStanceChoice ChooseStance(TownHero hero, int dirX, int dirY, bool finisher)
        {
            GroundStanceChoice choice = _ground.ChooseStance(hero, dirX, dirY, finisher);
            Selections.Add(new Selection(Step, dirX, dirY, finisher, choice.Stance, choice.YawCorrection, choice.PitchCorrection));
            return choice;
        }

        public void AfterFire(TownHero hero, GroundShotRelease release, HeroProjectile shot)
        {
            GroundFires.Add((release, shot));
            _ground.AfterFire(hero, release, shot);
        }

        public double PitchCorrectionDegrees(TownHero hero, AirShotRelease release)
        {
            double value = _air.PitchCorrectionDegrees(hero, release);
            AirQueries.Add(new AirQuery(true, release.Hand, release.Number, release.MuzzleX, release.MuzzleY, release.MuzzleZ, value));
            return value;
        }

        public double YawCorrectionDegrees(TownHero hero, AirShotRelease release)
        {
            double value = _air.YawCorrectionDegrees(hero, release);
            AirQueries.Add(new AirQuery(false, release.Hand, release.Number, release.MuzzleX, release.MuzzleY, release.MuzzleZ, value));
            return value;
        }

        public void AfterFire(TownHero hero, AirShotRelease release, HeroProjectile shot)
        {
            AirFires.Add((release, shot));
            _air.AfterFire(hero, release, shot);
        }
    }

    /// <summary>
    /// 站着按住攻击键的小台子(地面链):第 0 步是按下的边沿,之后一直按着;方向键按步号给。每放出一发就记下步号与那颗子弹。
    /// </summary>
    public sealed class GroundRig
    {
        private long _before;

        public GroundRig(RoomCombatSession session)
        {
            S = session;
            Spy = new Spy(session);
            _before = session.HeroShotsFired;             // 台子之前放进去的子弹(比如把子弹表塞满)不算开枪
        }

        public RoomCombatSession S { get; }

        public Spy Spy { get; }

        /// <summary>已经走过的步数(下一步的步号)。</summary>
        public int Steps { get; private set; }

        public List<(int Step, HeroProjectile Shot)> Fired { get; } = new List<(int, HeroProjectile)>();

        /// <summary>每一步结束时主角的存值(选姿势存下的两个整数)与放行快照。</summary>
        public List<(int Step, int AimYaw, int AimPitch, int ReleaseYaw, int ReleasePitch, GroundStance ReleaseStance)> Trace { get; }
            = new List<(int, int, int, int, int, GroundStance)>();

        public void Run(int steps, Func<int, int> dirX = null, Func<int, int> dirY = null)
        {
            for (int n = 0; n < steps; n++)
            {
                int i = Steps++;
                Spy.Step = i;
                S.SkillsHeld = SkillKeys.Attack;
                S.Update(10, dirX?.Invoke(i) ?? 0, dirY?.Invoke(i) ?? 0, i == 0, false);
                TownHero h = S.Hero;
                if (S.HeroShotsFired > _before)
                {
                    Fired.Add((i, S.HeroShots[S.HeroShots.Count - 1]));
                    _before = S.HeroShotsFired;
                }
                Trace.Add((i, h.GroundShotAimYaw, h.GroundShotAimPitch, h.GroundShotReleaseYaw, h.GroundShotReleasePitch, h.GroundShotReleaseStance));
            }
        }
    }
}
