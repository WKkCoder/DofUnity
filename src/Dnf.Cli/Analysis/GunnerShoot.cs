using System.Diagnostics;
using System.Globalization;
using Dnf.Data;
using Dnf.Game;
using Dnf.Play;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Cli.Analysis;

/// <summary>
/// gunner-check shoot:神枪手线 G-2(联网枪手与女枪手在副本里的"跳跃射击"最小子弹)的本机数据核对。
/// 两种用法:
/// <list type="bullet">
/// <item>缺省(核对):对枪资料表(<see cref="GunInfoTable"/>)里的每一种枪,各取一把这个职业能穿、副本里每个动作都画得全的武器(从物品目录里按 [sub type] 挑),
/// 经联网主角进度穿上、用职业档案造副本房间会话(<see cref="DemoCombat.CreateJobSession"/>,与联网副本宿主同一个入口),然后核对:
/// ① 子弹配方读得出(<see cref="HeroProjectileTemplate.Load"/>:速度为正、或 .ptl 没有任何轴的运动而是原地爆发(速度 0,本机数据里手炮的跳射就是这样);寿命为正;子弹动画有帧且至少一帧带攻击框);
/// ② 空房间里起跳、离地后按着攻击键:恰好开一枪(一次跳跃一枪),子弹每一步的位移与配方一致(水平分量按朝向、竖直分量按俯仰角、y 不变、年龄每步加一步长),
///    到寿命、落地(.ptl 写 [vanish] 时)或动画播完就消失、不留在场上,日志行是"没打中"那一行;
/// ③ 怪物站在主角前方:按几组"离地后等几步再开枪 × 怪离多远"试,每个种子都至少有一组打中——打中的那一步怪物挨了一击、总伤害增加、放出伤害数字,
///    子弹同一步消失、之后不再命中,日志行是"打中"那一行。
/// 每个职业 × 每种枪 × <see cref="SeedCount"/> 个种子(从 <c>--seed</c> 起)各跑一遍;任何一项不满足退出码为 1。</item>
/// <item>给了 <c>--play "秒:动作,…"</c>(动作写法同 combat-check,再加 jump):每个职业 × 每种枪各按时间表跑一段(怪物站在前方 <see cref="PlayDistance"/> 像素),
/// 打印开枪、命中与日志行,<c>--shots-at 秒,秒,…</c> 配 <c>--png &lt;前缀&gt;</c> 在这些时刻各写一张 800×600 的 PNG(文件名 前缀-j职业-g枪-秒.png)。这一用法只看画面与过程,不判通过与否(造不出会话、抛异常除外)。</item>
/// </list>
/// 只输出个数、毫秒数与通过与否(速度、俯仰、寿命、伤害这些数来自本机的数据,只在终端看,不要抄进入库的文件);不输出路径、标签名、物品编号与名字。
/// 子弹的飞行手感(枪口位置、开枪时刻、俯仰角的轴与正负号、不随俯仰角旋转的精灵、落地与穿透方式)都是<b>占位</b>,这里验证"数据对得上、飞得和配方一致、打得到、消失得干净",不验证"手感对"。
/// </summary>
internal static class GunnerShoot
{
    /// <summary>探测时每步推进多少毫秒(与会话内部的切片同大:一步一飞,位移才好与配方逐步比)。</summary>
    internal const int StepMs = 10;

    /// <summary>核对时每种枪、每个职业用几个种子(从 <c>--seed</c> 起各加一)。</summary>
    internal const int SeedCount = 3;

    /// <summary>--play 时怪物站在主角前方多少像素。</summary>
    internal const int PlayDistance = 110;

    /// <summary>起跳后最多等多少步主角才离地。</summary>
    private const int MaxJumpSteps = 150;

    /// <summary>开枪后最多看子弹飞多少步(4 秒;比任何寿命都长,飞不完说明消失条件失灵)。</summary>
    private const int MaxFlightSteps = 400;

    /// <summary>落地之前最多再推多少步。</summary>
    private const int MaxLandSteps = 300;

    /// <summary>打中之后再推多少步,看子弹有没有再打一次。</summary>
    private const int AfterHitSteps = 20;

    /// <summary>挑房间时最多看副本房间池里的前多少张普通房间。</summary>
    private const int MaxRoomScan = 24;

    /// <summary>--play 缺省模拟多少秒。</summary>
    private const double DefaultPlaySeconds = 3.0;

