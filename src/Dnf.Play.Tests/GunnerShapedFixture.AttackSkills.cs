using Dnf.Data.Tests;
using Dnf.Game;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5a(枪手主动技能第一批)的合成数据与它的手算底稿(<see cref="GunShotSpec.WithAttackSkills"/> 的世界用)。
/// 技能号与被动对象编号取自默认登记表(<see cref="SkillRecipes.AllJobRecipes"/> 里按匿名号 <c>S58</c>、<c>S33</c> 找),所以测试源码里没有任何真实编号;
/// 下面的数值(帧时长、耗蓝、冷却、[static data]、[level info]、判定框)全是编的小数,与原版数据无关,只为手算时一眼看得出"取的是哪一项"。
/// 世界里的 S58 动画:5 帧,时长 40、60、50、70、80(第 3 帧从 150 毫秒起,整段 300 毫秒);S33 动画:4 帧各 50 毫秒(整段 200 毫秒,第 1、2 帧带攻击框);S30 动画:3 帧 80、60、100(整段 240 毫秒,第 1、2 帧带攻击框)。
/// </summary>
internal static class AttackSkillData
{
    // ------------------------------------------------------------------ 技能号(取自默认登记表,按匿名号)

    private static JobRecipeEntry Entry(string label, int job)
    {
        return SkillRecipes.Default.AllJobRecipes.Single(e => e.Label == label && e.Job == job);
    }

    public static int S58Id => Entry("S58", JobCombatProfile.GunnerJob).Recipe.SkillId;

    public static int S33Id => Entry("S33", JobCombatProfile.GunnerJob).Recipe.SkillId;

    public static int S30Id => Entry("S30", JobCombatProfile.GunnerJob).Recipe.SkillId;

    /// <summary>神枪手线 M5b-1:S31 的技能号(同样按匿名号取;S31 借 S30 的表,自己只有耗蓝与冷却)。</summary>
    public static int S31Id => Entry("S31", JobCombatProfile.GunnerJob).Recipe.SkillId;

    /// <summary>M4 的限时增益 S21 的技能号(默认登记表里的增益条目,按匿名号;取消口测试要一条"登记过但不走 BeginSkillMotion"的现成技能)。</summary>
    public static int S21Id => SkillRecipes.Default.AllJobBuffs.Single(e => e.Job == JobCombatProfile.GunnerJob && e.Recipe.Label == "S21").Recipe.SkillId;

    /// <summary>S58 放出的被动对象编号(登记表里的对象规格;passiveobject.lst 的键)。</summary>
    public static int S58ObjectId => Entry("S58", JobCombatProfile.GunnerJob).Recipe.Objects[0].ObjectId;

    /// <summary>按匿名号与职业取那一条登记。</summary>
    public static JobRecipeEntry Registered(string label, int job) => Entry(label, job);

    // ------------------------------------------------------------------ 动画(世界里 [etc motion] 的两段)

    /// <summary>S58 施放动画的帧时长(动画毫秒):第 3 帧从 40 + 60 + 50 = 150 毫秒起,整段 300。</summary>
    public static readonly int[] S58FrameMs = { 40, 60, 50, 70, 80 };

    public const int S58FrameThreeStartMs = 150;

    public const int S58TotalMs = 300;

    /// <summary>S33 施放动画的帧时长:四帧各 50(整段 200 毫秒),第 1、2 帧带攻击框(一次命中里同一目标只打一次,要有两帧框才看得出)。</summary>
    public static readonly int[] S33FrameMs = { 50, 50, 50, 50 };

    public const int S33TotalMs = 200;

    /// <summary>S30 动画的帧时长:三帧 80、60、100(整段 240 毫秒),第 1、2 帧带攻击框(第 1 帧从 80 毫秒起)。</summary>
    public static readonly int[] S30FrameMs = { 80, 60, 100 };

    public const int S30TotalMs = 240;

    // ------------------------------------------------------------------ .skl 数值

    public const int HeroMp = 100;

    /// <summary>世界里迷你怪物的生命上限(普通怪物基础表那一行的生命基数):大到整局测试里打不死。</summary>
    public const int MonsterHp = 1_000_000;

    public const int S58Mp = 7;

    public const int S58CoolMs = 3000;

    public const int S33Mp = 11;

    public const int S33CoolMs = 5000;

