using Dnf.Data;
using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play.Tests;

/// <summary>
/// 神枪手线 G-1b:副本里的"动作覆盖"规则(<see cref="DungeonLookRule"/>)与它读的动作集合(<see cref="DungeonMotionSet"/>、<see cref="DungeonMotion"/>)。
/// 数据全是 <see cref="GunnerShapedFixture"/> 里追加的合成数据,期望值是手算的字面数:
/// 夹具角色脚本里各动作用到的最大帧号是 休息 1、战斗站立 1、行走 1、冲刺 1、普攻两段各 1、冲刺攻击 1、跳跃 1、空中攻击 0、受击一 0 与二 1(受击种类取大者 1)、倒地 1,没有增益动作;
/// 所以一张只有一帧的图对每个种类都缺,除了空中攻击(最大帧号 0,一帧够用):缺的种类位是 0 到 6、8、9 = 0x37F;图缺失时每个种类都缺 = 0 到 9 位 = 0x3FF;够帧(两帧)则 0。
/// </summary>
public sealed class DungeonLookRuleTests
{
    /// <summary>夹具角色脚本里出现的动作种类位(休息到倒地,共 10 种,没有增益)。</summary>
    private const int AllKinds = 0x3FF;

    /// <summary>只有一帧的图在夹具角色脚本上缺的种类:除空中攻击(位 7)外的 9 种。</summary>
    private const int OneFrameMissing = 0x37F;

    private static (DungeonLookRule Rule, AvatarClass Cls) RuleFor(GunnerShapedFixture fx)
    {
        AvatarClass cls = AvatarClass.FromChr(fx.Assets, fx.ChrPath, fx.JobTag);
        return (new DungeonLookRule(fx.Assets, cls, DungeonMotionSet.Read(fx.Assets, fx.ChrPath)), cls);
    }

    private static AvatarItem ReadItem(GunnerShapedFixture fx, AvatarClass cls, GunnerShapedFixture.LookItem item)
    {
        AvatarItem read = AvatarItem.Read(fx.Assets, cls, item.EquPath);
        Assert.NotNull(read);
        return read;
    }

    /// <summary>每个种类一个动画,第 k 号种类用到的帧号是 0 到 k(最大帧号 k):帧数为 n 的图,缺的恰是种类 n 到 10。</summary>
    private static DungeonMotionSet Gradient()
    {
        var list = new List<DungeonMotion>();
        for (int k = 0; k < DungeonMotionSet.KindCount; k++)
        {
            list.Add(new DungeonMotion((DungeonMotionKind)k, "synthetic/gradient" + k, Enumerable.Range(0, k + 1)));
        }
        return new DungeonMotionSet(list);
    }

    // ------------------------------------------------------------------ 动作集合:从角色脚本读

    [Fact]
    public void The_motion_set_of_the_fixture_character_lists_every_dungeon_motion_in_tag_order_with_hand_counted_frames()
    {
        using var fx = new GunnerShapedFixture();

        DungeonMotionSet set = DungeonMotionSet.Read(fx.Assets, fx.ChrPath);

        // 角色脚本里的标签顺序:rest、waiting、move、dash、attack(两段)、dashattack、jump、jumpattack、damage 1、damage 2、down;[buff motion] 没写,[sit motion] 不算
        string d = fx.ChrDir + "animation/";
        var expected = new (DungeonMotionKind Kind, string Path, string Frames)[]
        {
            (DungeonMotionKind.Rest, d + "rest.ani", "0,1"),
            (DungeonMotionKind.Waiting, d + "wait.ani", "0,1"),
            (DungeonMotionKind.Move, d + "move.ani", "0,1"),
            (DungeonMotionKind.Dash, d + "dash.ani", "0,1"),
            (DungeonMotionKind.Attack, d + "attack1.ani", "0,1"),
            (DungeonMotionKind.Attack, d + "attack2.ani", "0,1"),
            (DungeonMotionKind.DashAttack, d + "dashattack.ani", "0,1"),
            (DungeonMotionKind.Jump, d + "jump.ani", "0,1"),
            (DungeonMotionKind.JumpAttack, d + "jumpattack.ani", "0"),
            (DungeonMotionKind.Damage, d + "damage1.ani", "0"),
            (DungeonMotionKind.Damage, d + "damage2.ani", "1"),
            (DungeonMotionKind.Down, d + "down.ani", "0,1"),
        };
        Assert.Equal(expected, set.Motions.Select(m => (m.Kind, m.Path, string.Join(",", m.Frames))).ToArray());
        Assert.Equal(new[] { 1, 1, 1, 1, 1, 1, 1, 1, 0, 0, 1, 1 }, set.Motions.Select(m => m.MaxFrame).ToArray());
    }

