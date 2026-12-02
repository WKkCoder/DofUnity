using System.Reflection;
using System.Text;
using Dnf.Data;
using Dnf.Data.Tests;
using Dnf.Game;
using Dnf.Render;
using Dnf.Script;
using Kit = Dnf.Play.Tests.OnlineSettlementGapBKit;

namespace Dnf.Play.Tests;

/// <summary>
/// S-8:联网结算的"是否可叠加"查询器(<see cref="OnlineSettlementHeroHelpers.CreateItemStackableResolver"/>)。
/// 自己拼一份迷你资源包(临时目录里的合成 Script.pvf,用完删除):装备列表与可叠加物品列表各列几件合成物品,
/// 另有"列了但脚本文件不存在""脚本不是标记流"的条目,以及 0 与负数号条目(列了、脚本也写了——守卫放宽就会拿到答案)。
/// 查询器的答案:装备 → false、可叠加物品 → true、查不到(不在列表、脚本缺失、脚本读不出、物品号 ≤ 0)→ null。
/// 另用反射读出查询器闭包里的缓存字典与目录对象,钉住"非正数不查缓存、不建目录;目录惰性只建一次;查过的号(含查不到的)进缓存;缓存先于目录被查"。
/// 数据全是合成的(物品号 9870 段)。
/// </summary>
public sealed class OnlineSettlementS8StackableResolverTests
{
    private const int Belt = 9871;            // 装备
    private const int Ring = 9872;            // 装备
    private const int LostEquipment = 9875;   // 装备列表里有,脚本文件不存在
    private const int PlainEquipment = 9876;  // 装备列表里有,脚本不是标记流
    private const int Gem = 9881;             // 可叠加物品
    private const int Stone = 9882;           // 可叠加物品
    private const int LostStackable = 9883;   // 可叠加物品列表里有,脚本文件不存在
    private const int PlainStackable = 9884;  // 可叠加物品列表里有,脚本不是标记流
    private const int Unlisted = 9999;        // 两张列表里都没有
    private const int Big = 1234567890;       // 合成的 10 位大整数

    /// <summary>
    /// 临时目录里的迷你资源包:Script.pvf(合成字符串表 + 令牌脚本)与空的 ImagePacks2。
    /// 装备列表五项:0、Belt、Ring、LostEquipment(无脚本)、PlainEquipment(脚本是纯文本);
    /// 可叠加物品列表七项:-1、-4(同一脚本)、1(最小的正数)、Gem、Stone、LostStackable(无脚本)、PlainStackable(脚本是纯文本)。
    /// 能读出来的脚本都只有一个最小的 <c>[grade]</c> 标签。
    /// </summary>
    private sealed class ItemAssets : IDisposable
    {
        private const byte TagType = (byte)TokenType.Tag;
        private const byte IntType = (byte)TokenType.Int;
        private const byte StrType = (byte)TokenType.String;

        private readonly List<string> _pool = new List<string>();
        private readonly List<(string Name, byte[] Data)> _scripts = new List<(string, byte[])>();

