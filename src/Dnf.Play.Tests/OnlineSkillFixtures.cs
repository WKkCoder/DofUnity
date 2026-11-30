using System.Text;
using Dnf.Game;
using Dnf.Game.Tests;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 联网技能同步(I-2)测试用的合成世界:一份只有两个职业的游戏数据——职业 0(鬼剑士的位置)有七个主动技能与三个被动技能,
/// 职业 2(枪手的位置)有八个主动技能与四个被动技能。技能号、最高级、图标名全是编的(两个职业的号码段不重叠,也避开已有配方的号段:见 <see cref="OnlineSkillFixtureTests"/>),
/// 与原版数据无关;图标是纯色块,颜色标记就是技能号。每级技能点数 3、每级经验门槛 100 的表与别的联网主角测试一样。
/// </summary>
internal static class OnlineSkillWorld
{
    public const int SlayerJob = 0;
    public const int GunnerJob = 2;

    /// <summary>职业 0 的主动技能(最高级见 <see cref="MaxLevelOf"/>):203 最高 5 级,其余 10 级。</summary>
    public static readonly int[] SlayerActives = { 201, 202, 203, 204, 205, 206, 207 };

    /// <summary>职业 0 的被动技能:211 最高 5 级,212 与 213 最高 3 级。</summary>
    public static readonly int[] SlayerPassives = { 211, 212, 213 };

    /// <summary>职业 2 的主动技能:233 最高 6 级,其余 10 级。</summary>
    public static readonly int[] GunnerActives = { 231, 232, 233, 234, 235, 236, 237, 238 };

    /// <summary>职业 2 的被动技能:241 最高 5 级,242 与 243 最高 3 级,244 最高 2 级。</summary>
    public static readonly int[] GunnerPassives = { 241, 242, 243, 244 };

    private static readonly Dictionary<int, int> MaxLevels = new()
    {
        [201] = 10, [202] = 10, [203] = 5, [204] = 10, [205] = 10, [206] = 10, [207] = 10,
        [211] = 5, [212] = 3, [213] = 3,
        [231] = 10, [232] = 10, [233] = 6, [234] = 10, [235] = 10, [236] = 10, [237] = 10, [238] = 10,
        [241] = 5, [242] = 3, [243] = 3, [244] = 2,
    };

    /// <summary>合成技能的最高级(技能脚本里的 <c>[maximum level]</c>,没有成长类型表,所以也是存档上限)。</summary>
    public static int MaxLevelOf(int skillId) => MaxLevels[skillId];

    /// <summary>合成技能脚本里写的图标图名(能用时是帧 0,灰的是帧 1;和原版脚本一样不带 sprite/ 前缀、大小写混着)。</summary>
    public static string IconImage(int skillId) => "Skill/Test/S" + skillId + ".img";

    /// <summary>底栏取这张图标时用的精灵键(<c>sprite/</c> 加小写的图名)。</summary>
    public static string IconKey(int skillId) => "sprite/skill/test/s" + skillId + ".img";

    private static string ClassFile(int job) => job == SlayerJob ? "slayer" : "gunner";

    private static void AddSkill(Fixture fx, int job, int skillId, bool active)
    {
        string image = IconImage(skillId);
        fx.Tokens("skill/" + ClassFile(job) + "/s" + skillId + ".skl", w => w
            .Tag("[type]").Str(active ? "[active]" : "[passive]")
            .Tag("[maximum level]").Int(MaxLevelOf(skillId))
            .Tag("[icon]").Str(image).Int(0).Str(image).Int(1));
    }

