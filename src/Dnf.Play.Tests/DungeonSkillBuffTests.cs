using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// 副本技能栏(I-6)里"增益格的键放出来的就是格子上的增益":技能表取自服务端技能视图(职业 2、5 的"混合摆放",位置 2 的格是基类增益 175、8 级),
/// 主角用带施法动作的合成角色(<see cref="AvatarFixture"/>,枪手形的合成战斗数据里没有施法动作,放不了增益),房间会话里的整条链
/// (按键 → 播施法动作、扣魔法、进冷却 → 施法正常结束才挂增益 → 属性消费者)是现成的(<see cref="HeroBuffTests"/>),这里只证明视图表给出来的槽走得通这条链。
/// 数值全是 <see cref="DungeonSkillWorld"/> 里的合成数:175 耗魔 12、冷却 2000、增益时长 3000(与等级无关)、增益数值 30(跳跃力)。
/// </summary>
public sealed class DungeonSkillBuffTests
{
    private sealed class Arena : IDisposable
    {
        private readonly DungeonSkillWorld _world = new DungeonSkillWorld();
        private readonly AvatarFixture _fx = new AvatarFixture();

        public DnfAssets Assets { get; }
        public RoomCombatSession Session { get; }
        public HeroVitals Vitals { get; }
        public TownHero Hero => Session.Hero;
        public HeroSkills Skills { get; }

        public Arena(int job, int mp = 50)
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
            TownHero hero = TownHero.Create(Assets, AvatarFixture.ActionChrPath, outfit, new List<WorldRect>(), 300, 100, false, TownHero.DungeonRestTag);
            var room = new RoomSession(Assets, content, hero, new TownCamera(0, map.MaxCameraX, hero.X));

            // 技能表:与会话造表同一个调用(A 类:取视图簿,职业取视图的职业)
            OnlineSkillView view = _world.HeroWith(job, DungeonSkillWorld.MixedSync()).OnlineSkillView;
            Skills = HeroSkills.Create(_world.Data, _world.Data.GetCharacter(view.Job), view.Job, view.Skills);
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
            _world.Dispose();
        }
    }

    [Theory]
    [InlineData(DungeonSkillWorld.GunnerJob)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob)]
    public void The_slot_of_the_buff_cell_carries_the_recipe_with_the_duration_and_amount_the_data_gives(int job)
    {
        using var arena = new Arena(job);

        // 表是视图簿排出来的:位置 2 的格是 175(8 级),键 D
        HeroSkillSlot slot = arena.Skills.SlotOf(SkillKeys.D);
        Assert.Equal((2, DungeonSkillWorld.JumpBuff, 8), (slot.Position, slot.SkillId, slot.Level));
        Assert.NotNull(slot.Buff);
        Assert.Equal(BuffStat.JumpPower, slot.Buff.Stat);
        Assert.True(arena.Skills.IsSlotImplemented(slot));
        Assert.Equal((12, 2000), (slot.ConsumeMp, slot.CooldownMs));
        Assert.Equal((3000.0, 30.0), (slot.BuffDurationMs, slot.BuffAmount));
    }

    [Theory]
    [InlineData(DungeonSkillWorld.GunnerJob)]
    [InlineData(DungeonSkillWorld.FemaleGunnerJob)]
    public void The_key_of_the_buff_cell_casts_it_and_the_buff_lands_when_the_cast_motion_ends(int job)
    {
        using var arena = new Arena(job);
        RoomCombatSession s = arena.Session;

        arena.Run(10, SkillKeys.D);

        // 放出来:播施法动作、扣 12 点魔法、进 2000 毫秒冷却,此时还没有增益
        Assert.Equal(SkillCastResult.Cast, s.Skills.LastCastResult);
        Assert.Equal((1, 1, 0, 0), (s.SkillCasts, s.BuffCasts, s.BuffsApplied, s.Buffs.Count));
        Assert.Equal((HeroMotion.Skill, DungeonSkillWorld.JumpBuff), (arena.Hero.Motion, arena.Hero.SkillId));
        Assert.Equal(50 - 12, arena.Vitals.Mp);
        HeroSkillSlot slot = s.Skills.SlotOfSkill(DungeonSkillWorld.JumpBuff);
        Assert.False(slot.Ready);
        Assert.InRange(slot.CooldownLeftMs, 1900.0, 2000.0);

        // 施法动作播完(合成角色的施法动作 300 毫秒):挂上 175 的增益,数值 30、时长 3000(挂上之后才开始计时)
        arena.Run(400);
        HeroBuff buff = Assert.Single(s.Buffs.Active);
        Assert.Equal((DungeonSkillWorld.JumpBuff, BuffStat.JumpPower, 30.0, 3000.0), (buff.SkillId, buff.Stat, buff.Amount, buff.DurationMs));
        Assert.Equal((1, 1, 0), (s.BuffsApplied, s.BuffCasts, s.BuffsInterrupted));
        arena.Run(10);
        Assert.Equal(30.0, arena.Hero.JumpPowerBonus);
    }

    [Theory]
    [InlineData(SkillKeys.A)]
    [InlineData(SkillKeys.S)]
    [InlineData(SkillKeys.F)]
    [InlineData(SkillKeys.H)]
    public void The_keys_of_the_other_cells_do_not_cast_the_buff(SkillKeys key)
    {
        using var arena = new Arena(DungeonSkillWorld.GunnerJob);
        RoomCombatSession s = arena.Session;

        arena.Run(10, key);
        arena.Run(400);

        Assert.Equal(0, s.BuffCasts);
        Assert.Empty(s.Buffs.Active);
        Assert.True(s.Skills.SlotOfSkill(DungeonSkillWorld.JumpBuff).Ready);     // 增益格没动过
    }
}
