using System.Text;
using Dnf.Data;
using Dnf.Data.Tests;
using Dnf.Game;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 副本技能栏(I-6)测试用的合成世界,Play 与 Client 两个测试程序集共用(同一份源文件,链接进去):
/// 临时目录里的一份合成 PVF——职业 0(鬼剑士的位置)有七个主动与三个被动技能(技能号 201 起),职业 2 与职业 5(两个枪手的位置)共用一份"枪手形目录":
/// 五个基类共享技能(后跳 169、倒地起身 190、三个基类增益 175、176、180,生产代码里只有它们放得出来)加上放法没有实现的技能 101 到 106、111 到 116、121 到 149、151 到 162;
/// 每个技能脚本带 <c>[icon]</c>(图名 <see cref="IconImage"/>,帧 0 亮、帧 1 灰),主动技能带 [consume MP] 与 [cool time](两个端点相同,所以与等级无关)。
/// 技能号与数值全是编的,与原版数据无关(后跳、倒地起身与三个增益用生产代码里的真实技能号,是因为"放不放得出来"按技能号查配方表)。
/// 另带联网主角档案与"服务端技能数据"的构造函数(<see cref="Sync"/>);底栏图集与战斗会话的造法在 <see cref="DungeonSkillRig"/>。
/// </summary>
internal sealed class DungeonSkillWorld : IDisposable
{
    public const int SlayerJob = 0;
    public const int GunnerJob = 2;
    public const int FemaleGunnerJob = 5;

    // ------------------------------------------------------------------ 五个基类共享技能与它们的合成数值

    public const int BackStep = 169;
    public const int QuickStand = 190;
    public const int JumpBuff = 175;
    public const int MagicBuff = 176;
    public const int ArmorBuff = 180;

    public const int MaxLevel = 30;

    public const int BackStepMp = 2;
    public const int BackStepCoolMs = 1500;
    public const int BackStepPower = 270;
    public const int QuickStandMp = 5;
    public const int QuickStandCoolMs = 4000;
    public const int QuickStandMs = 150;
    public const int JumpBuffMp = 12;
    public const int JumpBuffCoolMs = 2000;
    public const int JumpBuffMs = 3000;
    public const int JumpBuffAmount = 30;
    public const int MagicBuffMp = 10;
    public const int MagicBuffCoolMs = 3000;
    public const int MagicBuffMs = 5000;
    public const int MagicBuffAmount = 40;
    public const int ArmorBuffMp = 8;
    public const int ArmorBuffCoolMs = 6000;

    /// <summary>其余主动技能(没有放法)的耗蓝与冷却。</summary>
    public const int PlainMp = 20;

    public const int PlainCoolMs = 5000;

    /// <summary>主角的魔法上限(合成角色脚本的初始值;够放任何一个合成技能)。</summary>
    public const int HeroMp = 100;

    public static readonly int[] SharedSkills = { BackStep, JumpBuff, MagicBuff, ArmorBuff, QuickStand };

    public static readonly int[] SlayerActives = { 201, 202, 203, 204, 205, 206, 207 };

    public static readonly int[] SlayerPassives = { 211, 212, 213 };

    // ------------------------------------------------------------------ 两份常用的摆放(手算,测试里照抄这些数)

    /// <summary>主行六格:后跳、无放法、增益 175、无放法、倒地起身、无放法。</summary>
    public static readonly int[] MixedQuick = { BackStep, 102, JumpBuff, 104, QuickStand, 106 };

    public static readonly int[] MixedQuickLevels = { 1, 17, 8, 3, 22, 12 };

    /// <summary>扩展行六格:无放法、增益 176、无放法、增益 180、无放法、无放法。</summary>
    public static readonly int[] MixedExtension = { 111, MagicBuff, 113, ArmorBuff, 115, 116 };

    public static readonly int[] MixedExtensionLevels = { 5, 14, 3, 26, 9, 20 };

    /// <summary>"混合摆放"的剩余技能点;职业 0 与枪手各自主簿的剩余点数是按等级算的(见 <see cref="MainBookSp"/>),与它不同。</summary>
    public const int MixedSp = 47;

    public const int MixedSfp = 9;

    /// <summary>职业 0 的摆放:主行 201 到 206,扩展行只有第一格 207;剩余技能点 <see cref="SlayerSp"/>。</summary>
    public static readonly int[] SlayerQuick = { 201, 202, 203, 204, 205, 206 };

