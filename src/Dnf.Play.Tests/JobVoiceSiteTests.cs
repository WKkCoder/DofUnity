using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Render.Tests;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 G-1:战斗会话里每个发声点读的是档案里的语音表,而不是写死鬼剑士的常量。
/// 每个用例都是一对:没有档案的老路径与职业 0 的档案放的是鬼剑士的声音(对照,逐字不变),枪手档案(职业 2、5)里没有这一项的声音,所以静音。
/// 房间与技能簿用 <see cref="AvatarFixture"/> 的合成数据(技能簿是首职业的,借它只是为了让"没魔法 / 冷却中 / 上挑"这几个发声点走得到;
/// 生产里枪手只放得出五个共用技能,见 <c>JobCombatSessionTests</c>),档案用 <see cref="RoomCombatSession"/> 的内部入口装上。
/// 声音标签是鬼剑士客户端里写死的那几个(<see cref="SwordmanVoice"/>),枪手的表里没有它们。
/// </summary>
public sealed class JobVoiceSiteTests
{
    private const int HeroX = 300;
    private const int HeroY = 100;

    private static readonly WeaponSound Weapon = new WeaponSound("SW_A", "SW_B", "HIT_A", "HIT_B");

    private static JobCombatProfile ProfileOf(int job)
    {
        return job == JobCombatGate.None ? null : JobCombatProfile.For(job);
    }

    private sealed class Arena : IDisposable
    {
        private readonly AvatarFixture _fx = new AvatarFixture();

        public DnfAssets Assets { get; }

        public RoomCombatSession Session { get; }

        /// <param name="profile">null 是没有档案的老路径。</param>
        /// <param name="mpMax">魔法值上限(1 就是"放不起任何技能")。</param>
        public Arena(JobCombatProfile profile, int mpMax)
        {
            Assets = DnfAssets.Open(_fx.Root);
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
            TownHero hero = TownHero.Create(Assets, AvatarFixture.ActionChrPath, outfit, new List<WorldRect>(), HeroX, HeroY, false, TownHero.DungeonRestTag);
            var room = new RoomSession(Assets, content, hero, new TownCamera(0, map.MaxCameraX, hero.X));
            var data = new GameData(new PvfScriptSource(Assets.Pvf));
            HeroSkills skills = HeroSkills.Create(data, data.GetCharacter(0), 0);
            var strikes = new[] { new HeroStrikeInfo(0, 0, false), new HeroStrikeInfo(0, 0, false), new HeroStrikeInfo(0, 0, false) };
            var vitals = new HeroVitals(1, 100, mpMax, 100, 0, 0, 0.0);
            Session = new RoomCombatSession(Assets, room, new List<MonsterActor>(), strikes, 1, default, default, skills, 0, -1f, null, vitals, null, Weapon);
            Session.UseJobProfile(profile);
            Drain();
        }

        public List<SoundCue> Drain()
        {
            var list = new List<SoundCue>();
            Session.DrainSounds(list);
            return list;
        }

        /// <summary>每 10 毫秒一步推进 <paramref name="ms"/> 毫秒,第一步按下 <paramref name="keys"/>,把期间发出的提示都收集起来。</summary>
        public List<SoundCue> Run(int ms, SkillKeys keys = SkillKeys.None)
        {
            var all = new List<SoundCue>();
            for (int t = 0; t < ms; t += 10)
            {
                Session.Update(10, 0, 0, false, false, t == 0 ? keys : SkillKeys.None);
                Session.DrainSounds(all);
            }
            return all;
        }

        /// <summary>双击右方向键跑起来,再按攻击键出奔跑攻击;返回出招那一步发出的提示。</summary>
        public List<SoundCue> DashAttack()
        {
            Session.Update(50, 1, 0);
            Session.Update(50, 0, 0);
            Session.Update(50, 1, 0);
            Assert.Equal(HeroMotion.Dash, Session.Hero.Motion);
            Drain();
            Session.Update(10, 1, 0, true);
            Assert.Equal(HeroMotion.DashAttack, Session.Hero.Motion);
            return Drain();
        }

        public void Dispose()
        {
            Assets.Dispose();
            _fx.Dispose();
        }
    }

    private static string[] Keys(IEnumerable<SoundCue> cues)
    {
        return cues.Select(c => c.Kind + ":" + c.Key).ToArray();
    }

    // ------------------------------------------------------------------ 没魔法