        public ItemAssets()
        {
            Root = Path.Combine(Path.GetTempPath(), "dnf-s8-stackable-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(Root, "ImagePacks2"));

            AddTokens(ItemCatalog.EquipmentListPath, new List<(byte, int)>
            {
                (IntType, 0), (StrType, Intern("s8/zero.equ")),
                (IntType, Belt), (StrType, Intern("s8/belt.equ")),
                (IntType, Ring), (StrType, Intern("s8/ring.equ")),
                (IntType, LostEquipment), (StrType, Intern("s8/lost.equ")),
                (IntType, PlainEquipment), (StrType, Intern("s8/plain.equ")),
            });
            AddMinimal("equipment/s8/zero.equ");
            AddMinimal("equipment/s8/belt.equ");
            AddMinimal("equipment/s8/ring.equ");
            _scripts.Add(("equipment/s8/plain.equ", Encoding.ASCII.GetBytes("plain text, not a token stream")));

            AddTokens(ItemCatalog.StackableListPath, new List<(byte, int)>
            {
                (IntType, -1), (StrType, Intern("s8/minus.stk")),
                (IntType, -4), (StrType, Intern("s8/minus.stk")),
                (IntType, 1), (StrType, Intern("s8/one.stk")),
                (IntType, Gem), (StrType, Intern("s8/gem.stk")),
                (IntType, Stone), (StrType, Intern("s8/stone.stk")),
                (IntType, LostStackable), (StrType, Intern("s8/lost.stk")),
                (IntType, PlainStackable), (StrType, Intern("s8/plain.stk")),
            });
            AddMinimal("stackable/s8/minus.stk");
            AddMinimal("stackable/s8/one.stk");
            AddMinimal("stackable/s8/gem.stk");
            AddMinimal("stackable/s8/stone.stk");
            _scripts.Add(("stackable/s8/plain.stk", Encoding.ASCII.GetBytes("plain text, not a token stream")));

            var files = new List<TestData.PvfFileSpec>();
            var strings = new List<byte[]>();
            foreach (string s in _pool)
            {
                strings.Add(Encoding.ASCII.GetBytes(s));
            }
            files.Add(new TestData.PvfFileSpec("stringtable.bin", TestData.BuildStringTable(strings), 0));
            foreach ((string name, byte[] data) in _scripts)
            {
                files.Add(new TestData.PvfFileSpec(name, data, 0));
            }
            (byte[] pvf, int _) = TestData.BuildPvf(files, validChecksums: true);
            File.WriteAllBytes(Path.Combine(Root, "Script.pvf"), pvf);
            Assets = DnfAssets.Open(Root);
        }

        public string Root { get; }

        public DnfAssets Assets { get; }

        private int Intern(string text)
        {
            int at = _pool.IndexOf(text);
            if (at < 0)
            {
                _pool.Add(text);
                at = _pool.Count - 1;
            }
            return at;
        }

        private void AddTokens(string path, List<(byte Type, int Value)> tokens)
        {
            _scripts.Add((path, TestData.BuildTokenScript(tokens)));
        }

        /// <summary>最小的物品脚本:只有 <c>[grade] 5</c>。</summary>
        private void AddMinimal(string path)
        {
            AddTokens(path, new List<(byte, int)> { (TagType, Intern("[grade]")), (IntType, 5) });
        }

        public void Dispose()
        {
            Assets.Dispose();
            try
            {
                Directory.Delete(Root, true);
            }
            catch (IOException)
            {
                // 临时目录清理失败不影响测试结论
            }
        }
    }

    private static Func<int, bool?> Create(ItemAssets fx)
    {
        Func<int, bool?> resolve = OnlineSettlementHeroHelpers.CreateItemStackableResolver(fx.Assets);
        Assert.NotNull(resolve);
        return resolve;
    }

    // 保护的行为:没有资源(assets == null)就没有查询器(返回 null,调用方据此退回"没有查询器"的旧行为),不抛异常。
    [Fact]
    public void Without_assets_there_is_no_resolver()
    {
        Assert.Null(OnlineSettlementHeroHelpers.CreateItemStackableResolver(null));
    }

