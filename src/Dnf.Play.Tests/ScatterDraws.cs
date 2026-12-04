namespace Dnf.Play.Tests;

/// <summary>
/// 散布测试用的"按次序给定"的随机源(M3b-1):按给定的值一个一个返回,记下每一次问的上界(顺序与个数);值用完了再问就报错(证明"没多抽")。
/// <see cref="Cycle"/> 造的是循环给值的(不限次数,用于"一整条开枪链里每一发都抽"的场面)。
/// </summary>
internal sealed class ScatterDraws
{
    private readonly int[] _values;
    private readonly bool _cycle;
    private int _next;

    public ScatterDraws(params int[] values)
        : this(values, false)
    {
    }

    private ScatterDraws(int[] values, bool cycle)
    {
        _values = values;
        _cycle = cycle;
    }

    /// <summary>循环给 <paramref name="values"/>(给一对「方位角, 偏角」就是每一发都抽同样的一对)。</summary>
    public static ScatterDraws Cycle(params int[] values)
    {
        return new ScatterDraws(values, true);
    }

    /// <summary>每一次问的上界,按问的顺序。</summary>
    public List<int> Bounds { get; } = new List<int>();

    /// <summary>被问了几次。</summary>
    public int Calls => Bounds.Count;

    public int Next(int bound)
    {
        Bounds.Add(bound);
        if (_values.Length == 0 || (!_cycle && _next >= _values.Length))
        {
            throw new InvalidOperationException("多抽了一次随机数(上界 " + bound + ")");
        }
        int value = _values[_next % _values.Length];
        _next++;
        return value;
    }
}
