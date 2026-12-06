using System.Diagnostics;
using System.Globalization;
using Dnf.Data;
using Dnf.Game;
using Dnf.Play;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Cli.Analysis;

/// <summary>
/// gunner-check:神枪手线 G-1(联网枪手与女枪手进副本,按自己的职业档案打"近身击倒"普攻)的本机数据核对与无头战斗检查。三个子命令:
/// <list type="bullet">
/// <item><c>profile</c>:枪手(职业 2)与女枪手(职业 5)各走一遍——档案(<see cref="JobCombatProfile.For"/>)的字段与已有的职业表(<see cref="DnfCharacterTitles"/>、
/// <see cref="EquipRules"/>、<see cref="JobOutfits"/>)一致;角色脚本读得出,[attack motion] 与 [attack info] 各 2 段;基础外观(<see cref="JobCombatProfile.CreateBaseOutfit"/>)有图层、不缺图、不带武器;
/// 语音表里的标签在 audio.xml 里都有、都解析得到文件;攻击动画定住帧放行策略前后,每一击(两段普攻、冲刺攻击、空中攻击)的时长是多少毫秒
/// (并且推进主角时实际挥完的时刻与时间表一致);宿主选择函数(<see cref="JobCombatGate.Select"/>)的真值表;
/// 以及“成长来源”一节(神枪手线 M2,逻辑在 <see cref="GunnerGrowthCheck"/>):联网枪手的属性成长取自自己职业的角色脚本(生命魔法上限与鬼剑士曲线不同、进度字段不变、屏蔽脚本后的退路可达),只输出个数与布尔。</item>
/// <item><c>combat</c>:用档案造副本房间会话(<see cref="DemoCombat.CreateJobSession"/>,与联网副本宿主同一个入口),每个职业四段:
/// ① 自动机(<see cref="DungeonBot.NextInRoom"/>)打 <c>--seconds</c>(默认 60)秒:至少命中一次、没有异常、攻击动画没有在同一帧上停留超过 <see cref="StallLimitMs"/> 毫秒、连招打到过第二段,
/// 主角每挨一次没被挡下的打,就恰好有一条受击(或死亡)语音;② 动作巡礼(房间里没有怪):普攻、起跳、空中攻击、奔跑与冲刺攻击、六个技能键(魔法耗尽时、冷却中、正常放)逐个走到,
/// 起跳与落地放通用音效;③ 把主角的生命压到 1 再让自动机打,挨一下就倒,恰好一条死亡语音;④ 同样压到 1、房间里没有怪,挂一个必中的出血,被持续伤害打死,恰好一条死亡语音。
/// 四段合起来:声音提示里没有鬼剑士专属的语音标签(起跳与落地两个通用音效不算)。</item>
/// <item>⑤ 占位攻击对照(G-1c,<see cref="JobCombatPanel"/>,只在 <c>combat</c> 里、每个职业最后跑):没武器的枪手面板带一份"与同级鬼剑士起手武器持平"的攻击数值;
/// 拿同一间房的真怪、同一组固定种子,比鬼剑士与枪手第 1 段普攻的原版公式伤害之比,再各让自动机打 <c>--seconds</c> 秒数"打死一只真怪要几击"。
/// 因为带了占位的枪手清房很快、常常在被怪打到之前就清完,①③ 里"主角被打到"的那几项检查在没挨打时改成靠近怪但先不出手、挨一下再打(见 <see cref="Fight"/> 的 <c>passiveUntilHit</c>)。</item>
/// <item><c>look</c>(G-1b):联网枪手进副本穿服务端下发的武器与时装。从物品目录里统计每个部位这个职业能穿的件数:城镇那一关(<see cref="OnlineLook"/>)过不去的(没有外观、缺图)、
/// 城镇过了但副本里某个动作画不全而整件跳过的(按动作种类分,<see cref="DungeonLookRule"/>)、副本里每个动作都画得全的;再从"画得全"的里面按部位各挑几件(首、中、尾)组成几套,
/// 经联网主角进度(角色列表紧凑记录的外观起点)造职业会话,自动机打 <c>--seconds</c> 秒:没有异常、攻击动画不卡、受击与死亡语音条数对得上,
/// 并且战斗结果与基线逐项相同(命中、击杀、挨打、挡下、主角倒没倒、清空与否与时刻、普攻最高段;G-1b × G-1c 整合:每套都只靠紧凑记录起步,枪不在装备栏里、时装不进面板,
/// 面板的装备加成只有占位;不一样就是外观链与占位叠加出了毛病——整合之前枪画在手上、占位让位、面板落到 0,每击 1 点)。基线按套里有没有武器取:没有武器的与空手基线比;
/// 有武器的(M3a 起穿着枪的联网枪手地面普攻走开枪链,战斗本就与空手不同,链本身由 <c>ground</c> 核对)与"只穿这把武器、不穿时装"的基线比,时装不改战斗;
/// 另外穿枪的整局里至少开过一枪,空手基线一枪没开。</item>
/// </list>
/// 只输出个数、毫秒数与通过与否;不输出路径、标签名、编号与数值内容(件数与毫秒数来自本机的数据,只在终端看,不要抄进入库的文件)。
/// 放行的毫秒数是<b>占位</b>:没有原版录像或原生核对过,这里只验证"数据对得上、没有卡住、声音没串",不验证"手感对";也不含子弹、射击与枪手技能;成长来源只在 <c>profile</c> 的那一节里核对(<c>combat</c> 的主角是本地主角,<c>look</c> 与 <c>shoot</c> 走联网进度)。
/// 任何一项不满足以退出码 1 结束。
/// 另有三个子命令各在自己的文件里:<c>shoot</c>(<see cref="GunnerShoot"/>,G-2 空中攻击最小子弹)、<c>ground</c>(<see cref="GunnerGround"/>,M3a 地面普攻 5 步链)、
/// <c>feel</c>(<see cref="GunnerFeel"/>,M3b-1 开枪"手感层":圆形散布、枪口火光、火枪烟尘、枪械固定标签声)。
/// </summary>
internal static class GunnerCheck
{
    /// <summary>"卡住"的判定线(毫秒):攻击动画在同一帧上停留超过它就算卡住(枪手普攻动画的最后一帧写着很长的延时,不放行就会把主角定住好几秒)。</summary>
    internal const double StallLimitMs = 1000.0;

    /// <summary><c>combat</c> 缺省模拟多少秒。</summary>
    private const double DefaultCombatSeconds = 60.0;

    /// <summary>挑房间时最多看副本房间池里的前多少张普通房间。</summary>
    private const int MaxRoomScan = 24;

    /// <summary>推进主角测"实际挥完"时,最多推多少毫秒(不带策略的老时间轴要停十来秒)。</summary>
    private const int SwingProbeLimitMs = 60000;

    /// <summary>推进测得的挥完时刻与时间表允许的差(毫秒):按 10 毫秒一步推进,起手那一步也计入。</summary>
    private const int SwingProbeSlackMs = 20;

    /// <summary>动作巡礼里每个动作最多等多少毫秒(等主角回到站立)。</summary>
    private const double TourWaitLimitMs = 6000.0;

