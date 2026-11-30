using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// G-1 第 3 步:<see cref="JobCombatProfile"/> 工厂与宿主选择器 <see cref="JobCombatGate"/>。纯数据测试(不读任何游戏数据);
/// 职业用编号说话("职业 2"),路径一律和已有的职业表(<see cref="DnfCharacterTitles"/>、<see cref="EquipRules"/>、<see cref="JobOutfits"/>、<see cref="JobLook"/>)对账,
/// 不在测试里写任何真实素材路径。
/// </summary>
public sealed class JobCombatProfileTests
{
    // ───────────────────────── 职业 0:与 DemoHero 常量字面相等 ─────────────────────────

    [Fact]
    public void Job_zero_profile_equals_the_DemoHero_constants_item_by_item()
    {
        JobCombatProfile profile = JobCombatProfile.For(0)!;

        Assert.NotNull(profile);
        Assert.Equal(0, profile.Job);
        Assert.Equal(DemoHero.SwordmanChrPath, profile.ChrPath);
        Assert.Equal(DemoHero.SwordmanJobTag, profile.JobTag);
        Assert.Equal(DemoHero.SwordmanEquipRoot, profile.EquipRoot);
        Assert.Equal(DemoHero.StarterWeapon, profile.StarterWeapon);
        Assert.Null(profile.HoldFramePolicy);
        Assert.Same(JobVoice.Swordman, profile.Voice);
        Assert.True(profile.CombatEnabled);
    }

    [Fact]
    public void Job_zero_profile_agrees_with_the_look_tables()
    {
        JobCombatProfile profile = JobCombatProfile.For(0)!;
        JobLook look = JobLook.For(0)!;

        Assert.Equal(look.ChrPath, profile.ChrPath);
        Assert.Equal(look.JobTag, profile.JobTag);
        Assert.Equal(look.EquipRoot, profile.EquipRoot);
    }

    // ───────────────────────── 职业 2 与 5:枪手档案 ─────────────────────────

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void Gunner_profiles_take_their_paths_from_the_job_tables(int job)
    {
        JobCombatProfile profile = JobCombatProfile.For(job)!;

        Assert.NotNull(profile);
        Assert.Equal(job, profile.Job);
        Assert.Equal(DnfCharacterTitles.ChrPathOf(job), profile.ChrPath);
        Assert.Equal(EquipRules.JobTag(job), profile.JobTag);
        Assert.Equal(JobOutfits.EquipRootOf(job), profile.EquipRoot);
        Assert.Equal(JobLook.For(job)!.ChrPath, profile.ChrPath);
        Assert.Equal(JobLook.For(job)!.JobTag, profile.JobTag);
        Assert.Equal(JobLook.For(job)!.EquipRoot, profile.EquipRoot);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void Gunner_profiles_have_no_starter_weapon_a_placeholder_policy_and_their_own_voice(int job)
    {
        JobCombatProfile profile = JobCombatProfile.For(job)!;

        Assert.Null(profile.StarterWeapon);
        Assert.Same(HoldFramePolicy.Placeholder, profile.HoldFramePolicy);
        Assert.Same(JobVoice.Gunner, profile.Voice);
        Assert.True(profile.CombatEnabled);
        Assert.NotEqual(DemoHero.SwordmanChrPath, profile.ChrPath);
        Assert.NotEqual(DemoHero.SwordmanJobTag, profile.JobTag);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void Gunner_profile_paths_have_the_shape_of_a_character_script_and_an_equipment_root(int job)
    {
        JobCombatProfile profile = JobCombatProfile.For(job)!;

        Assert.StartsWith("character/", profile.ChrPath);
        Assert.EndsWith(".chr", profile.ChrPath);
        Assert.StartsWith("equipment/character/", profile.EquipRoot);
        Assert.DoesNotContain("\\", profile.ChrPath);
        Assert.StartsWith("[", profile.JobTag);
        Assert.EndsWith("]", profile.JobTag);
    }

    [Fact]
    public void The_two_gunner_jobs_are_different_scripts_with_different_tags()
    {
        JobCombatProfile a = JobCombatProfile.For(JobCombatProfile.GunnerJob)!;
        JobCombatProfile b = JobCombatProfile.For(JobCombatProfile.FemaleGunnerJob)!;

        Assert.Equal(2, a.Job);
        Assert.Equal(5, b.Job);
        Assert.NotEqual(a.ChrPath, b.ChrPath);
        Assert.NotEqual(a.JobTag, b.JobTag);
    }

    // ───────────────────────── 其余职业:没有档案 ─────────────────────────

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(100)]
    [InlineData(-1)]
    [InlineData(-2)]
    [InlineData(int.MaxValue)]
    [InlineData(int.MinValue)]
    public void Every_other_or_out_of_range_job_has_no_profile(int job)
    {
        Assert.Null(JobCombatProfile.For(job));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    [InlineData(7, false)]
    [InlineData(10, false)]
    [InlineData(11, false)]
    [InlineData(-1, false)]
    public void Only_jobs_two_and_five_are_gunners(int job, bool expected)
    {
        Assert.Equal(expected, JobCombatProfile.IsGunner(job));
    }

    [Fact]
    public void Profiles_are_fresh_objects_but_with_equal_values()
    {
        JobCombatProfile a = JobCombatProfile.For(2)!;
        JobCombatProfile b = JobCombatProfile.For(2)!;

        Assert.NotSame(a, b);
        Assert.Equal(a.ChrPath, b.ChrPath);
        Assert.Same(a.HoldFramePolicy, b.HoldFramePolicy);
    }

    // ───────────────────────── 宿主选择器:开关 × 职业 ─────────────────────────

    public static IEnumerable<object[]> GateCombos()
    {
        foreach (bool on in new[] { false, true })
        {
            for (int job = -3; job <= 13; job++)
            {
                yield return new object[] { on, job };
            }
            yield return new object[] { on, int.MinValue };
            yield return new object[] { on, int.MaxValue };
        }
    }

    [Theory]
    [MemberData(nameof(GateCombos))]
    public void The_gate_picks_the_new_path_only_for_switch_on_and_a_gunner_job(bool switchOn, int onlineJob)
    {
        int expected = switchOn && (onlineJob == 2 || onlineJob == 5) ? onlineJob : -1;

        Assert.Equal(expected, JobCombatGate.Select(switchOn, onlineJob));
    }

    [Fact]
    public void The_gate_never_selects_the_swordman_whatever_the_switch_says()
    {
        Assert.Equal(JobCombatGate.None, JobCombatGate.Select(true, 0));
        Assert.Equal(JobCombatGate.None, JobCombatGate.Select(false, 0));
        Assert.Equal(-1, JobCombatGate.None);
    }

    [Fact]
    public void A_selected_job_always_has_an_enabled_profile()
    {
        for (int job = -3; job <= 13; job++)
        {
            int picked = JobCombatGate.Select(true, job);
            if (picked == JobCombatGate.None)
            {
                continue;
            }
            JobCombatProfile profile = JobCombatProfile.For(picked)!;
            Assert.NotNull(profile);
            Assert.True(profile.CombatEnabled);
            Assert.Equal(job, profile.Job);
        }
    }

    [Fact]
    public void The_switch_off_selects_nothing_for_every_job()
    {
        for (int job = -3; job <= 13; job++)
        {
            Assert.Equal(JobCombatGate.None, JobCombatGate.Select(false, job));
        }
    }
}