    [Theory]
    [InlineData(JobCombatGate.None)]
    [InlineData(EquipRules.SwordmanJob)]
    public void Without_enough_mp_the_swordman_voiced_paths_say_so(int job)
    {
        using var arena = new Arena(ProfileOf(job), mpMax: 1);

        string[] keys = Keys(arena.Run(30, SkillKeys.A));

        Assert.Equal(new[] { "Voice:" + SwordmanVoice.NoMana }, keys);
        Assert.Equal(0, arena.Session.SkillCasts);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Without_enough_mp_a_gunner_stays_silent(int job)
    {
        using var arena = new Arena(ProfileOf(job), mpMax: 1);

        List<SoundCue> cues = arena.Run(30, SkillKeys.A);

        Assert.Empty(cues);
        Assert.Equal(0, arena.Session.SkillCasts);                                  // 确实没放出来(不是没按到)
    }

    // ------------------------------------------------------------------ 冷却中

    [Theory]
    [InlineData(JobCombatGate.None)]
    [InlineData(EquipRules.SwordmanJob)]
    public void Pressing_a_skill_key_during_its_cooldown_the_swordman_voiced_paths_say_so(int job)
    {
        using var arena = new Arena(ProfileOf(job), mpMax: 500);
        arena.Run(10, SkillKeys.A);
        Assert.Equal(1, arena.Session.SkillCasts);
        arena.Drain();

        string[] keys = Keys(arena.Run(10, SkillKeys.A));

        Assert.Equal(new[] { "Voice:" + SwordmanVoice.CoolTime }, keys);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void Pressing_a_skill_key_during_its_cooldown_a_gunner_stays_silent(int job)
    {
        using var arena = new Arena(ProfileOf(job), mpMax: 500);
        arena.Run(10, SkillKeys.A);
        Assert.Equal(1, arena.Session.SkillCasts);
        arena.Drain();

        List<SoundCue> cues = arena.Run(10, SkillKeys.A);

        Assert.Empty(cues);
        Assert.Equal(1, arena.Session.SkillCasts);                                  // 第二次确实被冷却挡下了
    }

    // ------------------------------------------------------------------ 上挑

    [Theory]
    [InlineData(JobCombatGate.None)]
    [InlineData(EquipRules.SwordmanJob)]
    public void A_cast_upper_slash_makes_its_sound_on_the_swordman_voiced_paths(int job)
    {
        using var arena = new Arena(ProfileOf(job), mpMax: 500);

        string[] keys = Keys(arena.Run(30, SkillKeys.S));

        Assert.Contains("Effect:" + SwordmanVoice.UpperSlash, keys);
        Assert.Equal(1, arena.Session.SkillCasts);
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_cast_upper_slash_makes_no_sound_with_a_gunner_table(int job)
    {
        using var arena = new Arena(ProfileOf(job), mpMax: 500);

        List<SoundCue> cues = arena.Run(30, SkillKeys.S);

        Assert.Equal(1, arena.Session.SkillCasts);                                  // 放出来了,只是这张表里没有它的声音
        Assert.DoesNotContain(cues, c => c.Key == SwordmanVoice.UpperSlash);
        Assert.DoesNotContain(cues, c => c.Kind == SoundCueKind.Voice);
    }

    // ------------------------------------------------------------------ 奔跑攻击(突刺)

    [Theory]
    [InlineData(JobCombatGate.None)]
    [InlineData(EquipRules.SwordmanJob)]
    public void A_dash_attack_shouts_the_thrust_voice_on_the_swordman_voiced_paths(int job)
    {
        using var arena = new Arena(ProfileOf(job), mpMax: 500);

        string[] keys = Keys(arena.DashAttack());

        Assert.Contains("Voice:" + SwordmanVoice.Thrust, keys);
        Assert.DoesNotContain("Voice:" + SwordmanVoice.Attack, keys);               // 不是普攻的喊声
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void A_dash_attack_shouts_nothing_with_a_gunner_table(int job)
    {
        using var arena = new Arena(ProfileOf(job), mpMax: 500);

        List<SoundCue> cues = arena.DashAttack();

        Assert.DoesNotContain(cues, c => c.Kind == SoundCueKind.Voice);
        Assert.Contains(cues, c => c.Kind == SoundCueKind.Effect);                  // 武器的挥动声还在(它不属于语音表)
    }
}
