using Dnf.Game;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// S-7:联网主角进度里时装槽的"清除装扮号"(<see cref="OnlineItemSlotEntry.ClearAvatarCode"/>)解析成什么(<see cref="HeroProgress.OnlineAvatarClones"/>、<see cref="AvatarCloneState"/>)
/// 与 <see cref="HeroProgress.OnlineAvatarVersion"/> 的增减规则。物品都是 <see cref="LookWorld"/> 的合成物品目录里的(编号、脚本全是合成的),号码是随手编的小数。
/// 钉住的事:四种状态与边界(0、全 1、比 int 最大值还大的、查到却不是装备的、部位对不上的);解析失败从不进 <see cref="OnlineItemSyncReport"/> 的任何计数;
/// "部位→物品"或"部位→清除装扮号"变了版本号才加一(只是强化等级变了不算);离线与没同步过时是空表。
/// </summary>
public class HeroProgressCloneTests
{
    private static OnlineItemSlotEntry Entry(LookWorld world, WardrobeFixture.Equ equ, uint clear, int slot = -1, int upgrade = 0)
    {
        ItemInfo info = world.Info(equ);
        return new OnlineItemSlotEntry((ushort)(slot < 0 ? info.Part : slot), (uint)info.Code, 1, upgrade, false, true, 0, 0, clear);
    }

    private static OnlineItemSyncReport Apply(HeroProgress progress, params OnlineItemSlotEntry[] avatars) =>
        progress.ApplyOnlineItems(LookWorld.Sync(Array.Empty<OnlineItemSlotEntry>(), avatars));

    // ------------------------------------------------------------------ 四种状态

    [Fact]
    public void EverySlotOfTheListGetsOneRecordInPartOrderAndTheStateFollowsTheCatalog()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        uint coatDonor = (uint)world.CodeOf(WardrobeFixture.CoatOne);
        uint shoes = (uint)world.CodeOf(WardrobeFixture.Shoes);
        uint potion = LookWorld.PotionCode;

        Apply(progress,
            Entry(world, WardrobeFixture.Belt, 4242),                      // 部位 7:目录里没有 4242:Absent(故意倒着给,记录要按部位排)
            Entry(world, WardrobeFixture.Hat, 0),                          // 部位 0:没有克隆
            Entry(world, WardrobeFixture.CoatTwo, coatDonor),              // 部位 3:指向另一件上衣:Resolved
            Entry(world, WardrobeFixture.Pants, shoes),                    // 部位 4:指向的是鞋(部位 5):WrongPart
            Entry(world, WardrobeFixture.Shoes, potion),                   // 部位 5:指向一瓶药水(查得到、不是装备):NotEquipment
            Entry(world, WardrobeFixture.SkinWorn, uint.MaxValue));        // 部位 8:全 1:没有克隆

        IReadOnlyList<OnlineAvatarClone> clones = progress.OnlineAvatarClones;

        Assert.Equal(new[] { 0, 3, 4, 5, 7, 8 }, clones.Select(c => c.Part));
        Assert.Equal(
            new[]
            {
                AvatarCloneState.NotCloned, AvatarCloneState.Resolved, AvatarCloneState.WrongPart,
                AvatarCloneState.NotEquipment, AvatarCloneState.Absent, AvatarCloneState.NotCloned,
            },
            clones.Select(c => c.State));
        Assert.Equal(new[] { 0u, coatDonor, shoes, potion, 4242u, uint.MaxValue }, clones.Select(c => c.Code));
        Assert.Equal(new[] { 0, 3, 4, 5, 7, 8 }, progress.OnlineAvatarItems.Select(i => i.Part));          // 外观清单本身照旧

