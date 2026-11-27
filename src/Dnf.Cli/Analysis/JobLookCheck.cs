using System.Diagnostics;
using System.Globalization;
using System.Text;
using Dnf.Data;
using Dnf.Game;
using Dnf.Play;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Cli.Analysis;

/// <summary>
/// job-look-check:联网城镇里主角按服务端职业显示外观(T-E)的数据核对与出图。逐个职业(0 到 10)走一遍"联网城镇里会走的路":
/// 基础外观(<see cref="JobLook.CreateBase"/>)→ 与宿主同一个入口造城镇会话(<see cref="AtlasTownWorld.UseJobLook"/>、<see cref="AtlasTownWorld.Create"/>)→
/// 站立、行走、奔跑三个动作各出一帧精灵;并统计这个职业能穿的武器与时装有多少画得出来(外观读不读得出、图片在不在,武器五个动作的动画齐不齐)。
/// 出图(<c>out/job-look/</c>,不入库):每个职业一张城镇画面(<c>jobNN.png</c>)、11 个职业三个动作的总览(<c>contact.png</c>)、
/// 枪手"基础外观 / 穿上一套时装与一把武器"的对照(<c>gunner-dressed.png</c>)与选角界面里同一个枪手的头像对照(<c>gunner-select.png</c>)。
/// 机器可核对的"不是空图":每张图里主角像素超过下限;任何一项不满足就以退出码 1 结束。
/// 物品只按部位、数量与成败统计,不打印名字与路径;件数来自本机数据,只在终端看,不要抄进入库的文件。
/// </summary>
internal static class JobLookCheck
{
    /// <summary>"主角画出来了"的像素下限:站立图里与背景不同的像素至少这么多(合成单件外观也远超它,空图是 0)。</summary>
    private const int MinHeroPixels = 400;

    private const int CardWidth = 1200;
    private const int CardHeight = 660;
    private const int RowPitch = 210;
    private const int ColumnPitch = 104;
    private static readonly byte[] Background = { 40, 40, 40, 255 };

    private sealed class Tally
    {
        public int Checks;
        public int Failures;

        public void Check(bool ok, string what)
        {
            Checks++;
            if (!ok)
            {
                Failures++;
                Console.WriteLine("  [失败] " + what);
            }
        }
    }

