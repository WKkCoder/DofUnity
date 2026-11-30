using Dnf.Data;
using Dnf.Data.Tests;
using Dnf.Game;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 副本技能栏(I-6)的战斗会话台:一份"枪手形"的合成战斗数据(<see cref="GunnerShapedFixture"/>:角色脚本、基础外观、迷你怪物,没有跳跃之外的技能动作)
/// 再加一个只含底栏图集的 NPK(<see cref="HudPack"/>,底栏、SP 数字、扩展行背景与字母、每个合成技能的图标),全部在临时目录里;
/// 战斗用的资源 <see cref="Assets"/> 是打开这个目录的结果,技能数据一侧的世界是 <see cref="World"/>(联网主角进度从它来)。
/// 两种造会话的路径:<see cref="Profiled"/> 走职业档案的生产路径(宿主给枪手拼房间的那条,A、B 类),<see cref="Default"/> 走没有档案的默认路径(联网鬼剑士、离线,C、D 类)。
/// 另带取精灵的小函数(按标签找、取标记色、认灰图标、指纹)。
/// </summary>
internal sealed class DungeonSkillRig : IDisposable
{
    public DungeonSkillRig(int job)
    {
        Job = job;
        World = new DungeonSkillWorld();
        JobCombatProfile profile = JobCombatProfile.For(job);
        // 角色目录里同时登记职业 0:默认路径(联网鬼剑士、离线)按职业 0 找角色脚本,用的是同一份合成脚本
        Fixture = new GunnerShapedFixture(profile.ChrPath, profile.JobTag, profile.EquipRoot, false, null, job, DungeonSkillWorld.SlayerJob);
        File.WriteAllBytes(Path.Combine(Fixture.Root, "ImagePacks2", "b_hud.npk"), HudPack());
        Assets = DnfAssets.Open(Fixture.Root);
        Data = new GameData(new PvfScriptSource(Assets.Pvf));
    }

    public int Job { get; }

    public DungeonSkillWorld World { get; }

    public GunnerShapedFixture Fixture { get; }

    /// <summary>战斗会话用的资源:合成战斗数据加底栏图集。</summary>
    public DnfAssets Assets { get; }

    /// <summary>战斗一侧的游戏数据(会话造技能表时读的那一份,期望值的"同一份表"用它造)。</summary>
    public GameData Data { get; }

    // ------------------------------------------------------------------ 造会话

    public static RoomMap EmptyMap()
    {
        // 通行表 14 列 × 30 行(宽 1120、高 360 像素,全可走):主角站在 (300, 100),水平挪动(后跳)不会被地图边界挡住
        var tiles = new List<TileFile>();
        for (int i = 0; i < 5; i++)
        {
            tiles.Add(new TileFile("t" + i, new List<KeyValuePair<string, int>>(), 80, new byte[14 * 30]));
        }
        return new RoomMap("map/test/dungeon-bar.map", "[normal]", tiles, 50, 80, 120, new List<RoomBackground>(), new List<MapAnimation>(),
            new List<int[]> { null, null, null, null }, null);
    }

    private static Func<RoomMap, IReadOnlyList<RoomMonsterSpawn>> PlanAt(int[] xs)
    {
        RoomMonsterSpawn[] plan = xs.Select(x => HostedRoomFixture.Spawn(GunnerShapedFixture.MonsterCode, x)).ToArray();
        return map => plan;
    }

    /// <summary>走职业档案的生产路径(<see cref="HostedRoomCombat.CreateJobSession"/>,宿主给枪手拼房间的那条):主角站在 (300, 100) 朝右,默认有生命与魔法、没有怪物。</summary>
    public RoomCombatSession Profiled(HeroProgress progress, bool vitals = true, params int[] monsterXs)
    {
        RoomCombatSession s = HostedRoomCombat.CreateJobSession(Assets, EmptyMap(), new List<RoomGate>(), 300, 100, false, 1, vitals, progress, PlanAt(monsterXs), Job);
        Assert.NotNull(s);
        return s;
    }

