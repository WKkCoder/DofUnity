using System.Text;
using Dnf.Data;
using Dnf.Data.Tests;
using Dnf.Game;
using Dnf.Net.Session;
using Dnf.Play;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Client.Tests;

/// <summary>
/// "真服形状"的扩展技能栏(I-5):与 <see cref="OnlineSkillRealShapeTests"/> 同一形状的 PvE 树(41 条,主行槽 0 到 5 满、扩展行槽 198 到 203 满、29 条页槽,
/// 技能号 101 到 106 / 111 到 116 / 121 到 149,等级照那份表),另带一棵只有 12 条的 PvP 树做干扰(技能号 151 到 162,和 PvE 树完全不同);
/// 从技能下行包的合成字节出发,走适配器、联网主角建立(<c>HeroProgress.CreateForOnlineHero</c> 带着技能数据)、城镇底栏(<see cref="TownHud"/>),验证最后画出的精灵:
/// 12 块技能图标(主行 y = 558、扩展行 y = 520,x = 538 + 30n)、互不重叠、12 个热键字母(主行 A S D F G H 取自底栏字母条,扩展行 Q W E R T Y 取自 keyshortcut 的字形帧)、
/// 等级小字取 PvE 树的等级。图标与字形全是合成的色块(图标颜色标记 = 技能号,字母颜色标记 = 字母的码值);技能号、等级都是编的,与任何真实角色无关。
/// </summary>
public sealed class OnlineExtensionRowShapeTests
{
    // PvE 树,线上顺序:主行 6 条 + 页槽 29 条 + 扩展行 6 条 = 41 条。(槽, 技能号, 等级)——与 OnlineSkillRealShapeTests 里的同一份数
    private static readonly (int Slot, int Id, int Level)[] Pve =
    {
        (0, 101, 29), (1, 102, 1), (2, 103, 17), (3, 104, 8), (4, 105, 22), (5, 106, 12),
        (6, 121, 1), (12, 122, 2), (18, 123, 3), (24, 124, 4), (30, 125, 5), (36, 126, 6),
        (42, 127, 7), (48, 128, 8), (54, 129, 9), (60, 130, 10), (66, 131, 11), (72, 132, 12),
        (78, 133, 13), (84, 134, 14), (90, 135, 15), (96, 136, 16), (102, 137, 17), (108, 138, 18),
        (114, 139, 19), (120, 140, 20), (126, 141, 21), (132, 142, 22), (150, 143, 23), (156, 144, 24),
        (162, 145, 25), (168, 146, 26), (174, 147, 27), (180, 148, 28), (186, 149, 29),
        (198, 111, 5), (199, 112, 14), (200, 113, 3), (201, 114, 26), (202, 115, 9), (203, 116, 20),
    };

    // PvP 树(干扰项):主行 151 到 156、扩展行 157 到 162
    private static readonly (int Slot, int Id, int Level)[] Pvp =
    {
        (0, 151, 2), (1, 152, 4), (2, 153, 6), (3, 154, 8), (4, 155, 10), (5, 156, 12),
        (198, 157, 3), (199, 158, 6), (200, 159, 9), (201, 160, 12), (202, 161, 15), (203, 162, 18),
    };

    private static readonly int[] MainLevels = { 29, 1, 17, 8, 22, 12 };       // 技能 101 到 106
    private static readonly int[] ExtensionLevels = { 5, 14, 3, 26, 9, 20 };   // 技能 111 到 116

    /// <summary>目录:101 到 106、111 到 116、151 到 162 是主动,121 到 149 里奇数号主动、偶数号被动;最高级 30(不会夹等级)。两个职业共用。</summary>
    private static (int Id, bool Active, int Max)[] Catalog()
    {
        var skills = new List<(int Id, bool Active, int Max)>();
        for (int id = 101; id <= 106; id++)
        {
            skills.Add((id, true, 30));
        }
        for (int id = 111; id <= 116; id++)
        {
            skills.Add((id, true, 30));
        }
        for (int id = 121; id <= 149; id++)
        {
            skills.Add((id, id % 2 == 1, 30));
        }
        for (int id = 151; id <= 162; id++)
        {
            skills.Add((id, true, 30));
        }
        return skills.ToArray();
    }

