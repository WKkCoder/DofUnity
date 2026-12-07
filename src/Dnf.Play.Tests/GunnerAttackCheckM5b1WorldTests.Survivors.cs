using Dnf.Game;
using Dnf.Render;
using static Dnf.Play.Tests.GunnerRecipeVariants;

namespace Dnf.Play.Tests;

/// <summary>
/// 检查类变异里活下来的三处接线(接力二补;与 <see cref="GunnerAttackCheckM5b1WorldTests"/> 同一个类的另一半,共用它的合成世界与断言小工具):
/// 主文件的故障世界里每一击(每一种按法)的行为恰好相同,"判据吃的是第几个采样记录"这一类接线错了也分不出来。
/// 这里造"各次采样彼此不同"的世界,并且点名失败原因里的采样名与失败条数:
/// (1)S31 只在顺按时才冲——五个不前冲的采样里只有顺按那一个红,不能是第一个采样的记录喂了五遍;
/// (2)S30 的前冲在第二击放完之后失灵——换击重判里只有第 3 击红,不能是第一击的记录被判了两遍;
/// (3)S31 哪里都打不到——借表采样量的是 S31 自己够得着的距离(量不出就是"探测没跑成"),不是被借的 S30 的距离(那样会变成"S31 打出 0 伤害")。
/// </summary>
public sealed partial class GunnerAttackCheckM5b1WorldTests
{
    [Fact]
    public void AnS31ThatLungesOnlyWhenForwardIsHeldIsRedForTheForwardSampleAloneAndNotForTheFourOthers()
    {
        Outcome o = Run(World(Gunner, Slot31Is(Shape(AttackSkillData.S31Id, lungeStartFrame: GunnerAttackRules.S30LungeStartFrame,
            tableSkillId: AttackSkillData.S30Id, originSkillId: AttackSkillData.S31Id, holdMs: GunnerAttackRules.S31MinHoldMs))));
        AssertReds(o, S31Still);
        AssertReasons(o, "该原地不动却位移了", "该原地不动却发出了前冲");
        // 只有顺按那一击上弦、会冲(别的四种按法不上弦,原地):失败恰是顺按的两条(位移了、发出了前冲);采样记录是各按法自己的
        Assert.Equal(2, o.Tally.Failures);
        Assert.All(o.Failures, f => Assert.Contains("S31 前冲 顺按", f));
    }

    [Fact]
    public void AnS30WhoseLungeStopsWorkingAfterItsSecondSwingIsRedForTheThirdSwingOfTheRedecisionAlone()
    {
        Outcome o = Run(World(Gunner, (rig, request) =>
        {
            if (rig.Slot30 == null)
            {
                return;
            }
            int swings = 0;
            Func<TownHero, bool> previous = rig.Hero.SkillFollowUp;
            rig.Hero.SkillFollowUp = hero =>
            {
                // 每放完一次 S30 数一次;数到第 2 次,配方换成没有前冲的同形配方——之后的(第 3 次)施放不再前冲
                if (hero.SkillId == rig.Slot30.SkillId && ++swings == 2)
                {
                    rig.Slot30.Recipe = Shape(AttackSkillData.S30Id);
                }
                return previous != null && previous(hero);
            };
        }));
        AssertReds(o, LungeSwings);
        AssertReasons(o, "前冲发晚了", "前冲的总位移比配方常量积分出来的小", "一次前冲也没有发出");
        Assert.Equal(3, o.Tally.Failures);                      // 第 3 击三项;第 1 击(还在冲)与第 2 击(没按,本来就不动)都不红
        Assert.All(o.Failures, f => Assert.Contains("换击重判第 3 击", f));
    }

    [Fact]
    public void AnS31ThatCannotHitAnywhereIsAProbeFailureOfTheBorrowItemNotAZeroDamageOne()
    {
        // S31 的段换成没有攻击框的动作(S58 的动画):它在哪个距离都打不到。借表采样先量 S31 自己够得着的距离,量不出就是"探测没跑成:……打不到";
        // 若错用被借的 S30 的距离,量得出、采到的是"S31 打出 0 伤害"——那是另一句话
        Outcome o = Run(World(Gunner, Slot31Is(Shape(AttackSkillData.S31Id, tableSkillId: AttackSkillData.S30Id, originSkillId: AttackSkillData.S31Id,
            holdMs: GunnerAttackRules.S31MinHoldMs, motionIndex: GunnerAttackRules.S58MotionIndex))));
        Assert.Contains(BorrowValues, o.Reds);
        Assert.Contains(o.Failures, f => f.Contains("S31 借表", StringComparison.Ordinal) && f.Contains("的探测没跑成:", StringComparison.Ordinal)
            && f.Contains("在前方的每个候选距离上都打不到", StringComparison.Ordinal));
        Assert.DoesNotContain(o.Failures, f => f.Contains("借表的一方没打出伤害", StringComparison.Ordinal));
    }
}