        OnlineAvatarClone resolved = clones[1];
        Assert.NotNull(resolved.Donor);
        Assert.Equal((int)coatDonor, resolved.Donor.Code);
        Assert.Equal(world.Info(WardrobeFixture.CoatOne).Path, resolved.Donor.Path);
        Assert.Equal(3, resolved.Donor.Part);
        Assert.All(clones.Where(c => c.State != AvatarCloneState.Resolved), c => Assert.Null(c.Donor));    // 只有 Resolved 才有被指向的那一件
    }

    [Theory]
    [InlineData(0u, AvatarCloneState.NotCloned)]
    [InlineData(uint.MaxValue, AvatarCloneState.NotCloned)]
    [InlineData(1u, AvatarCloneState.Absent)]
    [InlineData(2147483647u, AvatarCloneState.Absent)]                          // 最大的 int:仍去目录查,查不到
    [InlineData(2147483648u, AvatarCloneState.Absent)]                          // 比 int 最大值大 1:不去查,直接算目录里没有(不是"不是装备")
    [InlineData(4294967294u, AvatarCloneState.Absent)]                          // 全 1 减 1:不是"没有"的写法
    [InlineData((uint)LookWorld.PotionCode, AvatarCloneState.NotEquipment)]     // 目录里有:一瓶药水(可叠加物品),不是装备
    [InlineData((uint)LookWorld.OddStackableCode, AvatarCloneState.NotEquipment)]   // 目录里有:带了装备类型标记的可叠加物品,仍不是装备
    public void TheBoundariesOfTheNumberAreClassifiedAsDocumented(uint clear, AvatarCloneState expected)
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();

        Apply(progress, Entry(world, WardrobeFixture.CoatOne, clear));

        OnlineAvatarClone clone = Assert.Single(progress.OnlineAvatarClones);
        Assert.Equal(3, clone.Part);
        Assert.Equal(clear, clone.Code);
        Assert.Equal(expected, clone.State);
        Assert.Null(clone.Donor);
    }

    [Fact]
    public void ANumberThatPointsAtTheSlotsOwnItemIsJustResolvedLikeAnyOtherNumber()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        uint own = (uint)world.CodeOf(WardrobeFixture.CoatOne);

        Apply(progress, Entry(world, WardrobeFixture.CoatOne, own));

        OnlineAvatarClone clone = Assert.Single(progress.OnlineAvatarClones);
        Assert.Equal(AvatarCloneState.Resolved, clone.State);
        Assert.Equal((int)own, clone.Donor.Code);
    }

    [Fact]
    public void AWeaponNumberAtAFashionSlotIsAWrongPartNotAResolvedDonor()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        uint weapon = (uint)world.CodeOf(WardrobeFixture.WeaponStart);

        Apply(progress, Entry(world, WardrobeFixture.Hat, weapon));

        OnlineAvatarClone clone = Assert.Single(progress.OnlineAvatarClones);
        Assert.Equal(AvatarCloneState.WrongPart, clone.State);
        Assert.Null(clone.Donor);
    }

    [Fact]
    public void AnOddStackableWithAnEquipmentTypeTagIsStillNotAnEquipmentDonor()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();

        Apply(progress, Entry(world, WardrobeFixture.Hat, LookWorld.OddStackableCode));

        Assert.Equal(AvatarCloneState.NotEquipment, Assert.Single(progress.OnlineAvatarClones).State);
    }

    [Fact]
    public void ARecordKeepsTheDonorOnlyWhenItIsResolved()
    {
        using var world = new LookWorld();
        ItemInfo coat = world.Info(WardrobeFixture.CoatOne);

        Assert.Same(coat, new OnlineAvatarClone(3, 7u, AvatarCloneState.Resolved, coat).Donor);
        foreach (AvatarCloneState state in new[] { AvatarCloneState.NotCloned, AvatarCloneState.Absent, AvatarCloneState.NotEquipment, AvatarCloneState.WrongPart })
        {
            Assert.Null(new OnlineAvatarClone(3, 7u, state, coat).Donor);               // 构造时就把非 Resolved 的 donor 丢掉:被指向的那件只在 Resolved 时有
        }
    }

    // ------------------------------------------------------------------ 不进任何计数

    [Fact]
    public void AFailedNumberNeverChangesAnyCountOfTheSyncReport()
    {
        using var world = new LookWorld();
        OnlineAvatarCountsCase(world, includeNumbers: true, out OnlineItemSyncReport withNumbers);
        OnlineAvatarCountsCase(world, includeNumbers: false, out OnlineItemSyncReport withoutNumbers);

        // 手算:槽 1 的物品(目录里没有)算未知 1 件;槽 2 的物品部位是 5、槽号 2 对不上算槽位无效;槽 12 越界算槽位无效;两件(槽 0、槽 3)记进清单
        Assert.Equal(1, withoutNumbers.UnknownItemCount);
        Assert.Equal(2, withoutNumbers.InvalidEquipSlotCount);
        Assert.Equal(2, withoutNumbers.AvatarsApplied);

        Assert.Equal(withoutNumbers.UnknownItemCount, withNumbers.UnknownItemCount);
        Assert.Equal(withoutNumbers.InvalidEquipSlotCount, withNumbers.InvalidEquipSlotCount);
        Assert.Equal(withoutNumbers.AvatarsApplied, withNumbers.AvatarsApplied);
        Assert.Equal(withoutNumbers.EquipsApplied, withNumbers.EquipsApplied);
        Assert.Equal(withoutNumbers.EquipsSynced, withNumbers.EquipsSynced);
    }

    private static HeroProgress OnlineAvatarCountsCase(LookWorld world, bool includeNumbers, out OnlineItemSyncReport report)
    {
        HeroProgress progress = world.NewOnlineHero();
        // 清单里的两件(槽 0 帽子、槽 3 上衣)带着解析不了、对不上部位的号;其余三条本来就进不了清单:
        // 槽 1 目录里没有的物品、槽 2 物品的部位(5)与槽号(2)对不上、槽 12 越界;它们带的号是能解析成功的号(只是它们自己进不了清单,号不参与计数)
        uint good = (uint)world.CodeOf(WardrobeFixture.CoatOne);
        uint failing = includeNumbers ? 4242u : 0u;
        uint wrongPart = includeNumbers ? (uint)world.CodeOf(WardrobeFixture.Shoes) : 0u;
        uint resolvable = includeNumbers ? good : 0u;
        report = Apply(progress,
            Entry(world, WardrobeFixture.Hat, failing),
            new OnlineItemSlotEntry(1, 777777, 1, 0, false, true, 0, 0, resolvable),
            Entry(world, WardrobeFixture.Shoes, resolvable, slot: 2),
            Entry(world, WardrobeFixture.CoatOne, wrongPart),
            Entry(world, WardrobeFixture.Hat, resolvable, slot: 12));
        return progress;
    }

    // ------------------------------------------------------------------ 没进清单的槽没有记录

    [Fact]
    public void ASlotThatDidNotMakeItIntoTheListHasNoRecordAndNeitherDoesAnEmptyList()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        uint donor = (uint)world.CodeOf(WardrobeFixture.CoatTwo);

        Apply(progress,
            new OnlineItemSlotEntry(1, 777777, 1, 0, false, true, 0, 0, donor),              // 槽 1:目录里没有的物品
            Entry(world, WardrobeFixture.Shoes, donor, slot: 2),                             // 槽 2:物品部位对不上
            Entry(world, WardrobeFixture.Hat, donor, slot: 12));                             // 槽 12:越界

        Assert.Empty(progress.OnlineAvatarItems);
        Assert.Empty(progress.OnlineAvatarClones);
        Assert.NotNull(progress.OnlineAvatarClones);
    }

    [Fact]
    public void ForTheSameSlotTheLaterEntryWinsAndItsNumberGoesWithIt()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        uint donor = (uint)world.CodeOf(WardrobeFixture.CoatOne);

        Apply(progress,
            Entry(world, WardrobeFixture.CoatTwo, donor),                                    // 先给的:有号、能解析
            Entry(world, WardrobeFixture.CoatOne, 0));                                       // 后给的:同槽,没有号

        OnlineAvatarClone clone = Assert.Single(progress.OnlineAvatarClones);
        Assert.Equal(world.CodeOf(WardrobeFixture.CoatOne), Assert.Single(progress.OnlineAvatarItems).Code);
        Assert.Equal(AvatarCloneState.NotCloned, clone.State);
        Assert.Equal(0u, clone.Code);
    }

    // ------------------------------------------------------------------ 版本号

    [Fact]
    public void TheVersionGrowsOnlyWhenThePartToItemOrThePartToNumberMapChanges()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        uint donorA = (uint)world.CodeOf(WardrobeFixture.CoatOne);
        uint donorB = (uint)world.CodeOf(WardrobeFixture.CoatTwo);
        Assert.Equal(0, progress.OnlineAvatarVersion);

        Apply(progress, Entry(world, WardrobeFixture.CoatTwo, donorA));
        Assert.Equal(1, progress.OnlineAvatarVersion);                                        // 第一次有清单

        Apply(progress, Entry(world, WardrobeFixture.CoatTwo, donorA));
        Assert.Equal(1, progress.OnlineAvatarVersion);                                        // 什么都没变:不加

        Apply(progress, Entry(world, WardrobeFixture.CoatTwo, donorB));
        Assert.Equal(2, progress.OnlineAvatarVersion);                                        // 只有号变了(同一件物品):加一
        Assert.Equal(AvatarCloneState.Resolved, Assert.Single(progress.OnlineAvatarClones).State);
        Assert.Equal((int)donorB, progress.OnlineAvatarClones[0].Donor.Code);                 // 记录跟着换

        Apply(progress, Entry(world, WardrobeFixture.CoatTwo, donorB, upgrade: 5));
        Assert.Equal(2, progress.OnlineAvatarVersion);                                        // 只是强化等级变了:不加

        Apply(progress, Entry(world, WardrobeFixture.CoatTwo, 0));
        Assert.Equal(3, progress.OnlineAvatarVersion);                                        // 号清掉:加一
        Assert.Equal(AvatarCloneState.NotCloned, progress.OnlineAvatarClones[0].State);

        Apply(progress, Entry(world, WardrobeFixture.CoatOne, 0));
        Assert.Equal(4, progress.OnlineAvatarVersion);                                        // 同槽换了物品、号不变:加一

        Apply(progress);
        Assert.Equal(5, progress.OnlineAvatarVersion);                                        // 清单空了:加一
        Assert.Empty(progress.OnlineAvatarClones);

        Apply(progress);
        Assert.Equal(5, progress.OnlineAvatarVersion);                                        // 空了再给空:不加
    }

    [Fact]
    public void ANumberOnASlotThatIsNotInTheListNeverMovesTheVersion()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();

        Apply(progress, new OnlineItemSlotEntry(1, 777777, 1, 0, false, true, 0, 0, 5));      // 槽 1 的物品进不了清单
        Apply(progress, new OnlineItemSlotEntry(1, 777777, 1, 0, false, true, 0, 0, 6));      // 只有它的号变了

        Assert.Equal(0, progress.OnlineAvatarVersion);
        Assert.Empty(progress.OnlineAvatarClones);
    }

    [Fact]
    public void ChangingTheNumberOfOnePartLeavesTheRecordsOfTheOtherPartsAsTheyWere()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        uint coatDonor = (uint)world.CodeOf(WardrobeFixture.CoatOne);

        Apply(progress, Entry(world, WardrobeFixture.Hat, 0), Entry(world, WardrobeFixture.CoatTwo, 0));
        Apply(progress, Entry(world, WardrobeFixture.Hat, 0), Entry(world, WardrobeFixture.CoatTwo, coatDonor));

        Assert.Equal(new[] { AvatarCloneState.NotCloned, AvatarCloneState.Resolved }, progress.OnlineAvatarClones.Select(c => c.State));
        Assert.Equal(2, progress.OnlineAvatarVersion);
    }

    // ------------------------------------------------------------------ 离线、没同步过、只有起点

    [Fact]
    public void AnOfflineHeroAndAnUnsyncedOnlineHeroHaveAnEmptyTable()
    {
        using var world = new LookWorld();
        HeroProgress offline = ExpTests.Progress(level: 5);
        HeroProgress online = world.NewOnlineHero();

        Assert.NotNull(offline.OnlineAvatarClones);
        Assert.Empty(offline.OnlineAvatarClones);
        Assert.NotNull(online.OnlineAvatarClones);
        Assert.Empty(online.OnlineAvatarClones);
    }

    [Fact]
    public void ADataPackWithoutEquipmentDataLeavesTheRecordsAndTheVersionAlone()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        Apply(progress, Entry(world, WardrobeFixture.CoatTwo, (uint)world.CodeOf(WardrobeFixture.CoatOne)));
        int version = progress.OnlineAvatarVersion;

        progress.ApplyOnlineItems(new OnlineItemSyncData(true, 500, null, null, null, false, false));         // 只有金币,没有装备数据

        Assert.Equal(version, progress.OnlineAvatarVersion);
        Assert.Equal(AvatarCloneState.Resolved, Assert.Single(progress.OnlineAvatarClones).State);
    }

    [Fact]
    public void TheSeedFromTheCharacterListGoesThroughTheSamePathAndTheEquipmentDataReplacesIt()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        uint donor = (uint)world.CodeOf(WardrobeFixture.CoatOne);

        int applied = progress.SeedOnlineLook(new[] { Entry(world, WardrobeFixture.CoatTwo, donor), Entry(world, WardrobeFixture.Hat, 0) });

        Assert.Equal(2, applied);
        Assert.Equal(new[] { AvatarCloneState.NotCloned, AvatarCloneState.Resolved }, progress.OnlineAvatarClones.Select(c => c.State));

        Apply(progress, Entry(world, WardrobeFixture.Belt, 0));                              // 收到装备数据:以它为准,起点作废
        OnlineAvatarClone only = Assert.Single(progress.OnlineAvatarClones);
        Assert.Equal(7, only.Part);

        int version = progress.OnlineAvatarVersion;
        Assert.Equal(0, progress.SeedOnlineLook(new[] { Entry(world, WardrobeFixture.CoatTwo, donor) }));   // 起点作废之后什么也不做
        Assert.Equal(version, progress.OnlineAvatarVersion);
        Assert.Equal(7, Assert.Single(progress.OnlineAvatarClones).Part);
    }

    [Fact]
    public void ReadingTheTableNeverChangesAnythingAndGivesTheSameContentsEachTime()
    {
        using var world = new LookWorld();
        HeroProgress progress = world.NewOnlineHero();
        Apply(progress, Entry(world, WardrobeFixture.CoatTwo, (uint)world.CodeOf(WardrobeFixture.CoatOne)));
        int version = progress.OnlineAvatarVersion;

        IReadOnlyList<OnlineAvatarClone> first = progress.OnlineAvatarClones;
        IReadOnlyList<OnlineAvatarClone> second = progress.OnlineAvatarClones;

        Assert.Equal(first.Count, second.Count);
        Assert.Equal(first[0].Code, second[0].Code);
        Assert.Equal(version, progress.OnlineAvatarVersion);
    }
}