    /// <summary>位移比对的容差(像素;两边都是同一个公式,只差浮点误差)。</summary>
    private const double Tolerance = 1e-6;

    private static readonly int[] Jobs = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };

    /// <summary>打中怪物的尝试:离地后再等几步才按攻击键。</summary>
    private static readonly int[] AirWaits = { 0, 10, 25 };

    /// <summary>打中怪物的尝试:怪物站在主角前方多少像素。</summary>
    private static readonly int[] Distances = { 70, 110, 160, 230 };

    private sealed class Tally
    {
        public int Checks;
        public int Failures;

        public void Check(bool ok, string what)
        {
            Checks++;
            if (!ok)
            {
                Failures++;
                Console.WriteLine("  [失败] " + what);
            }
        }
    }

    // ------------------------------------------------------------------ 探测(不依赖数据来源:合成数据的测试也用)

    /// <summary>一颗子弹从开枪到消失的观察(<see cref="Fly"/>)。</summary>
    internal sealed class FlightReport
    {
        /// <summary>起跳后主角离了地(没离地就没法测)。</summary>
        public bool Airborne;

        /// <summary>开枪那一步之后场上恰有一颗子弹、并且多记了一枪。</summary>
        public bool Fired;

        /// <summary>从开枪到落地一直按着攻击键,一共开了几枪(该是 1)。</summary>
        public int Shots;

        /// <summary>开枪那一步起子弹飞了几步(含开枪那一步)。</summary>
        public int Steps;

        /// <summary>开枪之后每一步子弹的位移都与配方一致。</summary>
        public bool Consistent = true;

        /// <summary>第一步不一致发生在第几步(0 是没有)。</summary>
        public int FirstMismatchStep;

        /// <summary>子弹消失了、并且已经不在场上。</summary>
        public bool Vanished;

        /// <summary>消失的原因:寿命、落地、动画播完;都不是时为 null。</summary>
        public string? Cause;

        /// <summary>消失时子弹的年龄(毫秒)。</summary>
        public double EndAgeMs;

        /// <summary>子弹是打中东西才消失的(空房间里不该出现)。</summary>
        public bool Hit;

        /// <summary>过程中会话攒下的开枪日志行。</summary>
        public readonly List<string> Log = new();
    }

    /// <summary>一颗子弹打怪物的观察(<see cref="ShootAtMonster"/>)。</summary>
    internal sealed class HitReport
    {
        public bool Airborne;

        /// <summary>开枪那一步多记了一枪。</summary>
        public bool Fired;

        /// <summary>子弹打中了东西(怪物或物件)。</summary>
        public bool Hit;

        /// <summary>打中的那一步,怪物挨了一击(<see cref="RoomCombatSession.Hits"/> 增加;打中的是物件时为假)。</summary>
        public bool Hurt;

        /// <summary>打中的那一步,总伤害增加了多少。</summary>
        public long Damage;

        /// <summary>打中的那一步放出了伤害数字。</summary>
        public bool Popup;

        /// <summary>打中的那一步之后场上没有这颗子弹了。</summary>
        public bool Gone;

        /// <summary>打中之后再推 <see cref="AfterHitSteps"/> 步,子弹的命中数仍是一次。</summary>
        public bool Once;

        public readonly List<string> Log = new();
    }

    /// <summary>
    /// 在空房间里让主角起跳、离地后第一步按下攻击键并一直按到落地,观察开枪、飞行与消失。
    /// <paramref name="template"/> 是这把枪的子弹配方(逐步位移按它算);会话该是空房间(没有怪物、没有物件挡路)。
    /// </summary>
    internal static FlightReport Fly(RoomCombatSession session, HeroProjectileTemplate template)
    {
        var report = new FlightReport();
        TownHero hero = session.Hero;
        if (!TakeOff(session))
        {
            return report;
        }
        report.Airborne = true;
        int firedBefore = session.HeroShotsFired;
        session.Update(StepMs, 0, 0, true, false);
        report.Fired = session.HeroShotsFired == firedBefore + 1 && session.HeroShots.Count == 1;
        if (report.Fired)
        {
            HeroProjectile shot = session.HeroShots[0];
            double stepX = (shot.FacingLeft ? -1.0 : 1.0) * template.HorizontalSpeed * StepMs / 1000.0;
            double stepZ = template.VerticalSpeed * StepMs / 1000.0;
            report.Steps = 1;
            while (report.Steps < MaxFlightSteps && !shot.Finished)
            {
                double x = shot.X, y = shot.Y, z = shot.Z, age = shot.AgeMs;
                session.Update(StepMs, 0, 0, true, false);
                report.Steps++;
                if (report.Consistent && (Math.Abs(shot.X - x - stepX) > Tolerance || Math.Abs(shot.Z - z - stepZ) > Tolerance
                    || Math.Abs(shot.Y - y) > Tolerance || Math.Abs(shot.AgeMs - age - StepMs) > Tolerance))
                {
                    report.Consistent = false;
                    report.FirstMismatchStep = report.Steps;
                }
            }
            report.Vanished = shot.Finished && session.HeroShots.Count == 0;
            report.Hit = shot.Hit;
            report.EndAgeMs = shot.AgeMs;
            ProjectileTemplate flight = template.Flight;
            if (shot.AgeMs >= flight.LifeMs)
            {
                report.Cause = "寿命";
            }
            else if (template.VanishOnGround && shot.Z <= 0.0)
            {
                report.Cause = "落地";
            }
            else if (flight.DestroyOnAnimationEnd && !flight.Timeline.Loops && shot.AgeMs >= flight.Timeline.TotalMilliseconds)
            {
                report.Cause = "动画播完";
            }
        }
        for (int i = 0; i < MaxLandSteps && hero.Z > 0; i++)
        {
            session.Update(StepMs, 0, 0, true, false);
        }
        report.Shots = session.HeroShotsFired - firedBefore;
        session.DrainGunShotLog(report.Log);
        return report;
    }

    /// <summary>
    /// 让主角起跳、离地后再等 <paramref name="wait"/> 步、按一下攻击键开一枪,看子弹打没打中怪物:打中的那一步怪物挨没挨一击、伤害多少、放没放数字、子弹有没有同一步消失、
    /// 之后再推 <see cref="AfterHitSteps"/> 步有没有再打一次。会话里的怪物要摆在主角前方(朝向一侧)。
    /// </summary>
    internal static HitReport ShootAtMonster(RoomCombatSession session, int wait)
    {
        var report = new HitReport();
        TownHero hero = session.Hero;
        if (!TakeOff(session))
        {
            return report;
        }
        report.Airborne = true;
        for (int i = 0; i < wait && hero.Z > 0; i++)
        {
            session.Update(StepMs, 0, 0, false, false);
        }
        int firedBefore = session.HeroShotsFired;
        int shotHitsBefore = session.HeroShotHits;
        for (int i = 0; i <= MaxFlightSteps; i++)
        {
            int hitsPrev = session.Hits;
            long damagePrev = session.TotalDamage;
            session.Update(StepMs, 0, 0, i == 0, false);
            if (i == 0)
            {
                report.Fired = session.HeroShotsFired == firedBefore + 1;
                if (!report.Fired)
                {
                    return report;
                }
            }
            if (session.HeroShotHits > shotHitsBefore)
            {
                report.Hit = true;
                report.Hurt = session.Hits > hitsPrev;
                report.Damage = session.TotalDamage - damagePrev;
                report.Popup = session.Popups.Any(p => p.AgeMs <= StepMs * 2 && p.Value > 0);
                report.Gone = session.HeroShots.Count == 0;
                break;
            }
            if (session.HeroShots.Count == 0)
            {
                break;
            }
        }
        if (report.Hit)
        {
            for (int i = 0; i < AfterHitSteps; i++)
            {
                session.Update(StepMs, 0, 0, false, false);
            }
            report.Once = session.HeroShotHits == shotHitsBefore + 1;
        }
        session.DrainGunShotLog(report.Log);
        return report;
    }

    /// <summary>按下跳跃键,推到主角离地(最多 <see cref="MaxJumpSteps"/> 步);离了地返回真。</summary>
    private static bool TakeOff(RoomCombatSession session)
    {
        TownHero hero = session.Hero;
        session.Update(StepMs, 0, 0, false, true);
        for (int i = 0; i < MaxJumpSteps && hero.Z <= 0; i++)
        {
            session.Update(StepMs, 0, 0, false, false);
        }
        return hero.Z > 0;
    }

    /// <summary>主角身上穿着的武器的 [sub type](没穿武器返回 -1)。</summary>
    internal static int WornGunKind(TownHero hero)
    {
        if (hero.Outfit == null)
        {
            return -1;
        }
        foreach (AvatarItem item in hero.Outfit.Items)
        {
            if (string.Equals(item.EquipmentType, "[weapon]", StringComparison.OrdinalIgnoreCase))
            {
                return item.SubType;
            }
        }
        return -1;
    }

    // ------------------------------------------------------------------ 命令

    public static int Run(DnfLocation loc, Options opts)
    {
        if (opts.JobFilter >= 0 && !JobCombatProfile.IsGunner(opts.JobFilter))
        {
            throw new UserError("gunner-check 的 --only-job 只能是 2(枪手)或 5(女枪手)");
        }
        bool play = !string.IsNullOrEmpty(opts.Play);
        IReadOnlyList<double> shotTimes = ParseShotTimes(opts, play);
        if (play)
        {
            ParsePlay(opts.Play);
        }

        var watch = Stopwatch.StartNew();
        var tally = new Tally();
        using DnfAssets assets = DnfAssets.Open(loc.DnfDir);
        var data = new GameData(new PvfScriptSource(assets.Pvf));
        string? mapPath = PickRoom(assets, opts.Dungeon, out int monsters);
        tally.Check(mapPath != null, "副本的房间池里挑不出带怪的普通房间");
        GunInfoTable table = data.GunInfo;
        tally.Check(table.Count > 0, "枪资料表读不到或没有行");
        if (mapPath != null && table.Count > 0)
        {
            RoomMonsterSpawn? sample = FirstMonster(assets, mapPath);
            tally.Check(sample != null, "房间的地图读不出可用的怪物");
            if (sample != null)
            {
                var catalog = new ItemCatalog(data);
                var gear = new List<ItemInfo>();
                foreach (int code in catalog.EquipmentCodes())
                {
                    ItemInfo? item = catalog.Get(code);
                    if (item != null && item.IsEquipment)
                    {
                        gear.Add(item);
                    }
                }
                Console.WriteLine("枪的种类 " + table.Count + " 种;装备总数 " + gear.Count + ";房间:怪物 " + monsters + " 只;"
                    + (play ? "按 --play 的时间表" : "种子 " + SeedList(opts.Seed) + ",每种枪每个种子最多试 " + AirWaits.Length * Distances.Length + " 组位置")
                    + ",怪物" + (opts.NoDamage ? "不还手" : "还手"));
                foreach (int job in Jobs)
                {
                    if (opts.JobFilter < 0 || opts.JobFilter == job)
                    {
                        ShootJob(assets, data, table, gear, mapPath, sample.Value, job, opts, play, shotTimes, tally);
                    }
                }
            }
        }
        Console.WriteLine("核对 " + tally.Checks + " 项,失败 " + tally.Failures + " 项(用时 " + watch.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + " 秒)");
        Console.WriteLine(tally.Failures == 0 ? "全部通过" : "有 " + tally.Failures + " 项失败");
        return tally.Failures == 0 ? 0 : 1;
    }

    private static string SeedList(int first)
    {
        return string.Join("、", Enumerable.Range(0, SeedCount).Select(i => (first + i).ToString(CultureInfo.InvariantCulture)));
    }

    private static void ShootJob(DnfAssets assets, GameData data, GunInfoTable table, List<ItemInfo> gear, string mapPath, RoomMonsterSpawn sample, int job, Options opts,
        bool play, IReadOnlyList<double> shotTimes, Tally tally)
    {
        string name = "职业 " + job;
        Console.WriteLine(name + ":");
        JobCombatProfile? profile = JobCombatProfile.For(job);
        AvatarOutfit? baseOutfit = profile?.CreateBaseOutfit(assets);
        tally.Check(profile != null && baseOutfit != null, name + " 没有档案或基础外观读不出");
        if (profile == null || baseOutfit == null)
        {
            return;
        }
        Dictionary<int, ItemInfo> weapons = DrawableWeapons(assets, gear, profile, baseOutfit, out int usable, out int drawable);
        Console.WriteLine("  武器:能穿 " + usable + " 把,副本里每个动作都画得全 " + drawable + " 把,覆盖枪的种类 " + weapons.Count + " 种");
        foreach (GunInfoRow row in table.Rows)
        {
            if (!weapons.TryGetValue(row.SubType, out ItemInfo? weapon))
            {
                tally.Check(false, name + " 枪 " + row.SubType + " 没有这个职业能穿、副本里每个动作都画得全的这种枪");
                continue;
            }
            if (play)
            {
                PlayGun(assets, data, mapPath, sample, job, row, weapon, opts, shotTimes, tally);
            }
            else
            {
                CheckGun(assets, data, mapPath, sample, job, row, weapon, opts, tally);
            }
        }
    }

    /// <summary>这个职业能穿、城镇与副本都画得出来的武器,按 [sub type](枪的种类)各取物品目录里的第一件。</summary>
    private static Dictionary<int, ItemInfo> DrawableWeapons(DnfAssets assets, List<ItemInfo> gear, JobCombatProfile profile, AvatarOutfit baseOutfit, out int usable, out int drawable)
    {
        usable = 0;
        drawable = 0;
        AvatarClass cls = baseOutfit.Class;
        DungeonMotionSet motions = DungeonMotionSet.Read(assets, profile.ChrPath);
        var rule = new DungeonLookRule(assets, cls, motions);
        var result = new Dictionary<int, ItemInfo>();
        foreach (ItemInfo item in gear)
        {
            if (item.Part != EquipmentParts.Weapon || !EquipRules.UsableBy(item, profile.Job))
            {
                continue;
            }
            usable++;
            if (!OnlineLook.TryReadWeapon(assets, cls, item.Path, out AvatarItem? look) || look == null || rule.MissingMotions(look) != 0)
            {
                continue;
            }
            drawable++;
            if (!result.ContainsKey(look.SubType))
            {
                result[look.SubType] = item;
            }
        }
        return result;
    }

    private static RoomMonsterSpawn? FirstMonster(DnfAssets assets, string mapPath)
    {
        try
        {
            RoomMap? map = RoomMap.Read(assets, mapPath);
            if (map != null)
            {
                foreach (RoomMonsterSpawn spawn in map.Monsters)
                {
                    if (!spawn.IsBoss)
                    {
                        return spawn;
                    }
                }
            }
        }
        catch (DnfFormatException)
        {
        }
        return null;
    }

    /// <summary>
    /// 联网主角进度穿上 <paramref name="weapon"/>(角色列表紧凑记录的外观起点,与 gunner-check look 同一个造法)、用职业档案造副本房间会话。
    /// 造不出返回 null;异常交给调用方。
    /// </summary>
    private static RoomCombatSession? MakeSession(DnfAssets assets, GameData data, string mapPath, int job, ItemInfo weapon, int seed, Options opts,
        Func<RoomMap, IReadOnlyList<RoomMonsterSpawn>> plan)
    {
        var entries = new List<OnlineItemSlotEntry> { new OnlineItemSlotEntry((ushort)weapon.Part, (uint)weapon.Code) };
        var hero = new OnlineHeroProfile(0, 9201, 9202, job, 0, 0, 0, Math.Max(1, opts.HeroLevel), "shoot", "shoot", entries.Count, null, default, null, true, entries);
        HeroProgress? progress = HeroProgress.CreateOnline(data, null, hero);
        return progress == null ? null : DemoCombat.CreateJobSession(assets, mapPath, job, seed, !opts.NoDamage, progress, plan);
    }

    private static IReadOnlyList<RoomMonsterSpawn> NoMonsters(RoomMap map) => Array.Empty<RoomMonsterSpawn>();

    private static Func<RoomMap, IReadOnlyList<RoomMonsterSpawn>> MonsterAhead(RoomMonsterSpawn sample, RoomCombatSession probe, int distance)
    {
        double x = probe.Hero.X + (probe.Hero.FacingLeft ? -distance : distance);
        var placed = new RoomMonsterSpawn(sample.Code, sample.FlagA, sample.FlagB, (int)Math.Round(x), (int)Math.Round(probe.Hero.Y), 0, sample.Grade, sample.FlagC,
            sample.Placement, sample.Class);
        return _ => new[] { placed };
    }

    // ------------------------------------------------------------------ 核对

    private static void CheckGun(DnfAssets assets, GameData data, string mapPath, RoomMonsterSpawn sample, int job, GunInfoRow row, ItemInfo weapon, Options opts, Tally tally)
    {
        string name = "职业 " + job + " 枪 " + row.SubType;
        try
        {
            HeroProjectileTemplate? template = HeroProjectileTemplate.Load(assets, data, row.JumpParticle, new HeroStrikeInfo(0, 0, false));
            tally.Check(template != null, name + " 的子弹配方读不出(跳射 .ptl 缺、飞行既不是只沿 x 轴的直线也不是原地不动、速度不是正数、被动对象或它的动画读不到)");
            if (template == null)
            {
                return;
            }
            int attackFrames = template.Flight.Ani.Frames.Count(f => f.Boxes.Any(b => b.Type == AniBoxType.Attack));
            Console.WriteLine("  枪 " + row.SubType + ":子弹 "
                + (template.Speed > 0 ? "速度 " + Number(template.Speed) + " 像素每秒,俯仰 " + template.PitchDegrees + " 度" : "原地爆发(.ptl 没有任何轴的运动,速度 0,留在枪口)")
                + ",寿命 " + template.LifeMs + " 毫秒,落地" + (template.VanishOnGround ? "消失" : "不消失") + ",动画 " + template.Flight.Ani.Frames.Length + " 帧(带攻击框 "
                + attackFrames + " 帧);行里 " + (row.FireSoundA != null ? "有" : "没有") + "开枪声标签");
            tally.Check(template.Speed >= 0 && template.LifeMs > 0, name + " 的子弹速度是负数或寿命不是正数");
            tally.Check(attackFrames > 0, name + " 的子弹动画没有一帧带攻击框(永远打不中)");

            // ② 空房间里飞一次
            RoomCombatSession? empty = MakeSession(assets, data, mapPath, job, weapon, opts.Seed, opts, NoMonsters);
            tally.Check(empty != null, name + " 造不出空房间会话");
            if (empty == null)
            {
                return;
            }
            tally.Check(empty.JobLookActive && WornGunKind(empty.Hero) == row.SubType, name + " 的会话里主角手里不是这种枪(外观链没把武器穿上)");
            FlightReport flight = Fly(empty, template);
            tally.Check(flight.Airborne, name + " 起跳后主角一直没有离地");
            tally.Check(flight.Fired, name + " 离地后按攻击键没有开出恰好一颗子弹");
            if (flight.Fired)
            {
                string cause = flight.Cause ?? "不明";
                Console.WriteLine("     空房间:飞 " + flight.Steps + " 步,位移" + (flight.Consistent ? "与配方一致" : "第 " + flight.FirstMismatchStep + " 步起与配方不一致")
                    + ",消失于" + cause + "(" + Number(flight.EndAgeMs) + " 毫秒),一次跳跃共开 " + flight.Shots + " 枪");
                tally.Check(flight.Consistent, name + " 的子弹飞行与配方不一致(第 " + flight.FirstMismatchStep + " 步)");
                tally.Check(flight.Vanished, name + " 的子弹飞了 " + flight.Steps + " 步还没有消失");
                tally.Check(flight.Cause != null && flight.EndAgeMs <= template.LifeMs + StepMs, name + " 的子弹消失的原因对不上(不是寿命、落地或动画播完,或超过寿命一步以上)");
                tally.Check(!flight.Hit, name + " 在空房间里的子弹却记成打中了东西");
                tally.Check(flight.Shots == 1, name + " 一次跳跃一直按着攻击键开了 " + flight.Shots + " 枪(该是 1 枪)");
                tally.Check(flight.Log.Count == 1 && flight.Log[0] == RoomCombatSession.GunShotLogLine(job, row.SubType, false),
                    name + " 的开枪日志行不对(" + flight.Log.Count + " 行;该是一行\"没打中\")");
            }

            // ③ 怪物在前方:每个种子都该有一组位置打得中
            for (int i = 0; i < SeedCount; i++)
            {
                int seed = opts.Seed + i;
                string label = name + " 种子 " + seed;
                int attempts = 0;
                HitReport? found = null;
                int foundWait = 0, foundDistance = 0;
                string? problem = null;
                RoomCombatSession? probe = MakeSession(assets, data, mapPath, job, weapon, seed, opts, NoMonsters);
                if (probe == null)
                {
                    tally.Check(false, label + " 造不出探路会话");
                    continue;
                }
                foreach (int wait in AirWaits)
                {
                    foreach (int distance in Distances)
                    {
                        if (found != null || problem != null)
                        {
                            continue;
                        }
                        attempts++;
                        RoomCombatSession? s = MakeSession(assets, data, mapPath, job, weapon, seed, opts, MonsterAhead(sample, probe, distance));
                        if (s == null)
                        {
                            problem = "造不出会话";
                            continue;
                        }
                        HitReport r = ShootAtMonster(s, wait);
                        if (!r.Airborne || !r.Fired)
                        {
                            problem = r.Airborne ? "没有开枪" : "没有离地";
                            continue;
                        }
                        if (r.Hit && r.Hurt)
                        {
                            found = r;
                            foundWait = wait;
                            foundDistance = distance;
                        }
                    }
                }
                tally.Check(problem == null, label + " 打怪的尝试中出错:" + problem);
                tally.Check(found != null, label + " 试了 " + attempts + " 组位置,子弹一颗也没打中怪物");
                if (found == null)
                {
                    Console.WriteLine("     种子 " + seed + ":试了 " + attempts + " 组,没打中");
                    continue;
                }
                Console.WriteLine("     种子 " + seed + ":第 " + attempts + " 组(离地后等 " + foundWait + " 步、怪在前方 " + foundDistance + " 像素)打中,伤害 " + found.Damage
                    + ",伤害数字" + (found.Popup ? "有" : "无") + ",子弹" + (found.Gone ? "同一步消失" : "没有消失") + ",之后" + (found.Once ? "不再命中" : "又命中了"));
                tally.Check(found.Damage > 0, label + " 打中怪物的那一步总伤害没有增加");
                tally.Check(found.Popup, label + " 打中怪物的那一步没有放出伤害数字");
                tally.Check(found.Gone, label + " 打中之后子弹没有同一步消失");
                tally.Check(found.Once, label + " 一颗子弹打中之后又命中了");
                tally.Check(found.Log.Count == 1 && found.Log[0] == RoomCombatSession.GunShotLogLine(job, row.SubType, true),
                    label + " 的开枪日志行不对(" + found.Log.Count + " 行;该是一行\"打中\")");
            }
        }
        catch (Exception e)
        {
            tally.Check(false, name + " 核对中抛了 " + e.GetType().Name);
        }
    }

    // ------------------------------------------------------------------ 按时间表跑一段

    private static void PlayGun(DnfAssets assets, GameData data, string mapPath, RoomMonsterSpawn sample, int job, GunInfoRow row, ItemInfo weapon, Options opts,
        IReadOnlyList<double> shotTimes, Tally tally)
    {
        string name = "职业 " + job + " 枪 " + row.SubType;
        try
        {
            RoomCombatSession? probe = MakeSession(assets, data, mapPath, job, weapon, opts.Seed, opts, NoMonsters);
            tally.Check(probe != null, name + " 造不出探路会话");
            if (probe == null)
            {
                return;
            }
            RoomCombatSession? session = MakeSession(assets, data, mapPath, job, weapon, opts.Seed, opts, MonsterAhead(sample, probe, PlayDistance));
            tally.Check(session != null, name + " 造不出会话");
            if (session == null)
            {
                return;
            }
            CombatScript script = ParsePlay(opts.Play);
            double totalMs = (opts.SecondsGiven ? opts.Seconds : DefaultPlaySeconds) * 1000.0;
            Console.WriteLine("  枪 " + row.SubType + ":怪物 " + session.Monsters.Count + " 只,主角 (" + F(session.Hero.X) + "," + F(session.Hero.Y) + ") 朝" + (session.Hero.FacingLeft ? "左" : "右")
                + ",怪物站在前方 " + PlayDistance + " 像素");
            int shotIndex = 0, lastFired = 0, lastHits = 0;
            var lines = new List<string>();
            while (script.TimeMs < totalMs)
            {
                script.Step(session);
                double t = script.TimeMs;
                if (session.HeroShotsFired != lastFired)
                {
                    string positions = string.Concat(session.HeroShots.Select(b => " [子弹 (" + F(b.X) + "," + F(b.Y) + "," + F(b.Z) + ") 朝" + (b.FacingLeft ? "左" : "右") + "]"));
                    Console.WriteLine("    t=" + Seconds(t) + "s  开枪 +" + (session.HeroShotsFired - lastFired) + " 累计 " + session.HeroShotsFired + " 场上 " + session.HeroShots.Count + positions);
                    lastFired = session.HeroShotsFired;
                }
                if (session.HeroShotHits != lastHits)
                {
                    Console.WriteLine("    t=" + Seconds(t) + "s  子弹命中 +" + (session.HeroShotHits - lastHits) + " 累计 " + session.HeroShotHits + " 总伤害 " + session.TotalDamage
                        + string.Concat(session.Popups.Where(p => !p.OnHero && p.AgeMs <= CombatScript.StepMs * 2).Select(p => " [数字 " + p.Value + "]")));
                    lastHits = session.HeroShotHits;
                }
                lines.Clear();
                session.DrainGunShotLog(lines);
                foreach (string line in lines)
                {
                    Console.WriteLine("    t=" + Seconds(t) + "s  日志 " + line);
                }
                while (shotIndex < shotTimes.Count && shotTimes[shotIndex] * 1000.0 <= t)
                {
                    WriteShot(session, shotTimes[shotIndex], opts.PngFile + "-j" + job + "-g" + row.SubType);
                    shotIndex++;
                }
            }
            Console.WriteLine("    结束:开枪 " + session.HeroShotsFired + " 枪,命中 " + session.HeroShotHits + " 次,场上还有 " + session.HeroShots.Count + " 颗,总伤害 " + session.TotalDamage
                + ",怪物挨打 " + session.Hits + " 次");
        }
        catch (Exception e)
        {
            tally.Check(false, name + " 按时间表跑时抛了 " + e.GetType().Name);
        }
    }

    private static void WriteShot(RoomCombatSession session, double seconds, string prefix)
    {
        var canvas = new RgbaCanvas(800, 600);
        canvas.Clear(40, 40, 40, 255);
        TownScene.Render(canvas, session.Build((long)(seconds * 1000.0)));
        string path = prefix + "-" + seconds.ToString("0.00", CultureInfo.InvariantCulture) + ".png";
        PngWriter.Write(path, 800, 600, canvas.Pixels);
        Console.WriteLine("    已写 " + path);
    }

    private static IReadOnlyList<double> ParseShotTimes(Options opts, bool play)
    {
        var times = new List<double>();
        if (opts.ShotsAt == null)
        {
            return times;
        }
        if (!play)
        {
            throw new UserError("--shots-at 要和 --play 一起用(核对模式不出图)");
        }
        if (opts.PngFile == null)
        {
            throw new UserError("--shots-at 需要 --png <文件名前缀>(每个时刻写成 前缀-j职业-g枪-秒.png)");
        }
        foreach (string item in opts.ShotsAt.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            times.Add(double.Parse(item, NumberStyles.Float, CultureInfo.InvariantCulture));
        }
        times.Sort();
        return times;
    }

    private static CombatScript ParsePlay(string? text)
    {
        try
        {
            return CombatScript.Parse(text ?? string.Empty);
        }
        catch (FormatException e)
        {
            throw new UserError("--play:" + e.Message);
        }
    }

    /// <summary>从副本的房间池里挑一张房间地图:前 <see cref="MaxRoomScan"/> 张普通房间(不是首领、不是假首领)里怪最多的(并列取先出现的)。与 gunner-check 其余子命令同一个挑法。</summary>
    private static string? PickRoom(DnfAssets assets, string dungeon, out int monsterCount)
    {
        monsterCount = 0;
        DungeonRoomPool pool = DungeonRoomPool.ReadFor(assets, dungeon);
        string? best = null;
        int scanned = 0;
        foreach (RoomCandidate room in pool.Rooms)
        {
            if (room.IsBoss || room.IsDummy)
            {
                continue;
            }
            if (scanned++ >= MaxRoomScan)
            {
                break;
            }
            int count = 0;
            try
            {
                RoomMap? map = RoomMap.Read(assets, room.MapPath);
                count = map?.Monsters.Count ?? 0;
            }
            catch (DnfFormatException)
            {
                count = 0;
            }
            if (count > monsterCount)
            {
                monsterCount = count;
                best = room.MapPath;
            }
        }
        return best;
    }

    private static string F(double v) => v.ToString("F1", CultureInfo.InvariantCulture);

    private static string Number(double v) => ((long)Math.Round(v)).ToString(CultureInfo.InvariantCulture);

    private static string Seconds(double ms) => (ms / 1000.0).ToString("F2", CultureInfo.InvariantCulture);
}