    /// <summary>没有职业档案的默认路径(<see cref="HostedRoomCombat.CreateSession"/>:联网鬼剑士、离线的造法),用同一份合成角色脚本。</summary>
    public RoomCombatSession Default(HeroProgress progress, bool vitals = true, params int[] monsterXs)
    {
        AvatarClass cls = AvatarClass.FromChr(Assets, Fixture.ChrPath, Fixture.JobTag);
        AvatarOutfit outfit = AvatarOutfit.CreateDefault(Assets, cls, Fixture.EquipRoot, null);
        RoomSession room = DemoRoom.CreateRoom(Assets, EmptyMap(), new List<RoomGate>(), outfit, 300, 100, false, Fixture.ChrPath, null);
        RoomCombatSession s = HostedRoomCombat.CreateSession(Assets, room, 1, vitals, progress, PlanAt(monsterXs));
        Assert.NotNull(s);
        return s;
    }

    /// <summary>"这份视图簿该排出的技能表":与会话造表同一个调用(<see cref="HeroSkills.Create(GameData, CharacterDef, int, SkillBook, SkillRecipes)"/>,职业取视图的职业)。</summary>
    public HeroSkills ExpectedTable(HeroProgress progress)
    {
        OnlineSkillView view = progress.OnlineSkillView;
        return HeroSkills.Create(Data, Data.GetCharacter(view.Job), view.Job, view.Skills);
    }

    /// <summary>每 10 毫秒一步推进 <paramref name="ms"/> 毫秒;第一步按下 <paramref name="keys"/>。</summary>
    public static void Run(RoomCombatSession s, int ms, SkillKeys keys = SkillKeys.None)
    {
        for (int t = 0; t < ms; t += 10)
        {
            s.Update(10, 0, 0, false, false, t == 0 ? keys : SkillKeys.None);
        }
    }

    public static List<SceneSprite> Scene(RoomCombatSession s) => s.Build(0);

    public void Dispose()
    {
        Assets.Dispose();
        Fixture.Dispose();
        World.Dispose();
    }

    // ------------------------------------------------------------------ 取精灵

    public static List<SceneSprite> Of(IEnumerable<SceneSprite> list, string tag) => list.Where(s => s.AnimationPath == tag).ToList();

    /// <summary>底栏扩展行的全部精灵(标签以 hud-ext 开头:背景、图标、小字、遮罩、字母)。</summary>
    public static List<SceneSprite> Extension(IEnumerable<SceneSprite> list) => list.Where(s => s.AnimationPath.StartsWith("hud-ext", StringComparison.Ordinal)).ToList();

    /// <summary>精灵的标记色(图标是技能号,字母是码值,SP 数字是 60 加数字)。</summary>
    public static int Tag(SceneSprite s) => s.Frame.Rgba[2];

    /// <summary>是不是灰图标(合成图集里灰图标的不透明度是 254)。</summary>
    public static bool IsGrayIcon(SceneSprite s) => s.Frame.Rgba[3] == 254;

    private static int Checksum(byte[] rgba)
    {
        unchecked
        {
            int hash = (int)2166136261;
            foreach (byte b in rgba)
            {
                hash = (hash ^ b) * 16777619;
            }
            return hash;
        }
    }

    /// <summary>一个精灵的指纹:种类、位置、尺寸、像素内容。</summary>
    public static (string, int, int, int, int, int) Print(SceneSprite s) => (s.AnimationPath, s.ScreenX, s.ScreenY, s.Frame.Width, s.Frame.Height, Checksum(s.Frame.Rgba));

    public static (string, int, int, int, int, int)[] Prints(IEnumerable<SceneSprite> list) => list.Select(Print).ToArray();

    public static bool Overlaps(SceneSprite a, SceneSprite b) =>
        a.ScreenX < b.ScreenX + b.Frame.Width && b.ScreenX < a.ScreenX + a.Frame.Width
        && a.ScreenY < b.ScreenY + b.Frame.Height && b.ScreenY < a.ScreenY + a.Frame.Height;

    // ------------------------------------------------------------------ 底栏图集

