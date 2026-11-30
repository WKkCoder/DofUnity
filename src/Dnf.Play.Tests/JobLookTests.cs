using Dnf.Data;
using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 联网主角按服务端职业显示外观(T-E)的职业描述(<see cref="JobLook"/>):职业号 0 到 10 各有角色脚本、换装标签、装备根目录,越界的没有;
/// 基础形象走 <see cref="JobOutfits.CreateBase"/>(鬼剑士之外都不带武器)。数据是合成的枪手布局(只有脚本,目录形状与真实一致)。
/// </summary>
public class JobLookTests
{
    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(9, true)]
    [InlineData(10, true)]
    [InlineData(11, false)]
    [InlineData(255, false)]
    [InlineData(int.MinValue, false)]
    public void OnlyJobNumbersZeroToTenHaveALook(int job, bool expected)
    {
        Assert.Equal(expected, JobLook.IsSupported(job));
        Assert.Equal(expected, JobLook.For(job) != null);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    public void EveryJobGetsTheScriptTagAndRootThatTheExistingJobTablesGive(int job)
    {
        JobLook look = JobLook.For(job);

        Assert.NotNull(look);
        Assert.Equal(job, look.Job);
        Assert.Equal(DnfCharacterTitles.ChrPathOf(job), look.ChrPath);
        Assert.Equal(EquipRules.JobTag(job), look.JobTag);
        Assert.Equal(JobOutfits.EquipRootOf(job), look.EquipRoot);
        Assert.Equal(job == 0, look.IsSwordman);
    }

    [Fact]
    public void TheGunnerUsesTheGunnerScriptTagAndEquipmentFolder()
    {
        JobLook look = JobLook.For(2);

        Assert.Equal("character/gunner/gunner.chr", look.ChrPath);
        Assert.Equal("[gunner]", look.JobTag);
        Assert.Equal("equipment/character/gunner", look.EquipRoot);
        Assert.False(look.IsSwordman);
    }

    [Fact]
    public void AtGunnerSharesTheGunnerFolderButHasItsOwnScriptAndTag()
    {
        JobLook look = JobLook.For(5);

        Assert.Equal("character/gunner/atgunner.chr", look.ChrPath);
        Assert.Equal("[at gunner]", look.JobTag);
        Assert.Equal("equipment/character/gunner", look.EquipRoot);
    }

    [Fact]
    public void TheSwordmanIsJobZeroAndTheOnlyOneThatIsSwordman()
    {
        Assert.True(JobLook.For(0).IsSwordman);
        for (int job = 1; job < EquipRules.JobCount; job++)
        {
            Assert.False(JobLook.For(job).IsSwordman);
        }
    }

    [Fact]
    public void ABaseLookIsTheDefaultPartsOfTheJobWithoutAWeapon()
    {
        using var world = new LookWorld();

        AvatarOutfit outfit = JobLook.For(2).CreateBase(world.Assets);

        Assert.Equal(5, outfit.SkinNumber);                                              // 皮肤件的变体 (0, 5)
        Assert.Equal(new[] { "skin", "coat_a", "hair_a" }, outfit.Layers.Select(l => l.Name));
        Assert.Equal("[gunner]", outfit.Class.JobTag);
        Assert.Null(HeroLook.WeaponPathOf(outfit));                                      // 武器由服务端那一把补上,基础形象不自带
    }

    [Fact]
    public void ABaseLookThatCannotBeReadIsAFormatErrorAndNeverAnotherJobsFigure()
    {
        using var world = new LookWorld();

        Assert.Throws<DnfFormatException>(() => JobLook.For(4).CreateBase(world.Assets));   // 牧师:脚本在,装备一件也没有
        Assert.Throws<DnfFormatException>(() => JobLook.For(6).CreateBase(world.Assets));   // 盗贼:连角色脚本都没有
        Assert.Throws<ArgumentNullException>(() => JobLook.For(2).CreateBase(null));
    }
}