    /// <summary>S58 的 [static data] 第 0 项(恢复毫秒)、第 1、2 项(对象创建参数,未接线)、第 3 项(攻击次数上限:1 = 与每个目标只打一次等价)。</summary>
    public const int S58RecoveryMs = 100;

    public const int S58ObjectParam1 = 5;

    public const int S58ObjectParam2 = 6;

    public const int S58HitCap = 1;

    /// <summary>
    /// S58 的 [level info](每级 2 列:第 0 列伤害百分比、第 1 列敌人僵直时间比率,未接线),第 1 到 3 级各一行。
    /// </summary>
    public static readonly int[][] S58Levels = { new[] { 120, 30 }, new[] { 140, 35 }, new[] { 160, 40 } };

    /// <summary>
    /// S33 的 [level info](每级 7 列:第 0 列固定值、第 1 列发动速度增加率、第 2 到 5 列眩晕几率/等级/持续与击退时间比率(未接线)、第 6 列伤害百分比),第 1 到 3 级各一行。
    /// 发动速度增加率 20、25、30 → 动画倍率 1.20、1.25、1.30。
    /// </summary>
    public static readonly int[][] S33Levels =
    {
        new[] { 50, 20, 10, 1, 1000, 100, 300 },
        new[] { 60, 25, 11, 2, 1100, 110, 350 },
        new[] { 70, 30, 12, 3, 1200, 120, 400 },
    };

    /// <summary>
    /// S30 的耗蓝、冷却与 [level info](每级 4 列:第 0 列伤害百分比、第 1 列发动速度增加率、第 2 列没读通的字段(未接线)、第 3 列固定值),第 1 到 3 级各一行。
    /// 发动速度增加率 10、20、40 → 动画倍率 1.10、1.20、1.40。
    /// </summary>
    public const int S30Mp = 9;

    public const int S30CoolMs = 4000;

    public static readonly int[][] S30Levels = { new[] { 110, 10, 5, 40 }, new[] { 130, 20, 6, 50 }, new[] { 150, 40, 7, 60 } };

    /// <summary>
    /// 神枪手线 M5b-1:S31 自己的耗蓝、冷却与 [level info]。S31 取"等级列"时借的是 S30 的表(<see cref="SkillRecipe.TableSkillId"/>),所以这里 4 列的值故意编得与 S30 的两两不同、
    /// 且远离 S30 的值(伤害百分比 910 起、发动速度增加率 77 起、固定值 920 起):测试里一旦读错了表(拿了 S31 自己的),伤害与动画倍率会差一个数量级,一眼看得出;
    /// 耗蓝 13、冷却 6000 毫秒也与 S30 的(9、4000)不同,证明"耗蓝与冷却仍是自己的"。
    /// </summary>
    public const int S31Mp = 13;

    public const int S31CoolMs = 6000;

    public static readonly int[][] S31Levels = { new[] { 910, 77, 8, 920 }, new[] { 930, 78, 9, 940 }, new[] { 950, 79, 10, 960 } };

    public const int MaxLevel = 20;

    /// <summary>S21(M4 增益,取消口测试里当"别的入口"的代表)的耗蓝、冷却与 [level info](7 列:持续毫秒、攻击力百分比、五个枪种的发射数上限)。</summary>
    public const int S21Mp = 5;

    public const int S21CoolMs = 1000;

    public static readonly int[][] S21Levels =
    {
        new[] { 60000, 10, 1, 1, 1, 1, 1 },
        new[] { 60000, 12, 1, 1, 1, 1, 1 },
        new[] { 60000, 14, 1, 1, 1, 1, 1 },
    };

    // ------------------------------------------------------------------ S58 的被动对象与 S33 的攻击信息

    /// <summary>对象动画:三帧各 100 毫秒、不循环,每帧一块很高的攻击框:x 从 −40 起宽 140、y 从 −30 起深 60、z 从 −300 起高 800(够得着离地 94 到 115 像素的出生高度与站在地上的怪物)。</summary>
    public static readonly (ushort Type, int[] Values) ObjectBox = ((ushort)15, new[] { -40, -30, -300, 140, 60, 800 });

    public const int ObjectFrames = 3;

    public const int ObjectFrameMs = 100;

    /// <summary>S58 对象的攻击信息 [damage bonus] 与水平击退([push aside])。</summary>
    public const int ObjectBonus = 61;

    public const int ObjectPushAside = 43;