    /// <summary>
    /// 合成的底栏图集(一个 NPK):底栏图 hud.img(帧 0 底栏、1 与 2 两个球、45 字母条,其余帧是 1×1 透明占位——帧号要连续)、SP 数字 sp.img(帧 1 到 10 是数字 0 到 9,标记色 60 加数字)、
    /// 扩展行背景 exskillquickslot.img、扩展行字母 keyshortcut.img(Q W E R T Y 取帧 71、77、59、72、74、79,标记色是字母的码值)、
    /// 每个合成技能的图标(帧 0 亮、帧 1 灰,28×28,标记色是技能号;灰帧的不透明度是 254,用来认出它)。像素 (x, y) = (R = y, G = x, B = 标记)。
    /// </summary>
    public static byte[] HudPack()
    {
        var entries = new List<(string, byte[])>();

        var hud = new List<TestData.ImgFrameSpec>();
        for (int frame = 0; frame <= 72; frame++)
        {
            hud.Add(Filler());
        }
        hud[HudArt.BarFrame] = Coded(800, 91, 1, 0, 1);
        hud[HudArt.HpFillFrame] = Coded(56, 56, 2);
        hud[HudArt.MpFillFrame] = Coded(56, 56, 3);
        hud[HudArt.KeyLabelStripFrame] = Coded(448, 7, 4, 107, 461);
        entries.Add((HudArt.HudImage, TestData.BuildImg(hud)));

        var sp = new List<TestData.ImgFrameSpec> { Coded(8, 4, 59, 2, 4) };
        for (int d = 0; d < 10; d++)
        {
            sp.Add(d == 1 ? Coded(8, 11, (byte)(60 + d), 2, 0) : Coded(12, 11, (byte)(60 + d)));
        }
        entries.Add((HudArt.SpDigitImage, TestData.BuildImg(sp)));

        entries.Add((HudArt.ExtensionSlotImage, TestData.BuildImg(new[] { Coded(28, 28, 70) })));

        var keys = new List<TestData.ImgFrameSpec>();
        for (int frame = 0; frame <= 79; frame++)
        {
            keys.Add(Filler());
        }
        keys[71] = Coded(6, 7, (byte)'Q', 22, 21);
        keys[77] = Coded(7, 7, (byte)'W', 21, 21);
        keys[59] = Coded(6, 7, (byte)'E', 22, 21);
        keys[72] = Coded(6, 7, (byte)'R', 22, 21);
        keys[74] = Coded(7, 7, (byte)'T', 21, 21);
        keys[79] = Coded(7, 7, (byte)'Y', 21, 21);
        entries.Add((HudArt.KeyShortcutImage, TestData.BuildImg(keys)));

        foreach ((int id, bool _) in DungeonSkillWorld.GunnerCatalog())
        {
            entries.Add((DungeonSkillWorld.IconKey(id), TestData.BuildImg(new[] { Coded(28, 28, (byte)id), Coded(28, 28, (byte)id, 0, 0, 254) })));
        }
        foreach (int id in DungeonSkillWorld.SlayerActives.Concat(DungeonSkillWorld.SlayerPassives))
        {
            entries.Add((DungeonSkillWorld.IconKey(id), TestData.BuildImg(new[] { Coded(28, 28, (byte)id), Coded(28, 28, (byte)id, 0, 0, 254) })));
        }
        return TestData.BuildNpk(entries);
    }

    /// <summary>1×1 的全透明占位帧。</summary>
    private static TestData.ImgFrameSpec Filler() => Coded(1, 1, 0, 0, 0, 0);

    /// <summary>一帧色块:像素 (x, y) 的字节(按 IMG 里的 BGRA 次序)是 (标记, x, y, 不透明度),解出来是 R = y、G = x、B = 标记。</summary>
    private static TestData.ImgFrameSpec Coded(int width, int height, byte tag, int offsetX = 0, int offsetY = 0, byte alpha = 255)
    {
        var bgra = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int o = (y * width + x) * 4;
                bgra[o] = tag;
                bgra[o + 1] = (byte)(x % 256);
                bgra[o + 2] = (byte)(y % 256);
                bgra[o + 3] = alpha;
            }
        }
        TestData.ImgFrameSpec f = TestData.ImgFrameSpec.Raw(ImgPixelFormat.Argb8888, width, height, bgra);
        f.X = offsetX;
        f.Y = offsetY;
        f.FrameWidth = width;
        f.FrameHeight = height;
        return f;
    }
}