    private static string IconImage(int skillId) => "Skill/Test/S" + skillId + ".img";

    private static string IconKey(int skillId) => "sprite/skill/test/s" + skillId + ".img";

    private static byte[] Entry((int Slot, int Id, int Level) row) => SynthSkillWire.Entry(row.Slot, row.Id, row.Level);

    private static SkillSyncSnapshot Snapshot(IEnumerable<(int Slot, int Id, int Level)> pve) =>
        SynthSkillWire.Snapshot(SynthSkillWire.Body(
            SynthSkillWire.Block(45, pve.Select(Entry).ToArray()),
            SynthSkillWire.Block(12, Pvp.Select(Entry).ToArray()),
            sfp2: 7,
            sfp3: 3));

    /// <summary>一份合成的 PVF:职业 0 与职业 2 各有一个角色脚本,两个职业共用同一份技能目录,每个技能脚本带 <c>[icon]</c>(图名 <see cref="IconImage"/>,帧 0 亮、帧 1 灰)。</summary>
    private sealed class Assets : IDisposable
    {
        private readonly string _root;
        private readonly List<string> _strings = new List<string>();
        private readonly Dictionary<string, int> _index = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly List<TestData.PvfFileSpec> _files = new List<TestData.PvfFileSpec>();

        public Assets()
        {
            _root = Path.Combine(Path.GetTempPath(), "dnf-clientext-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_root, "ImagePacks2"));

            var thresholds = new int[99];
            for (int i = 0; i < thresholds.Length; i++)
            {
                thresholds[i] = (i + 1) * 100;
            }
            AddTokens(ExpTable.Path, thresholds.Select(t => ((byte)TokenType.Int, t)).ToArray());
            AddTokens(GameData.CharacterListPath,
                ((byte)TokenType.Int, EquipRules.SwordmanJob), ((byte)TokenType.String, Intern("swordman/test.chr")),
                ((byte)TokenType.Int, 2), ((byte)TokenType.String, Intern("gunner/test.chr")));
            AddTokens("character/swordman/test.chr", ((byte)TokenType.Tag, Intern("[job]")), ((byte)TokenType.String, Intern("[swordman]")));
            AddTokens("character/gunner/test.chr", ((byte)TokenType.Tag, Intern("[job]")), ((byte)TokenType.String, Intern("[gunner]")));
            AddTokens(GameData.SkillListPath,
                ((byte)TokenType.Int, EquipRules.SwordmanJob), ((byte)TokenType.String, Intern("swordman.lst")),
                ((byte)TokenType.Int, 2), ((byte)TokenType.String, Intern("gunner.lst")));
            foreach (string folder in new[] { "swordman", "gunner" })
            {
                var tokens = new List<(byte Type, int Value)>();
                foreach (var skill in Catalog())
                {
                    tokens.Add(((byte)TokenType.Int, skill.Id));
                    tokens.Add(((byte)TokenType.String, Intern(folder + "/s" + skill.Id + ".skl")));
                    AddSkill("skill/" + folder + "/s" + skill.Id + ".skl", skill.Id, skill.Active, skill.Max);
                }
                AddTokens("skill/" + folder + ".lst", tokens.ToArray());
            }

            byte[][] rawStrings = _strings.Select(s => Encoding.Latin1.GetBytes(s)).ToArray();
            _files.Add(new TestData.PvfFileSpec(GameData.StringTablePath, TestData.BuildStringTable(rawStrings), 0));
            (byte[] pvf, int _) = TestData.BuildPvf(_files, validChecksums: true);
            File.WriteAllBytes(Path.Combine(_root, "Script.pvf"), pvf);
            Value = DnfAssets.Open(_root);
        }

        public DnfAssets Value { get; }

        private void AddSkill(string path, int id, bool active, int maxLevel)
        {
            int image = Intern(IconImage(id));
            AddTokens(path,
                ((byte)TokenType.Tag, Intern("[type]")), ((byte)TokenType.String, Intern(active ? "[active]" : "[passive]")),
                ((byte)TokenType.Tag, Intern("[maximum level]")), ((byte)TokenType.Int, maxLevel),
                ((byte)TokenType.Tag, Intern("[icon]")), ((byte)TokenType.String, image), ((byte)TokenType.Int, 0), ((byte)TokenType.String, image), ((byte)TokenType.Int, 1));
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

        private void AddTokens(string path, params (byte Type, int Value)[] tokens)
        {
            _files.Add(new TestData.PvfFileSpec(path, TestData.BuildTokenScript(tokens), 0));
        }

        public void Dispose()
        {
            Value.Dispose();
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

    /// <summary>
    /// 合成的底栏图集:只有创建底栏必须的几张(底栏、两个球的液体、字母条)、扩展行的背景与六个字母帧、每个技能的图标(28×28,颜色标记 = 技能号)。
    /// 像素 (x, y) = (R = y, G = x, B = 标记, A = 255)。
    /// </summary>
    private sealed class Sprites : ISpriteSource
    {
        private readonly Dictionary<(string, int), SpriteFrame> _frames = new Dictionary<(string, int), SpriteFrame>();

        public Sprites()
        {
            Add(HudArt.HudImage, HudArt.BarFrame, 800, 91, 1, 0, 1);
            Add(HudArt.HudImage, HudArt.HpFillFrame, 56, 56, 2);
            Add(HudArt.HudImage, HudArt.MpFillFrame, 56, 56, 3);
            Add(HudArt.HudImage, HudArt.KeyLabelStripFrame, 448, 7, 4, 107, 461);
            Add(HudArt.ExtensionSlotImage, HudArt.ExtensionSlotFrame, 28, 28, 70);
            Add(HudArt.KeyShortcutImage, 71, 6, 7, (byte)'Q', 22, 21);
            Add(HudArt.KeyShortcutImage, 77, 7, 7, (byte)'W', 21, 21);
            Add(HudArt.KeyShortcutImage, 59, 6, 7, (byte)'E', 22, 21);
            Add(HudArt.KeyShortcutImage, 72, 6, 7, (byte)'R', 22, 21);
            Add(HudArt.KeyShortcutImage, 74, 7, 7, (byte)'T', 21, 21);
            Add(HudArt.KeyShortcutImage, 79, 7, 7, (byte)'Y', 21, 21);
            foreach (var skill in Catalog())
            {
                Add(IconKey(skill.Id), 0, 28, 28, (byte)skill.Id);
            }
        }

        private void Add(string image, int frame, int width, int height, byte tag, int offsetX = 0, int offsetY = 0)
        {
            var rgba = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int o = (y * width + x) * 4;
                    rgba[o] = (byte)(y % 256);
                    rgba[o + 1] = (byte)(x % 256);
                    rgba[o + 2] = tag;
                    rgba[o + 3] = 255;
                }
            }
            _frames[(image, frame)] = new SpriteFrame(width, height, offsetX, offsetY, width, height, rgba);
        }

        public bool TryGetFrame(string imageName, int frame, out SpriteFrame sprite) => _frames.TryGetValue((imageName, frame), out sprite);
    }

    /// <summary>一次完整的落地:合成资源 → 测试台里的真会话宿主与控制器 → 带着技能数据建联网主角、绑定 → 城镇底栏。</summary>
    private sealed class Flow : IDisposable
    {
        private readonly Assets _assets;

        public Flow(SkillSyncSnapshot snapshot, int slot)
        {
            _assets = new Assets();
            Rig = OnlineSkillFlowTests.Rig(snapshot, slot);
            Controller = OnlineSkillFlowTests.Controller(Rig);
            Hero = HeroProgress.CreateForOnlineHero(_assets.Value, Controller.Profile, null, Controller.BuildInitialSkillSyncData());
            Controller.BindOnlineSkills(Hero, applyInitial: false);
            var data = new GameData(new PvfScriptSource(_assets.Value.Pvf));
            CharacterDef chr = data.GetCharacter(0);
            Art = HudArt.For(new Sprites());
            Town = new TownHud(Art, HeroSkills.Create(data, chr, 0), data, chr);
        }

        public TownHostRig Rig { get; }

        public OnlineTownController Controller { get; }

        public HeroProgress Hero { get; }

        public HudArt Art { get; }

        public TownHud Town { get; }

        /// <summary>所属技能簿:鬼剑士的主簿、非鬼剑士的视图簿。</summary>
        public SkillBook Book => Hero.OnlineSkillView != null ? Hero.OnlineSkillView.Skills : Hero.Skills;

        public List<SceneSprite> Build()
        {
            var list = new List<SceneSprite>();
            int order = 0;
            Assert.True(Town.Build(list, ref order, Hero));
            return list;
        }

        public void Dispose()
        {
            Controller.Dispose();
            Rig.Dispose();
            _assets.Dispose();
        }
    }

    private static List<SceneSprite> Of(List<SceneSprite> list, string tag) => list.Where(s => s.AnimationPath == tag).ToList();

    private static int Tag(SceneSprite s) => s.Frame.Rgba[2];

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
    private static (string, int, int, int, int, int) Print(SceneSprite s) => (s.AnimationPath, s.ScreenX, s.ScreenY, s.Frame.Width, s.Frame.Height, Checksum(s.Frame.Rgba));

    private static (string, int, int, int, int, int)[] Prints(IEnumerable<SceneSprite> list) => list.Select(Print).ToArray();

    private static bool Overlaps(SceneSprite a, SceneSprite b) =>
        a.ScreenX < b.ScreenX + b.Frame.Width && b.ScreenX < a.ScreenX + a.Frame.Width
        && a.ScreenY < b.ScreenY + b.Frame.Height && b.ScreenY < a.ScreenY + a.Frame.Height;

    private static bool Inside(SceneSprite inner, int x, int y, int size) =>
        inner.ScreenX >= x && inner.ScreenY >= y && inner.ScreenX + inner.Frame.Width <= x + size && inner.ScreenY + inner.Frame.Height <= y + size;

    /// <summary>期望:让同一个底栏直接画这些扩展行状态(技能取目录里的、等级取手算的 PvE 表),取其中的扩展行精灵。</summary>
    private static (string, int, int, int, int, int)[] ExpectedExtension(Flow flow)
    {
        HudSkillState[] states = Enumerable.Range(0, 6)
            .Select(n => new HudSkillState(n, flow.Book.Catalog.Find(111 + n), true, 0.0, ExtensionLevels[n], false))
            .ToArray();
        var list = new List<SceneSprite>();
        int order = 0;
        flow.Art.Build(list, ref order, 52, 100, 100, 50, 50, new HudSkillState[0], null, null, null, states);
        return Prints(list.Where(s => s.AnimationPath.StartsWith("hud-ext", StringComparison.Ordinal)));
    }

    private static void AssertTwoRows(Flow flow)
    {
        List<SceneSprite> list = flow.Build();

        // 12 块图标:主行 101 到 106 在 y = 558,扩展行 111 到 116 在 y = 520,x = 538 + 30n(槽 n)
        List<SceneSprite> main = Of(list, "hud-skill");
        List<SceneSprite> extension = Of(list, "hud-ext-skill");
        Assert.Equal(new[] { 538, 568, 598, 628, 658, 688 }, main.Select(s => s.ScreenX).ToArray());
        Assert.Equal(new[] { 538, 568, 598, 628, 658, 688 }, extension.Select(s => s.ScreenX).ToArray());
        Assert.All(main, s => Assert.Equal(558, s.ScreenY));
        Assert.All(extension, s => Assert.Equal(520, s.ScreenY));
        Assert.Equal(new[] { 101, 102, 103, 104, 105, 106 }, main.Select(Tag).ToArray());
        Assert.Equal(new[] { 111, 112, 113, 114, 115, 116 }, extension.Select(Tag).ToArray());          // PvE 树的扩展行,不是 PvP 树的 157 到 162
        Assert.DoesNotContain(main.Concat(extension), s => Tag(s) >= 151);

        // 12 块互不重叠
        List<SceneSprite> blocks = main.Concat(extension).ToList();
        Assert.Equal(12, blocks.Count);
        for (int i = 0; i < blocks.Count; i++)
        {
            for (int j = i + 1; j < blocks.Count; j++)
            {
                Assert.False(Overlaps(blocks[i], blocks[j]), "图标 " + i + " 与 " + j + " 重叠");
            }
        }

        // 12 个热键字母:主行 6 个、扩展行 6 个(Q W E R T Y 依次对着槽 198 到 203),都落在自己那一格里
        List<SceneSprite> mainKeys = Of(list, "hud-key");
        List<SceneSprite> extensionKeys = Of(list, "hud-ext-key");
        Assert.Equal(6, mainKeys.Count);
        Assert.Equal("QWERTY", new string(extensionKeys.Select(s => (char)Tag(s)).ToArray()));
        for (int n = 0; n < 6; n++)
        {
            Assert.True(Inside(mainKeys[n], 538 + 30 * n, 558, 28), "主行字母 " + n);
            Assert.True(Inside(extensionKeys[n], 538 + 30 * n, 520, 28), "扩展行字母 " + n);
        }
        Assert.Equal(6, Of(list, "hud-ext-slot").Count);

        // 等级小字:每个有等级的技能一对("Lv." 与数字)。扩展行的与"让底栏直接画手算的状态"逐个相同(等级 5 14 3 26 9 20)
        Assert.Equal(12, Of(list, "hud-skill-level").Count);
        Assert.Equal(12, Of(list, "hud-ext-skill-level").Count);
        Assert.Equal(ExpectedExtension(flow), Prints(list.Where(s => s.AnimationPath.StartsWith("hud-ext", StringComparison.Ordinal))));
        Assert.Equal(MainLevels, new[] { 101, 102, 103, 104, 105, 106 }.Select(flow.Book.LevelOf).ToArray());
        Assert.Equal(ExtensionLevels, new[] { 111, 112, 113, 114, 115, 116 }.Select(flow.Book.LevelOf).ToArray());
    }

    // ------------------------------------------------------------------ 画出两行

    [Fact]
    public void A_gunner_with_the_41_row_tree_gets_twelve_icons_in_two_rows_twelve_letters_and_the_levels_of_the_pve_tree()
    {
        using var flow = new Flow(Snapshot(Pve), slot: 1);
        Assert.True(flow.Hero.IsJobFallback);
        Assert.NotNull(flow.Hero.OnlineSkillView);
        Assert.Equal(new[] { 111, 112, 113, 114, 115, 116 }, flow.Hero.OnlineExtensionCells);

        AssertTwoRows(flow);
    }

    [Fact]
    public void A_slayer_with_the_41_row_tree_gets_the_same_twelve_icons_from_its_main_book()
    {
        using var flow = new Flow(Snapshot(Pve), slot: 0);
        Assert.False(flow.Hero.IsJobFallback);
        Assert.Null(flow.Hero.OnlineSkillView);
        Assert.Equal(new[] { 111, 112, 113, 114, 115, 116 }, flow.Hero.OnlineExtensionCells);

        AssertTwoRows(flow);
    }

    // ------------------------------------------------------------------ 不画:整份序列同没有这个功能时

    [Fact]
    public void Without_a_usable_extension_row_on_the_wire_the_whole_bar_is_the_same_as_for_a_tree_without_it()
    {
        // 基线:树里干脆没有槽 198 到 203 的条目
        IEnumerable<(int Slot, int Id, int Level)> mainAndPages = Pve.Where(r => r.Slot < 198);
        // 扩展行放了目录里没有的号(191 到 196):适配器照收,簿子认不得、丢掉
        IEnumerable<(int Slot, int Id, int Level)> unknownIds = mainAndPages.Concat(new[] { (198, 191, 5), (199, 192, 14), (200, 193, 3), (201, 194, 26), (202, 195, 9), (203, 196, 20) });

        foreach (int slot in new[] { 0, 1 })
        {
            using var baseline = new Flow(Snapshot(mainAndPages), slot);
            using var unknown = new Flow(Snapshot(unknownIds), slot);
            List<SceneSprite> expected = baseline.Build();
            List<SceneSprite> actual = unknown.Build();

            Assert.Equal(new[] { 0, 0, 0, 0, 0, 0 }, baseline.Hero.OnlineExtensionCells);                // 前提:基线的扩展行六格全空
            Assert.DoesNotContain(actual, s => s.AnimationPath.StartsWith("hud-ext", StringComparison.Ordinal));
            Assert.DoesNotContain(expected, s => s.AnimationPath.StartsWith("hud-ext", StringComparison.Ordinal));
            Assert.Equal(6, Of(actual, "hud-skill").Count);                                              // 主行照画
            Assert.Equal(Prints(expected), Prints(actual));
            Assert.Equal(expected.Select(s => s.SortKey).ToArray(), actual.Select(s => s.SortKey).ToArray());
        }
    }
}
