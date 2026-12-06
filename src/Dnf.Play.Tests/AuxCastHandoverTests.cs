using Dnf.Game;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5b-1 的保持规格与交接缝的单元层:
/// <list type="number">
/// <item><see cref="SkillHoldSpec"/>(配方上的"命中后保持"规格:最短保持毫秒必须是正数)与 <see cref="SkillRecipe.WithHold"/>(复制、不动原件、与另两个可选字段互不覆盖);</item>
/// <item>登记里的字面集合:只有 S31 带保持(200 毫秒 = <see cref="GunnerAttackRules.S31MinHoldMs"/>),S30、S58、S33 都没有;建槽(<c>ExpandFor</c> 复制一次)之后字段还在;</item>
/// <item>交接缝 <see cref="IAuxCastHandover"/>:默认实现 <see cref="AuxCastHandovers.EndDirectly"/> 对任何上下文都回答 false("没有人接手,直接结束"),上下文原样带出四个字段;</item>
/// <item><see cref="JobSkillKey"/> 是公开类型(缝的上下文要用)。</item>
/// </list>
/// 会话层的行为(触发、计时、两种回答、打断)见 <see cref="GunnerAttackHoldPhaseTests"/>。数值全是合成的。
/// </summary>
public class AuxCastHandoverTests
{
    private static readonly SkillRecipes Registry = SkillRecipes.Default;

    private static readonly int[] GunnerJobs = { JobCombatProfile.GunnerJob, JobCombatProfile.FemaleGunnerJob };