    [Fact]
    public void The_motion_set_takes_the_first_line_and_the_first_non_empty_animation_and_drops_what_cannot_be_read_or_has_no_frames()
    {
        using var fx = new GunnerShapedFixture();

        DungeonMotionSet set = DungeonMotionSet.Read(fx.Assets, fx.SetChrPath);

        // 小角色脚本的写法(见夹具;a 的帧号 3、2、3 → {2,3},c 的帧号 7、0 → {0,7};每个标签都写了第二个动画,多取了就会多出动作):
        //   rest:a、c 两个,只取第一个(a);waiting:空串跳过、取第一个非空的(c),后面的 a 不取;
        //   move:第一个非空动画读不出 → 这个标签没有动作(第二个 a 不接力);dash:第一个动画没有帧 → 当不存在(第二个 a 也不接力);
        //   attack:三个里读不出的跳过、其余全取(a、c);dashattack:a;jump:有两行,只读第一行的第一个(a);jumpattack:c;
        //   damage 1:a、damage 2:c(两个都算种类 damage);down:前面有个逗号分隔符(Text 非空但不是字符串值,跳过)、再取第一个动画 a;buff:c;sit 与 etc 不算
        string d = fx.ChrDir + "animation/";
        var expected = new (DungeonMotionKind Kind, string Path, string Frames)[]
        {
            (DungeonMotionKind.Rest, d + "g1b_a.ani", "2,3"),
            (DungeonMotionKind.Waiting, d + "g1b_c.ani", "0,7"),
            (DungeonMotionKind.Attack, d + "g1b_a.ani", "2,3"),
            (DungeonMotionKind.Attack, d + "g1b_c.ani", "0,7"),
            (DungeonMotionKind.DashAttack, d + "g1b_a.ani", "2,3"),
            (DungeonMotionKind.Jump, d + "g1b_a.ani", "2,3"),
            (DungeonMotionKind.JumpAttack, d + "g1b_c.ani", "0,7"),
            (DungeonMotionKind.Damage, d + "g1b_a.ani", "2,3"),
            (DungeonMotionKind.Damage, d + "g1b_c.ani", "0,7"),
            (DungeonMotionKind.Down, d + "g1b_a.ani", "2,3"),
            (DungeonMotionKind.Buff, d + "g1b_c.ani", "0,7"),
        };
        Assert.Equal(expected, set.Motions.Select(m => (m.Kind, m.Path, string.Join(",", m.Frames))).ToArray());
        Assert.Equal(new[] { 3, 7, 3, 7, 3, 3, 7, 3, 7, 3, 7 }, set.Motions.Select(m => m.MaxFrame).ToArray());
    }

    [Fact]
    public void Reading_a_script_without_motion_tags_gives_an_empty_set_and_a_missing_script_or_assets_is_rejected()
    {
        using var fx = new GunnerShapedFixture();

        Assert.Empty(DungeonMotionSet.Read(fx.Assets, fx.ChrDir + "attackinfo/atk1.atk").Motions);   // 脚本在,但没有任何动作标签
        Assert.Throws<DnfFormatException>(() => DungeonMotionSet.Read(fx.Assets, "character/nothing/none.chr"));
        Assert.Throws<ArgumentNullException>(() => DungeonMotionSet.Read(null, fx.ChrPath));
        Assert.Throws<ArgumentNullException>(() => new DungeonMotionSet(null));
    }

