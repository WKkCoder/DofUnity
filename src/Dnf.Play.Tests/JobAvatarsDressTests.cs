using System.Reflection;
using Dnf.Data;
using Dnf.Render;
using Dnf.Render.Tests;

namespace Dnf.Play.Tests;

/// <summary>
/// 选角界面头像的"穿装备"这一层(T-E):<see cref="DnfCharacterAvatars.BaseOutfit"/> 与 <see cref="DnfCharacterAvatars.PoseWith"/>(站立动画不变、换一套外观摆),
/// 以及 <see cref="DnfJobAvatars"/> 的 <c>dress</c> 钩子——联网角色带服务端装备记录时按穿好的外观摆,其余情形(没钩子、没记录、离线角色、穿不上、读不出基础形象)一律走老路径。
/// 素材是合成的迷你职业(<see cref="AvatarFixture"/>),与 <see cref="JobAvatarsTests"/> 同一套。
/// </summary>
public class JobAvatarsDressTests
{
    private static AvatarOutfit MiniOutfit(DnfAssets assets)
    {
        AvatarClass cls = AvatarClass.FromChr(assets, AvatarFixture.ChrPath, AvatarFixture.JobTag);
        return AvatarOutfit.CreateDefault(assets, cls, AvatarFixture.EquipRoot, AvatarFixture.WeaponEqu);
    }

    private static CharacterSlot SlotOfJob(int job, bool withEquips)
    {
        var equips = withEquips ? new[] { new OnlineCharacterEquip(10, 12345, 0, 0, 0, 0) } : Array.Empty<OnlineCharacterEquip>();
        return OnlineCharacterRoster.SlotOf(RosterKit.Entry("名", job: (byte)job, equips: equips), 0);
    }

    private static DnfCharacterAvatars Mini(DnfAssets assets, string poseTag = TownHero.TownRestTag) =>
        new(assets, poseTag, AvatarFixture.ChrPath, MiniOutfit);

    private static (string Tag, int X, int Y, int W, int H)[] Shape(IReadOnlyList<SceneSprite> sprites) =>
        sprites.Select(s => (s.AnimationPath, s.ScreenX, s.ScreenY, s.Frame.Width, s.Frame.Height)).ToArray();

    // ------------------------------------------------------------------ DnfCharacterAvatars

    [Fact]
    public void TheBaseOutfitIsTheOneThePoseDrawsAndIsOnlyReadOnce()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        int made = 0;
        var avatars = new DnfCharacterAvatars(assets, TownHero.TownRestTag, AvatarFixture.ChrPath, a =>
        {
            made++;
            return MiniOutfit(a);
        });

        AvatarOutfit baseOutfit = avatars.BaseOutfit;

