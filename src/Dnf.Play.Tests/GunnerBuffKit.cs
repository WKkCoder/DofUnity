using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M4(增益九条)测试共用的合成数据与小场地。技能号、列值、毫秒数全是虚构的,与原版数据无关;登记表只通过公开的工厂方法
/// (<see cref="SkillRecipes.GunnerBuffS21"/> 一类,技能号由测试自己给)和匿名号取用,测试里不出现任何真实的 (职业, 技能号)。
/// </summary>
internal static class GunnerBuffKit
{
    /// <summary>一条整数行:<c>[tag] v1 v2 ...</c>。</summary>
    public static ScriptLine Line(string tag, params int[] values)
    {
        return new ScriptLine(tag, values.Select(v => new ScriptValue(ScriptValueKind.Int, v, null)).ToArray());
    }

    /// <summary>
    /// 合成技能定义:[type]、[maximum level]、成对的 [cool time] / [consume MP] / [casting time](第 1 级与最高级两个端点,按等级线性插值)、
    /// [static data] 与 [level info](第一个数是列数,每行一级)。传 null 的项不写;<paramref name="duelLevelRows"/> 给了就另写一段决斗场的表
    /// ([pvp] … [/pvp] 里的 [level info]),<paramref name="duelStatics"/> 给了就在同一段里再写一行决斗场的 [static data]
    /// (神枪手线 M5a 接力:两者都是为了确认取数的代码只读普通模式的表)。
    /// </summary>
    public static SkillDef Def(int id, int maxLevel, int[] coolTime, int[] consumeMp, int[] castTime, int[] statics, int[][] levelRows, bool passive = false, int[][] duelLevelRows = null, int[] duelStatics = null)
    {
        var lines = new List<ScriptLine>
        {
            new ScriptLine("[type]", new[] { new ScriptValue(ScriptValueKind.String, 0, passive ? "[passive]" : "[active]") }),
            Line("[maximum level]", maxLevel),
        };
        if (coolTime != null)
        {
            lines.Add(Line("[cool time]", coolTime));
        }
        if (consumeMp != null)
        {
            lines.Add(Line("[consume MP]", consumeMp));
        }
        if (castTime != null)
        {
            lines.Add(Line("[casting time]", castTime));
        }
        if (statics != null)
        {
            lines.Add(Line("[static data]", statics));
        }
        if (levelRows != null && levelRows.Length > 0)
        {
            var flat = new List<int> { levelRows[0].Length };
            foreach (int[] row in levelRows)
            {
                flat.AddRange(row);
            }
            lines.Add(Line("[level info]", flat.ToArray()));
        }
        bool hasDuelRows = duelLevelRows != null && duelLevelRows.Length > 0;
        if (hasDuelRows || duelStatics != null)
        {
            lines.Add(new ScriptLine("[pvp]", Array.Empty<ScriptValue>()));
            if (duelStatics != null)
            {
                lines.Add(Line("[static data]", duelStatics));
            }
            if (hasDuelRows)
            {
                var duel = new List<int> { duelLevelRows[0].Length };
                foreach (int[] row in duelLevelRows)
                {
                    duel.AddRange(row);
                }
                lines.Add(Line("[level info]", duel.ToArray()));
            }
            lines.Add(new ScriptLine("[/pvp]", Array.Empty<ScriptValue>()));
        }
        return new SkillDef(id, "skill/test/m4_" + id + ".skl", lines.ToArray());
    }

    /// <summary>一个放在 A 键上的槽;配方由调用方挂(<c>{ Buff = ... }</c> 或 <c>{ Throw = ... }</c>)。</summary>
    public static HeroSkillSlot Slot(int skillId, int level, SkillDef def, SkillKeys key = SkillKeys.A)
    {
        return new HeroSkillSlot(key, skillId, level, def);
    }

    /// <summary>
    /// 一个迷你房间(没有怪物)、主角与只有一个技能槽的技能表,用来走"放出来 → 播施法动作 → 施法正常结束才挂增益"这条真链路。
    /// 主角用带 [buff motion] 的合成角色脚本(<see cref="AvatarFixture.ActionChrPath"/>),施法动作 300 毫秒。
    /// </summary>
    internal sealed class Arena : IDisposable
    {
        private readonly AvatarFixture _fx = new AvatarFixture();

        public DnfAssets Assets { get; }

        public RoomCombatSession Session { get; }

        public HeroVitals Vitals { get; }

        public HeroSkills Skills { get; }

        public TownHero Hero => Session.Hero;

        public Arena(HeroSkills skills, int mp = 100, string chr = AvatarFixture.ActionChrPath, int job = JobCombatProfile.GunnerJob)
        {
            Assets = DnfAssets.Open(_fx.Root);
            Vitals = new HeroVitals(1, 1000, mp, 0, 0, 0);
            var tiles = new List<TileFile>();
            for (int i = 0; i < 5; i++)
            {
                tiles.Add(new TileFile("t" + i, new List<KeyValuePair<string, int>>(), 80, new byte[14 * 6]));
            }
            var map = new RoomMap("map/test/arena.map", "[normal]", tiles, 50, 80, 120, new List<RoomBackground>(), new List<MapAnimation>(),
                new List<int[]> { null, null, null, null }, null);
            var content = new RoomContent(map, null, null, null, null);
            AvatarClass cls = AvatarClass.FromChr(Assets, AvatarFixture.ChrPath, AvatarFixture.JobTag);
            AvatarOutfit outfit = AvatarOutfit.CreateDefault(Assets, cls, AvatarFixture.EquipRoot, AvatarFixture.WeaponEqu);
            TownHero hero = TownHero.Create(Assets, chr, outfit, new List<WorldRect>(), 300, 100, false, TownHero.DungeonRestTag);
            var room = new RoomSession(Assets, content, hero, new TownCamera(0, map.MaxCameraX, hero.X));
            Skills = skills;
            var plain = new[] { new HeroStrikeInfo(0, 0, false), new HeroStrikeInfo(0, 0, false), new HeroStrikeInfo(0, 0, false) };
            Session = new RoomCombatSession(Assets, room, new List<MonsterActor>(), plain, 1, default, default, Skills, 0, -1f, null, Vitals, null);
        }

        /// <summary>每 10 毫秒一步推进 <paramref name="ms"/> 毫秒;第一步按下 <paramref name="keys"/>。</summary>
        public void Run(int ms, SkillKeys keys = SkillKeys.None)
        {
            for (int t = 0; t < ms; t += 10)
            {
                Session.Update(10, 0, 0, false, false, t == 0 ? keys : SkillKeys.None);
            }
        }

        public void Dispose()
        {
            Assets.Dispose();
            _fx.Dispose();
        }
    }
}