    // ------------------------------------------------------------------ 保持规格

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void AMinimumHoldThatIsNotPositiveIsRejected(int bad)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SkillHoldSpec(bad));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(200)]
    [InlineData(int.MaxValue)]
    public void APositiveMinimumHoldIsKeptAsGiven(int ms)
    {
        Assert.Equal(ms, new SkillHoldSpec(ms).MinHoldMs);                    // 边界:1 是最小的合法值
    }

    [Fact]
    public void ARecipeHasNoHoldByDefaultAndWithHoldCopiesItLeavingTheOriginalUntouched()
    {
        SkillRecipe plain = SkillRecipes.GunnerAttackS30(900501);
        Assert.Null(plain.Hold);                                              // 缺省没有保持规格

        var spec = new SkillHoldSpec(123);
        SkillRecipe held = plain.WithHold(spec);
        Assert.NotSame(plain, held);
        Assert.Same(spec, held.Hold);
        Assert.Null(plain.Hold);                                              // 原件不动
        Assert.Equal(plain.SkillId, held.SkillId);                            // 其余成员原样
        Assert.Equal(plain.TableSkillId, held.TableSkillId);
        Assert.Equal(plain.OriginSkillId, held.OriginSkillId);
        Assert.Same(plain.Stages[0], held.Stages[0]);
        Assert.Same(plain.BodyHit, held.BodyHit);
        Assert.Equal(plain.UnwiredColumns.Count, held.UnwiredColumns.Count);
    }

    [Fact]
    public void WithHoldRejectsNullAndDoesNotDisturbTheTableAndOriginFields()
    {
        SkillRecipe plain = SkillRecipes.GunnerAttackS30(900501);
        Assert.Throws<ArgumentNullException>(() => plain.WithHold(null));

        var spec = new SkillHoldSpec(77);
        SkillRecipe all = plain.WithTableSkill(900502).WithOriginSkill(900777).WithHold(spec);       // 三个可选字段互不覆盖
        Assert.Equal((900502, 900777, 77), (all.TableSkillId, all.OriginSkillId, all.Hold.MinHoldMs));
        SkillRecipe reordered = plain.WithHold(spec).WithOriginSkill(900777).WithTableSkill(900502);
        Assert.Equal((900502, 900777, 77), (reordered.TableSkillId, reordered.OriginSkillId, reordered.Hold.MinHoldMs));
        Assert.Same(spec, reordered.Hold);
    }

    // ------------------------------------------------------------------ 登记里的字面集合

    [Fact]
    public void TheS31FactoryCarriesTheEngineMinimumHoldWhileTheOtherAttackFactoriesCarryNone()
    {
        Assert.Equal(200, GunnerAttackRules.S31MinHoldMs);                    // 引擎常量的字面值(原版客户端的抓握最短时间)
        SkillRecipe s31 = SkillRecipes.GunnerAttackS31(900701, 900501);
        Assert.Equal(GunnerAttackRules.S31MinHoldMs, s31.Hold.MinHoldMs);
        Assert.Null(SkillRecipes.GunnerAttackS30(900501).Hold);
    }

    [Fact]
    public void OnlyS31IsRegisteredWithAHoldAcrossBothGunnerJobs()
    {
        var holders = new List<string>();
        foreach (JobRecipeEntry e in Registry.AllJobRecipes)
        {
            if (e.Recipe.Hold != null)
            {
                holders.Add(e.Job + ":" + e.Label);
            }
        }
        holders.Sort(StringComparer.Ordinal);
        Assert.Equal(new[] { JobCombatProfile.GunnerJob + ":S31", JobCombatProfile.FemaleGunnerJob + ":S31" }.OrderBy(x => x, StringComparer.Ordinal).ToArray(), holders.ToArray());       // 字面集合:谁带保持写死,不随表缩水

        foreach (int job in GunnerJobs)
        {
            foreach (string label in new[] { "S58", "S33", "S30" })
            {
                Assert.Null(Registry.AllJobRecipes.Single(e => e.Job == job && e.Label == label).Recipe.Hold);
            }
        }
    }

    [Theory]
    [InlineData(JobCombatProfile.GunnerJob)]
    [InlineData(JobCombatProfile.FemaleGunnerJob)]
    public void TheHoldSurvivesBuildingTheSkillSlotAndOnlyS31OwnsOne(int job)
    {
        using var rig = AttackRig.Create(job, 0, new[] { 350 }, learnS30: true, learnS31: true);
        Assert.Equal(GunnerAttackRules.S31MinHoldMs, rig.Slot31.Recipe.Hold.MinHoldMs);        // 建槽时配方被 ExpandFor 复制过一次,字段还在
        Assert.Null(rig.Slot30.Recipe.Hold);
        Assert.Null(rig.Slot58.Recipe.Hold);
        Assert.Null(rig.Slot33.Recipe.Hold);
    }

    // ------------------------------------------------------------------ 交接缝

    [Theory]
    [InlineData(true, 0, 200L)]
    [InlineData(false, 0, 200L)]
    [InlineData(true, -1, 0L)]
    [InlineData(false, 7, 5000L)]
    [InlineData(true, int.MaxValue, long.MaxValue)]
    public void EndDirectlyAlwaysDeclinesWhateverTheContextSays(bool present, int monsterId, long elapsedMs)
    {
        var ctx = new AuxCastHandoverContext(new JobSkillKey(JobCombatProfile.GunnerJob, 900701), present, monsterId, elapsedMs);
        Assert.False(AuxCastHandovers.EndDirectly.TryHandOver(in ctx));
    }

    [Fact]
    public void EndDirectlyIsASingleSharedInstance()
    {
        Assert.NotNull(AuxCastHandovers.EndDirectly);
        Assert.Same(AuxCastHandovers.EndDirectly, AuxCastHandovers.EndDirectly);
    }

    [Fact]
    public void TheContextCarriesExactlyTheFourValuesItWasGiven()
    {
        var mode = new JobSkillKey(JobCombatProfile.FemaleGunnerJob, 900702);
        var a = new AuxCastHandoverContext(mode, true, 7, 2500);
        Assert.Equal((mode, true, 7, 2500L), (a.Mode, a.TrackedPresent, a.TrackedMonsterId, a.ElapsedMs));

        var otherMode = new JobSkillKey(JobCombatProfile.GunnerJob, 900703);
        var b = new AuxCastHandoverContext(otherMode, false, -1, 0);          // 四个字段取不同的值:读错、互换都会露出来
        Assert.Equal((otherMode, false, -1, 0L), (b.Mode, b.TrackedPresent, b.TrackedMonsterId, b.ElapsedMs));
    }

    [Fact]
    public void ARecordingHandoverReceivesTheContextByReadOnlyReference()
    {
        var recorder = new Recorder(true);
        IAuxCastHandover seam = recorder;
        var ctx = new AuxCastHandoverContext(new JobSkillKey(JobCombatProfile.GunnerJob, 900701), true, 3, 200);
        Assert.True(seam.TryHandOver(in ctx));                                // 接手方回答 true:原样转给调用者
        Assert.Equal(new[] { 3 }, recorder.Ids.ToArray());
        Assert.False(new Recorder(false).TryHandOver(in ctx));
    }

    private sealed class Recorder : IAuxCastHandover
    {
        private readonly bool _answer;

        public Recorder(bool answer)
        {
            _answer = answer;
        }

        public List<int> Ids { get; } = new List<int>();

        public bool TryHandOver(in AuxCastHandoverContext ctx)
        {
            Ids.Add(ctx.TrackedMonsterId);
            return _answer;
        }
    }

    [Fact]
    public void JobSkillKeyIsPublicSoTheHandoverContextCanBeUsedOutsideTheAssembly()
    {
        Assert.True(typeof(JobSkillKey).IsPublic);
        Assert.True(typeof(AuxCastHandoverContext).IsPublic);
        Assert.True(typeof(IAuxCastHandover).IsPublic);
        Assert.True(typeof(AuxCastHandovers).IsPublic);
        Assert.True(typeof(SkillHoldSpec).IsPublic);
        Assert.True(typeof(AuxHoldPhase).IsPublic);
    }
}
