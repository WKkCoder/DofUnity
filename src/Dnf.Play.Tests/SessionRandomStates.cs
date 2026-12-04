using System.Reflection;
using Dnf.Game;

namespace Dnf.Play.Tests;

/// <summary>
/// 战斗会话里各路随机数的"当前状态"快照(测试用,靠反射读私有字段):客户端线性同余的种子(名字以 <c>Seed</c> 结尾的 uint 字段:怪物语音、.act 声音、.act 粒子、枪手散布)
/// 与掉落用的 <see cref="DropRandom"/>(它私有的 <c>_state</c>)。比较前后两份快照,变了的键就是被动过的那一路随机序列——
/// 用来证明一个动作(开枪)"只动了自己那一路,没有扰动别的序列"(<c>RoomCombatSession.ScatterRandom</c> 的承诺)。
/// 读不到约定的字段(改了名、改了类型)时让调用它的测试直接失败,不会静默放过。
/// </summary>
internal static class SessionRandomStates
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;

    public static SortedDictionary<string, uint> Snapshot(RoomCombatSession session)
    {
        FieldInfo dropState = typeof(DropRandom).GetField("_state", Fields);
        Assert.True(dropState != null && dropState.FieldType == typeof(uint), "DropRandom 不再有私有 uint 字段 _state:请同步 SessionRandomStates");
        var states = new SortedDictionary<string, uint>(StringComparer.Ordinal);
        foreach (FieldInfo field in typeof(RoomCombatSession).GetFields(Fields))
        {
            if (field.FieldType == typeof(uint) && field.Name.EndsWith("Seed", StringComparison.Ordinal))
            {
                states[field.Name] = (uint)field.GetValue(session);
            }
            else if (field.FieldType == typeof(DropRandom))
            {
                states[field.Name] = (uint)dropState.GetValue(field.GetValue(session));
            }
        }
        return states;
    }
}
