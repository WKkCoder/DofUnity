using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 M5c-1:单发特殊射击建槽时的"被动威力倍率"(E-181)——折进槽上两个伤害数(<see cref="HeroSkillSlot.ShotRatePercent"/>、<see cref="HeroSkillSlot.ShotFixed"/>)的那一步。
/// 直接驱动 <c>HeroSkills.BuildShotSlot</c> 的合成数据(技能号、列、静态数据全是编的小数):主动技能的 [level info] 每级 3 列,第 1 级(200, 7, 60)、第 2 级(300, 8, 90),
/// 伤害百分比取第 0 列、固定值取第 2 列;被动技能的 [static data] 第 0 项 50(加 0.5)、第 1 项 20(加 0.2),[executable states] 含 0(建槽时问的原生状态号)。
/// 倍率 = 1 + 各条生效链接的 static × 0.01;槽上的数 = 取到的列值 × 倍率,四舍五入(远离零)。
/// </summary>
public class GunnerSpecialPowerRateTests
{
    private const int ActiveId = 9101;
    private const int OtherActiveId = 9102;
    private const int PassiveA = 9201;
    private const int PassiveB = 9202;

    private static SkillDef Def(int id, string type, int[] levelInfo = null, int[] staticData = null, int[] executableStates = null)
    {
        var lines = new List<ScriptLine> { Str("[type]", type) };
        if (staticData != null)
        {
            lines.Add(Ints("[static data]", staticData));
        }
        if (levelInfo != null)
        {
            lines.Add(Ints("[level info]", levelInfo));
        }
        if (executableStates != null)
        {
            lines.Add(Ints("[executable states]", executableStates));
        }
        return new SkillDef(id, "synthetic/p" + id + ".skl", lines.ToArray());
    }

    private static ScriptLine Ints(string tag, params int[] values)
    {
        var list = new ScriptValue[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            list[i] = new ScriptValue(ScriptValueKind.Int, values[i], null);
        }
        return new ScriptLine(tag, list);
    }

    private static ScriptLine Str(string tag, string text) => new ScriptLine(tag, new[] { new ScriptValue(ScriptValueKind.String, 0, text) });

    /// <summary>主动技能:每级 3 列,第 1 级(200, 7, 60)、第 2 级(300, 8, 90)。</summary>
    private static SkillDef Active(int id = ActiveId) => Def(id, "[active]", levelInfo: new[] { 3, 200, 7, 60, 300, 8, 90 });

    private static SkillDef Passive(int id, int static0, int static1, params int[] states) => Def(id, "[passive]", staticData: new[] { static0, static1 }, executableStates: states);

    private static GunnerSpecialShotSpec Spec(int rateColumn, int fixedColumn, int swingAddColumn = GunnerSpecialShotSpec.NoColumn)
    {
        return new GunnerSpecialShotSpec(ActiveId, rateColumn, fixedColumn, GunnerSpecialShotSpec.NoColumn, GunnerSpecialShotSpec.NoColumn, false, swingAddColumn: swingAddColumn);
    }

    private static readonly SkillPassivePowerRate.Link[] BothLinks =
    {
        new SkillPassivePowerRate.Link(PassiveA, ActiveId, 0),
        new SkillPassivePowerRate.Link(PassiveB, ActiveId, 1),
    };

    private static SkillDef Resolve(int id)
    {
        return id switch
        {
            PassiveA => Passive(PassiveA, 50, 7, 0),
            PassiveB => Passive(PassiveB, 9, 20, 0),
            ActiveId => Active(),
            _ => null,
        };
    }

    private static HeroSkillSlot Build(int level, GunnerSpecialShotSpec spec, Func<int, int> learned, IReadOnlyList<SkillPassivePowerRate.Link> links, Func<int, SkillDef> resolve = null)
    {
        SkillDef def = Active();
        var slot = new HeroSkillSlot(SkillKeys.A, def.Id, level, def);
        HeroSkills.BuildShotSlot(slot, null, null, def, spec, learned, resolve ?? Resolve, links);
        return slot;
    }

    private static int AllLearned(int id) => 1;

    private static int NothingLearned(int id) => 0;

    [Theory]
    [InlineData(1, 340, 102)]      // 倍率 1 + 0.5 + 0.2 = 1.7:200 × 1.7 = 340,60 × 1.7 = 102
    [InlineData(2, 510, 153)]      // 300 × 1.7 = 510,90 × 1.7 = 153
    public void BothLearnedPassivesRaiseTheRateAndTheFixedPartByTheSameFactor(int level, int rate, int fixedPart)
    {
        HeroSkillSlot slot = Build(level, Spec(0, 2), AllLearned, BothLinks);
        Assert.Equal((rate, fixedPart), (slot.ShotRatePercent, slot.ShotFixed));
    }

    [Fact]
    public void OnlyTheLearnedPassivesCount()
    {
        HeroSkillSlot onlyA = Build(1, Spec(0, 2), id => id == PassiveA ? 1 : 0, BothLinks);
        Assert.Equal((300, 90), (onlyA.ShotRatePercent, onlyA.ShotFixed));        // × 1.5
        HeroSkillSlot onlyB = Build(1, Spec(0, 2), id => id == PassiveB ? 1 : 0, BothLinks);
        Assert.Equal((240, 72), (onlyB.ShotRatePercent, onlyB.ShotFixed));        // × 1.2
        HeroSkillSlot none = Build(1, Spec(0, 2), NothingLearned, BothLinks);
        Assert.Equal((200, 60), (none.ShotRatePercent, none.ShotFixed));
    }