    // 保护的行为:正数物品号按"列表 → 脚本"取答案——装备 false、可叠加物品 true;
    // 不在任何列表里(含最大的 int)、列了但脚本文件缺失、脚本不是标记流的号返回 null、不抛异常;
    // 同一个号第二次查询(走缓存)与第一次结果相同,对查不到的号也一样。
    // 先用目录直接问一遍确认前提("这几件确实读得出、种类与列表一致;缺失与纯文本的读不出")。
    [Fact]
    public void Equipment_answers_false_stackables_answer_true_and_everything_else_answers_unknown()
    {
        using var fx = new ItemAssets();

        var catalog = new ItemCatalog(new GameData(new PvfScriptSource(fx.Assets.Pvf)));
        Assert.True(catalog.Get(Belt)?.IsEquipment);
        Assert.True(catalog.Get(Ring)?.IsEquipment);
        Assert.True(catalog.Get(Gem)?.IsStackable);
        Assert.True(catalog.Get(Stone)?.IsStackable);
        Assert.True(catalog.Get(1)?.IsStackable);
        Assert.Null(catalog.Get(LostEquipment));
        Assert.Null(catalog.Get(PlainEquipment));
        Assert.Null(catalog.Get(LostStackable));
        Assert.Null(catalog.Get(PlainStackable));
        Assert.Null(catalog.Get(Unlisted));

        Func<int, bool?> resolve = Create(fx);
        for (int pass = 0; pass < 2; pass++)
        {
            Assert.False(resolve(Belt));
            Assert.False(resolve(Ring));
            Assert.True(resolve(Gem));
            Assert.True(resolve(Stone));
            Assert.True(resolve(1));                 // 最小的正数照样去查(守卫的边界在 0 与 1 之间)
            Assert.Null(resolve(LostEquipment));
            Assert.Null(resolve(PlainEquipment));
            Assert.Null(resolve(LostStackable));
            Assert.Null(resolve(PlainStackable));
            Assert.Null(resolve(Unlisted));
            Assert.Null(resolve(int.MaxValue));
        }
    }

    // 保护的行为:物品号 ≤ 0 的查询一律是 null("未知"),哪怕目录里恰好列了 0 号与负号条目、脚本也读得出来——
    // 0 不是合法的物品号,不能去查目录;查过正数物品(缓存与目录都已建好)之后再问也一样。
    // 期望值:直接问目录,0 是装备、-1 与 -4 是可叠加物品(前提);查询器对这些号仍给 null(不是 false/true)。
    [Fact]
    public void Non_positive_ids_answer_unknown_even_when_the_catalog_lists_and_scripts_them()
    {
        using var fx = new ItemAssets();

        var catalog = new ItemCatalog(new GameData(new PvfScriptSource(fx.Assets.Pvf)));
        Assert.True(catalog.Get(0)?.IsEquipment);
        Assert.True(catalog.Get(-1)?.IsStackable);
        Assert.True(catalog.Get(-4)?.IsStackable);

        Func<int, bool?> resolve = Create(fx);
        Assert.Null(resolve(0));
        Assert.Null(resolve(-1));
        Assert.Null(resolve(-4));
        Assert.Null(resolve(int.MinValue));

        // 先查一个正数(目录建好、缓存有了内容)之后,0 与负数仍然是 null;最小的正数 1(列了、可叠加)有答案(守卫另一侧的边界)
        Assert.True(resolve(Gem));
        Assert.True(resolve(1));
        Assert.Null(resolve(0));
        Assert.Null(resolve(-1));
        Assert.Null(resolve(-4));
    }

    /// <summary>查询器闭包里捕获的缓存字典与目录字段(按类型找,不依赖编译器生成的名字)。</summary>
    private static (object Closure, Dictionary<int, bool?> Cache, FieldInfo CatalogField) Inspect(Func<int, bool?> resolve)
    {
        object closure = resolve.Target;
        Assert.NotNull(closure);
        FieldInfo[] fields = closure.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        FieldInfo cacheField = fields.Single(f => f.FieldType == typeof(Dictionary<int, bool?>));
        FieldInfo catalogField = fields.Single(f => f.FieldType == typeof(ItemCatalog));
        return (closure, (Dictionary<int, bool?>)cacheField.GetValue(closure), catalogField);
    }