    [Fact]
    public void A_motion_keeps_its_frames_deduplicated_ascending_and_non_negative_and_its_max_frame_is_minus_one_when_there_are_none()
    {
        var motion = new DungeonMotion(DungeonMotionKind.Attack, "synthetic/x", new[] { 5, 3, 5, -2, 0, 3 });
        Assert.Equal(DungeonMotionKind.Attack, motion.Kind);
        Assert.Equal("synthetic/x", motion.Path);
        Assert.Equal(new[] { 0, 3, 5 }, motion.Frames.ToArray());
        Assert.Equal(5, motion.MaxFrame);

        Assert.Equal(-1, new DungeonMotion(DungeonMotionKind.Rest, "synthetic/y", new int[0]).MaxFrame);
        Assert.Equal(-1, new DungeonMotion(DungeonMotionKind.Rest, "synthetic/y", new[] { -1, -7 }).MaxFrame);
        Assert.Empty(new DungeonMotion(DungeonMotionKind.Rest, "synthetic/y", new[] { -1 }).Frames);
        Assert.Throws<ArgumentNullException>(() => new DungeonMotion(DungeonMotionKind.Rest, "synthetic/y", null));
    }

    [Fact]
    public void Kind_names_and_the_kind_count_are_stable()
    {
        Assert.Equal(11, DungeonMotionSet.KindCount);
        string[] names = { "rest", "waiting", "move", "dash", "attack", "dashattack", "jump", "jumpattack", "damage", "down", "buff" };
        for (int k = 0; k < names.Length; k++)
        {
            Assert.Equal(names[k], DungeonMotionSet.KindName((DungeonMotionKind)k));
            Assert.Equal(k, (int)(DungeonMotionKind)k);
        }
        Assert.Equal("unknown", DungeonMotionSet.KindName((DungeonMotionKind)11));
        Assert.Equal("unknown", DungeonMotionSet.KindName((DungeonMotionKind)(-1)));
    }