    /// <summary>S33 的攻击信息([etc attack info] 第 3 项)的 [damage bonus] 与水平击退。</summary>
    public const int S33Bonus = 33;

    public const int S33PushAside = 55;

    /// <summary>S30 的攻击信息([etc attack info] 第 1 项)的 [damage bonus] 与水平击退。</summary>
    public const int S30Bonus = 27;

    public const int S30PushAside = 37;

    // ------------------------------------------------------------------ 技能栏摆放

    /// <summary>
    /// 联网主角的服务端技能树:S58 进快捷格 0(键 A)、S33 进快捷格 1(键 S),等级各给 <paramref name="level58"/>、<paramref name="level33"/>;
    /// <paramref name="withBuff"/> 为真时再学一个 M4 的限时增益 S21(等级 1,进快捷格 2,键 D);
    /// <paramref name="withS30"/> 为真时再学 S30(等级 <paramref name="level30"/>,进快捷格 3,键 F);
    /// <paramref name="withS31"/> 为真时再学 S31(等级 <paramref name="level31"/>,进快捷格 4,键 G;可以不学 S30 单独学它,测"被借的 S30 没学会")。
    /// </summary>
    public static OnlineSkillSyncData Sync(int level58 = 2, int level33 = 2, bool withBuff = false, bool withS30 = false, int level30 = 2, bool withS31 = false, int level31 = 2)
    {
        var rows = new List<OnlineSkillRow> { new OnlineSkillRow(S58Id, level58, 0), new OnlineSkillRow(S33Id, level33, 1) };
        var cells = new List<int> { S58Id, S33Id };
        if (withBuff)
        {
            rows.Add(new OnlineSkillRow(S21Id, 1, 2));          // S21 进快捷格 2(键 D)
            cells.Add(S21Id);
        }
        if (withS30)
        {
            rows.Add(new OnlineSkillRow(S30Id, level30, 3));    // S30 进快捷格 3(键 F)
            while (cells.Count < 3)
            {
                cells.Add(0);
            }
            cells.Add(S30Id);
        }
        if (withS31)
        {
            rows.Add(new OnlineSkillRow(S31Id, level31, 4));    // S31 进快捷格 4(键 G)
            while (cells.Count < 4)
            {
                cells.Add(0);
            }
            cells.Add(S31Id);
        }
        return new OnlineSkillSyncData(0, 0, rows, cells, null);
    }
}

internal sealed partial class GunnerShapedFixture
{
    /// <summary>动画文件:S58、S33、S30 的施放动画(S58 对象的动画另在对象目录里)。</summary>
    private const string S58Ani = "animation/gs_s58.ani";

    private const string S33Ani = "animation/gs_s33.ani";

    private const string S33AtkPath = "attackinfo/gs_s33.atk";

    private const string S30Ani = "animation/gs_s30.ani";

    private const string S30AtkPath = "attackinfo/gs_s30.atk";

