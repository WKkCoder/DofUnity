using Dnf.Game;

namespace Dnf.Game.Tests;

/// <summary>
/// 伤害输入"零输入逐位不变"的差分扫描(神枪手线 M4):用一台固定种子的小随机数发生器,在攻击信息、攻击者面板、防御者面板、公式常量与随机种子的各个维度上
/// 抽几万个组合,逐个调 <see cref="HitDamage.Roll"/>,把(伤害、是否暴击)按 FNV-1a 折成一个 64 位指纹。
/// 这个文件只用 M4 之前就有的接口(不碰 <see cref="AttackerPanel.PhysicalPercent"/> 一类新输入),所以同一份源码可以在 M4 之前的基线检出上编译运行:
/// 基线算出的指纹钉在 <see cref="HitDamageAdditionalInputsTests"/> 里,新代码在新输入全为缺省(零)时必须算出同一个指纹。
/// 全部取值都是虚构的合成数据,与原版数值无关。
/// </summary>
internal static class HitDamageSweep
{
    /// <summary>抽多少个组合。</summary>
    public const int Samples = 60000;

    private const ulong FnvOffset = 14695981039346656037UL;
    private const ulong FnvPrime = 1099511628211UL;

    /// <summary>固定种子的 xorshift64*(自己实现,不依赖运行时的随机数实现,保证任何机器上抽到同一批组合)。</summary>
    private sealed class Rng
    {
        private ulong _state;

        public Rng(ulong seed)
        {
            _state = seed;
        }

        public int Next(int count)
        {
            _state ^= _state >> 12;
            _state ^= _state << 25;
            _state ^= _state >> 27;
            ulong mixed = _state * 2685821657736338717UL;
            return (int)((mixed >> 33) % (ulong)count);
        }

        public T Pick<T>(T[] values)
        {
            return values[Next(values.Length)];
        }
    }

    private static ulong Mix(ulong hash, long value)
    {
        ulong v = (ulong)value;
        for (int i = 0; i < 8; i++)
        {
            hash ^= (v >> (8 * i)) & 0xFF;
            hash *= FnvPrime;
        }
        return hash;
    }

    private static DamageConstants Constants(int variant)
    {
        if (variant == 0)
        {
            return new DamageConstants
            {
                PhysicalDamageRate = 100f,
                MagicalDamageRate = 100f,
                PhysicalReduceRate = 20f,
                MagicalReduceRate = 20f,
                CommonElementBase = 100f,
            };
        }
        return new DamageConstants
        {
            PhysicalDamageRate = 120f,
            MagicalDamageRate = 80f,
            PhysicalReduceRate = 15f,
            MagicalReduceRate = 25f,
            PhysicalRandomBase = 3f,
            PhysicalRandomRate = 0.5f,
            MagicalRandomBase = 2f,
            MagicalRandomRate = 0.25f,
            CommonElementBase = 90f,
        };
    }

    /// <summary>扫描并返回指纹;<paramref name="observer"/> 给了就把每一击的(伤害、是否暴击)交给它(看扫描有没有覆盖到各种结果用)。</summary>
    public static ulong Run(Action<int, bool> observer = null)
    {
        var rng = new Rng(0x9E3779B97F4A7C15UL);
        DamageConstants[] constants = { Constants(0), Constants(1) };
        AttackKind[] kinds = { AttackKind.Physic, AttackKind.Magic, AttackKind.IgnoreDefense };
        float[] damagePercents = { -15f, 0f, 100f };
        float[] baseDamages = { 0f, 12.5f, 240f };
        int[] absolutes = { 0, 7, 120 };
        float[] criticals = { -1000f, 3f, 10000f };
        int[] elementMasks = { 0, 1, 5 };
        float[] rates = { 100f, 60f, 140f };
        int[] levels = { 1, 10, 127 };
        int[] physicalAttacks = { 0, 50, 400, -300 };
        int[] magicalAttacks = { 0, 100, 350 };
        int[][] bonusBases = { new[] { 0, 0 }, new[] { 30, 20 }, new[] { 300, 260 } };
        float[] criticalStats = { 0f, 2.5f };
        int[] elementAttacks = { 0, 5 };
        int[] defenderLevels = { 5, 60 };
        int[][] defenses = { new[] { 0, 0 }, new[] { 40, 25 }, new[] { 150, 100 } };
        int[][] categories = { Array.Empty<int>(), new[] { 0x14 }, new[] { 0x15 }, new[] { 0x16 }, new[] { 0x14, 0x15 } };
        int[] resists = { 0, 20 };
        uint[] seeds = { 1u, 7u, 123456789u, 0xFFFFFFFFu };

        ulong hash = FnvOffset;
        for (int i = 0; i < Samples; i++)
        {
            var input = new HitInput(rng.Pick(baseDamages), rng.Next(2) == 0, rng.Pick(kinds), rng.Pick(damagePercents), rng.Pick(absolutes),
                rng.Pick(criticals), rng.Next(5) == 0, rng.Pick(elementMasks), rng.Pick(rates), rng.Pick(rates), rng.Pick(rates));
            int[] bonus = rng.Pick(bonusBases);
            var attacker = new AttackerPanel
            {
                Level = rng.Pick(levels),
                SecondLevel = rng.Pick(levels),
                PhysicalAttack = rng.Pick(physicalAttacks),
                MagicalAttack = rng.Pick(magicalAttacks),
                PhysicalBonusBase = bonus[0],
                MagicalBonusBase = bonus[1],
                PhysicalCritical = rng.Pick(criticalStats),
                MagicalCritical = rng.Pick(criticalStats),
            };
            int elementAttack = rng.Pick(elementAttacks);
            for (int e = 0; e < 4; e++)
            {
                attacker.SetElementAttack(e, elementAttack);
            }
            int[] defense = rng.Pick(defenses);
            var defender = new DefenderPanel
            {
                Level = rng.Pick(defenderLevels),
                PhysicalDefense = defense[0],
                MagicalDefense = defense[1],
                CategoryIds = rng.Pick(categories),
            };
            int resist = rng.Pick(resists);
            for (int e = 0; e < 4; e++)
            {
                defender.SetElementResist(e, resist);
            }
            bool bonusHit = rng.Next(3) == 0;
            int damage = HitDamage.Roll(input, attacker, defender, bonusHit, constants[rng.Next(2)], rng.Pick(seeds), out bool critical);
            hash = Mix(hash, damage);
            hash = Mix(hash, critical ? 1 : 0);
            observer?.Invoke(damage, critical);
        }
        return hash;
    }
}