    private static readonly int[] Jobs = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };

    private static readonly SkillKeys[] SkillSlots = { SkillKeys.A, SkillKeys.S, SkillKeys.D, SkillKeys.F, SkillKeys.G, SkillKeys.H };

    /// <summary>鬼剑士专属的语音标签:枪手的会话里一个也不该出现(起跳与落地的 <see cref="SwordmanVoice.JumpStart"/>、<see cref="SwordmanVoice.JumpEnd"/> 是通用音效,不在其中)。</summary>
    private static readonly HashSet<string> SwordmanOnlyVoices = new(StringComparer.OrdinalIgnoreCase)
    {
        SwordmanVoice.JumpAttack, SwordmanVoice.Attack, SwordmanVoice.Hurt, SwordmanVoice.Die, SwordmanVoice.Jump, SwordmanVoice.Backstep,
        SwordmanVoice.Thrust, SwordmanVoice.NoMana, SwordmanVoice.CoolTime, SwordmanVoice.CommandPet, SwordmanVoice.Throw, SwordmanVoice.UpperSlash,
        SwordmanVoice.AirSword,
    };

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

    public static int Run(DnfLocation loc, Options opts, IReadOnlyList<string> positional)
    {
        string sub = positional.Count == 1 ? positional[0] : string.Empty;
        if (sub == "buffs") { return GunnerBuffsCheck.Run(loc, opts); }   // M4:增益九条的本机数据核对,在 GunnerBuffsCheck.cs
        if (sub == "wire") { return GunnerWireCheck.Run(loc, opts); }   // M4W:增益接进射击链的本机数据核对(耗弹、命中放大、限时增益条件),在 GunnerWireCheck.cs
        if (sub == "attack") { return GunnerAttackCheck.Run(loc, opts); }   // M5a:枪手主动技能第一批(放出、对象、命中、时长、开枪链里的取消)的本机数据核对,在 GunnerAttackCheck.cs
        if (sub == "status") { return GunnerStatusCheck.Run(loc, opts); }   // MS-1:怪物侧受控状态(S05 冰冻、S33 眩晕:登记、施加、行为、默认路径、隔离)的本机数据核对,在 GunnerStatusCheck.cs
        if (sub == "special") { return GunnerSpecialCheck.Run(loc, opts); }   // M5c-1:枪手主动技能第二批(单发特殊射击:登记、放出、链形状、时长、子弹与伤害、取消、回归)的本机数据核对,在 GunnerSpecialCheck.cs
        if (sub == "shoot")
        {
            return GunnerShoot.Run(loc, opts);      // G-2:联网枪手的跳跃射击(最小子弹)的本机数据核对,在 GunnerShoot.cs
        }
        if (sub == "ground")
        {
            return GunnerGround.Run(loc, opts);     // M3a:联网枪手的地面普攻 5 步链(挥击 1 → 连发 → 挥击 2 → 终结弹 → 换弹)的本机数据核对,在 GunnerGround.cs
        }
        if (sub == "feel")
        {
            return GunnerFeel.Run(loc, opts);       // M3b-1:联网枪手开枪的"手感层"(圆形散布、枪口火光、火枪烟尘、枪械固定标签声)的本机数据核对,在 GunnerFeel.cs
        }
        if (sub == "aim")
        {
            return GunnerAimCheck.Run(loc, opts);   // M3b-2b:自动瞄准接进射击链(映射健康、地面选并存、跳射放行时现算)的本机数据核对,在 GunnerAimCheck.cs
        }
        if (sub != "profile" && sub != "combat" && sub != "look")
        {
            throw new UserError("gunner-check 需要一个子命令: profile|combat|look|shoot|ground|feel|aim|buffs|wire|attack|status|special");
        }
        if (opts.JobFilter >= 0 && !JobCombatProfile.IsGunner(opts.JobFilter))
        {
            throw new UserError("gunner-check 的 --only-job 只能是 2(枪手)或 5(女枪手)");
        }

        var watch = Stopwatch.StartNew();
        var tally = new Tally();
        using DnfAssets assets = DnfAssets.Open(loc.DnfDir);
        if (sub == "profile")
        {
            RunProfile(loc, assets, opts, tally);
        }
        else if (sub == "look")
        {
            RunLook(assets, opts, tally);
        }
        else
        {
            RunCombat(loc, assets, opts, tally);
        }
        Console.WriteLine("核对 " + tally.Checks + " 项,失败 " + tally.Failures + " 项(用时 " + watch.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + " 秒)");
        Console.WriteLine(tally.Failures == 0 ? "全部通过" : "有 " + tally.Failures + " 项失败");
        return tally.Failures == 0 ? 0 : 1;
    }

    private static bool Wanted(Options opts, int job)
    {
        return opts.JobFilter < 0 || opts.JobFilter == job;
    }

    private static string Ms(double value)
    {
        return ((long)Math.Round(value)).ToString(CultureInfo.InvariantCulture);
    }

    // ------------------------------------------------------------------ profile

    private static void RunProfile(DnfLocation loc, DnfAssets assets, Options opts, Tally tally)
    {
        var data = new GameData(new PvfScriptSource(assets.Pvf));
        using SoundLibrary lib = SoundLibrary.Open(loc.DnfDir);
        tally.Check(lib.HasCatalog, "数据目录里没有 audio.xml,语音标签没法核对");
        CheckGate(tally);
        foreach (int job in Jobs)
        {
            if (Wanted(opts, job))
            {
                CheckProfile(assets, data, lib, job, tally);
                CheckGrowthSource(data, job, tally);
            }
        }
        CheckGrowthControl(data, tally);
    }

    /// <summary>"成长来源"一节(神枪手线 M2,逻辑在 <see cref="GunnerGrowthCheck"/>):联网枪手的成长取自自己职业的角色脚本,只打印个数与布尔。</summary>
    private static void CheckGrowthSource(GameData data, int job, Tally tally)
    {
        string name = "职业 " + job;
        Console.WriteLine(name + " 成长来源:");
        PrintGrowth(GunnerGrowthCheck.Evaluate(data, job), name, tally);
    }

    /// <summary>成长来源的对照一节:鬼剑士与其它非枪手职业的成长来源不变。</summary>
    private static void CheckGrowthControl(GameData data, Tally tally)
    {
        Console.WriteLine("成长来源对照:");
        PrintGrowth(GunnerGrowthCheck.EvaluateControl(data), "成长来源对照", tally);
    }

    private static void PrintGrowth(GunnerGrowthCheck.Report report, string name, Tally tally)
    {
        report.Replay(name, tally.Check, Console.WriteLine);
    }

    /// <summary>宿主选择函数的真值表(纯逻辑,与数据无关):开关开且职业 2 或 5 才走新路径,其余一律走旧路径。</summary>
    private static void CheckGate(Tally tally)
    {
        bool ok = JobCombatGate.Select(true, JobCombatProfile.GunnerJob) == JobCombatProfile.GunnerJob
            && JobCombatGate.Select(true, JobCombatProfile.FemaleGunnerJob) == JobCombatProfile.FemaleGunnerJob
            && JobCombatGate.Select(true, EquipRules.SwordmanJob) == JobCombatGate.None
            && JobCombatGate.Select(true, 1) == JobCombatGate.None
            && JobCombatGate.Select(true, EquipRules.JobCount - 1) == JobCombatGate.None
            && JobCombatGate.Select(false, JobCombatProfile.GunnerJob) == JobCombatGate.None
            && JobCombatGate.Select(false, JobCombatProfile.FemaleGunnerJob) == JobCombatGate.None
            && JobCombatGate.Select(false, EquipRules.SwordmanJob) == JobCombatGate.None;
        tally.Check(ok, "宿主选择函数的真值表不对");
        Console.WriteLine("宿主选择函数:开关开且职业 2 或 5 才走新路径,其余走旧路径" + (ok ? "(符合)" : "(不符)"));
    }

    private static void CheckProfile(DnfAssets assets, GameData data, SoundLibrary lib, int job, Tally tally)
    {
        string name = "职业 " + job;
        Console.WriteLine(name + ":");
        JobCombatProfile? profile = JobCombatProfile.For(job);
        tally.Check(profile != null, name + " 没有战斗档案");
        if (profile == null)
        {
            return;
        }

        // 1. 档案的字段取自已有的职业表,不重算
        bool fields = profile.Job == job
            && string.Equals(profile.ChrPath, DnfCharacterTitles.ChrPathOf(job), StringComparison.Ordinal)
            && string.Equals(profile.JobTag, EquipRules.JobTag(job), StringComparison.Ordinal)
            && string.Equals(profile.EquipRoot, JobOutfits.EquipRootOf(job), StringComparison.Ordinal)
            && profile.CombatEnabled;
        tally.Check(fields, name + " 档案的字段与职业表(DnfCharacterTitles、EquipRules、JobOutfits)不一致");
        bool shape = profile.StarterWeapon == null && profile.HoldFramePolicy != null && ReferenceEquals(profile.Voice, JobVoice.Gunner);
        tally.Check(shape, name + " 档案不是枪手形态(没有起手武器、有放行策略、用枪手语音表)");
        Console.WriteLine("  档案:字段与职业表一致 " + (fields ? "是" : "否") + ",无起手武器 " + (profile.StarterWeapon == null ? "是" : "否")
            + ",放行策略 " + (profile.HoldFramePolicy != null ? "有(阈值 " + profile.HoldFramePolicy.ThresholdMs + " 毫秒,放行 " + profile.HoldFramePolicy.ReleaseMs + " 毫秒,占位)" : "无"));

        // 2. 角色脚本:character.lst 找得到、与档案是同一份、两段普攻与两份攻击信息
        CharacterDef? chr = data.GetCharacter(job);
        tally.Check(chr != null, name + " 的角色脚本读不出");
        if (chr != null)
        {
            bool same = string.Equals(chr.Path, profile.ChrPath, StringComparison.OrdinalIgnoreCase);
            bool tagOk = string.Equals(chr.JobTag, profile.JobTag, StringComparison.OrdinalIgnoreCase);
            tally.Check(same, name + " 角色目录(character.lst)给的角色脚本与档案的不是同一份");
            tally.Check(tagOk, name + " 角色脚本的 [job] 与档案的职业标签不一致");
            tally.Check(chr.AttackMotions.Length == 2, name + " 的 [attack motion] 是 " + chr.AttackMotions.Length + " 段,不是 2 段");
            tally.Check(chr.AttackInfos.Length == chr.AttackMotions.Length, name + " 的 [attack info] 是 " + chr.AttackInfos.Length + " 项,与 [attack motion] 的 "
                + chr.AttackMotions.Length + " 段不同");
            Console.WriteLine("  角色脚本:读得出,与档案同一份 " + (same ? "是" : "否") + ",[job] 与档案标签一致 " + (tagOk ? "是" : "否")
                + ",[attack motion] " + chr.AttackMotions.Length + " 段,[attack info] " + chr.AttackInfos.Length + " 项");
        }

        // 3. 基础外观:有图层、不缺图、不带武器
        AvatarOutfit? outfit = profile.CreateBaseOutfit(assets);
        tally.Check(outfit != null, name + " 的基础外观读不出");
        if (outfit == null)
        {
            return;
        }
        int missing = 0;
        foreach (AvatarLayer layer in outfit.Layers)
        {
            if (layer.ImagePath == null || !assets.TryGetFrame(layer.ImagePath, 0, out _))
            {
                missing++;
            }
        }
        bool armed = HeroLook.WeaponPathOf(outfit) != null;
        Console.WriteLine("  基础外观:件数 " + outfit.Items.Count + ",图层 " + outfit.Layers.Count + ",缺图 " + missing + ",带武器 " + (armed ? "是" : "否"));
        tally.Check(outfit.Layers.Count > 0, name + " 的基础外观没有图层");
        tally.Check(missing == 0, name + " 的基础外观缺 " + missing + " 张图");
        tally.Check(!armed, name + " 的基础外观带了武器");

        // 4. 语音表
        CheckVoices(lib, profile.Voice, name, tally);

        // 5. 放行策略前后的一击时长,并推进主角核对"实际挥完"与时间表一致
        var area = new List<WorldRect>();
        TownHero before = TownHero.Create(assets, profile.ChrPath, outfit, area, 300, 100, false, TownHero.DungeonRestTag);
        TownHero after = TownHero.Create(assets, profile.ChrPath, outfit, area, 300, 100, false, TownHero.DungeonRestTag);
        tally.Check(before.HoldFramePolicy == null, name + " 的主角缺省就带了放行策略(不该)");
        after.HoldFramePolicy = profile.HoldFramePolicy;
        tally.Check(before.AttackCount == 2 && after.AttackCount == 2, name + " 的主角连招不是 2 段(" + before.AttackCount + ")");
        Swings b = Measure(before);
        Swings a = Measure(after);
        PrintSwings(b, a);
        bool shorter = false;
        bool neverLonger = true;
        for (int i = 0; i < a.Stages.Length && i < b.Stages.Length; i++)
        {
            shorter |= a.Stages[i] < b.Stages[i];
            neverLonger &= a.Stages[i] <= b.Stages[i];
        }
        tally.Check(neverLonger && a.Dash <= b.Dash && a.JumpAttack <= b.JumpAttack, name + " 的放行策略让某个动作变长了");
        tally.Check(shorter, name + " 的放行策略对这份数据没有起作用(没有一段普攻变短)");
        int steppedBefore = MsUntilSwingEnds(before, SwingProbeLimitMs);
        int steppedAfter = MsUntilSwingEnds(after, SwingProbeLimitMs);
        Console.WriteLine("  推进主角实测第 1 段挥完(毫秒,不带策略 → 带策略):" + steppedBefore + " → " + steppedAfter);
        if (b.Stages.Length > 0)
        {
            tally.Check(Math.Abs(steppedBefore - b.Stages[0]) <= SwingProbeSlackMs, name + " 不带策略时实际挥完的时刻与时间表对不上");
            tally.Check(Math.Abs(steppedAfter - a.Stages[0]) <= SwingProbeSlackMs, name + " 带策略时实际挥完的时刻与时间表对不上");
        }
    }

    private static void CheckVoices(SoundLibrary lib, JobVoice voice, string name, Tally tally)
    {
        int filled = 0;
        int found = 0;
        int playable = 0;
        foreach (string? tag in voice.All())
        {
            if (tag == null)
            {
                continue;
            }
            filled++;
            if (!lib.HasCatalog || !lib.Catalog.Contains(tag))
            {
                continue;
            }
            found++;
            if (lib.Catalog.CollectFiles(tag).Any(lib.Exists))
            {
                playable++;
            }
        }
        Console.WriteLine("  语音表:" + filled + " 项有标签(共 " + voice.All().Length + " 项,其余静音);audio.xml 里有 " + found + " 项,解析得到文件的 " + playable + " 项");
        tally.Check(filled > 0 && filled == voice.FilledCount, name + " 语音表的有标签项数对不上");
        tally.Check(found == filled, name + " 语音表里有 " + (filled - found) + " 个标签 audio.xml 里没有");
        tally.Check(playable == filled, name + " 语音表里有 " + (filled - playable) + " 个标签解析不到存在的文件");
    }

    private sealed class Swings
    {
        public double[] Stages = Array.Empty<double>();
        public double Dash;
        public double JumpAttack;
    }

    private static Swings Measure(TownHero hero)
    {
        var s = new Swings { Stages = new double[hero.AttackCount] };
        for (int i = 0; i < s.Stages.Length; i++)
        {
            s.Stages[i] = hero.AttackDurationMs(i);
        }
        s.Dash = hero.DashAttackDurationMs;
        s.JumpAttack = hero.JumpAttackDurationMs;
        return s;
    }

    private static void PrintSwings(Swings before, Swings after)
    {
        var parts = new List<string>();
        for (int i = 0; i < after.Stages.Length && i < before.Stages.Length; i++)
        {
            parts.Add("第 " + (i + 1) + " 段 " + Ms(before.Stages[i]) + " → " + Ms(after.Stages[i]));
        }
        parts.Add("冲刺攻击 " + Ms(before.Dash) + " → " + Ms(after.Dash));
        parts.Add("空中攻击 " + Ms(before.JumpAttack) + " → " + Ms(after.JumpAttack));
        Console.WriteLine("  一击时长(毫秒,不带策略 → 带策略):" + string.Join(",", parts));
    }

    /// <summary>按下攻击键、再每 10 毫秒推进一步不按键,直到这一击挥完;返回经过的毫秒数(起手那一步的 10 毫秒也计入)。</summary>
    private static int MsUntilSwingEnds(TownHero hero, int limitMs)
    {
        hero.Update(10, 0, 0, true);
        int elapsed = 10;
        while (hero.IsAttacking && elapsed < limitMs)
        {
            hero.Update(10, 0, 0);
            elapsed += 10;
        }
        return elapsed;
    }

    // ------------------------------------------------------------------ combat

    /// <summary>声音提示的统计:全部提示数、主角自己放的鬼剑士专属语音(串音)、枪手受击与死亡语音、通用的起跳与落地音效。怪物放的(<see cref="SoundCue.Owner"/> 非 0)只计总数。</summary>
    private sealed class CueTally
    {
        public long Cues;
        public int Leaks;
        public int HurtCues;
        public int DieCues;
        public int JumpStartCues;
        public int JumpEndCues;
        public readonly HashSet<string> HeroKeys = new(StringComparer.OrdinalIgnoreCase);

        public void Add(SoundCue cue)
        {
            Cues++;
            if (cue.Owner != 0)
            {
                return;
            }
            HeroKeys.Add(cue.Key);
            if (SwordmanOnlyVoices.Contains(cue.Key))
            {
                Leaks++;
            }
            if (cue.Kind == SoundCueKind.Voice)
            {
                if (string.Equals(cue.Key, JobVoice.GunnerHurt, StringComparison.OrdinalIgnoreCase))
                {
                    HurtCues++;
                }
                else if (string.Equals(cue.Key, JobVoice.GunnerDie, StringComparison.OrdinalIgnoreCase))
                {
                    DieCues++;
                }
            }
            else if (cue.Kind == SoundCueKind.Effect)
            {
                if (string.Equals(cue.Key, SwordmanVoice.JumpStart, StringComparison.OrdinalIgnoreCase))
                {
                    JumpStartCues++;
                }
                else if (string.Equals(cue.Key, SwordmanVoice.JumpEnd, StringComparison.OrdinalIgnoreCase))
                {
                    JumpEndCues++;
                }
            }
        }
    }

    private sealed class CombatRun
    {
        public double SimulatedMs;
        public bool Cleared;
        public int MaxStage;
        public double LongestHoldMs;
        public readonly CueTally Cues = new();
        public string? Exception;
    }

    private static void RunCombat(DnfLocation loc, DnfAssets assets, Options opts, Tally tally)
    {
        double seconds = opts.SecondsGiven ? opts.Seconds : DefaultCombatSeconds;
        string? mapPath = PickRoom(assets, opts.Dungeon, out int monsters);
        tally.Check(mapPath != null, "副本的房间池里挑不出带怪的普通房间");
        if (mapPath == null)
        {
            return;
        }
        Console.WriteLine("房间:怪物 " + monsters + " 只;自动机最多打 " + seconds.ToString("F0", CultureInfo.InvariantCulture) + " 秒,种子 " + opts.Seed
            + ",怪物" + (opts.NoDamage ? "不还手" : "还手") + "(主角的面板与生命取自本地默认主角的一级进度,枪手的成长还没接)");
        using SoundLibrary lib = SoundLibrary.Open(loc.DnfDir);
        foreach (int job in Jobs)
        {
            if (Wanted(opts, job))
            {
                CombatJob(assets, lib, mapPath, job, seconds, opts, tally);
            }
        }
    }

    /// <summary>从副本的房间池里挑一张房间地图:前 <see cref="MaxRoomScan"/> 张普通房间(不是首领、不是假首领)里怪最多的(并列取先出现的)。</summary>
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

    /// <summary>用职业档案造一个房间会话;<paramref name="withMonsters"/> 为假时房间里一只怪也没有(动作巡礼用)。造不出返回 null,异常交给调用方。</summary>
    private static RoomCombatSession? CreateSession(DnfAssets assets, string mapPath, int job, Options opts, bool withMonsters, bool heroVitals)
    {
        Func<RoomMap, IReadOnlyList<RoomMonsterSpawn>>? plan = withMonsters ? null : (_ => Array.Empty<RoomMonsterSpawn>());
        return DemoCombat.CreateJobSession(assets, mapPath, job, opts.Seed, heroVitals, ExpCheck.ProgressFor(assets, opts), plan);
    }

    private static void CombatJob(DnfAssets assets, SoundLibrary lib, string mapPath, int job, double seconds, Options opts, Tally tally)
    {
        string name = "职业 " + job;
        Console.WriteLine(name + ":");
        JobCombatProfile? profile = JobCombatProfile.For(job);
        tally.Check(profile != null, name + " 没有战斗档案");
        if (profile == null)
        {
            return;
        }

        // ① 自动机打 --seconds 秒
        RoomCombatSession? session;
        try
        {
            session = CreateSession(assets, mapPath, job, opts, true, !opts.NoDamage);
        }
        catch (Exception e)
        {
            tally.Check(false, name + " 造会话抛了 " + e.GetType().Name);
            return;
        }
        tally.Check(session != null, name + " 造不出会话(基础外观读不出)");
        if (session == null)
        {
            return;
        }
        tally.Check(session.CombatJob == job, name + " 的会话没有按这个职业的档案造");
        TownHero hero = session.Hero;
        tally.Check(hero.AttackCount == 2, name + " 会话里主角的连招不是 2 段(" + hero.AttackCount + ")");
        tally.Check(hero.HoldFramePolicy != null && hero.HoldFramePolicy.Equals(profile.HoldFramePolicy), name + " 会话里的主角没有带档案的放行策略");
        Console.WriteLine("  会话:怪物 " + session.Monsters.Count + " 只,主角连招 " + hero.AttackCount + " 段,生命 " + (session.Vitals != null ? "有" : "无")
            + ",语音表 " + profile.Voice.FilledCount + " 项有标签");

        // 放行策略前后的一击时长:同一个主角摘下策略量一遍,再装回去(时间轴随策略即时重建)
        Swings withPolicy = Measure(hero);
        HoldFramePolicy? policy = hero.HoldFramePolicy;
        hero.HoldFramePolicy = null;
        Swings without = Measure(hero);
        hero.HoldFramePolicy = policy;
        PrintSwings(without, withPolicy);
        tally.Check(Measure(hero).Stages.SequenceEqual(withPolicy.Stages), name + " 装回策略之后一击时长没有恢复");

        CombatRun run = Fight(session, seconds, false);
        int expectedVoices = session.HeroHits - session.GuardBlocks;
        Console.WriteLine("  ① 自动机 " + (run.SimulatedMs / 1000.0).ToString("F1", CultureInfo.InvariantCulture) + " 秒" + (run.Cleared ? "(房间清空后停)" : string.Empty)
            + ":命中 " + session.Hits + ",击杀 " + session.Kills + ",主角被打 " + session.HeroHits + " 次(挡下 " + session.GuardBlocks + " 次)," + (session.HeroDead ? "主角倒下" : "主角活着"));
        Console.WriteLine("     普攻打到过第 " + (run.MaxStage + 1) + " 段,攻击动画单帧最长停留 " + Ms(run.LongestHoldMs) + " 毫秒(判卡住的线 " + Ms(StallLimitMs) + " 毫秒)");
        Console.WriteLine("     声音提示 " + run.Cues.Cues + " 条:主角受击语音 " + run.Cues.HurtCues + " 条、死亡语音 " + run.Cues.DieCues + " 条(应有 " + expectedVoices
            + " 条),鬼剑士专属语音 " + run.Cues.Leaks + " 条;主角自己放的不同标签 " + run.Cues.HeroKeys.Count + " 种,audio.xml 里有 "
            + run.Cues.HeroKeys.Count(k => lib.HasCatalog && lib.Catalog.Contains(k)) + " 种");

        if (session.HeroHits == 0 && !opts.NoDamage)
        {
            // G-1c:带占位的枪手清房很快,常常在怪碰到他之前就清完了,受击与死亡语音这一项就没被检验到:换一个新会话,主角靠近怪但先不出手、挨到一次之后再让自动机打,下面的检查按这一次算
            RoomCombatSession? waited = CreateSession(assets, mapPath, job, opts, true, true);
            if (waited != null)
            {
                session = waited;
                run = Fight(session, seconds, false, true);
                expectedVoices = session.HeroHits - session.GuardBlocks;
                Console.WriteLine("  ①′ 上面一次主角没被打到(怪在被清完之前没碰到他);换新会话,主角靠近怪但先不出手、挨到一次之后再让自动机打 "
                    + (run.SimulatedMs / 1000.0).ToString("F1", CultureInfo.InvariantCulture) + " 秒" + (run.Cleared ? "(房间清空后停)" : string.Empty) + ":命中 " + session.Hits
                    + ",击杀 " + session.Kills + ",主角被打 " + session.HeroHits + " 次(挡下 " + session.GuardBlocks + " 次)," + (session.HeroDead ? "主角倒下" : "主角活着"));
                Console.WriteLine("     普攻打到过第 " + (run.MaxStage + 1) + " 段,攻击动画单帧最长停留 " + Ms(run.LongestHoldMs) + " 毫秒;主角受击语音 " + run.Cues.HurtCues + " 条、死亡语音 "
                    + run.Cues.DieCues + " 条(应有 " + expectedVoices + " 条),鬼剑士专属语音 " + run.Cues.Leaks + " 条");
            }
        }

        tally.Check(run.Exception == null, name + " 战斗中抛了 " + run.Exception);
        tally.Check(session.Hits >= 1, name + " 一次命中也没有");
        tally.Check(run.LongestHoldMs <= StallLimitMs, name + " 攻击动画在同一帧上停了 " + Ms(run.LongestHoldMs) + " 毫秒,超过 " + Ms(StallLimitMs));
        tally.Check(run.MaxStage >= 1, name + " 连招一直没打到第二段");
        tally.Check(run.Cues.Leaks == 0, name + " 的声音提示里出现了 " + run.Cues.Leaks + " 条鬼剑士专属语音");
        tally.Check(session.HeroHits >= 1, name + " 主角一次也没被打到,受击语音这一项没有被检验(换种子、房间或副本再试)");
        int voices = run.Cues.HurtCues + run.Cues.DieCues;
        tally.Check(run.Cues.DieCues <= 1 && voices >= expectedVoices && voices <= expectedVoices + 1,
            name + " 受击与死亡语音的条数(" + voices + ")与没被挡下的受击次数(" + expectedVoices + ")对不上");
        tally.Check(run.Cues.DieCues == (session.HeroDead ? 1 : 0), name + " 死亡语音的条数与主角倒没倒下对不上");

        // ② 动作巡礼(没有怪、有生命与魔法)
        TourPhase(assets, mapPath, job, opts, tally, name);

        // ③ 生命压到 1 再打:挨一下就倒
        DeathPhase(assets, mapPath, job, seconds, opts, tally, name);

        // ⑤ 没武器的枪手:占位攻击与同级鬼剑士对照(G-1c)
        PlaceholderPhase(assets, mapPath, profile, seconds, opts, tally, name);
    }

    /// <summary>让自动机打 <paramref name="seconds"/> 秒(房间里的怪都死了就提前停;<paramref name="stopOnDeath"/> 时主角倒下也停),逐步收集声音提示与攻击动画的停留。</summary>
    /// <param name="passiveUntilHit">
    /// 为真时主角照自动机的走位靠近怪,但不出手,等怪打到他一次再放手去打(G-1c:带占位的枪手清房很快,常常在被怪打到之前就清完,
    /// 要检验受击与死亡语音就得让他先挨一下;缺省 false 是原来的打法)。
    /// </param>
    private static CombatRun Fight(RoomCombatSession session, double seconds, bool stopOnDeath, bool passiveUntilHit = false)
    {
        var run = new CombatRun();
        var bot = new DungeonBot(false);
        var scratch = new List<SoundCue>();
        TownHero hero = session.Hero;
        double limit = seconds * 1000.0;
        double step = CombatScript.StepMs;
        var holdKey = (Motion: HeroMotion.Rest, Stage: -1, Frame: -1);
        double holdMs = 0;
        try
        {
            while (run.SimulatedMs < limit)
            {
                bool attack = bot.NextInRoom(session, out int dirX, out int dirY);
                if (passiveUntilHit && session.HeroHits == 0)
                {
                    attack = false;                                          // 照自动机的走位靠近怪,但不出手,等挨到一次(G-1c)
                }
                session.Update(step, dirX, dirY, attack, false);
                run.SimulatedMs += step;

                if (hero.IsAttacking)
                {
                    var key = (hero.Motion, hero.AttackStage, hero.CurrentFrame);
                    holdMs = key == holdKey ? holdMs + step : step;
                    holdKey = key;
                    run.LongestHoldMs = Math.Max(run.LongestHoldMs, holdMs);
                    if (hero.Motion == HeroMotion.Attack)
                    {
                        run.MaxStage = Math.Max(run.MaxStage, hero.AttackStage);
                    }
                }
                else
                {
                    holdKey = (HeroMotion.Rest, -1, -1);
                    holdMs = 0;
                }

                scratch.Clear();
                session.DrainSounds(scratch);
                foreach (SoundCue cue in scratch)
                {
                    run.Cues.Add(cue);
                }

                if (session.AliveCount == 0)
                {
                    run.Cleared = true;
                    break;
                }
                if (stopOnDeath && session.HeroDead)
                {
                    break;
                }
            }
        }
        catch (Exception e)
        {
            run.Exception = e.GetType().Name;
        }
        return run;
    }

    // ------------------------------------------------------------------ 动作巡礼

    private sealed class TourRun
    {
        public bool Normal;
        public bool Jumped;
        public bool JumpAttacked;
        public bool Ran;
        public bool DashAttacked;
        public bool BackStepped;
        public int Casts;
        public int Cooldowns;
        public int NoMps;
        public int NotBound;
        public int NotImplemented;
        public int Busy;
        public readonly List<string> Trail = new();
        public readonly CueTally Cues = new();
        public string? Exception;
    }

    /// <summary>
    /// 按固定顺序把主角能做的动作走一遍(房间里没有怪,没有任何外来的打断):普攻、起跳、空中攻击、奔跑与冲刺攻击;
    /// 魔法耗尽时按六个技能键(没绑的是"没绑",绑了但魔法不够的是"魔法不够")、魔法回满后各按一次、紧接着再按一次(冷却中)。
    /// 目的不是看动作好不好看,而是让会话里每个发声点(起跳、落地、后跳、普攻、冲刺攻击、空中攻击、魔法不够、冷却中)真的被走到,统计里有没有串进鬼剑士的语音。
    /// </summary>
    private sealed class TourDriver
    {
        private readonly RoomCombatSession _session;
        private readonly TownHero _hero;
        private readonly List<SoundCue> _scratch = new();

        public TourDriver(RoomCombatSession session)
        {
            _session = session;
            _hero = session.Hero;
            Run = new TourRun();
        }

        public TourRun Run { get; }

        public bool Free => _hero.Motion == HeroMotion.Rest || _hero.Motion == HeroMotion.Move;

        public void Step(int dirX = 0, bool attack = false, bool jump = false, SkillKeys skills = SkillKeys.None)
        {
            _session.Update(CombatScript.StepMs, dirX, 0, attack, jump, skills);
            switch (_hero.Motion)
            {
                case HeroMotion.Attack:
                    Run.Normal = true;
                    break;
                case HeroMotion.Jump:
                    Run.Jumped = true;
                    Run.BackStepped |= _hero.IsBackStep;
                    break;
                case HeroMotion.JumpAttack:
                    Run.JumpAttacked = true;
                    break;
                case HeroMotion.Dash:
                    Run.Ran = true;
                    break;
                case HeroMotion.DashAttack:
                    Run.DashAttacked = true;
                    break;
            }
            _scratch.Clear();
            _session.DrainSounds(_scratch);
            foreach (SoundCue cue in _scratch)
            {
                Run.Cues.Add(cue);
            }
        }

        public void Idle(double ms)
        {
            for (double t = 0; t < ms; t += CombatScript.StepMs)
            {
                Step();
            }
        }

        public void IdleUntilFree(double limitMs)
        {
            for (double t = 0; !Free && t < limitMs; t += CombatScript.StepMs)
            {
                Step();
            }
        }

        /// <summary>按一下技能键,记下这一次的结果,再等主角回到站立。</summary>
        public void Press(SkillKeys key)
        {
            Step(skills: key);
            Run.Trail.Add(_session.Skills.LastCastResult.ToString());
            switch (_session.Skills.LastCastResult)
            {
                case SkillCastResult.Cast:
                    Run.Casts++;
                    break;
                case SkillCastResult.Cooldown:
                    Run.Cooldowns++;
                    break;
                case SkillCastResult.NoMp:
                    Run.NoMps++;
                    break;
                case SkillCastResult.NotBound:
                    Run.NotBound++;
                    break;
                case SkillCastResult.NotImplemented:
                    Run.NotImplemented++;
                    break;
                default:
                    Run.Busy++;
                    break;
            }
            IdleUntilFree(TourWaitLimitMs);
        }
    }

    private static void TourPhase(DnfAssets assets, string mapPath, int job, Options opts, Tally tally, string name)
    {
        RoomCombatSession? session;
        try
        {
            session = CreateSession(assets, mapPath, job, opts, false, true);
        }
        catch (Exception e)
        {
            tally.Check(false, name + " 动作巡礼造会话抛了 " + e.GetType().Name);
            return;
        }
        tally.Check(session != null && session.Vitals != null, name + " 动作巡礼造不出带生命魔法的会话");
        if (session == null || session.Vitals == null)
        {
            return;
        }

        var d = new TourDriver(session);
        try
        {
            d.Idle(500);                                                     // 站稳
            d.Step(attack: true);                                            // 普攻
            d.IdleUntilFree(TourWaitLimitMs);
            d.Idle(300);
            d.Step(jump: true);                                              // 起跳、落地
            d.IdleUntilFree(TourWaitLimitMs);
            d.Idle(300);
            d.Step(jump: true);                                              // 空中攻击:升空之后按攻击键
            for (int i = 0; i < 120 && session.Hero.Motion != HeroMotion.JumpAttack; i++)
            {
                d.Step(attack: i > 12);
            }
            d.IdleUntilFree(TourWaitLimitMs);
            d.Idle(300);
            for (int i = 0; i < 3; i++)                                      // 双击右方向键:按、松、按
            {
                d.Step(dirX: 1);
            }
            for (int i = 0; i < 3; i++)
            {
                d.Step();
            }
            for (int i = 0; i < 90 && session.Hero.Motion != HeroMotion.Dash; i++)
            {
                d.Step(dirX: 1);
            }
            for (int i = 0; i < 12; i++)
            {
                d.Step(dirX: 1);
            }
            d.Step(dirX: 1, attack: true);                                   // 奔跑中挥击
            d.IdleUntilFree(TourWaitLimitMs);
            d.Idle(300);

            session.Vitals.TrySpendMp(session.Vitals.Mp);                    // 魔法耗尽:绑了的技能放不出,是"魔法不够"
            foreach (SkillKeys key in SkillSlots)
            {
                d.Idle(200);
                d.Press(key);
            }
            session.Vitals.Restore();                                        // 魔法回满:各按一次,再紧接着按一次(冷却中)
            foreach (SkillKeys key in SkillSlots)
            {
                d.Idle(200);
                d.Press(key);
                d.Press(key);
            }
            d.Idle(300);
        }
        catch (Exception e)
        {
            d.Run.Exception = e.GetType().Name;
        }

        TourRun run = d.Run;
        // 技能槽的事实:绑了键的、放得出的(这一版只有基类共享的五个)、其中带冷却的与耗魔法的——决定"冷却中""魔法不够""后跳"这几个发声点对这个职业走不走得到
        int bound = 0;
        int castable = 0;
        int withCooldown = 0;
        int withMp = 0;
        bool hasBackStep = false;
        foreach (HeroSkillSlot slot in session.Skills.Slots)
        {
            if (slot.Position < 0)
            {
                continue;
            }
            bound++;
            if (!HeroSkills.IsImplemented(job, slot.SkillId))
            {
                continue;
            }
            castable++;
            withCooldown += slot.CooldownMs > 0 ? 1 : 0;
            withMp += slot.ConsumeMp > 0 ? 1 : 0;
            hasBackStep |= slot.SkillId == SkillIds.BackStep;
        }
        Console.WriteLine("  ② 动作巡礼:普攻 " + Yn(run.Normal) + ",起跳 " + Yn(run.Jumped) + ",空中攻击 " + Yn(run.JumpAttacked) + ",奔跑 " + Yn(run.Ran) + ",冲刺攻击 "
            + Yn(run.DashAttacked) + ",后跳 " + Yn(run.BackStepped));
        Console.WriteLine("     技能槽 " + session.Skills.Slots.Count + " 个:绑了键 " + bound + ",其中放得出 " + castable + "(带冷却 " + withCooldown + "、耗魔法 " + withMp
            + ",含后跳 " + Yn(hasBackStep) + ")");
        Console.WriteLine("     六个技能键共按 " + run.Trail.Count + " 次:放出 " + run.Casts + ",冷却中 " + run.Cooldowns + ",魔法不够 " + run.NoMps + ",没绑 " + run.NotBound + ",没实现 "
            + run.NotImplemented + ",不能放 " + run.Busy + ";起跳音效 " + run.Cues.JumpStartCues + " 条,落地音效 " + run.Cues.JumpEndCues + " 条,鬼剑士专属语音 " + run.Cues.Leaks + " 条");
        tally.Check(run.Exception == null, name + " 动作巡礼中抛了 " + run.Exception);
        tally.Check(run.Normal && run.Jumped && run.JumpAttacked && run.DashAttacked, name + " 动作巡礼没有把普攻、起跳、空中攻击、冲刺攻击都走到");
        tally.Check(run.Cues.JumpStartCues >= 1 && run.Cues.JumpEndCues >= 1, name + " 起跳与落地的通用音效没有放");
        tally.Check(run.Cues.Leaks == 0, name + " 动作巡礼的声音提示里出现了 " + run.Cues.Leaks + " 条鬼剑士专属语音");
        tally.Check(!hasBackStep || run.BackStepped, name + " 技能槽里有放得出的后跳,巡礼却没有走到后跳");
        tally.Check(withMp == 0 || run.NoMps >= 1, name + " 有耗魔法的技能,魔法耗尽时按键却没有出现\"魔法不够\"");
        tally.Check(withCooldown == 0 || run.Cooldowns >= 1, name + " 有带冷却的技能,紧接着再按却没有出现\"冷却中\"");
        tally.Check(castable == 0 || run.Casts >= 1, name + " 有放得出的技能,魔法回满之后却一次也没放出来");
    }

    private static string Yn(bool value)
    {
        return value ? "是" : "否";
    }

    // ------------------------------------------------------------------ 倒下

    private static void DeathPhase(DnfAssets assets, string mapPath, int job, double seconds, Options opts, Tally tally, string name)
    {
        if (opts.NoDamage)
        {
            Console.WriteLine("  ③ 倒下:--no-damage 主角没有生命值,不测");
            return;
        }
        RoomCombatSession? session;
        try
        {
            session = CreateSession(assets, mapPath, job, opts, true, true);
        }
        catch (Exception e)
        {
            tally.Check(false, name + " 倒下一段造会话抛了 " + e.GetType().Name);
            return;
        }
        tally.Check(session != null && session.Vitals != null, name + " 倒下一段造不出带生命的会话");
        if (session == null || session.Vitals == null)
        {
            return;
        }
        session.Vitals.Damage(session.Vitals.Hp - 1);
        CombatRun run = Fight(session, seconds, true);
        if (session.HeroHits == 0 && !session.HeroDead && session.Monsters.Count > 0)
        {
            // G-1c:带占位的枪手清房很快,常常在怪碰到他之前就清完了,"挨一下就倒"没被检验到:换一个只留一只怪的新会话(几只怪同时扑上来会同一步打中好几下),
            // 生命压到 1,主角靠近怪但不出手,等怪来打,下面的检查按这一次算
            RoomCombatSession? waited = DemoCombat.CreateJobSession(assets, mapPath, job, opts.Seed, true, ExpCheck.ProgressFor(assets, opts),
                OnlyMonster(session.Monsters[0].Code));
            if (waited != null && waited.Vitals != null)
            {
                Console.WriteLine("  ③′ 上面一次主角没被打到就清完了房间;换只留一只怪的新会话,生命压到 1,主角靠近怪但不出手,等怪来打");
                session = waited;
                session.Vitals.Damage(session.Vitals.Hp - 1);
                run = Fight(session, seconds, true, true);
            }
        }
        Console.WriteLine("  ③ 生命压到 1 再打 " + (run.SimulatedMs / 1000.0).ToString("F1", CultureInfo.InvariantCulture) + " 秒:主角被打 " + session.HeroHits + " 次,"
            + (session.HeroDead ? "主角倒下" : "主角活着") + ",死亡语音 " + run.Cues.DieCues + " 条,受击语音 " + run.Cues.HurtCues + " 条,鬼剑士专属语音 " + run.Cues.Leaks + " 条");
        tally.Check(run.Exception == null, name + " 倒下一段抛了 " + run.Exception);
        tally.Check(session.HeroDead && session.HeroHits == 1, name + " 生命压到 1 之后没有挨一下就倒(被打 " + session.HeroHits + " 次)");
        tally.Check(run.Cues.DieCues == 1 && run.Cues.HurtCues == 0, name + " 倒下时的语音不是恰好一条死亡语音(死亡 " + run.Cues.DieCues + " 条、受击 " + run.Cues.HurtCues + " 条)");
        tally.Check(run.Cues.Leaks == 0, name + " 倒下一段的声音提示里出现了 " + run.Cues.Leaks + " 条鬼剑士专属语音");

        StatusDeath(assets, mapPath, job, opts, tally, name);
    }

    /// <summary>
    /// ④ 异常状态致死:房间里没有怪,生命压到 1,挂一个必中的出血,走时间;被那一跳打死——恰好一条死亡语音、没有受击语音、不算被打(状态伤害不计受击次数)。
    /// 这是会话里"持续伤害把主角打死"的发声点(与被怪物打死的不是同一处)。
    /// </summary>
    private static void StatusDeath(DnfAssets assets, string mapPath, int job, Options opts, Tally tally, string name)
    {
        RoomCombatSession? session;
        try
        {
            session = CreateSession(assets, mapPath, job, opts, false, true);
        }
        catch (Exception e)
        {
            tally.Check(false, name + " 状态致死一段造会话抛了 " + e.GetType().Name);
            return;
        }
        if (session == null || session.Vitals == null || session.HeroStatus == null)
        {
            tally.Check(false, name + " 状态致死一段造不出带生命与异常状态表的会话");
            return;
        }
        session.Vitals.Damage(session.Vitals.Hp - 1);
        ActiveStatusApply applied = session.HeroStatus.Apply(
            ActiveStatusEntry.Create(ActiveStatusKind.Bleeding, ActiveStatusFormulas.CertainProbability, 0, 3000, 100000), session.Vitals.Level, 0.0);
        var cues = new CueTally();
        var scratch = new List<SoundCue>();
        string? failure = null;
        double ms = 0;
        try
        {
            for (; ms < 6000 && !session.HeroDead; ms += CombatScript.StepMs)
            {
                session.Update(CombatScript.StepMs, 0, 0);
                scratch.Clear();
                session.DrainSounds(scratch);
                foreach (SoundCue cue in scratch)
                {
                    cues.Add(cue);
                }
            }
        }
        catch (Exception e)
        {
            failure = e.GetType().Name;
        }
        Console.WriteLine("  ④ 出血致死:挂上 " + Yn(applied == ActiveStatusApply.Applied) + ",走 " + (ms / 1000.0).ToString("F1", CultureInfo.InvariantCulture) + " 秒后"
            + (session.HeroDead ? "主角倒下" : "主角活着") + ",死亡语音 " + cues.DieCues + " 条,受击语音 " + cues.HurtCues + " 条,被打 " + session.HeroHits + " 次,鬼剑士专属语音 " + cues.Leaks + " 条");
        tally.Check(failure == null, name + " 状态致死一段抛了 " + failure);
        tally.Check(applied == ActiveStatusApply.Applied, name + " 出血没有挂上(" + applied + ")");
        tally.Check(session.HeroDead && session.HeroHits == 0, name + " 出血没有把生命为 1 的主角打死,或被算成了被打(被打 " + session.HeroHits + " 次)");
        tally.Check(cues.DieCues == 1 && cues.HurtCues == 0, name + " 出血致死时的语音不是恰好一条死亡语音(死亡 " + cues.DieCues + " 条、受击 " + cues.HurtCues + " 条)");
        tally.Check(cues.Leaks == 0, name + " 状态致死一段的声音提示里出现了 " + cues.Leaks + " 条鬼剑士专属语音");
    }

    // ------------------------------------------------------------------ ⑤ 占位攻击对照(G-1c)

    /// <summary>占位对照里每只怪掷几个固定种子(同一个种子给鬼剑士与枪手各掷一次)。</summary>
    private const int PlaceholderSeedCount = 8;

    /// <summary>
    /// "同一数量级"的线:鬼剑士 / 枪手的第 1 段普攻伤害总比落在 [1 / 线, 线] 里算持平;打死一只怪的击数不超过鬼剑士的这么多倍。
    /// 没有占位时枪手每击落在下限 1 点,比值与击数都会比这大得多。这是占位的粗核对(两个职业的普攻系数在真实数据里本来就不同,不要求相等),不是手感的判断。
    /// </summary>
    private const double PlaceholderRatioLimit = 10.0;

    private sealed class KillRun
    {
        public bool Killed;
        public int Hits;
        public long Damage;
        public double Ms;
        public int HpMax;
        public string? Exception;

        public string Describe()
        {
            if (Exception != null)
            {
                return "没测成(" + Exception + ")";
            }
            if (Killed)
            {
                return Hits + " 击(" + (Ms / 1000.0).ToString("F1", CultureInfo.InvariantCulture) + " 秒)";
            }
            double share = HpMax > 0 ? 100.0 * Damage / HpMax : 0.0;
            return (Ms / 1000.0).ToString("F0", CultureInfo.InvariantCulture) + " 秒内没杀死(命中 " + Hits + " 次,伤害合计是它生命的 "
                + share.ToString("F1", CultureInfo.InvariantCulture) + "%)";
        }
    }

    /// <summary>让自动机打 <paramref name="seconds"/> 秒,房间里那一只怪死了就停;主角每步回满(这一段只量"打死一只怪要几击",不比谁抗打)。</summary>
    private static KillRun HitsToKill(RoomCombatSession session, double seconds)
    {
        var run = new KillRun();
        if (session.Monsters.Count == 0)
        {
            run.Exception = "房间里没有怪";
            return run;
        }
        run.HpMax = session.Monsters[0].HpMax;
        var bot = new DungeonBot(false);
        double limit = seconds * 1000.0;
        double step = CombatScript.StepMs;
        try
        {
            while (run.Ms < limit)
            {
                bool attack = bot.NextInRoom(session, out int dirX, out int dirY);
                session.Update(step, dirX, dirY, attack, false);
                run.Ms += step;
                session.Vitals?.Restore();
                if (session.AliveCount == 0)
                {
                    run.Killed = true;
                    break;
                }
            }
        }
        catch (Exception e)
        {
            run.Exception = e.GetType().Name;
        }
        run.Hits = session.Hits;
        run.Damage = session.TotalDamage;
        return run;
    }

    /// <summary>只留一只怪的出生点计划:房间地图里第一个编号是 <paramref name="code"/> 的出生点(没有就一只也不留)。</summary>
    private static Func<RoomMap, IReadOnlyList<RoomMonsterSpawn>> OnlyMonster(int code)
    {
        return map =>
        {
            var one = new List<RoomMonsterSpawn>();
            foreach (RoomMonsterSpawn spawn in map.Monsters)
            {
                if (spawn.Code == code)
                {
                    one.Add(spawn);
                    break;
                }
            }
            return one;
        };
    }

    private static bool IsZero(EquipmentStats stats)
    {
        return stats.PhysicalAttack == 0 && stats.MagicalAttack == 0 && stats.PhysicalCritical == 0f && stats.MagicalCritical == 0f;
    }

    private static bool SameEquipment(EquipmentStats a, EquipmentStats b)
    {
        return a.PhysicalAttack == b.PhysicalAttack && a.MagicalAttack == b.MagicalAttack
            && a.PhysicalCritical == b.PhysicalCritical && a.MagicalCritical == b.MagicalCritical;
    }

    private static string Ratio(double value)
    {
        return double.IsInfinity(value) ? "无穷大" : value.ToString("F3", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// ⑤ 没武器的枪手,占位攻击数值(<see cref="JobCombatPanel"/>)与同级鬼剑士对照,只在 <c>combat</c> 里跑、只打印个数与比值:
    /// 两个会话——枪手(按档案造,装备栏没武器 → 面板带占位)、同级鬼剑士(老路径,外观里穿着起手武器)——同一间房、同样的进度;
    /// 对每只怪、每个固定种子,两边各掷一次第 1 段普攻的原版公式伤害(<see cref="RoomCombatSession.RollFormulaDamage"/>,不改会话状态),比总和;
    /// 再各造一个只留一只真怪的房间,自动机打 <c>--seconds</c> 秒,数打死它要几击。
    /// "没有占位"的对照不在这里:要看改动前的数,把 <c>RoomCombat.cs</c> 里两处 <c>JobCombatPanel.WithPlaceholder</c> 调用暂时还原重编、跑同一条命令即可
    /// (还原后这一段会报"装备加成与鬼剑士不同"失败,数照常打印)。
    /// </summary>
    private static void PlaceholderPhase(DnfAssets assets, string mapPath, JobCombatProfile profile, double seconds, Options opts, Tally tally, string name)
    {
        if (opts.NoDamage)
        {
            Console.WriteLine("  ⑤ 占位攻击:--no-damage 主角没有攻击面板与生命值,不测");
            return;
        }
        HeroProgress? gunnerProgress = ExpCheck.ProgressFor(assets, opts);
        bool slotWeapon = gunnerProgress != null && gunnerProgress.Worn.Get(EquipmentParts.Weapon) != null;
        RoomCombatSession? gunner;
        RoomCombatSession? sword;
        try
        {
            gunner = DemoCombat.CreateJobSession(assets, mapPath, profile.Job, opts.Seed, true, gunnerProgress);
            sword = DemoCombat.CreateSession(assets, mapPath, DemoHero.StarterWeapon, opts.Seed, true, ExpCheck.ProgressFor(assets, opts));
        }
        catch (Exception e)
        {
            tally.Check(false, name + " 占位对照造会话抛了 " + e.GetType().Name);
            return;
        }
        if (gunner == null || sword == null)
        {
            tally.Check(false, name + " 占位对照造不出会话(基础外观读不出)");
            return;
        }
        if (!gunner.UsesFormulaDamage || !sword.UsesFormulaDamage || gunner.Strikes.Count == 0 || sword.Strikes.Count == 0)
        {
            tally.Check(false, name + " 占位对照用的会话没有攻击面板、公式常量或普攻信息(原版公式伤害走不起来)");
            return;
        }
        int monsters = Math.Min(sword.Monsters.Count, gunner.Monsters.Count);
        tally.Check(monsters > 0, name + " 占位对照的房间里没有怪");
        if (monsters == 0)
        {
            return;
        }

        EquipmentStats gunnerEquip = gunner.Panel.Equipment;
        bool sameEquip = SameEquipment(gunnerEquip, sword.Panel.Equipment);
        bool sameMonsters = true;
        long sumSword = 0;
        long sumGunner = 0;
        double minRatio = double.MaxValue;
        double maxRatio = 0.0;
        for (int i = 0; i < monsters; i++)
        {
            sameMonsters &= sword.Monsters[i].Code == gunner.Monsters[i].Code;
            long rowSword = 0;
            long rowGunner = 0;
            for (int k = 0; k < PlaceholderSeedCount; k++)
            {
                uint seed = unchecked((uint)opts.Seed * 2654435761u + (uint)(k + 1) * 40503u);
                rowSword += sword.RollFormulaDamage(sword.Strikes[0], sword.Monsters[i], seed, out _);
                rowGunner += gunner.RollFormulaDamage(gunner.Strikes[0], gunner.Monsters[i], seed, out _);
            }
            sumSword += rowSword;
            sumGunner += rowGunner;
            double rowRatio = rowGunner > 0 ? (double)rowSword / rowGunner : double.PositiveInfinity;
            minRatio = Math.Min(minRatio, rowRatio);
            maxRatio = Math.Max(maxRatio, rowRatio);
        }
        double ratio = sumGunner > 0 ? (double)sumSword / sumGunner : double.PositiveInfinity;

        Console.WriteLine("  ⑤ 占位攻击(第 1 段普攻的原版公式伤害,同一间房 " + monsters + " 只怪 × " + PlaceholderSeedCount + " 个固定种子 = " + monsters * PlaceholderSeedCount
            + " 组;枪手装备栏里" + (slotWeapon ? "穿着" : "没有") + "武器):");
        Console.WriteLine("     装备加成四项与同级鬼剑士相同 " + Yn(sameEquip) + ",枪手的装备加成全零 " + Yn(IsZero(gunnerEquip)) + ";鬼剑士 / 枪手 = " + Ratio(ratio)
            + "(逐只怪最小 " + Ratio(minRatio) + "、最大 " + Ratio(maxRatio) + ")");
        tally.Check(sameMonsters, name + " 占位对照两个会话里的怪物对不上");
        tally.Check(sameEquip, name + " 枪手面板的装备加成与同级鬼剑士不一样(占位没有生效,或鬼剑士那边穿着别的)");
        tally.Check(!IsZero(gunnerEquip), name + " 枪手面板的装备加成全零(占位没有生效,或读不出鬼剑士起手武器的攻击力)");
        tally.Check(ratio >= 1.0 / PlaceholderRatioLimit && ratio <= PlaceholderRatioLimit, name + " 鬼剑士 / 枪手的伤害总比 " + Ratio(ratio) + " 不在同一数量级");

        // 只留一只真怪(房间里第一只造得出来的那种),两边各让自动机打 --seconds 秒,数打死它要几击
        Func<RoomMap, IReadOnlyList<RoomMonsterSpawn>> onlyOne = OnlyMonster(gunner.Monsters[0].Code);
        RoomCombatSession? oneSword;
        RoomCombatSession? oneGunner;
        try
        {
            oneSword = DemoCombat.CreateSession(assets, mapPath, DemoHero.StarterWeapon, opts.Seed, true, ExpCheck.ProgressFor(assets, opts), onlyOne);
            oneGunner = DemoCombat.CreateJobSession(assets, mapPath, profile.Job, opts.Seed, true, ExpCheck.ProgressFor(assets, opts), onlyOne);
        }
        catch (Exception e)
        {
            tally.Check(false, name + " 占位对照造只有一只怪的会话抛了 " + e.GetType().Name);
            return;
        }
        if (oneSword == null || oneGunner == null)
        {
            tally.Check(false, name + " 占位对照造不出只有一只怪的会话");
            return;
        }
        KillRun killSword = HitsToKill(oneSword, seconds);
        KillRun killGunner = HitsToKill(oneGunner, seconds);
        string secondsText = seconds.ToString("F0", CultureInfo.InvariantCulture);
        Console.WriteLine("     打死一只真怪(" + secondsText + " 秒自动机,主角不死):同级鬼剑士 " + killSword.Describe() + ";枪手 " + killGunner.Describe());
        tally.Check(killSword.Exception == null && killGunner.Exception == null, name + " 占位对照打一只怪那一段没测成");
        tally.Check(!killSword.Killed || killGunner.Killed, name + " 同级鬼剑士 " + secondsText + " 秒里杀得死这只怪,枪手却杀不死");
        tally.Check(!killSword.Killed || !killGunner.Killed || killGunner.Hits <= PlaceholderRatioLimit * killSword.Hits,
            name + " 枪手打死这只怪用了 " + killGunner.Hits + " 击,超过同级鬼剑士(" + killSword.Hits + " 击)的 " + PlaceholderRatioLimit.ToString("F0", CultureInfo.InvariantCulture) + " 倍");
    }

    // ------------------------------------------------------------------ look(G-1b)

    /// <summary>look 里每套装备的挑法:每个部位从"副本画得全"的件里取几件(首、中、尾),一套里每个部位取同一档的那一件。</summary>
    private const int LookSetCount = 3;

    private static readonly string[] LookPartNames = { "帽子", "头发", "脸", "上衣", "裤子", "鞋", "胸", "腰带", "皮肤", "灵气", "武器" };

    /// <summary>look 里一个部位(0 到 9 时装、10 武器)的统计:全是个数,物品只按件数计,不留名字与路径。</summary>
    private sealed class LookBucket
    {
        /// <summary>物品目录里这个职业能穿的件数。</summary>
        public int Usable;

        /// <summary>没有这个职业的外观:脚本读不出、部位对不上、没有本职业的块或没有图层(灵气是这一类)。</summary>
        public int NoLook;

        /// <summary>有外观,但城镇那一关就画不出(图片缺)。</summary>
        public int ImageMissing;

        /// <summary>过了城镇那一关。</summary>
        public int TownOk;

        /// <summary>其中副本里每个动作都画得全(会真穿上)。</summary>
        public int Drawable;

        /// <summary>画得全的件里,帧数比"副本动作用到的最大帧号 + 1"多出来的最小余量(帧);没有画得全的件时是 <see cref="int.MaxValue"/>。0 就是刚好够用。</summary>
        public int MinSlack = int.MaxValue;

        /// <summary>画得全的件里余量为 0(刚好够用)的件数:规则的边界上有多少件。</summary>
        public int TightCount;

        /// <summary>其中副本里某个动作画不全(整件跳过)。</summary>
        public int SkippedMotion;

        /// <summary>画不全的件里,各动作种类缺的件数(一件可以缺好几个种类)。</summary>
        public readonly int[] ByKind = new int[DungeonMotionSet.KindCount];

        /// <summary>画得全的件(按物品目录里的顺序)。</summary>
        public readonly List<ItemInfo> Items = new();
    }

    private static void RunLook(DnfAssets assets, Options opts, Tally tally)
    {
        double seconds = opts.SecondsGiven ? opts.Seconds : DefaultCombatSeconds;
        var data = new GameData(new PvfScriptSource(assets.Pvf));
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
        Console.WriteLine("装备总数 " + gear.Count);
        string? mapPath = PickRoom(assets, opts.Dungeon, out int monsters);
        tally.Check(mapPath != null, "副本的房间池里挑不出带怪的普通房间");
        if (mapPath == null)
        {
            return;
        }
        Console.WriteLine("房间:怪物 " + monsters + " 只;每套装备自动机最多打 " + seconds.ToString("F0", CultureInfo.InvariantCulture) + " 秒,种子 " + opts.Seed
            + ",怪物" + (opts.NoDamage ? "不还手" : "还手"));
        foreach (int job in Jobs)
        {
            if (Wanted(opts, job))
            {
                LookJob(assets, data, gear, mapPath, job, seconds, opts, tally);
            }
        }
    }

    private static void LookJob(DnfAssets assets, GameData data, List<ItemInfo> gear, string mapPath, int job, double seconds, Options opts, Tally tally)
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
        AvatarClass cls = baseOutfit.Class;

        // 副本里用到的动作:各种类有几个动画
        DungeonMotionSet motions = DungeonMotionSet.Read(assets, profile.ChrPath);
        var perKind = new int[DungeonMotionSet.KindCount];
        foreach (DungeonMotion motion in motions.Motions)
        {
            perKind[(int)motion.Kind]++;
        }
        Console.WriteLine("  副本动作(种类=动画数):" + string.Join(",", Enumerable.Range(0, perKind.Length).Select(k => DungeonMotionSet.KindName((DungeonMotionKind)k) + "=" + perKind[k])));
        tally.Check(perKind[(int)DungeonMotionKind.Waiting] > 0 && perKind[(int)DungeonMotionKind.Move] > 0 && perKind[(int)DungeonMotionKind.Attack] > 0
            && perKind[(int)DungeonMotionKind.Damage] > 0 && perKind[(int)DungeonMotionKind.Down] > 0, name + " 的副本动作缺基本的几类(战斗站立、行走、普攻、受击、倒地)");

        // 物品目录里这个职业能穿的武器与时装:城镇那一关、副本这一关各过了多少
        var wardrobe = new AvatarWardrobe(assets, baseOutfit);
        var rule = new DungeonLookRule(assets, cls, motions);
        var buckets = new LookBucket[EquipmentParts.Weapon + 1];
        for (int i = 0; i < buckets.Length; i++)
        {
            buckets[i] = new LookBucket();
        }
        foreach (ItemInfo item in gear)
        {
            int part = item.Part;
            bool weapon = part == EquipmentParts.Weapon;
            if (!weapon && !(EquipmentParts.IsAvatar(part) && part < AvatarWardrobe.PartCount))
            {
                continue;
            }
            if (!EquipRules.UsableBy(item, job))
            {
                continue;
            }
            LookBucket bucket = buckets[part];
            bucket.Usable++;
            AvatarItem? look;
            bool town = weapon ? OnlineLook.TryReadWeapon(assets, cls, item.Path, out look) : OnlineLook.TryReadAvatar(assets, wardrobe, item.Path, part, out look);
            if (!town || look == null)
            {
                // 画不出来的原因只分两类:这个职业根本没有这件的外观,或有外观但城镇那一关就缺图
                AvatarItem? read = ReadLookItem(assets, cls, item.Path);
                bool hasLook = read != null && (weapon || AvatarWardrobe.PartOf(read) == part) && read.HasVariation && (read.IsSkin || read.Layers.Count > 0);
                if (hasLook)
                {
                    bucket.ImageMissing++;
                }
                else
                {
                    bucket.NoLook++;
                }
                continue;
            }
            bucket.TownOk++;
            int missing = rule.MissingMotions(look);
            if (missing == 0)
            {
                bucket.Drawable++;
                bucket.Items.Add(item);
                int slack = LookSlack(assets, cls, look, motions);
                bucket.MinSlack = Math.Min(bucket.MinSlack, slack);
                bucket.TightCount += slack == 0 ? 1 : 0;
                continue;
            }
            bucket.SkippedMotion++;
            for (int kind = 0; kind < DungeonMotionSet.KindCount; kind++)
            {
                if ((missing & (1 << kind)) != 0)
                {
                    bucket.ByKind[kind]++;
                }
            }
        }
        var total = new LookBucket();
        for (int part = 0; part < buckets.Length; part++)
        {
            LookBucket b = buckets[part];
            if (b.Usable == 0)
            {
                continue;
            }
            total.Usable += b.Usable;
            total.NoLook += b.NoLook;
            total.ImageMissing += b.ImageMissing;
            total.TownOk += b.TownOk;
            total.Drawable += b.Drawable;
            total.MinSlack = Math.Min(total.MinSlack, b.MinSlack);
            total.TightCount += b.TightCount;
            total.SkippedMotion += b.SkippedMotion;
            for (int kind = 0; kind < DungeonMotionSet.KindCount; kind++)
            {
                total.ByKind[kind] += b.ByKind[kind];
            }
            Console.WriteLine("  " + LookPartNames[part] + ":" + LookBucketLine(b));
        }
        Console.WriteLine("  合计:" + LookBucketLine(total));
        tally.Check(total.TownOk == total.Drawable + total.SkippedMotion, name + " 的统计对不上(城镇可显示 " + total.TownOk + " ≠ 画得全 " + total.Drawable + " + 缺动作 " + total.SkippedMotion + ")");
        tally.Check(total.Usable == total.NoLook + total.ImageMissing + total.TownOk, name + " 的统计对不上(能穿 " + total.Usable + " ≠ 无外观 + 缺图 + 城镇可显示)");
        tally.Check(buckets[EquipmentParts.Weapon].Drawable > 0, name + " 没有一把副本里每个动作都画得全的武器(没有可穿的武器去打)");

        LookWeaponLayers(assets, data, job, baseOutfit, motions, buckets[EquipmentParts.Weapon].Items);

        // 挑几套画得全的装备,经联网主角进度造职业会话打一场,与空手基线比
        LookFightResult baseline = LookFight(assets, data, mapPath, job, Array.Empty<ItemInfo>(), seconds, opts);
        Console.WriteLine("  空手基线:" + LookFightLine(baseline));
        tally.Check(baseline.Failure == null && baseline.Active, name + " 空手基线没有跑起来:" + baseline.Failure);
        tally.Check(baseline.ShotsFired == 0, name + " 空手基线开出了子弹(没穿枪该走近战)");
        for (int set = 0; set < LookSetCount; set++)
        {
            List<ItemInfo> picked = PickLookSet(buckets, set);
            int avatars = picked.Count(i => i.Part != EquipmentParts.Weapon);
            bool hasWeapon = picked.Any(i => i.Part == EquipmentParts.Weapon);
            LookFightResult r = LookFight(assets, data, mapPath, job, picked, seconds, opts);
            Console.WriteLine("  第 " + (set + 1) + " 套(武器 " + (hasWeapon ? 1 : 0) + " 把,时装 " + avatars + " 件):" + LookFightLine(r));
            // M3a 起穿着枪的联网枪手地面普攻走开枪链,战斗本就与空手不同(链本身由 ground 核对);时装仍不进战斗,
            // 所以带武器的套比"只穿这把武器"的基线、没有武器的套比空手基线
            LookFightResult reference = baseline;
            string referenceName = "空手基线";
            ItemInfo? worn = picked.FirstOrDefault(i => i.Part == EquipmentParts.Weapon);
            if (worn != null)
            {
                reference = LookFight(assets, data, mapPath, job, new[] { worn }, seconds, opts);
                referenceName = "只穿这把武器的基线";
                Console.WriteLine("      只穿这把武器:" + LookFightLine(reference));
                tally.Check(reference.Failure == null && reference.Active, name + " 第 " + (set + 1) + " 套的“只穿这把武器”基线没有跑起来:" + reference.Failure);
                tally.Check(r.ShotsFired >= 1, name + " 第 " + (set + 1) + " 套穿着枪,一场战斗里却一枪也没开(地面开枪链没起作用)");
            }
            tally.Check(r.Failure == null, name + " 第 " + (set + 1) + " 套打斗中出错:" + r.Failure);
            tally.Check(r.Active, name + " 第 " + (set + 1) + " 套没有穿上服务端外观(外观链没起作用)");
            tally.Check(r.Report.HasValue && r.Report.Value.Weapon == (hasWeapon ? OnlineWeaponLook.Shown : OnlineWeaponLook.None)
                && r.Report.Value.AvatarsWanted == avatars && r.Report.Value.AvatarsShown == avatars,
                name + " 第 " + (set + 1) + " 套的对账不对:" + (r.Report.HasValue ? r.Report.Value.ToString() : "无"));
            tally.Check(r.LongestHoldMs <= StallLimitMs, name + " 第 " + (set + 1) + " 套攻击动画在同一帧上停了 " + Ms(r.LongestHoldMs) + " 毫秒");
            tally.Check(r.Hits >= 1, name + " 第 " + (set + 1) + " 套一次命中也没有");
            tally.Check(SameFight(r, reference), name + " 第 " + (set + 1) + " 套的战斗结果与" + referenceName + "不同(全套 / 基线:" + FightDiff(r, reference) + ";时装不进战斗,该与基线一样)");
            tally.Check(r.Leaks == 0, name + " 第 " + (set + 1) + " 套的声音提示里出现了鬼剑士专属语音");
            int voices = r.HurtCues + r.DieCues;
            tally.Check(r.DieCues <= 1 && voices >= r.ExpectedVoices && voices <= r.ExpectedVoices + 1,
                name + " 第 " + (set + 1) + " 套受击与死亡语音的条数(" + voices + ")与没被挡下的受击次数(" + r.ExpectedVoices + ")对不上");
            tally.Check(r.DieCues == (r.HeroDead ? 1 : 0), name + " 第 " + (set + 1) + " 套死亡语音的条数与主角倒没倒下对不上");
        }
    }

    private static string LookBucketLine(LookBucket b)
    {
        string kinds = string.Join(",", Enumerable.Range(0, b.ByKind.Length).Where(k => b.ByKind[k] > 0)
            .Select(k => DungeonMotionSet.KindName((DungeonMotionKind)k) + "=" + b.ByKind[k]));
        return "能穿 " + b.Usable + ";城镇画不出 " + (b.NoLook + b.ImageMissing) + "(无外观 " + b.NoLook + ",缺图 " + b.ImageMissing + ");城镇可显示 " + b.TownOk
            + ":副本画得全 " + b.Drawable + (b.Drawable > 0 ? "(最小余量 " + b.MinSlack + " 帧,刚好够用的 " + b.TightCount + " 件)" : string.Empty)
            + ",因缺动作跳过 " + b.SkippedMotion + (kinds.Length > 0 ? "(缺的动作:" + kinds + ")" : string.Empty);
    }

    /// <summary>
    /// 一件副本里画得全的装备的"帧数余量":它所有图片里最少的帧数,减去副本各动作用到的最大帧号再加 1。0 是刚好够用,负数是不够(规则不会放行)。
    /// 皮肤类时装看它换上的那张身体图。用来看规则的边界上有没有件、余量是不是大到规则形同虚设。
    /// </summary>
    private static int LookSlack(DnfAssets assets, AvatarClass cls, AvatarItem item, DungeonMotionSet motions)
    {
        int need = 0;
        foreach (DungeonMotion motion in motions.Motions)
        {
            need = Math.Max(need, motion.MaxFrame + 1);
        }
        int fewest = int.MaxValue;
        if (item.IsSkin)
        {
            fewest = assets.FrameCountOf(cls.BodyImage(item.AvatarNumber));
        }
        else
        {
            foreach (AvatarLayer layer in item.Layers)
            {
                fewest = Math.Min(fewest, assets.FrameCountOf(layer.ImagePath));
            }
        }
        return fewest == int.MaxValue ? 0 : fewest - need;
    }

    private static AvatarItem? ReadLookItem(DnfAssets assets, AvatarClass cls, string path)
    {
        try
        {
            return AvatarItem.Read(assets, cls, path.Replace('\\', '/'));
        }
        catch (DnfFormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// 画得全的武器里,每把武器的图层动画(装备脚本目录下 &lt;层名&gt;/&lt;动作&gt;.ani,枪手的攻击框写在角色自己的动画里,图层动画有没有、带不带攻击框决定
    /// <see cref="HeroStrikeBoxes"/> 会不会因为穿上这把武器多出攻击框),以及跟武器走的常量(角色脚本的 [weapon hit info] 与 [weapon wav] 按武器的 [sub type] 读得到几把):只打印件数。
    /// </summary>
    private static void LookWeaponLayers(DnfAssets assets, GameData data, int job, AvatarOutfit baseOutfit, DungeonMotionSet motions, List<ItemInfo> weapons)
    {
        CharacterDef? chr = data.GetCharacter(job);
        int hitReadable = 0;
        int stunPositive = 0;
        int rateSet = 0;
        int soundReadable = 0;
        var files = new List<string>();
        foreach (DungeonMotion motion in motions.Motions)
        {
            if (motion.Kind == DungeonMotionKind.Attack || motion.Kind == DungeonMotionKind.DashAttack || motion.Kind == DungeonMotionKind.JumpAttack)
            {
                files.Add(motion.Path.Substring(motion.Path.LastIndexOf('/') + 1));
            }
        }
        int withLayerAni = 0;
        int withBoxes = 0;
        int checkedCount = 0;
        foreach (ItemInfo weapon in weapons)
        {
            AvatarItem? item = ReadLookItem(assets, baseOutfit.Class, weapon.Path);
            if (item == null)
            {
                continue;
            }
            checkedCount++;
            if (chr != null && chr.TryGetWeaponHitInfo(item.SubType, out WeaponHitInfo hit))
            {
                hitReadable++;
                stunPositive += hit.StunMs > 0 ? 1 : 0;
                rateSet += hit.DelayRate >= 0f ? 1 : 0;
            }
            if (chr != null && chr.TryGetWeaponSound(item.SubType, out _))
            {
                soundReadable++;
            }
            AvatarOutfit armed = baseOutfit.WithWeapon(item);
            bool any = false;
            bool boxes = false;
            foreach (string file in files)
            {
                foreach (string path in armed.WeaponAnimationPaths(file))
                {
                    AniFile? ani = assets.LoadAni(path);
                    if (ani == null)
                    {
                        continue;
                    }
                    any = true;
                    foreach (AniFrame frame in ani.Frames)
                    {
                        foreach (AniBox box in frame.Boxes)
                        {
                            boxes |= box.Type == AniBoxType.Attack;
                        }
                    }
                }
            }
            withLayerAni += any ? 1 : 0;
            withBoxes += boxes ? 1 : 0;
        }
        Console.WriteLine("  画得全的武器 " + checkedCount + " 把:图层动画(攻击、冲刺攻击、空中攻击三类)读得到的 " + withLayerAni + " 把,其中带攻击框(类型 15)的 " + withBoxes + " 把;"
            + "跟武器走的常量:[weapon hit info] 读得到 " + hitReadable + " 把(命中停顿大于 0 的 " + stunPositive + " 把,延迟倍率有值的 " + rateSet + " 把),[weapon wav] 读得到 " + soundReadable + " 把");
    }

    /// <summary>第 <paramref name="set"/> 套:每个部位(时装 0 到 8 与武器)从画得全的件里按"首、中、尾"取第 set 档;没有画得全的件的部位跳过。</summary>
    private static List<ItemInfo> PickLookSet(LookBucket[] buckets, int set)
    {
        var picked = new List<ItemInfo>();
        for (int part = 0; part < buckets.Length; part++)
        {
            if (part == EquipmentParts.AuroraAvatar)
            {
                continue;   // 灵气没有换装图层
            }
            List<ItemInfo> items = buckets[part].Items;
            if (items.Count == 0)
            {
                continue;
            }
            int index = LookSetCount <= 1 ? 0 : set * (items.Count - 1) / (LookSetCount - 1);
            picked.Add(items[index]);
        }
        return picked;
    }

    private sealed class LookFightResult
    {
        public string? Failure;
        public bool Active;
        public OnlineLookReport? Report;
        public double SimulatedMs;
        public bool Cleared;
        public int Hits;
        public int Kills;
        public int HeroHits;
        public int GuardBlocks;
        public bool HeroDead;
        public double LongestHoldMs;
        public int MaxStage;
        public int HurtCues;
        public int DieCues;
        public int Leaks;
        public bool WeaponStunPositive;
        public bool WeaponDelayRateSet;
        public bool WeaponSoundSet;

        /// <summary>主角这一局开出的子弹数(会话的开枪计数;M3a 起穿着枪的联网枪手地面普攻走开枪链,空手与近战为 0)。</summary>
        public int ShotsFired;
        public int ExpectedVoices => HeroHits - GuardBlocks;
    }

    /// <summary>
    /// 用联网主角进度(角色列表紧凑记录的外观起点:每件装备一条槽位记录,槽号就是部位号)造职业会话,自动机打 <paramref name="seconds"/> 秒。
    /// <paramref name="items"/> 为空就是空手基线。造会话与打斗中的异常记在 <see cref="LookFightResult.Failure"/>(只记异常类型名)。
    /// </summary>
    private static LookFightResult LookFight(DnfAssets assets, GameData data, string mapPath, int job, IReadOnlyList<ItemInfo> items, double seconds, Options opts)
    {
        var result = new LookFightResult();
        try
        {
            var entries = new List<OnlineItemSlotEntry>();
            foreach (ItemInfo item in items)
            {
                entries.Add(new OnlineItemSlotEntry((ushort)item.Part, (uint)item.Code));
            }
            var hero = new OnlineHeroProfile(0, 9201, 9202, job, 0, 0, 0, Math.Max(1, opts.HeroLevel), "look", "look", entries.Count, null, default, null, true, entries);
            HeroProgress? progress = HeroProgress.CreateOnline(data, null, hero);
            if (progress == null)
            {
                result.Failure = "造不出联网主角进度";
                return result;
            }
            RoomCombatSession? session = DemoCombat.CreateJobSession(assets, mapPath, job, opts.Seed, !opts.NoDamage, progress, null);
            if (session == null)
            {
                result.Failure = "造不出会话";
                return result;
            }
            result.Active = session.JobLookActive;
            result.Report = session.JobLookReport;
            result.WeaponStunPositive = session.WeaponStunMs > 0;
            result.WeaponDelayRateSet = session.WeaponDelayRate >= 0f;
            result.WeaponSoundSet = !session.HeroWeaponSound.IsEmpty;
            CombatRun run = Fight(session, seconds, false);
            result.Failure = run.Exception;
            result.SimulatedMs = run.SimulatedMs;
            result.Cleared = run.Cleared;
            result.Hits = session.Hits;
            result.Kills = session.Kills;
            result.HeroHits = session.HeroHits;
            result.GuardBlocks = session.GuardBlocks;
            result.HeroDead = session.HeroDead;
            result.ShotsFired = session.HeroShotsFired;
            result.LongestHoldMs = run.LongestHoldMs;
            result.MaxStage = run.MaxStage;
            result.HurtCues = run.Cues.HurtCues;
            result.DieCues = run.Cues.DieCues;
            result.Leaks = run.Cues.Leaks;
        }
        catch (Exception e)
        {
            result.Failure = e.GetType().Name;
        }
        return result;
    }

    /// <summary>
    /// 两场战斗的结果逐项相同:命中、击杀、挨打、挡下、主角倒没倒、有没有清空、清空的时刻(毫秒,模拟是固定步长,不该有差)、普攻最高段。
    /// 时装不进攻击面板(按 0)也不改动作,所以同一把武器上加不加时装,战斗该一样;没穿枪时与空手基线一样。穿着枪时(M3a 起)地面普攻走开枪链,与空手本就不同,所以比的是"只穿这把武器"。
    /// </summary>
    private static bool SameFight(LookFightResult a, LookFightResult b)
    {
        return a.Hits == b.Hits && a.Kills == b.Kills && a.HeroHits == b.HeroHits && a.GuardBlocks == b.GuardBlocks && a.HeroDead == b.HeroDead
            && a.Cleared == b.Cleared && a.MaxStage == b.MaxStage && Math.Abs(a.SimulatedMs - b.SimulatedMs) < 0.5;
    }

    /// <summary><see cref="SameFight"/> 不通过时给人看的计数(带装备 / 空手):命中、击杀、挨打。</summary>
    private static string FightDiff(LookFightResult a, LookFightResult b)
    {
        return "命中 " + a.Hits + "/" + b.Hits + ",击杀 " + a.Kills + "/" + b.Kills + ",挨打 " + a.HeroHits + "/" + b.HeroHits;
    }

    private static string LookFightLine(LookFightResult r)
    {
        return "外观链 " + Yn(r.Active) + (r.Report.HasValue ? "(" + r.Report.Value + ")" : string.Empty) + ";武器常量:命中停顿 " + (r.WeaponStunPositive ? "有" : "无") + ",延迟倍率 "
            + (r.WeaponDelayRateSet ? "有" : "无") + ",挥击与命中音 " + (r.WeaponSoundSet ? "有" : "无") + ";打 " + (r.SimulatedMs / 1000.0).ToString("F1", CultureInfo.InvariantCulture)
            + " 秒" + (r.Cleared ? "(清空后停)" : string.Empty) + ":命中 " + r.Hits + ",击杀 " + r.Kills + ",挨打 " + r.HeroHits + "(挡下 " + r.GuardBlocks + ")," + (r.HeroDead ? "主角倒下" : "主角活着")
            + ",普攻最高第 " + (r.MaxStage + 1) + " 段,攻击动画单帧最长停留 " + Ms(r.LongestHoldMs) + " 毫秒,受击语音 " + r.HurtCues + " 条、死亡语音 " + r.DieCues + " 条" + (r.Failure != null ? ";异常 " + r.Failure : string.Empty);
    }
}