    /// <summary>
    /// 合成游戏数据。<paramref name="slayerSkills"/> 为假时职业 0 没有技能列表(技能簿接不上数据);
    /// <paramref name="gunnerCharacter"/> 为假时角色列表里没有职业 2;<paramref name="gunnerSkills"/> 为假时职业 2 没有技能列表。
    /// </summary>
    public static GameData Data(bool slayerSkills = true, bool gunnerCharacter = true, bool gunnerSkills = true)
    {
        var thresholds = new int[99];
        for (int i = 0; i < thresholds.Length; i++)
        {
            thresholds[i] = (i + 1) * 100;
        }
        var fx = new Fixture();
        var characters = new List<(int Id, string Path)> { (SlayerJob, "slayer/test.chr") };
        if (gunnerCharacter)
        {
            characters.Add((GunnerJob, "gunner/test.chr"));
        }
        fx.List(GameData.CharacterListPath, characters.ToArray())
            .Tokens("character/slayer/test.chr", w => w.Tag("[job]").Str("[swordman]"));
        if (gunnerCharacter)
        {
            fx.Tokens("character/gunner/test.chr", w => w.Tag("[job]").Str("[gunner]"));
        }
        fx.Tokens(ExpTable.Path, w => w.Ints(thresholds))
            .Tokens(SpTable.Path, w =>
            {
                w.Tag("[sp table]");
                for (int level = 1; level <= 60; level++)
                {
                    w.Int(level).Int(3);
                }
            });

        var jobs = new List<(int Id, string Path)>();
        if (slayerSkills)
        {
            jobs.Add((SlayerJob, "slayer.lst"));
            fx.List("skill/slayer.lst", SlayerActives.Concat(SlayerPassives).Select(id => (id, "slayer/s" + id + ".skl")).ToArray());
            foreach (int id in SlayerActives)
            {
                AddSkill(fx, SlayerJob, id, active: true);
            }
            foreach (int id in SlayerPassives)
            {
                AddSkill(fx, SlayerJob, id, active: false);
            }
        }
        if (gunnerSkills)
        {
            jobs.Add((GunnerJob, "gunner.lst"));
            fx.List("skill/gunner.lst", GunnerActives.Concat(GunnerPassives).Select(id => (id, "gunner/s" + id + ".skl")).ToArray());
            foreach (int id in GunnerActives)
            {
                AddSkill(fx, GunnerJob, id, active: true);
            }
            foreach (int id in GunnerPassives)
            {
                AddSkill(fx, GunnerJob, id, active: false);
            }
        }
        if (jobs.Count > 0)
        {
            fx.List("skill/skilllist.lst", jobs.ToArray());
        }
        return new GameData(fx.Build());
    }

    /// <summary>联网主角档案(合成的角色条目:职业 <paramref name="job"/>、等级 <paramref name="level"/>,名字是编的)。</summary>
    public static OnlineHeroProfile Profile(int job, int level = 52)
    {
        var entry = new OnlineCharacterEntry(9301, Encoding.UTF8.GetBytes("SkillHero"), 0, (byte)job, 0, (byte)level,
            0, 0, null, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        return OnlineHeroProfile.FromEntry(entry, 0);
    }

    /// <summary>用合成数据造联网主角进度(没有服务端技能数据的状态)。</summary>
    public static HeroProgress Hero(int job, GameData data = null, int level = 52)
    {
        return HeroProgress.CreateOnline(data ?? Data(), null, Profile(job, level));
    }

    public static OnlineSkillRow Row(int skillId, int level, int slot = 0) => new OnlineSkillRow(skillId, level, slot);

    /// <summary>服务端技能数据:<paramref name="quick"/> 是主行六格,<paramref name="extension"/> 是扩展行六格(都可以少给,补 0)。</summary>
    public static OnlineSkillSyncData Sync(int sp, int sfp, OnlineSkillRow[] rows, int[] quick, int[] extension = null, int slotOutOfRange = 0)
    {
        return new OnlineSkillSyncData(sp, sfp, rows, quick, extension, slotOutOfRange);
    }

    /// <summary>主技能簿此刻的内容:已学技能与等级(按技能号从小到大,平铺成"号 级 号 级……")。</summary>
    public static int[] LearnedFlat(SkillBook book)
    {
        return book.Learned.SelectMany(p => new[] { p.Key, p.Value }).ToArray();
    }

    /// <summary>主技能簿快捷栏六格各放的技能号。</summary>
    public static int[] QuickRow(SkillBook book)
    {
        return Enumerable.Range(0, SkillBook.QuickSlots).Select(book.QuickAt).ToArray();
    }

    /// <summary>底栏用的合成图集:底栏本身的块加上每个合成技能的图标(帧 0,28×28,颜色标记 = 技能号)。</summary>
    public static HudArtTests.FakeSprites Sprites()
    {
        HudArtTests.FakeSprites sprites = HudArtTests.Hud();
        foreach (int id in SlayerActives.Concat(SlayerPassives).Concat(GunnerActives).Concat(GunnerPassives))
        {
            sprites.Frames[(IconKey(id), 0)] = HudArtTests.Coded(28, 28, (byte)id);
        }
        return sprites;
    }
}