    /// <summary>
    /// M5a(只有 <see cref="GunShotSpec.WithAttackSkills"/> 一类的规格才调):追加战斗用 PVF 里三个技能的合成数据——S58 的被动对象、S33 与 S30 的攻击信息、三段身体动画、角色脚本里的 [etc attack info] 与 [initial value]
    /// (技能目录与 .skl 在联网主角进度读的内存游戏数据里,见 <see cref="AddAttackSkillCatalog"/>)。
    /// 在 passiveobject.lst 末尾追加之前调(对象行要先进 <paramref name="objectList"/>)。<c>[etc motion]</c> 的追加在别处(<see cref="AttackSkillEtcMotions"/>)。
    /// </summary>
    private void AddAttackSkillData(List<(string Name, byte[] Data)> scripts, Script objectList, string chrPath, string bodyImage)
    {
        string animDir = ChrDir + "animation/";
        string atkDir = ChrDir + "attackinfo/";

        // 两段身体动画:都不循环,每帧带主角受击框;S33 的第 1、2 帧带攻击框(StrikeBox:x 从 +20 起宽 60)
        var s58Frames = new List<(int FrameIndex, int DelayMs, bool Hurt, (ushort Type, int[] Values)? Box)>();
        for (int k = 0; k < AttackSkillData.S58FrameMs.Length; k++)
        {
            s58Frames.Add((k % 2, AttackSkillData.S58FrameMs[k], true, null));
        }
        scripts.Add((animDir + "gs_s58.ani", BuildAni(bodyImage, false, s58Frames.ToArray())));
        var s33Frames = new List<(int FrameIndex, int DelayMs, bool Hurt, (ushort Type, int[] Values)? Box)>();
        for (int k = 0; k < AttackSkillData.S33FrameMs.Length; k++)
        {
            s33Frames.Add((k % 2, AttackSkillData.S33FrameMs[k], true, k == 1 || k == 2 ? StrikeBox : ((ushort Type, int[] Values)?)null));
        }
        scripts.Add((animDir + "gs_s33.ani", BuildAni(bodyImage, false, s33Frames.ToArray())));
        var s30Frames = new List<(int FrameIndex, int DelayMs, bool Hurt, (ushort Type, int[] Values)? Box)>();
        for (int k = 0; k < AttackSkillData.S30FrameMs.Length; k++)
        {
            s30Frames.Add((k % 2, AttackSkillData.S30FrameMs[k], true, k == 1 || k == 2 ? StrikeBox : ((ushort Type, int[] Values)?)null));
        }
        scripts.Add((animDir + "gs_s30.ani", BuildAni(bodyImage, false, s30Frames.ToArray())));

        // S33 的攻击信息:[etc attack info] 第 3 项
        scripts.Add((atkDir + "gs_s33.atk", NewScript().Tag("[damage bonus]").Int(AttackSkillData.S33Bonus).Tag("[damage reaction]").Tag("[damage]")
            .Tag("[push aside]").Int(AttackSkillData.S33PushAside).Build()));

        // S30 的攻击信息:[etc attack info] 第 1 项
        scripts.Add((atkDir + "gs_s30.atk", NewScript().Tag("[damage bonus]").Int(AttackSkillData.S30Bonus).Tag("[damage reaction]").Tag("[damage]")
            .Tag("[push aside]").Int(AttackSkillData.S30PushAside).Build()));

        // S58 的被动对象:基础动画三帧(每帧一块很高的攻击框)、攻击信息;对象一个字都不写时限,动画播完它自己结束
        const string objDir = "passiveobject/gtest/";
        var objFrames = new List<TestData.AniFrameSpec>();
        for (int k = 0; k < AttackSkillData.ObjectFrames; k++)
        {
            var f = new TestData.AniFrameSpec { ImageIndex = 0, FrameIndex = k % 2, X = -3, Y = -4 };
            f.Props.Add((12, TestData.LE32(AttackSkillData.ObjectFrameMs)));
            f.Boxes.Add(AttackSkillData.ObjectBox);
            objFrames.Add(f);
        }
        scripts.Add((objDir + "animation/gs_s58obj.ani", TestData.BuildAni(new[] { "Gtest/Shot/Bullet.img" }, new (ushort, byte[])[0], objFrames)));
        scripts.Add((objDir + "attackinfo/gs_s58obj.atk", NewScript().Tag("[damage bonus]").Int(AttackSkillData.ObjectBonus).Tag("[damage reaction]").Tag("[damage]")
            .Tag("[push aside]").Int(AttackSkillData.ObjectPushAside).Build()));
        scripts.Add((objDir + "gs_s58obj.obj", NewScript().Tag("[basic motion]").Str("animation/gs_s58obj.ani").Tag("[attack info]").Str("attackinfo/gs_s58obj.atk").Build()));
        objectList.Int(AttackSkillData.S58ObjectId).Str("gtest/gs_s58obj.obj");

        // 角色脚本追加:[etc attack info](下标 0、2 是已有的攻击信息文件占位,第 1 项是 S30 的,第 3 项是 S33 的)
        int chrAt = scripts.FindIndex(t => t.Name == chrPath);
        scripts[chrAt] = (chrPath, SpliceScripts(scripts[chrAt].Data, NewScript()
            .Tag("[etc attack info]").Str("attackinfo/atk1.atk", S30AtkPath, "attackinfo/dash.atk", S33AtkPath)
            .Tag("[buff motion]").Str(S33Ani).Build()));         // [buff motion] 借 S33 的身体动画(它在 [etc motion] 里,增益施法动作要在那张表里按路径找)

        // 皮实的怪物:普通怪物基础属性表放一行(等级 1、生命基数 MonsterHp,其余全 0),迷你怪物按它算生命上限——不放这一行的世界里怪物只有 1 点生命,
        // 第一下命中就倒下,"每个目标只打一次"这类断言没法证明(倒下的怪物本来就不会再被打中)。
        var table = new int[MonsterBaseRowColumns];
        table[0] = 1;
        table[5] = AttackSkillData.MonsterHp;
        scripts.Add((MonsterBaseTables.Paths[MonsterBaseTables.Common], NewScript().Int(table).Build()));
    }