    public static readonly int[] SlayerQuickLevels = { 10, 3, 4, 5, 2, 8 };

    public static readonly int[] SlayerExtension = { 207, 0, 0, 0, 0, 0 };

    public static readonly int[] SlayerExtensionLevels = { 6, 0, 0, 0, 0, 0 };

    public const int SlayerSp = 33;

    /// <summary>联网主角档案的默认等级 52 时,主技能簿(白送全部技能点)的剩余点数:合成 SP 表每级 3 点、共 52 级。</summary>
    public const int MainBookSp = 156;

    private readonly string _root;
    private readonly List<string> _strings = new List<string>();
    private readonly Dictionary<string, int> _index = new Dictionary<string, int>(StringComparer.Ordinal);
    private readonly List<(string Path, ScriptBuilder Script)> _scripts = new List<(string, ScriptBuilder)>();

    /// <param name="slayerSkills">为假时职业 0 没有技能列表(联网鬼剑士的技能簿接不上数据:造"没有技能数据的联网鬼剑士"用)。</param>
    public DungeonSkillWorld(bool slayerSkills = true)
    {
        _root = Path.Combine(Path.GetTempPath(), "dnf-dungeonbar-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_root, "ImagePacks2"));

        var thresholds = new int[99];
        for (int i = 0; i < thresholds.Length; i++)
        {
            thresholds[i] = (i + 1) * 100;
        }
        NewScript(ExpTable.Path).Int(thresholds);
        NewScript(SpTable.Path).Tag("[sp table]").Int(Enumerable.Range(1, 60).SelectMany(level => new[] { level, 3 }).ToArray());

        NewScript(GameData.CharacterListPath)
            .Int(SlayerJob).Str("swordman/test.chr")
            .Int(GunnerJob).Str("gunner/test.chr")
            .Int(FemaleGunnerJob).Str("fgunner/test.chr");
        // 职业 0 的角色脚本带初始生命与魔法(联网主角的生命魔法取自它,魔法 100:见 HeroMp);枪手的角色脚本只在目录里占个位
        NewScript("character/swordman/test.chr").Tag("[job]").Str("[swordman]")
            .Tag("[initial value]").Tag("[HP MAX]").Int(1000).Tag("[MP MAX]").Int(HeroMp);
        NewScript("character/gunner/test.chr").Tag("[job]").Str("[gunner]");
        NewScript("character/fgunner/test.chr").Tag("[job]").Str("[fgunner]");

        ScriptBuilder skillList = NewScript(GameData.SkillListPath);
        if (slayerSkills)
        {
            skillList.Int(SlayerJob).Str("swordman.lst");
        }
        skillList.Int(GunnerJob).Str("gunner.lst").Int(FemaleGunnerJob).Str("fgunner.lst");
        if (slayerSkills)
        {
            AddFolder("swordman", SlayerActives.Select(id => (id, true)).Concat(SlayerPassives.Select(id => (id, false))).ToArray());
        }
        (int Id, bool Active)[] gunner = GunnerCatalog();
        AddFolder("gunner", gunner);
        AddFolder("fgunner", gunner);

        // 所有脚本都写完了(字符串表才定得下来),统一落进文件表
        var files = new List<TestData.PvfFileSpec>();
        foreach ((string path, ScriptBuilder script) in _scripts)
        {
            files.Add(new TestData.PvfFileSpec(path, script.ToBytes(), 0));
        }
        byte[][] rawStrings = _strings.Select(s => Encoding.Latin1.GetBytes(s)).ToArray();
        files.Add(new TestData.PvfFileSpec(GameData.StringTablePath, TestData.BuildStringTable(rawStrings), 0));
        (byte[] pvf, int _) = TestData.BuildPvf(files, validChecksums: true);
        File.WriteAllBytes(Path.Combine(_root, "Script.pvf"), pvf);
        Assets = DnfAssets.Open(_root);
        Data = new GameData(new PvfScriptSource(Assets.Pvf));
    }

    /// <summary>读合成 PVF 的资源(技能数据一侧;战斗会话用的资源另见 <see cref="DungeonSkillRig"/>)。</summary>
    public DnfAssets Assets { get; }

    public GameData Data { get; }

    /// <summary>枪手形目录:五个基类共享技能与 101 到 106、111 到 116 的主动技能、121 到 149(奇数号主动、偶数号被动)、151 到 162 的主动技能(干扰项)。</summary>
    public static (int Id, bool Active)[] GunnerCatalog()
    {
        var skills = new List<(int Id, bool Active)>();
        foreach (int id in SharedSkills)
        {
            skills.Add((id, true));
        }
        for (int id = 101; id <= 106; id++)
        {
            skills.Add((id, true));
        }
        for (int id = 111; id <= 116; id++)
        {
            skills.Add((id, true));
        }
        for (int id = 121; id <= 149; id++)
        {
            skills.Add((id, id % 2 == 1));
        }
        for (int id = 151; id <= 162; id++)
        {
            skills.Add((id, true));
        }
        return skills.ToArray();
    }

    /// <summary>合成技能脚本里写的图标图名(能用时是帧 0,灰的是帧 1;和原版脚本一样不带 sprite/ 前缀、大小写混着)。</summary>
    public static string IconImage(int skillId) => "Skill/Test/S" + skillId + ".img";

    /// <summary>底栏取这张图标时用的精灵键(<c>sprite/</c> 加小写的图名)。</summary>
    public static string IconKey(int skillId) => "sprite/skill/test/s" + skillId + ".img";

    // ------------------------------------------------------------------ 联网主角

    /// <summary>联网主角档案(合成的角色条目:职业 <paramref name="job"/>、等级 <paramref name="level"/>,名字是编的)。</summary>
    public static OnlineHeroProfile Profile(int job, int level = 52)
    {
        var entry = new OnlineCharacterEntry(9301, Encoding.UTF8.GetBytes("SkillHero"), 0, (byte)job, 0, (byte)level,
            0, 0, null, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        return OnlineHeroProfile.FromEntry(entry, 0);
    }

    /// <summary>联网主角进度(还没有服务端技能数据)。</summary>
    public HeroProgress Hero(int job, int level = 52)
    {
        return HeroProgress.CreateOnline(Data, null, Profile(job, level));
    }

    /// <summary>联网主角进度,并应用了服务端技能数据 <paramref name="sync"/>(应用结果必须落下,否则抛异常:测试数据写错了)。</summary>
    public HeroProgress HeroWith(int job, OnlineSkillSyncData sync, int level = 52)
    {
        HeroProgress hero = Hero(job, level);
        OnlineSkillSyncReport report = hero.ApplyOnlineSkills(sync);
        if (!report.Applied)
        {
            throw new InvalidOperationException("合成的技能同步数据没有落下");
        }
        return hero;
    }

    /// <summary>
    /// 服务端技能数据:主行 <paramref name="quick"/>、扩展行 <paramref name="extension"/> 各六格(0 为空格),格里每个技能按给的等级列为已学;
    /// <paramref name="extra"/> 是另外学会、不在两行上的技能(等级,槽号取 6 起的页槽)。
    /// </summary>
    public static OnlineSkillSyncData Sync(int sp, int sfp, int[] quick, int[] quickLevels, int[] extension, int[] extensionLevels, params (int Id, int Level)[] extra)
    {
        var rows = new List<OnlineSkillRow>();
        for (int n = 0; n < quick.Length; n++)
        {
            if (quick[n] != 0)
            {
                rows.Add(new OnlineSkillRow(quick[n], quickLevels[n], n));
            }
        }
        for (int n = 0; n < extension.Length; n++)
        {
            if (extension[n] != 0)
            {
                rows.Add(new OnlineSkillRow(extension[n], extensionLevels[n], 198 + n));
            }
        }
        for (int n = 0; n < extra.Length; n++)
        {
            rows.Add(new OnlineSkillRow(extra[n].Id, extra[n].Level, 6 + 6 * n));
        }
        return new OnlineSkillSyncData(sp, sfp, rows, quick, extension);
    }

    /// <summary>"混合摆放"(<see cref="MixedQuick"/> 与 <see cref="MixedExtension"/>,剩余点 <see cref="MixedSp"/>),另学了一个不在两行上的主动技能 121(4 级)与一个被动 122(2 级)。</summary>
    public static OnlineSkillSyncData MixedSync()
    {
        return Sync(MixedSp, MixedSfp, MixedQuick, MixedQuickLevels, MixedExtension, MixedExtensionLevels, (121, 4), (122, 2));
    }

    /// <summary>职业 0 的服务端技能数据(<see cref="SlayerQuick"/>、<see cref="SlayerExtension"/>、剩余点 <see cref="SlayerSp"/>),另学了一个不在两行上的被动 211(3 级)。</summary>
    public static OnlineSkillSyncData SlayerSync()
    {
        return Sync(SlayerSp, 4, SlayerQuick, SlayerQuickLevels, SlayerExtension, SlayerExtensionLevels, (211, 3));
    }

    // ------------------------------------------------------------------ 合成 PVF

    private void AddFolder(string folder, (int Id, bool Active)[] skills)
    {
        var list = NewScript("skill/" + folder + ".lst");
        foreach ((int id, bool active) in skills)
        {
            list.Int(id).Str(folder + "/s" + id + ".skl");
            AddSkill("skill/" + folder + "/s" + id + ".skl", id, active);
        }
    }

    private void AddSkill(string path, int id, bool active)
    {
        string image = IconImage(id);
        ScriptBuilder s = NewScript(path);
        s.Tag("[type]").Str(active ? "[active]" : "[passive]").Tag("[maximum level]").Int(MaxLevel);
        if (active)
        {
            (int mp, int cool, int[] statics, int[] levelInfo) = Numbers(id);
            s.Tag("[consume MP]").Int(mp, mp).Tag("[cool time]").Int(cool, cool);
            if (statics != null)
            {
                s.Tag("[static data]").Int(statics);
            }
            if (levelInfo != null)
            {
                s.Tag("[level info]").Int(levelInfo);
            }
        }
        s.Tag("[icon]").Str(image).Int(0).Str(image).Int(1);
    }

    /// <summary>主动技能的数值:耗蓝、冷却、[static data]、[level info](列数在前,只写一行,等级超出时取最后一行)。后跳的起跳力、起身时长、增益的时长与数值取自生产代码约定的位置。</summary>
    private static (int Mp, int Cool, int[] Statics, int[] LevelInfo) Numbers(int id)
    {
        switch (id)
        {
            case BackStep:
                return (BackStepMp, BackStepCoolMs, new[] { BackStepPower }, null);
            case QuickStand:
                return (QuickStandMp, QuickStandCoolMs, new[] { QuickStandMs }, null);
            case JumpBuff:
                return (JumpBuffMp, JumpBuffCoolMs, new[] { JumpBuffAmount }, new[] { 1, JumpBuffMs });
            case MagicBuff:
                return (MagicBuffMp, MagicBuffCoolMs, null, new[] { 2, MagicBuffMs, MagicBuffAmount });
            case ArmorBuff:
                return (ArmorBuffMp, ArmorBuffCoolMs, null, new[] { 2, 250, 7000 });
            default:
                return (PlainMp, PlainCoolMs, null, null);
        }
    }

    private int Intern(string text)
    {
        if (!_index.TryGetValue(text, out int idx))
        {
            idx = _strings.Count;
            _strings.Add(text);
            _index[text] = idx;
        }
        return idx;
    }

    private ScriptBuilder NewScript(string path)
    {
        var script = new ScriptBuilder(this);
        _scripts.Add((path, script));
        return script;
    }

    /// <summary>令牌流脚本的小构造器:写完之后由构造函数统一落进文件表(字符串表要等所有脚本写完才能定)。</summary>
    private sealed class ScriptBuilder
    {
        private readonly DungeonSkillWorld _world;
        private readonly List<(byte Type, int Value)> _tokens = new List<(byte, int)>();

        public ScriptBuilder(DungeonSkillWorld world)
        {
            _world = world;
        }

        public ScriptBuilder Tag(string name)
        {
            _tokens.Add(((byte)TokenType.Tag, _world.Intern(name)));
            return this;
        }

        public ScriptBuilder Str(string text)
        {
            _tokens.Add(((byte)TokenType.String, _world.Intern(text)));
            return this;
        }

        public ScriptBuilder Int(params int[] values)
        {
            foreach (int v in values)
            {
                _tokens.Add(((byte)TokenType.Int, v));
            }
            return this;
        }

        public byte[] ToBytes() => TestData.BuildTokenScript(_tokens);
    }

    public void Dispose()
    {
        Assets.Dispose();
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