        Assert.NotNull(baseOutfit);
        Assert.Same(baseOutfit, avatars.BaseOutfit);
        Assert.NotEmpty(avatars.Pose(null, 0, 100, 200));
        Assert.Equal(1, made);
        Assert.Null(avatars.Failure);
        Assert.Equal(Shape(avatars.Pose(null, 0, 100, 200)), Shape(avatars.PoseWith(baseOutfit, 0, 100, 200)));   // 摆的就是基础形象
        Assert.Equal(Shape(avatars.Pose(null, 0, 100, 200)), Shape(avatars.PoseWith(null, 0, 100, 200)));         // 不给外观就是基础形象
    }

    [Fact]
    public void PoseWithDrawsTheGivenOutfitInTheSameStandingMotion()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        DnfCharacterAvatars avatars = Mini(assets);
        AvatarOutfit bare = avatars.BaseOutfit.WithWeapon(null);

        IReadOnlyList<SceneSprite> withWeapon = avatars.Pose(null, 0, 100, 200);
        IReadOnlyList<SceneSprite> withoutWeapon = avatars.PoseWith(bare, 0, 100, 200);

        Assert.True(withoutWeapon.Count < withWeapon.Count);                             // 武器的图层没了,身体的还在
        Assert.NotEmpty(withoutWeapon);
        Assert.All(Shape(withoutWeapon), part => Assert.Contains(part, Shape(withWeapon)));   // 剩下的每一块都在原来的画面里,位置不变
        Assert.Equal(avatars.Pose(null, 130, 100, 200).Select(s => s.AniFrame), avatars.PoseWith(avatars.BaseOutfit, 130, 100, 200).Select(s => s.AniFrame));   // 动画时间一样推进
        Assert.NotEqual(avatars.Pose(null, 0, 100, 200).Select(s => s.AniFrame), avatars.Pose(null, 130, 100, 200).Select(s => s.AniFrame));                    // 且确实推进了
    }

    [Fact]
    public void WithoutReadableDataThereIsNoBaseOutfitAndPoseWithIsEmpty()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        DnfCharacterAvatars working = Mini(assets);
        AvatarOutfit anyOutfit = working.BaseOutfit;
        DnfCharacterAvatars broken = Mini(assets, "[no such motion]");

        Assert.Null(broken.BaseOutfit);
        Assert.NotNull(broken.Failure);
        Assert.Empty(broken.PoseWith(anyOutfit, 0, 10, 10));
        Assert.Empty(broken.PoseWith(null, 0, 10, 10));
    }

    // ------------------------------------------------------------------ DnfJobAvatars 的穿装备钩子

    [Fact]
    public void ACharacterWithServerEquipmentIsDrawnInTheDressedOutfit()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        DnfCharacterAvatars one = Mini(assets);
        AvatarOutfit dressed = null;
        var seen = new List<(CharacterSlot Slot, AvatarOutfit Base)>();
        var avatars = new DnfJobAvatars(assets, (job, chr) => one, (slot, baseOutfit) =>
        {
            seen.Add((slot, baseOutfit));
            dressed = baseOutfit.WithWeapon(null);
            return dressed;
        });
        CharacterSlot slotWith = SlotOfJob(2, withEquips: true);

        IReadOnlyList<SceneSprite> sprites = avatars.Pose(slotWith, 0, 100, 200);

        Assert.Single(seen);
        Assert.Same(slotWith, seen[0].Slot);
        Assert.Same(one.BaseOutfit, seen[0].Base);                                       // 交给钩子的是这个职业的基础形象
        Assert.Equal(Shape(one.PoseWith(dressed, 0, 100, 200)), Shape(sprites));
        Assert.True(sprites.Count < one.Pose(null, 0, 100, 200).Count);
    }

    [Fact]
    public void CharactersWithoutServerEquipmentAreNeverHandedToTheHook()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        DnfCharacterAvatars one = Mini(assets);
        int calls = 0;
        var avatars = new DnfJobAvatars(assets, (job, chr) => one, (slot, baseOutfit) =>
        {
            calls++;
            return baseOutfit.WithWeapon(null);
        });
        var plain = Shape(one.Pose(null, 0, 10, 10));

        Assert.Equal(plain, Shape(avatars.Pose(SlotOfJob(2, withEquips: false), 0, 10, 10)));      // 联网角色但没有装备记录
        Assert.Equal(plain, Shape(avatars.Pose(new CharacterSlot("名", "职", 1), 0, 10, 10)));       // 离线名册的角色
        Assert.Equal(plain, Shape(avatars.Pose(null, 0, 10, 10)));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void AHookThatChangesNothingOrReturnsNothingLeavesTheOldPose()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        DnfCharacterAvatars one = Mini(assets);
        var plain = Shape(one.Pose(null, 0, 10, 10));
        CharacterSlot slot = SlotOfJob(2, withEquips: true);

        var same = new DnfJobAvatars(assets, (job, chr) => one, (s, baseOutfit) => baseOutfit);
        var none = new DnfJobAvatars(assets, (job, chr) => one, (s, baseOutfit) => null);

        Assert.Equal(plain, Shape(same.Pose(slot, 0, 10, 10)));
        Assert.Equal(plain, Shape(none.Pose(slot, 0, 10, 10)));
    }

    [Fact]
    public void WithoutAHookACharacterWithEquipmentIsDrawnAsTheBaseExactlyAsBefore()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        DnfCharacterAvatars one = Mini(assets);
        var avatars = new DnfJobAvatars(assets, (job, chr) => one);

        Assert.Equal(Shape(one.Pose(null, 0, 10, 10)), Shape(avatars.Pose(SlotOfJob(2, withEquips: true), 0, 10, 10)));
    }

    [Fact]
    public void AJobWhoseBaseCannotBeReadIsNotDressedAndStaysEmpty()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        int calls = 0;
        var avatars = new DnfJobAvatars(assets, (job, chr) => Mini(assets, "[no such motion]"), (slot, baseOutfit) =>
        {
            calls++;
            return baseOutfit;
        });

        Assert.Empty(avatars.Pose(SlotOfJob(3, withEquips: true), 0, 10, 10));

        Assert.Equal(0, calls);                                                          // 没有基础形象就没有东西可穿,也不拿别的职业的冒充
        Assert.StartsWith("job 3:", avatars.Failure);
    }

    [Fact]
    public void EachFrameAsksTheHookAgainBecauseTheHookKeepsTheAnswer()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);
        DnfCharacterAvatars one = Mini(assets);
        int calls = 0;
        var avatars = new DnfJobAvatars(assets, (job, chr) => one, (slot, baseOutfit) =>
        {
            calls++;
            return baseOutfit.WithWeapon(null);
        });
        CharacterSlot slot2 = SlotOfJob(2, withEquips: true);

        avatars.Pose(slot2, 0, 10, 10);
        avatars.Pose(slot2, 100, 10, 10);

        Assert.Equal(2, calls);
    }

    // ------------------------------------------------------------------ 联网选角界面的接线

    [Fact]
    public void TheOnlineSelectSceneUsesJobAvatarsWithTheServerEquipmentHookConnected()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);

        CharacterSelectScene scene = CharacterSelectScene.ForOnline(assets);

        Assert.Same(assets, scene.Sprites);
        DnfJobAvatars avatars = Assert.IsType<DnfJobAvatars>(scene.Avatars);
        FieldInfo dress = typeof(DnfJobAvatars).GetField("_dress", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(dress);
        Assert.NotNull(dress.GetValue(avatars));                                         // 接上了穿装备的函数(没接上头像就只有基础形象)
        Assert.Throws<ArgumentNullException>(() => CharacterSelectScene.ForOnline(null));
    }

    [Fact]
    public void TheOfflineSelectSceneStaysWithTheSwordmanAvatarAndNoHook()
    {
        using var fx = new AvatarFixture();
        using DnfAssets assets = DnfAssets.Open(fx.Root);

        CharacterSelectScene scene = CharacterSelectScene.From(assets);

        Assert.IsType<DnfCharacterAvatars>(scene.Avatars);
    }
}