    /// <summary>怪物基础属性表一行的整数个数(<see cref="MonsterBaseRow.Columns"/>)。</summary>
    private const int MonsterBaseRowColumns = MonsterBaseRow.Columns;

    /// <summary>
    /// M5a(只有 <see cref="GunShotSpec.WithAttackSkills"/> 一类的规格才调,在 <see cref="BuildLookGameData"/> 里):联网主角进度读的那份内存游戏数据追加两个职业的技能目录——
    /// skilllist.lst 登记职业 2 与 5、各指向一份技能列表(都含 S58、S33、S21、S30、S31 五个技能),五个 .skl(主动,耗蓝、冷却、S58 的 [static data]、各技能的 [level info])。
    /// 进度的技能簿(<see cref="HeroProgress.ApplyOnlineSkills"/> 建的职业视图)与战斗里的技能槽读的都是这份;战斗用的 PVF(<see cref="AddAttackSkillData"/>)里不放技能脚本。
    /// </summary>
    private void AddAttackSkillCatalog(Func<string, int> intern, Action<string, (byte Type, int Value)[]> put)
    {
        (byte Type, int Value) Tag(string text) => (TagType, intern(text));
        (byte Type, int Value) Str(string text) => (StrType, intern(text));
        (byte Type, int Value) Int(int value) => (IntType, value);
        int unwired = Shots.AttackUnwiredFactor;

        put("skill/skilllist.lst", new[]
        {
            Int(JobCombatProfile.GunnerJob), Str("gs_gunner.lst"), Int(JobCombatProfile.FemaleGunnerJob), Str("gs_fgunner.lst"),
        });
        var list = new[]
        {
            Int(AttackSkillData.S58Id), Str("gs/s_a.skl"), Int(AttackSkillData.S33Id), Str("gs/s_b.skl"), Int(AttackSkillData.S21Id), Str("gs/s_c.skl"),
            Int(AttackSkillData.S30Id), Str("gs/s_d.skl"), Int(AttackSkillData.S31Id), Str(S31Skl),
        };
        if (Shots.SpecialShots)
        {
            // M5c-1:单发特殊射击追加在技能列表末尾(别的规格不放,列表与追加之前逐字节相同)
            list = list.Concat(SpecialShotCatalogEntries().SelectMany(x => new[] { Int(x.SkillId), Str(x.Path) })).ToArray();
            AddSpecialShotSkillFiles(intern, put, unwired);
        }
        put("skill/gs_gunner.lst", list);
        put("skill/gs_fgunner.lst", list);

        var a = new List<(byte Type, int Value)>
        {
            Tag("[type]"), Str("[active]"), Tag("[maximum level]"), Int(AttackSkillData.MaxLevel),
            Tag("[consume MP]"), Int(AttackSkillData.S58Mp), Int(AttackSkillData.S58Mp),
            Tag("[cool time]"), Int(AttackSkillData.S58CoolMs), Int(AttackSkillData.S58CoolMs),
            Tag("[static data]"), Int(Shots.AttackRecoveryMs), Int(AttackSkillData.S58ObjectParam1 * unwired), Int(AttackSkillData.S58ObjectParam2 * unwired), Int(AttackSkillData.S58HitCap * unwired),
            Tag("[level info]"), Int(2),
        };
        foreach (int[] row in AttackSkillData.S58Levels)
        {
            a.AddRange(row.Select((v, i) => Int(i == 1 ? v * unwired : v)));       // 第 1 列(敌人僵直时间比率)是未接线的
        }
        put("skill/gs/s_a.skl", a.ToArray());

        var b = new List<(byte Type, int Value)>
        {
            Tag("[type]"), Str("[active]"), Tag("[maximum level]"), Int(AttackSkillData.MaxLevel),
            Tag("[consume MP]"), Int(AttackSkillData.S33Mp), Int(AttackSkillData.S33Mp),
            Tag("[cool time]"), Int(AttackSkillData.S33CoolMs), Int(AttackSkillData.S33CoolMs),
            Tag("[level info]"), Int(7),
        };
        int[] stun = Shots.AttackStun;
        int knockback = Shots.AttackKnockbackFactor;
        foreach (int[] row in AttackSkillData.S33Levels)
        {
            // 第 2 到 4 列(眩晕几率、等级、持续时间)从神枪手线 MS-1 起有消费者(怪物侧受控状态):给了覆盖值就用覆盖值,否则沿用行值 × 放大倍数;
            // 第 5 列(击退时间比率)仍是未接线的
            b.AddRange(row.Select((v, i) => Int(i >= 2 && i <= 4 ? (stun != null ? stun[i - 2] : v * unwired) : i == 5 ? v * unwired * knockback : v)));
        }
        put("skill/gs/s_b.skl", b.ToArray());

        var c = new List<(byte Type, int Value)>
        {
            Tag("[type]"), Str("[active]"), Tag("[maximum level]"), Int(AttackSkillData.MaxLevel),
            Tag("[consume MP]"), Int(AttackSkillData.S21Mp), Int(AttackSkillData.S21Mp),
            Tag("[cool time]"), Int(AttackSkillData.S21CoolMs), Int(AttackSkillData.S21CoolMs),
            Tag("[level info]"), Int(7),
        };
        foreach (int[] row in AttackSkillData.S21Levels)
        {
            c.AddRange(row.Select(Int));
        }
        put("skill/gs/s_c.skl", c.ToArray());

        var d = new List<(byte Type, int Value)>
        {
            Tag("[type]"), Str("[active]"), Tag("[maximum level]"), Int(AttackSkillData.MaxLevel),
            Tag("[consume MP]"), Int(AttackSkillData.S30Mp), Int(AttackSkillData.S30Mp),
            Tag("[cool time]"), Int(AttackSkillData.S30CoolMs), Int(AttackSkillData.S30CoolMs),
            Tag("[level info]"), Int(4),
        };
        foreach (int[] row in AttackSkillData.S30Levels)
        {
            d.AddRange(row.Select((v, i) => Int(i == 2 ? v * unwired : v)));             // 第 2 列(没读通的字段)是未接线的
        }
        put("skill/gs/s_d.skl", d.ToArray());

        // 神枪手线 M5b-1:S31 自己的 .skl(耗蓝、冷却与一张故意与 S30 不同的 [level info];借表的 S31 不读这张表的列,只用它的耗蓝与冷却)
        var e = new List<(byte Type, int Value)>
        {
            Tag("[type]"), Str("[active]"), Tag("[maximum level]"), Int(AttackSkillData.MaxLevel),
            Tag("[consume MP]"), Int(AttackSkillData.S31Mp), Int(AttackSkillData.S31Mp),
            Tag("[cool time]"), Int(AttackSkillData.S31CoolMs), Int(AttackSkillData.S31CoolMs),
            Tag("[level info]"), Int(4),
        };
        foreach (int[] row in AttackSkillData.S31Levels)
        {
            e.AddRange(row.Select((v, i) => Int(i == 2 ? v * unwired : v)));             // 第 2 列(没读通的字段)是未接线的,与 S30 同
        }
        put("skill/" + S31Skl, e.ToArray());
    }