    [Fact]
    public void OnlyTheLinksPointingAtThisActiveSkillCount()
    {
        var links = new[]
        {
            new SkillPassivePowerRate.Link(PassiveA, OtherActiveId, 0),      // 指向别的主动技能:不算
            new SkillPassivePowerRate.Link(PassiveB, ActiveId, 1),           // 指向这一条:算(+0.2)
        };
        HeroSkillSlot slot = Build(1, Spec(0, 2), AllLearned, links);
        Assert.Equal((240, 72), (slot.ShotRatePercent, slot.ShotFixed));
    }

    [Fact]
    public void NoLinksOrNoLearnedCallbackLeaveTheRawColumns()
    {
        HeroSkillSlot noLinks = Build(2, Spec(0, 2), AllLearned, null);
        Assert.Equal((300, 90), (noLinks.ShotRatePercent, noLinks.ShotFixed));
        HeroSkillSlot emptyLinks = Build(2, Spec(0, 2), AllLearned, new SkillPassivePowerRate.Link[0]);
        Assert.Equal((300, 90), (emptyLinks.ShotRatePercent, emptyLinks.ShotFixed));
        // 没给"学了几级"的回调:没有哪条被动算学过,倍率是 1
        HeroSkillSlot noCallback = Build(1, Spec(0, 2), null, BothLinks);
        Assert.Equal((200, 60), (noCallback.ShotRatePercent, noCallback.ShotFixed));
    }

    [Fact]
    public void APassiveThatOnlyWorksInAnotherNativeStateDoesNotCount()
    {
        // 建槽时问的原生状态号是 0;被动的 [executable states] 里没有 0(只有 7)就不加
        SkillDef Other(int id) => id == PassiveA ? Passive(PassiveA, 50, 7, 7) : id == ActiveId ? Active() : null;
        HeroSkillSlot slot = Build(1, Spec(0, 2), AllLearned, new[] { new SkillPassivePowerRate.Link(PassiveA, ActiveId, 0) }, Other);
        Assert.Equal((200, 60), (slot.ShotRatePercent, slot.ShotFixed));
    }

    [Fact]
    public void AnActiveSkillMasqueradingAsAPassiveDoesNotCountEither()
    {
        SkillDef Wrong(int id) => id == PassiveA ? Def(PassiveA, "[active]", staticData: new[] { 50, 7 }, executableStates: new[] { 0 }) : id == ActiveId ? Active() : null;
        HeroSkillSlot slot = Build(1, Spec(0, 2), AllLearned, new[] { new SkillPassivePowerRate.Link(PassiveA, ActiveId, 0) }, Wrong);
        Assert.Equal((200, 60), (slot.ShotRatePercent, slot.ShotFixed));
    }

    [Fact]
    public void TheFoldedNumbersAreRoundedAwayFromZero()
    {
        // 倍率 1.5:15 × 1.5 = 22.5 → 23,25 × 1.5 = 37.5 → 38(银行家舍入会得 22 与 38)
        SkillDef Def15(int id) => id == PassiveA ? Passive(PassiveA, 50, 7, 0) : null;
        SkillDef active = Def(ActiveId, "[active]", levelInfo: new[] { 3, 15, 7, 25 });
        var slot = new HeroSkillSlot(SkillKeys.A, ActiveId, 1, active);
        HeroSkills.BuildShotSlot(slot, null, null, active, Spec(0, 2), AllLearned, Def15, new[] { new SkillPassivePowerRate.Link(PassiveA, ActiveId, 0) });
        Assert.Equal((23, 38), (slot.ShotRatePercent, slot.ShotFixed));
    }

    [Fact]
    public void ASpecWithNoDamageColumnFoldsNothingWhateverTheLinksAre()
    {
        GunnerSpecialShotSpec boost = Spec(GunnerSpecialShotSpec.NoColumn, GunnerSpecialShotSpec.NoColumn, swingAddColumn: 0);
        HeroSkillSlot slot = Build(2, boost, AllLearned, BothLinks);
        Assert.Same(boost, slot.Shot);
        Assert.Equal((0, 0), (slot.ShotRatePercent, slot.ShotFixed));
    }

    [Fact]
    public void ASpecWithOnlyOneDamageColumnFoldsTheOtherNumberToZero()
    {
        HeroSkillSlot rateOnly = Build(1, Spec(0, GunnerSpecialShotSpec.NoColumn), AllLearned, BothLinks);
        Assert.Equal((340, 0), (rateOnly.ShotRatePercent, rateOnly.ShotFixed));
        HeroSkillSlot fixedOnly = Build(1, Spec(GunnerSpecialShotSpec.NoColumn, 2), AllLearned, BothLinks);
        Assert.Equal((0, 102), (fixedOnly.ShotRatePercent, fixedOnly.ShotFixed));
    }

    [Fact]
    public void TheSpecIsAlwaysHungOnTheSlot()
    {
        GunnerSpecialShotSpec spec = Spec(0, 2);
        Assert.Same(spec, Build(1, spec, AllLearned, BothLinks).Shot);
    }

    [Fact]
    public void ASpecWithNoDamageColumnNeverLooksAtTheSkillDataWhenBuildingTheSlot()
    {
        // 没有伤害列(挥击变速类)时建槽只把规格挂上槽:不去读技能数据、不累计被动倍率——技能数据是空的(null)也不抛、两个数仍是 0
        GunnerSpecialShotSpec boost = Spec(GunnerSpecialShotSpec.NoColumn, GunnerSpecialShotSpec.NoColumn, swingAddColumn: 0);
        var slot = new HeroSkillSlot(SkillKeys.A, ActiveId, 1, null);
        HeroSkills.BuildShotSlot(slot, null, null, null, boost, AllLearned, Resolve, BothLinks);
        Assert.Same(boost, slot.Shot);
        Assert.Equal((0, 0), (slot.ShotRatePercent, slot.ShotFixed));
    }
}