    [Fact]
    public void The_named_kinds_carry_the_bit_numbers_the_mask_documents_so_a_script_read_motion_misses_on_its_own_bit()
    {
        // 种类的数值就是位号(枚举的说明里写了):掩码第 n 位 = 第 n 号种类缺。别的测试要么用 (DungeonMotionKind)k 的强制转换造动作、要么两头都写枚举名,
        // 看不出"名字本身的数值"被改成了别的(例如增益从 10 改成 11:掩码里的位号随之偏一位,不会撞车也不报错)。这里先把每个名字的数值钉成手写的字面数,
        // 再让经脚本读出来的动作(小角色脚本:有 [buff motion],没有 move 与 dash)去缺图,逐个种类按位号手算掩码。
        DungeonMotionKind[] named =
        {
            DungeonMotionKind.Rest, DungeonMotionKind.Waiting, DungeonMotionKind.Move, DungeonMotionKind.Dash, DungeonMotionKind.Attack, DungeonMotionKind.DashAttack,
            DungeonMotionKind.Jump, DungeonMotionKind.JumpAttack, DungeonMotionKind.Damage, DungeonMotionKind.Down, DungeonMotionKind.Buff,
        };
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }, named.Select(kind => (int)kind).ToArray());

        // 小角色脚本里各种类用到的最大帧号:rest 3、waiting 7、attack 7(两段 3 与 7)、dashattack 3、jump 3、jumpattack 7、damage 7(3 与 7)、down 3、buff 7;move、dash 没有动作
        using var fx = new GunnerShapedFixture();
        AvatarClass cls = AvatarClass.FromChr(fx.Assets, fx.ChrPath, fx.JobTag);
        var rule = new DungeonLookRule(fx.Assets, cls, DungeonMotionSet.Read(fx.Assets, fx.SetChrPath));

        // 3 帧的图(第 0 到 2 帧):最大帧号 ≥ 3 的都缺——rest(0)、waiting(1)、attack(4)、dashattack(5)、jump(6)、jumpattack(7)、damage(8)、down(9)、buff(10) = 0x7F3(move 与 dash 没动作,2、3 位不置)
        Assert.Equal(0x7F3, rule.MissingMotions(AvatarItem.Read(fx.Assets, cls, fx.RangeEquPath(3))));
        // 5 帧的图:最大帧号 ≥ 5 的才缺——waiting(1)、attack(4)、jumpattack(7)、damage(8)、buff(10) = 0x592
        Assert.Equal(0x592, rule.MissingMotions(AvatarItem.Read(fx.Assets, cls, fx.RangeEquPath(5))));
        // 8 帧的图什么都不缺
        Assert.Equal(0, rule.MissingMotions(AvatarItem.Read(fx.Assets, cls, fx.RangeEquPath(8))));
    }

    // ------------------------------------------------------------------ 规则:帧数与最大帧号的边界

    [Theory]
    [InlineData(1, 0x7FE)]
    [InlineData(2, 0x7FC)]
    [InlineData(3, 0x7F8)]
    [InlineData(4, 0x7F0)]
    [InlineData(5, 0x7E0)]
    [InlineData(6, 0x7C0)]
    [InlineData(7, 0x780)]
    [InlineData(8, 0x700)]
    [InlineData(9, 0x600)]
    [InlineData(10, 0x400)]
    [InlineData(11, 0)]
    public void An_image_with_n_frames_misses_exactly_the_kinds_whose_largest_frame_number_is_n_or_more(int frames, int expectedMask)
    {
        // 第 k 号种类的最大帧号是 k:n 帧的图有第 0 到 n-1 帧,恰好够种类 0 到 n-1,种类 n 到 10 要的帧号它没有
        using var fx = new GunnerShapedFixture();
        AvatarClass cls = AvatarClass.FromChr(fx.Assets, fx.ChrPath, fx.JobTag);
        var rule = new DungeonLookRule(fx.Assets, cls, Gradient());
        AvatarItem item = AvatarItem.Read(fx.Assets, cls, fx.RangeEquPath(frames));
        Assert.Single(item.Layers);
        Assert.Equal(frames, fx.Assets.FrameCountOf(item.Layers[0].ImagePath));

        Assert.Equal(expectedMask, rule.MissingMotions(item));
        Assert.Equal(expectedMask == 0, rule.AllowsAvatar(item, 7));
    }

    [Fact]
    public void A_motion_that_uses_a_high_frame_number_without_the_frames_in_between_still_needs_that_frame()
    {
        // 动画只用第 0 帧与第 9 帧(中间没有):最大帧号 9,九帧的图(第 0 到 8 帧)不够,十帧的够
        using var fx = new GunnerShapedFixture();
        AvatarClass cls = AvatarClass.FromChr(fx.Assets, fx.ChrPath, fx.JobTag);
        var rule = new DungeonLookRule(fx.Assets, cls, new DungeonMotionSet(new[] { new DungeonMotion(DungeonMotionKind.Jump, "synthetic/gap", new[] { 0, 9 }) }));

        Assert.Equal(1 << (int)DungeonMotionKind.Jump, rule.MissingMotions(AvatarItem.Read(fx.Assets, cls, fx.RangeEquPath(9))));
        Assert.Equal(0, rule.MissingMotions(AvatarItem.Read(fx.Assets, cls, fx.RangeEquPath(10))));
    }

    [Fact]
    public void A_missing_image_misses_every_motion_and_with_no_motions_nothing_is_missing()
    {
        using var fx = new GunnerShapedFixture();
        AvatarClass cls = AvatarClass.FromChr(fx.Assets, fx.ChrPath, fx.JobTag);
        AvatarItem noImage = ReadItem(fx, cls, fx.BreastNoImage);

        // 图缺了,每个种类都缺;哪怕某个动作没有帧(最大帧号 -1)也一样(缺图的帧数记 -1,-1 >= -1)
        var withEmptyMotion = new DungeonMotionSet(new[]
        {
            new DungeonMotion(DungeonMotionKind.Buff, "synthetic/none", new int[0]),
            new DungeonMotion(DungeonMotionKind.Down, "synthetic/some", new[] { 0 }),
        });
        var rule = new DungeonLookRule(fx.Assets, cls, withEmptyMotion);
        Assert.Equal((1 << (int)DungeonMotionKind.Buff) | (1 << (int)DungeonMotionKind.Down), rule.MissingMotions(noImage));

        // 图层连路径都没有(武器图按名字找不到)的同理:每个种类都缺,包括没有帧的那个
        AvatarItem noPath = ReadItem(fx, cls, fx.GunNoImage);
        Assert.Null(noPath.Layers[0].ImagePath);
        Assert.Equal((1 << (int)DungeonMotionKind.Buff) | (1 << (int)DungeonMotionKind.Down), rule.MissingMotions(noPath));

        // 图在(一帧)时,没有帧的动作(-1)与只用第 0 帧的动作(0)都够用(1 > -1、1 > 0);没有任何动作时什么都不缺,哪怕图缺失
        AvatarItem oneFrame = ReadItem(fx, cls, fx.WaistShort);
        Assert.Equal(0, rule.MissingMotions(oneFrame));
        var empty = new DungeonLookRule(fx.Assets, cls, new DungeonMotionSet(new DungeonMotion[0]));
        Assert.Equal(0, empty.MissingMotions(noImage));
        Assert.True(empty.AllowsAvatar(noImage, 6));
    }

    [Fact]
    public void A_missing_motion_whose_bit_is_the_sign_bit_still_blocks_the_item_because_only_zero_means_drawn_in_full()
    {
        // 位掩码的约定:0 才是"每个动作都画得全",任何别的值都是有缺——包括最高位(符号位)被置上、掩码成了负数。生产里的种类号只有 0 到 10,碰不到符号位;
        // 但"允许"的判定若写成"不大于 0"就会把这种缺着的装备放行,所以用一个号码为 31 的合成动作钉住:一帧的图缺它(最大帧号 1 ≥ 帧数 1),两帧的图不缺。
        using var fx = new GunnerShapedFixture();
        AvatarClass cls = AvatarClass.FromChr(fx.Assets, fx.ChrPath, fx.JobTag);
        var rule = new DungeonLookRule(fx.Assets, cls, new DungeonMotionSet(new[] { new DungeonMotion((DungeonMotionKind)31, "synthetic/sign-bit", new[] { 1 }) }));

        AvatarItem shortGun = ReadItem(fx, cls, fx.GunShort);        // 一层、一帧
        AvatarItem fullGun = ReadItem(fx, cls, fx.GunA);             // 两层、各两帧
        AvatarItem shortWaist = ReadItem(fx, cls, fx.WaistShort);    // 时装,一层、一帧
        AvatarItem fullCap = ReadItem(fx, cls, fx.CapA);

        Assert.Equal(int.MinValue, rule.MissingMotions(shortGun));
        Assert.False(rule.AllowsWeapon(shortGun));
        Assert.Equal(int.MinValue, rule.MissingMotions(shortWaist));
        Assert.False(rule.AllowsAvatar(shortWaist, fx.WaistShort.Part));
        Assert.Equal(0, rule.MissingMotions(fullGun));
        Assert.True(rule.AllowsWeapon(fullGun));
        Assert.Equal(0, rule.MissingMotions(fullCap));
        Assert.True(rule.AllowsAvatar(fullCap, fx.CapA.Part));
    }

    [Fact]
    public void The_rule_exposes_the_motion_set_it_was_built_with()
    {
        // 生产代码不读这个属性(只有测试拿它当"一份合法的动作集"传给别的构造),但它是公开的:给出去的得是造规则时给进来的那一份
        using var fx = new GunnerShapedFixture();
        AvatarClass cls = AvatarClass.FromChr(fx.Assets, fx.ChrPath, fx.JobTag);
        DungeonMotionSet set = DungeonMotionSet.Read(fx.Assets, fx.ChrPath);

        Assert.Same(set, new DungeonLookRule(fx.Assets, cls, set).Motions);
    }

    [Fact]
    public void A_motion_set_keeps_its_own_copy_of_the_motions_it_was_built_from()
    {
        // 规则靠动作集合判一件装备能不能穿;造好之后传进来的列表再怎么改(加、清)都不能影响它,否则同一件装备会前后判得不一样
        var source = new List<DungeonMotion> { new DungeonMotion(DungeonMotionKind.Rest, "synthetic/rest", new[] { 0, 1 }) };
        var set = new DungeonMotionSet(source);

        source.Add(new DungeonMotion(DungeonMotionKind.Move, "synthetic/move", new[] { 5 }));
        Assert.Single(set.Motions);
        source.Clear();

        Assert.Single(set.Motions);
        Assert.Equal(DungeonMotionKind.Rest, set.Motions[0].Kind);
        Assert.Equal(1, set.Motions[0].MaxFrame);
    }

    // ------------------------------------------------------------------ 规则:夹具里的合成装备

    [Fact]
    public void The_synthetic_items_have_the_hand_counted_masks_on_the_fixture_motion_set()
    {
        using var fx = new GunnerShapedFixture();
        (DungeonLookRule rule, AvatarClass cls) = RuleFor(fx);

        var expected = new (GunnerShapedFixture.LookItem Item, int Mask)[]
        {
            (fx.GunA, 0),                      // 两层、各两帧
            (fx.GunNeutral, 0),
            (fx.GunNoConst, 0),
            (fx.GunShort, OneFrameMissing),    // 一层、一帧
            (fx.GunNoImage, AllKinds),         // 图包里没有这张图(武器图按名字找不到,图层没有路径)
            (fx.GunHalf, OneFrameMissing),     // 两层:gunb 两帧(齐)、gunc 一帧(缺)→ 取并集,整件缺
            (fx.GunHalfFirst, OneFrameMissing),// 两层:gunb 一帧(缺)、gunc 两帧(齐)→ 缺的在第一层,同样整件缺
            (fx.CapA, 0),
            (fx.HairB, 0),
            (fx.FaceA, 0),
            (fx.CoatA, 0),
            (fx.CoatB, 0),
            (fx.PantsA, 0),
            (fx.ShoesA, 0),
            (fx.BreastNoImage, AllKinds),      // 路径有、图缺
            (fx.WaistShort, OneFrameMissing),
            (fx.SkinA, 0),                     // 皮肤看身体图:编号 9 的图两帧
            (fx.SkinShort, OneFrameMissing),   // 身体图编号 8 只有一帧
            (fx.SkinNoImage, AllKinds),        // 身体图编号 7 缺
        };
        foreach ((GunnerShapedFixture.LookItem item, int mask) in expected)
        {
            AvatarItem read = ReadItem(fx, cls, item);
            Assert.Equal(mask, rule.MissingMotions(read));
            if (item.Part == EquipmentParts.Weapon)
            {
                Assert.Equal(mask == 0, rule.AllowsWeapon(read));
            }
            else
            {
                Assert.Equal(mask == 0, rule.AllowsAvatar(read, item.Part));
            }
        }
    }

    [Fact]
    public void An_item_with_no_layers_for_this_job_passes_the_rule_because_the_town_gates_reject_it_not_this_one()
    {
        using var fx = new GunnerShapedFixture();
        (DungeonLookRule rule, _) = RuleFor(fx);
        var otherJob = new AvatarClass(fx.Assets, "[other]", fx.AvatarImageRoot, "gt_");

        AvatarItem noLayers = AvatarItem.Read(fx.Assets, otherJob, fx.CapA.EquPath);

        Assert.Empty(noLayers.Layers);
        Assert.Equal(0, rule.MissingMotions(noLayers));
    }

    [Fact]
    public void A_corrupt_image_is_not_swallowed_by_the_rule_and_the_arguments_are_checked()
    {
        using var fx = new GunnerShapedFixture();
        (DungeonLookRule rule, AvatarClass cls) = RuleFor(fx);

        // 被截断的 IMG:读帧表时抛格式错误,规则不吞(上一层 JobCombatLook 统一拦,退回基础外观)
        Assert.Throws<DnfFormatException>(() => rule.MissingMotions(ReadItem(fx, cls, fx.GunCorrupt)));
        Assert.Throws<ArgumentNullException>(() => rule.MissingMotions(null));
        Assert.Throws<ArgumentNullException>(() => new DungeonLookRule(null, cls, rule.Motions));
        Assert.Throws<ArgumentNullException>(() => new DungeonLookRule(fx.Assets, null, rule.Motions));
        Assert.Throws<ArgumentNullException>(() => new DungeonLookRule(fx.Assets, cls, null));
    }
}
