using Dnf.Cli.Analysis;
using Dnf.Game;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 MS-1-F2 K 条:<c>gunner-check status</c> 里"一个职业的登记核对与整套核对入口"(<see cref="GunnerStatusCheck.PlanJob"/>、<see cref="GunnerStatusCheck.StatusGun"/> 等)
/// 的合成零件:合成的登记表(S33 的配方登记项、S05 的持有物规格)、合成的技能目录、按合成登记表找要放的技能的替身(与命令行里的 <c>GunnerWireCheck.FindPick</c> 同形:
/// 登记表里有、技能目录里也有才给出要放的技能)。技能号、列值、等级个数全是编的。
/// </summary>
internal static class GunnerStatusJobKit
{
    public const int Job = 2;

    public const int StunSkill = 900101;

    public const int FreezeSkill = 900102;

    /// <summary>合成技能目录里没有的技能号(编的)。</summary>
    public const int AbsentSkill = 900199;

    /// <summary>技能同步包测试里两个要放的技能的号(编的)。</summary>
    public const int SyncSkillA = 900201;

    public const int SyncSkillB = 900202;

    /// <summary>三级技能每级一行 (几率列、等级列、持续列):几率列是千分数(100 → 10%、250 → 25%、500 → 50%),折出来都在 (0, 100] 内;等级与持续都为正。</summary>
    public static readonly int[][] ThreeLevelRows = { new[] { 100, 3, 700 }, new[] { 250, 4, 800 }, new[] { 500, 5, 900 } };

    /// <summary>几率列 0、等级列 1、持续列 2 的眩晕三列。</summary>
    public static UnwiredColumn[] StunColumns() => new[]
    {
        new UnwiredColumn(false, 0, UnwiredCategory.StunChance), new UnwiredColumn(false, 1, UnwiredCategory.StunLevel), new UnwiredColumn(false, 2, UnwiredCategory.StunDuration),
    };

    /// <summary>几率列 0、等级列 1、持续列 2 的冰冻三列。</summary>
    public static UnwiredColumn[] FreezeColumns() => new[]
    {
        new UnwiredColumn(false, 0, UnwiredCategory.FreezeChance), new UnwiredColumn(false, 1, UnwiredCategory.FreezeLevel), new UnwiredColumn(false, 2, UnwiredCategory.FreezeDuration),
    };

    /// <summary>某职业登记的"身体命中"配方条目(默认匿名号 S33),登记项是 <paramref name="columns"/>(缺省眩晕三列)。</summary>
    public static JobRecipeEntry StunEntry(int job = Job, int skillId = StunSkill, string label = "S33", UnwiredColumn[] columns = null)
    {
        SkillRecipe plain = new SkillRecipe(skillId, new[] { new SkillStageSpec(1, 0, 0, 1, -1, 0) }, -1, -1, -1, -1, 1, false);
        return new JobRecipeEntry(job, plain.WithUnwired(columns ?? StunColumns()), label);
    }

    /// <summary>某职业登记的"持有物"投掷条目(默认匿名号 S05),列表是 <paramref name="list"/>(缺省冰冻三列),<paramref name="unwired"/> 是只落表的静态位。</summary>
    public static JobThrowEntry FreezeEntry(int job = Job, int skillId = FreezeSkill, string label = "S05", UnwiredColumn[] list = null, UnwiredColumn[] unwired = null)
    {
        var spec = new GunnerHoldingSpec(label, 1, 0, 1, AdditionalPercentKind.Physical, 2, ConditionalRateTarget.Monster, true, 951, 0, list ?? FreezeColumns(), unwired);
        return new JobThrowEntry(job, ThrowRecipe.ForHolding(skillId, 0, 1, spec));
    }

    /// <summary>三级的合成技能定义:每级一行 <paramref name="rows"/>(缺省 <see cref="ThreeLevelRows"/>),可学等级个数 = 行数。</summary>
    public static SkillDef Def(int skillId, int[][] rows = null)
    {
        int[][] levels = rows ?? ThreeLevelRows;
        return GunnerBuffKit.Def(skillId, levels.Length, null, null, null, new[] { 0 }, levels);
    }

    /// <summary>与命令行里的 <c>GunnerWireCheck.FindPick</c> 同形的替身:这个职业登记的持有物投掷里有这个匿名号、技能目录里也有它的定义才给出要放的技能(弹药制),否则 null。</summary>
    public static Func<string, GunnerWireCheck.Pick> FindPickIn(int job, IReadOnlyList<JobThrowEntry> throws, SkillCatalog catalog)
    {
        return label =>
        {
            foreach (JobThrowEntry e in throws)
            {
                if (e.Job == job && e.Recipe.Label == label)
                {
                    SkillDef def = catalog.Find(e.Recipe.SkillId);
                    return def == null ? null : new GunnerWireCheck.Pick { Label = label, SkillId = e.Recipe.SkillId, Level = GunnerBuffsCheck.LearnableLevels(def), Ammo = true };
                }
            }
            return null;
        };
    }
}