    /// <summary>S31 的 .skl 路径(技能列表里的相对路径):故意不用 s_e 到 s_h 那一串——单发特殊射击的合成数据(<c>SpecialShotData</c>)占着它们。</summary>
    private const string S31Skl = "gs/s_attack31.skl";

    /// <summary>
    /// M5a:把角色脚本 <c>[etc motion]</c> 的路径表(下标 0 到 8 已有)补到 S58 的动作下标(<see cref="GunnerAttackRules.S58MotionIndex"/>):
    /// 中间的下标是读不到的占位路径,S33 的动作(<see cref="GunnerAttackRules.S33MotionIndex"/>)与 S58 的动作各指向自己的合成动画。
    /// </summary>
    private static string[] AttackSkillEtcMotions(string[] existing)
    {
        int last = Math.Max(GunnerAttackRules.S58MotionIndex, GunnerAttackRules.S33MotionIndex);
        var paths = new string[last + 1];
        for (int i = 0; i < paths.Length; i++)
        {
            paths[i] = i < existing.Length ? existing[i] : "animation/gs_missing.ani";
        }
        paths[GunnerAttackRules.S30MotionIndex] = S30Ani;
        paths[GunnerAttackRules.S33MotionIndex] = S33Ani;
        paths[GunnerAttackRules.S58MotionIndex] = S58Ani;
        return paths;
    }
}