    public static int Run(DnfLocation loc, Options opts)
    {
        using DnfAssets assets = DnfAssets.Open(loc.DnfDir);
        string outDir = Path.Combine(loc.OutDir, "job-look");
        Directory.CreateDirectory(outDir);
        var tally = new Tally();
        var watch = Stopwatch.StartNew();
        var data = new GameData(new PvfScriptSource(assets.Pvf));
        var catalog = new ItemCatalog(data);
        var gear = new List<ItemInfo>();
        foreach (int code in catalog.EquipmentCodes())
        {
            ItemInfo item = catalog.Get(code);
            if (item != null && item.IsEquipment)
            {
                gear.Add(item);
            }
        }
        Console.WriteLine("装备总数 " + gear.Count + "(整库读取 " + watch.ElapsedMilliseconds + " 毫秒)");

        TownAtlas atlas = TownAtlas.Open(assets);
        var canvas = new RgbaCanvas(CardWidth, CardHeight);
        ClearCard(canvas);
        var shown = new List<int>();
        for (int job = 0; job < EquipRules.JobCount; job++)
        {
            if (opts.JobFilter >= 0 && opts.JobFilter != job)
            {
                continue;
            }
            shown.Add(job);
            CheckJob(assets, atlas, job, gear, outDir, canvas, shown.Count - 1, tally);
        }
        if (shown.Count > 0)
        {
            PngWriter.Write(Path.Combine(outDir, "contact.png"), CardWidth, CardHeight, canvas.Pixels);
            Console.WriteLine("已写 out/job-look/contact.png(上到下:站立、行走、奔跑;左到右:" + string.Join(",", shown) + " 号职业)");
        }
        if (opts.JobFilter < 0 || opts.JobFilter == 2)
        {
            DressedGunner(assets, gear, outDir, tally);
        }
        Console.WriteLine("核对 " + tally.Checks + " 项,失败 " + tally.Failures + " 项");
        Console.WriteLine(tally.Failures == 0 ? "全部通过" : "有 " + tally.Failures + " 项失败");
        return tally.Failures == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ 逐个职业

    private static void CheckJob(DnfAssets assets, TownAtlas atlas, int job, List<ItemInfo> gear, string outDir, RgbaCanvas contact, int column, Tally tally)
    {
        JobLook look = JobLook.For(job);
        tally.Check(look != null, "职业 " + job + " 没有外观描述");
        if (look == null)
        {
            return;
        }
        Console.WriteLine("职业 " + job + " " + look.JobTag);
        AvatarOutfit baseOutfit;
        try
        {
            baseOutfit = look.CreateBase(assets);
        }
        catch (DnfFormatException e)
        {
            tally.Check(false, "职业 " + job + " 基础外观读不出:" + e.Message);
            return;
        }
        int missing = 0;
        foreach (AvatarLayer layer in baseOutfit.Layers)
        {
            if (layer.ImagePath == null || !assets.TryGetFrame(layer.ImagePath, 0, out _))
            {
                missing++;
            }
        }
        Console.WriteLine("  基础外观:件数 " + baseOutfit.Items.Count + ",图层 " + baseOutfit.Layers.Count + ",缺图 " + missing + ",皮肤号 " + baseOutfit.SkinNumber
            + ",带武器 " + (HeroLook.WeaponPathOf(baseOutfit) != null ? "是" : "否"));
        tally.Check(baseOutfit.Layers.Count > 1, "职业 " + job + " 基础外观只有皮肤");
        tally.Check(missing == 0, "职业 " + job + " 基础外观缺 " + missing + " 张图");

        // 宿主同一个入口:联网非鬼剑士主角的城镇会话
        var world = new AtlasTownWorld(assets, atlas, FlowCheck.DefaultTown, withSplashes: false);
        bool accepted = world.UseJobLook(look);
        tally.Check(accepted, "职业 " + job + " 的城镇世界不接受这个职业外观");
        if (!accepted)
        {
            return;
        }
        IHeroSession session = world.Create(world.Start);
        tally.Check(session != null && session.Hero != null, "职业 " + job + " 没造出城镇主角");
        if (session?.Hero == null)
        {
            return;
        }
        TownHero hero = session.Hero;
        var projection = new TownProjection(0, 0);
        HeroMotion[] motions = { HeroMotion.Rest, HeroMotion.Move, HeroMotion.Dash };
        var perMotion = new StringBuilder();
        var frameSets = new int[motions.Length][];
        for (int row = 0; row < motions.Length; row++)
        {
            hero.Place(60 + ColumnPitch * column, 130 + RowPitch * row, false, motions[row], 0);
            List<SceneSprite> sprites = hero.Sprites(assets, projection);
            TownScene.Render(contact, sprites);
            perMotion.Append(' ').Append(motions[row]).Append('=').Append(sprites.Count.ToString(CultureInfo.InvariantCulture));
            tally.Check(hero.Motion == motions[row], "职业 " + job + " 的角色脚本没有 " + motions[row] + " 动作(实际 " + hero.Motion + ")");
            tally.Check(sprites.Count > 0, "职业 " + job + " 的 " + motions[row] + " 动作没有精灵");
            frameSets[row] = ImageFrames(assets, hero.CurrentAnimationPath);
        }
        Console.WriteLine("  城镇主角精灵数:" + perMotion.ToString().TrimStart());

        // 单人的站立图:机器核对"不是空图"
        var card = new RgbaCanvas(260, 260);
        ClearCard(card);
        hero.Place(130, 220, false, HeroMotion.Rest, 0);
        TownScene.Render(card, hero.Sprites(assets, projection));
        int pixels = CountHeroPixels(card);
        Console.WriteLine("  站立图主角像素 " + pixels);
        tally.Check(pixels >= MinHeroPixels, "职业 " + job + " 站立图主角像素只有 " + pixels);

        // 城镇整幅画面(主角在登录落脚点)
        hero.Place(hero.X, hero.Y, false, HeroMotion.Rest, 0);
        var frame = new RgbaCanvas(800, 600);
        frame.Clear(Background[0], Background[1], Background[2], 255);
        TownScene.Render(frame, session.Build(0));
        string file = "job" + job.ToString("D2", CultureInfo.InvariantCulture) + ".png";
        PngWriter.Write(Path.Combine(outDir, file), 800, 600, frame.Pixels);
        Console.WriteLine("  已写 out/job-look/" + file);

        ScanItems(assets, job, baseOutfit, gear, frameSets);
    }

    // ------------------------------------------------------------------ 这个职业能穿的武器与时装

    private static void ScanItems(DnfAssets assets, int job, AvatarOutfit baseOutfit, List<ItemInfo> gear, int[][] townFrames)
    {
        AvatarClass cls = baseOutfit.Class;
        var wardrobe = new AvatarWardrobe(assets, baseOutfit);
        int usable = 0, scriptMissing = 0, noBlock = 0, noLayers = 0, imageMissing = 0, showable = 0;
        int[] motionCount = new int[HeroLook.RequiredWeaponMotions.Length];
        int allMotions = 0;
        var visible = new int[townFrames.Length];
        var avUsable = new int[AvatarWardrobe.PartCount];
        var avShowable = new int[AvatarWardrobe.PartCount];
        foreach (ItemInfo item in gear)
        {
            if (!EquipRules.UsableBy(item, job))
            {
                continue;
            }
            if (item.Part == EquipmentParts.Weapon)
            {
                usable++;
                AvatarItem look = AvatarItem.Read(assets, cls, item.Path);
                if (look == null)
                {
                    scriptMissing++;
                }
                else if (!look.HasVariation)
                {
                    noBlock++;
                }
                else if (look.Layers.Count == 0)
                {
                    noLayers++;
                }
                else if (!HeroLook.HasShowableLayers(assets, look))
                {
                    imageMissing++;
                }
                else
                {
                    showable++;
                    for (int t = 0; t < townFrames.Length; t++)
                    {
                        if (HasPixelsIn(assets, look, townFrames[t]))
                        {
                            visible[t]++;
                        }
                    }
                    int have = 0;
                    for (int m = 0; m < HeroLook.RequiredWeaponMotions.Length; m++)
                    {
                        if (HeroLook.CanShow(assets, item, cls, new[] { HeroLook.RequiredWeaponMotions[m] }))
                        {
                            motionCount[m]++;
                            have++;
                        }
                    }
                    if (have == HeroLook.RequiredWeaponMotions.Length)
                    {
                        allMotions++;
                    }
                }
            }
            else if (EquipmentParts.IsAvatar(item.Part) && item.Part < AvatarWardrobe.PartCount)
            {
                avUsable[item.Part]++;
                AvatarItem look = AvatarItem.Read(assets, cls, item.Path);
                if (look != null && AvatarWardrobe.PartOf(look) == item.Part && wardrobe.CanShow(look))
                {
                    avShowable[item.Part]++;
                }
            }
        }
        var motionText = new StringBuilder();
        for (int m = 0; m < HeroLook.RequiredWeaponMotions.Length; m++)
        {
            motionText.Append(' ').Append(HeroLook.RequiredWeaponMotions[m].Replace(".ani", string.Empty)).Append('=').Append(motionCount[m].ToString(CultureInfo.InvariantCulture));
        }
        Console.WriteLine("  武器:能穿 " + usable + ",可显示 " + showable + "(脚本读不出 " + scriptMissing + ",无本职业块 " + noBlock + ",无图层 " + noLayers + ",缺图 " + imageMissing
            + "),可显示里各动作的动画有:" + motionText.ToString().TrimStart() + ",五个动作齐全 " + allMotions);
        Console.WriteLine("  可显示的武器里,城镇动作的画面上真有武器像素的:站立 " + visible[0] + ",行走 " + visible[1] + ",奔跑 " + visible[2]
            + "(0 表示这个职业的武器图片在城镇动作用到的帧上全是占位小图,城镇里看不到武器,只有攻击动作才有)");
        var parts = new StringBuilder();
        for (int p = 0; p < AvatarWardrobe.PartCount; p++)
        {
            parts.Append(' ').Append(p.ToString(CultureInfo.InvariantCulture)).Append(':').Append(avShowable[p].ToString(CultureInfo.InvariantCulture))
                .Append('/').Append(avUsable[p].ToString(CultureInfo.InvariantCulture));
        }
        Console.WriteLine("  时装(部位:可显示/能穿):" + parts.ToString().TrimStart());
    }

    // ------------------------------------------------------------------ 枪手:基础外观 / 穿上时装与武器

    private static void DressedGunner(DnfAssets assets, List<ItemInfo> gear, string outDir, Tally tally)
    {
        const int gunner = 2;
        JobLook look = JobLook.For(gunner);
        AvatarOutfit baseOutfit = look.CreateBase(assets);
        var wardrobe = new AvatarWardrobe(assets, baseOutfit);
        AvatarClass cls = baseOutfit.Class;
        var chosen = new List<ItemInfo>();
        var parts = new HashSet<int>();
        ItemInfo? weaponChoice = null;
        foreach (ItemInfo item in gear)
        {
            if (!EquipRules.UsableBy(item, gunner))
            {
                continue;
            }
            if (item.Part == EquipmentParts.Weapon && weaponChoice == null)
            {
                if (OnlineLook.TryReadWeapon(assets, cls, item.Path, out _))
                {
                    weaponChoice = item;
                }
            }
            else if (item.Part >= 0 && item.Part < AvatarWardrobe.SkinPart && !parts.Contains(item.Part)
                && OnlineLook.TryReadAvatar(assets, wardrobe, item.Path, item.Part, out AvatarItem candidate)
                && candidate.Layers.Any(l => baseOutfit.Layers.All(b => b.ImagePath != l.ImagePath)))
            {
                // 每个部位取编号最小的、画得出来且图片与基础外观不同的一件(皮肤与灵气不选:皮肤只换肤色、灵气没有图层)
                parts.Add(item.Part);
                chosen.Add(item);
            }
        }
        Console.WriteLine("枪手穿搭:选到时装 " + chosen.Count + " 件(部位 " + string.Join(",", parts.OrderBy(p => p)) + "),武器 " + (weaponChoice != null ? "1 把" : "没找到"));
        tally.Check(weaponChoice != null, "枪手找不到一把画得出来的武器");
        tally.Check(chosen.Count > 0, "枪手找不到一件画得出来的时装");
        var items = new List<ItemInfo>(chosen);
        if (weaponChoice != null)
        {
            items.Add(weaponChoice);
        }
        AvatarOutfit dressed = OnlineLook.Dress(assets, baseOutfit, gunner, items, out OnlineLookReport report);
        Console.WriteLine("  穿搭对账:" + report);
        tally.Check(report.Weapon == (weaponChoice != null ? OnlineWeaponLook.Shown : OnlineWeaponLook.None), "枪手武器没穿上:" + OnlineLookReport.WeaponToken(report.Weapon));
        tally.Check(report.AvatarsShown == chosen.Count && report.AvatarsSkipped == 0, "枪手时装没全穿上:" + report);
        tally.Check(dressed.Layers.Count > baseOutfit.Layers.Count, "穿搭后图层数没有比基础外观多(" + dressed.Layers.Count + " 对 " + baseOutfit.Layers.Count + ")");

        // 对照图:左基础外观、右穿搭
        JobLook gunnerLook = look;
        var world = new AtlasTownWorld(assets, TownAtlas.Open(assets), FlowCheck.DefaultTown, withSplashes: false);
        tally.Check(world.UseJobLook(gunnerLook), "枪手的城镇世界不接受职业外观");
        TownHero hero = world.Create(world.Start).Hero;
        var projection = new TownProjection(0, 0);
        var canvas = new RgbaCanvas(480, 260);
        ClearCard(canvas);

        // 站立动画里武器图片大多数帧是占位小图:取第一次真有武器像素的那一刻,左右两边用同一个时刻对比
        long restMs = 0;
        if (weaponChoice != null && OnlineLook.TryReadWeapon(assets, cls, weaponChoice.Path, out AvatarItem weaponItem))
        {
            hero.Place(120, 220, false, HeroMotion.Rest, 0);
            restMs = WeaponVisibleAtMs(assets, weaponItem, hero.CurrentAnimationPath);
        }
        Console.WriteLine("  对照图用站立动画的第 " + restMs + " 毫秒(0 表示动画里没有武器像素,或第一帧就有)");
        hero.Outfit = baseOutfit;
        hero.Place(120, 220, false, HeroMotion.Rest, restMs);
        List<SceneSprite> baseSprites = hero.Sprites(assets, projection);
        TownScene.Render(canvas, baseSprites);
        int basePixels = CountHeroPixels(canvas);
        hero.Outfit = dressed;
        hero.Place(360, 220, false, HeroMotion.Rest, restMs);
        List<SceneSprite> dressedSprites = hero.Sprites(assets, projection);
        TownScene.Render(canvas, dressedSprites);
        int bothPixels = CountHeroPixels(canvas);
        PngWriter.Write(Path.Combine(outDir, "gunner-dressed.png"), 480, 260, canvas.Pixels);
        Console.WriteLine("  已写 out/job-look/gunner-dressed.png(左基础外观 " + basePixels + " 像素/" + baseSprites.Count + " 个精灵,右穿搭后共 " + (bothPixels - basePixels) + " 像素/" + dressedSprites.Count + " 个精灵)");
        tally.Check(bothPixels - basePixels >= MinHeroPixels, "穿搭后的枪手像素太少");
        tally.Check(weaponChoice == null || dressedSprites.Count > baseSprites.Count, "穿搭后站立画面的精灵数没有比基础外观多(武器没画出来):" + dressedSprites.Count + " 对 " + baseSprites.Count);

        SelectScreenGunner(assets, items, outDir, tally);
    }

    // 选角界面:同一个枪手,服务端角色列表里带这些装备记录 → 头像穿上它们(CharacterSelectScene.ForOnline)
    private static void SelectScreenGunner(DnfAssets assets, List<ItemInfo> items, string outDir, Tally tally)
    {
        const int gunner = 2;
        var equips = new List<OnlineCharacterEquip>();
        foreach (ItemInfo item in items)
        {
            equips.Add(new OnlineCharacterEquip((byte)item.Part, (uint)item.Code, 0, 0, 0, 0));
        }
        CharacterSlot bare = OnlineCharacterRoster.SlotOf(Entry(gunner, null), 0);
        CharacterSlot dressed = OnlineCharacterRoster.SlotOf(Entry(gunner, equips), 1);
        CharacterSelectScene scene = CharacterSelectScene.ForOnline(assets);
        var canvas = new RgbaCanvas(480, 260);
        ClearCard(canvas);
        IReadOnlyList<SceneSprite> bareSprites = scene.Avatars.Pose(bare, 0, 120, 220);
        IReadOnlyList<SceneSprite> dressedSprites = scene.Avatars.Pose(dressed, 0, 360, 220);
        TownScene.Render(canvas, bareSprites);
        int barePixels = CountHeroPixels(canvas);
        TownScene.Render(canvas, dressedSprites);
        int bothPixels = CountHeroPixels(canvas);
        PngWriter.Write(Path.Combine(outDir, "gunner-select.png"), 480, 260, canvas.Pixels);
        Console.WriteLine("选角头像:基础外观精灵 " + bareSprites.Count + "(" + barePixels + " 像素),穿搭后精灵 " + dressedSprites.Count + "(" + (bothPixels - barePixels) + " 像素)");
        Console.WriteLine("  已写 out/job-look/gunner-select.png(左没有装备记录、右带 " + equips.Count + " 条装备记录)");
        tally.Check(bareSprites.Count > 0, "选角头像:没有装备记录的枪手没有头像");
        tally.Check(dressedSprites.Count > bareSprites.Count, "选角头像:穿搭后精灵数没有变多(" + dressedSprites.Count + " 对 " + bareSprites.Count + ")");
        tally.Check(bothPixels - barePixels >= MinHeroPixels, "选角头像:穿搭后的像素太少");
    }

    private static OnlineCharacterEntry Entry(int job, IEnumerable<OnlineCharacterEquip>? equips)
    {
        byte[] name = Encoding.ASCII.GetBytes("Hero900");
        return new OnlineCharacterEntry(900, name, 0, (byte)job, 0, 30, 0, 0, equips, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
    }

    // 一个动画里每一帧用到的图片帧号(去重、从小到大)
    private static int[] ImageFrames(DnfAssets assets, string animationPath)
    {
        AniFile? ani = assets.LoadAni(animationPath);
        if (ani == null)
        {
            return Array.Empty<int>();
        }
        var set = new SortedSet<int>();
        foreach (AniFrame frame in ani.Frames)
        {
            set.Add(frame.FrameIndex);
        }
        return set.ToArray();
    }

    // 动画里第一次出现这把武器像素的时刻(毫秒,从动画开头算);没有时返回 0
    private static long WeaponVisibleAtMs(DnfAssets assets, AvatarItem weapon, string animationPath)
    {
        AniFile? ani = assets.LoadAni(animationPath);
        if (ani == null)
        {
            return 0;
        }
        long start = 0;
        foreach (AniFrame frame in ani.Frames)
        {
            if (HasPixelsIn(assets, weapon, new[] { frame.FrameIndex }))
            {
                return start;
            }
            start += frame.DelayMs;
        }
        return 0;
    }

    // 这件武器的某个图层在这些图片帧上有没有像素(与 AvatarOutfit.SpritesAt 的判据一致:帧在、有宽高、不是空白占位)
    private static bool HasPixelsIn(DnfAssets assets, AvatarItem weapon, int[] frames)
    {
        foreach (AvatarLayer layer in weapon.Layers)
        {
            if (layer.ImagePath == null)
            {
                continue;
            }
            foreach (int frame in frames)
            {
                if (assets.TryGetFrame(layer.ImagePath, frame, out SpriteFrame sprite) && sprite.Width > 0 && sprite.Height > 0 && !sprite.IsBlank)
                {
                    return true;
                }
            }
        }
        return false;
    }

    // ------------------------------------------------------------------ 画布小工具

    private static void ClearCard(RgbaCanvas canvas)
    {
        canvas.Clear(Background[0], Background[1], Background[2], Background[3]);
    }

    /// <summary>画布上与背景色不同的像素数。</summary>
    private static int CountHeroPixels(RgbaCanvas canvas)
    {
        int count = 0;
        byte[] px = canvas.Pixels;
        for (int o = 0; o + 3 < px.Length; o += 4)
        {
            if (px[o] != Background[0] || px[o + 1] != Background[1] || px[o + 2] != Background[2])
            {
                count++;
            }
        }
        return count;
    }
}