    // 保护的行为:缓存与目录的使用次序——
    //   (1) 物品号 ≤ 0 在查缓存、建目录之前就返回:查完 0、-1、-4 后缓存仍是空的、目录对象还没建(惰性);
    //   (2) 第一次查正数号才建目录(只建一次),查过的号都进缓存,查不到的号也进缓存(值为 null);
    //   (3) 再查同一个号直接取缓存:往缓存里塞一条目录里并不存在的号,再查原样取回;缓存里的"未知"(null)也算命中,不会回头去问目录;
    //   (4) 非正数的守卫排在缓存之前:缓存里塞了 0 号的答案,查 0 仍是 null。
    // 期望值手算:查 Gem(true)与 Unlisted(null)后缓存恰两项:{Gem: true, Unlisted: null}。
    [Fact]
    public void The_resolver_caches_queried_ids_in_order_but_never_caches_or_builds_the_catalog_for_non_positive_ids()
    {
        using var fx = new ItemAssets();
        Func<int, bool?> resolve = Create(fx);
        (object closure, Dictionary<int, bool?> cache, FieldInfo catalogField) = Inspect(resolve);

        // 刚造出来:缓存为空,目录还没建
        Assert.Empty(cache);
        Assert.Null(catalogField.GetValue(closure));

        // (1) 非正数:不进缓存、不建目录
        Assert.Null(resolve(0));
        Assert.Null(resolve(-1));
        Assert.Null(resolve(-4));
        Assert.Empty(cache);
        Assert.Null(catalogField.GetValue(closure));

        // (2) 正数:建一次目录;有答案的与查不到的都进缓存
        Assert.True(resolve(Gem));
        object catalog = catalogField.GetValue(closure);
        Assert.NotNull(catalog);
        Assert.Null(resolve(Unlisted));
        Assert.Equal(2, cache.Count);
        Assert.True(cache[Gem]);
        Assert.Contains(Unlisted, cache.Keys);
        Assert.Null(cache[Unlisted]);
        Assert.Same(catalog, catalogField.GetValue(closure));

        // 装备的答案 false 也进缓存(false 不会被当成"没缓存")
        Assert.False(resolve(Belt));
        Assert.Equal(3, cache.Count);
        Assert.False(cache[Belt]);
        Assert.Same(catalog, catalogField.GetValue(closure));

        // (3) 再查直接取缓存:目录里不存在的号 7777,缓存里放了 true,查询器原样给出;缓存里放 null 的也原样给 null
        cache[7777] = true;
        Assert.True(resolve(7777));
        Assert.True(resolve(Gem));
        Assert.Null(resolve(Unlisted));
        cache[Stone] = null;          // 目录里 Stone 是可叠加物品,但缓存里记的是"未知",以缓存为准
        Assert.Null(resolve(Stone));
        cache[Ring] = true;           // 目录里 Ring 是装备(false),缓存里是 true,以缓存为准
        Assert.True(resolve(Ring));
        Assert.Same(catalog, catalogField.GetValue(closure));

        // (4) 缓存里放了 0 号与负号的答案也不理:非正数的守卫在查缓存之前
        cache[0] = true;
        cache[-4] = false;
        Assert.Null(resolve(0));
        Assert.Null(resolve(-4));
    }

    // 保护的行为:真查询器接在 Build 上,任务清图物品与奖励槽位物品的数量各按答案取——
    // 期望值手算:任务 [Gem(5)→5, Belt(Big)→1];奖励槽 [Belt(Big)→1, Stone(7)→7, Unlisted(Big)→1(物品表里没有,按未知取 1)]。
    [Fact]
    public void The_real_resolver_drives_the_drop_counts_of_a_settlement()
    {
        using var fx = new ItemAssets();
        Func<int, bool?> resolve = Create(fx);

        OnlineSettlementSummary summary = OnlineSettlementSummaryBuilder.Build(
            Kit.Data(Kit.Reward(
                questItems: new[] { Kit.Quest(Gem, 5), Kit.Quest(Belt, Big) },
                rewards: new[] { Kit.Slot(2, 0, Belt, Big), Kit.Slot(2, 0, Stone, 7), Kit.Slot(2, 0, Unlisted, Big) })),
            local: null,
            resolveItemName: null,
            isStackable: resolve);

        Assert.Equal(new[] { Gem, Belt, Belt, Stone, Unlisted }, summary.Drops.Select(d => d.ItemId).ToArray());
        Assert.Equal(new[] { 5, 1, 1, 7, 1 }, summary.Drops.Select(d => d.Count).ToArray());
    }
}
