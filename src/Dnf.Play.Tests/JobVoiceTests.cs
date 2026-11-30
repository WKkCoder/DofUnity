using Dnf.Game;

namespace Dnf.Play.Tests;

/// <summary>
/// G-1 第 3 步:<see cref="JobVoice"/> 语音表。钉住:鬼剑士那张表逐项等于 <see cref="SwordmanVoice"/> 的常量(没有档案的战斗会话靠它保持声音一字不变);
/// 枪手那张只有通用起跳落地音效与受击死亡,其余缺项是 null;缺项发声点静音、不抛异常(<see cref="SoundCueQueue"/> 忽略空标签)。
/// 声音标签字符串本身不在测试里重写一遍:枪手受击与死亡的两个标签在 audio.xml 里是否真有对应条目,由 <c>dnf gunner-check profile</c> 在用户的数据上核对。
/// </summary>
public sealed class JobVoiceTests
{
    [Fact]
    public void The_swordman_table_is_the_twelve_SwordmanVoice_constants_in_order()
    {
        JobVoice v = JobVoice.Swordman;

        Assert.Equal(SwordmanVoice.JumpStart, v.JumpStart);
        Assert.Equal(SwordmanVoice.JumpEnd, v.JumpEnd);
        Assert.Equal(SwordmanVoice.Jump, v.Jump);
        Assert.Equal(SwordmanVoice.Backstep, v.Backstep);
        Assert.Equal(SwordmanVoice.Attack, v.Attack);
        Assert.Equal(SwordmanVoice.Thrust, v.Thrust);
        Assert.Equal(SwordmanVoice.JumpAttack, v.JumpAttack);
        Assert.Equal(SwordmanVoice.UpperSlash, v.UpperSlash);
        Assert.Equal(SwordmanVoice.NoMana, v.NoMana);
        Assert.Equal(SwordmanVoice.CoolTime, v.CoolTime);
        Assert.Equal(SwordmanVoice.Hurt, v.Hurt);
        Assert.Equal(SwordmanVoice.Die, v.Die);
        Assert.Equal(12, v.FilledCount);
        Assert.Equal(
            new[]
            {
                SwordmanVoice.JumpStart, SwordmanVoice.JumpEnd, SwordmanVoice.Jump, SwordmanVoice.Backstep, SwordmanVoice.Attack, SwordmanVoice.Thrust,
                SwordmanVoice.JumpAttack, SwordmanVoice.UpperSlash, SwordmanVoice.NoMana, SwordmanVoice.CoolTime, SwordmanVoice.Hurt, SwordmanVoice.Die,
            },
            v.All());
    }

    [Fact]
    public void The_gunner_table_only_has_the_generic_jump_sounds_and_hurt_and_die()
    {
        JobVoice v = JobVoice.Gunner;

        Assert.Equal(SwordmanVoice.JumpStart, v.JumpStart);   // 起跳与落地是通用音效,不属于哪个职业
        Assert.Equal(SwordmanVoice.JumpEnd, v.JumpEnd);
        Assert.Equal(JobVoice.GunnerHurt, v.Hurt);
        Assert.Equal(JobVoice.GunnerDie, v.Die);
        Assert.Null(v.Jump);
        Assert.Null(v.Backstep);
        Assert.Null(v.Attack);
        Assert.Null(v.Thrust);
        Assert.Null(v.JumpAttack);
        Assert.Null(v.UpperSlash);
        Assert.Null(v.NoMana);
        Assert.Null(v.CoolTime);
        Assert.Equal(4, v.FilledCount);
    }

    [Fact]
    public void The_gunner_hurt_and_die_are_their_own_tags_not_the_swordman_ones()
    {
        JobVoice g = JobVoice.Gunner;
        JobVoice s = JobVoice.Swordman;

        Assert.False(string.IsNullOrEmpty(g.Hurt));
        Assert.False(string.IsNullOrEmpty(g.Die));
        Assert.NotEqual(s.Hurt, g.Hurt);
        Assert.NotEqual(s.Die, g.Die);
        Assert.NotEqual(g.Hurt, g.Die);
    }

    [Fact]
    public void A_gunner_never_borrows_a_swordman_voice_line()
    {
        string[] swordman = JobVoice.Swordman.All();
        string[] gunner = JobVoice.Gunner.All();
        var borrowed = new List<string>();
        for (int i = 0; i < gunner.Length; i++)
        {
            // 起跳与落地(第 0、1 项)是通用音效,允许相同;其余各项只要不是 null 就必须与鬼剑士的不同
            if (i >= 2 && gunner[i] != null && gunner[i] == swordman[i])
            {
                borrowed.Add(gunner[i]);
            }
        }

        Assert.Empty(borrowed);
    }

    [Fact]
    public void An_empty_voice_table_is_all_null_and_counts_nothing()
    {
        var v = new JobVoice();

        Assert.Equal(0, v.FilledCount);
        Assert.All(v.All(), tag => Assert.Null(tag));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Blank_tags_become_null(string blank)
    {
        var v = new JobVoice(attack: blank, hurt: blank, die: "TAG_X");

        Assert.Null(v.Attack);
        Assert.Null(v.Hurt);
        Assert.Equal("TAG_X", v.Die);
        Assert.Equal(1, v.FilledCount);
    }

    [Fact]
    public void The_all_list_is_in_constructor_order()
    {
        var v = new JobVoice("a", "b", "c", "d", "e", "f", "g", "h", "i", "j", "k", "l");

        Assert.Equal(new[] { "a", "b", "c", "d", "e", "f", "g", "h", "i", "j", "k", "l" }, v.All());
        Assert.Equal("a", v.JumpStart);
        Assert.Equal("b", v.JumpEnd);
        Assert.Equal("c", v.Jump);
        Assert.Equal("d", v.Backstep);
        Assert.Equal("e", v.Attack);
        Assert.Equal("f", v.Thrust);
        Assert.Equal("g", v.JumpAttack);
        Assert.Equal("h", v.UpperSlash);
        Assert.Equal("i", v.NoMana);
        Assert.Equal("j", v.CoolTime);
        Assert.Equal("k", v.Hurt);
        Assert.Equal("l", v.Die);
    }

    [Fact]
    public void A_missing_voice_is_silent_and_never_throws_when_it_reaches_the_cue_queue()
    {
        var queue = new SoundCueQueue();
        JobVoice v = JobVoice.Gunner;

        queue.Add(v.Attack, SoundCueKind.Voice);
        queue.Add(v.Backstep, SoundCueKind.Voice);
        queue.Add(v.NoMana, SoundCueKind.Voice);
        queue.Add(v.UpperSlash, SoundCueKind.Effect);

        Assert.Equal(0, queue.TotalCount);
        Assert.Equal(0, queue.PendingCount);

        queue.Add(v.Hurt, SoundCueKind.Voice);
        Assert.Equal(1, queue.TotalCount);
        Assert.Equal(v.Hurt, queue.Pending[0].Key);
    }
}
