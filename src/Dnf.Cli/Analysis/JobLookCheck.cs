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
/// 枪手(2)与女枪手(5)各一套穿搭样张:槽 0 到 9 各取数据里第一件读得通的真实脚本(槽 8 皮肤换的是皮肤号、槽 9 灵气没有换装图层,都单独核对)
/// 加一把武器,逐槽单独穿与全套的 2 倍放大分格图(<c>gunner-parts.png</c>、<c>atgunner-parts.png</c>)、基础外观与全套的对照(<c>*-dressed.png</c>)、
/// 选角界面里同一个职业的头像对照(<c>*-select.png</c>);并核对"宿主城镇的路径(联网主角进度 + 职业装扮会话)与一次性穿搭逐像素一致"。
/// 机器可核对的"不是空图":每张图里主角像素超过下限;任何一项不满足就以退出码 1 结束。
/// 物品只按部位、数量与成败统计,不打印名字与路径;件数来自本机数据,只在终端看,不要抄进入库的文件。
/// 每个职业的"时装(部位:可显示/能穿)"一行之后(S-4)还有一段"整库原因直方图":时装部位 0 到 9 的全部装备(不限这个职业能穿的)逐件问
/// <see cref="OnlineLook.DiagnoseAvatar"/> 卡在哪一关,按部位与原因数件数(统计与排版见 <see cref="AvatarSkipHistogram"/>),并核对它与 <see cref="OnlineLook.TryReadAvatar"/> 的结论逐件一致。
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
            DressedJob(assets, gear, 2, "gunner", outDir, tally);
        }
        if (opts.JobFilter < 0 || opts.JobFilter == 5)
        {
            DressedJob(assets, gear, 5, "atgunner", outDir, tally);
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

        ScanItems(assets, job, baseOutfit, gear, frameSets, tally);
    }

    // ------------------------------------------------------------------ 这个职业能穿的武器与时装

    private static void ScanItems(DnfAssets assets, int job, AvatarOutfit baseOutfit, List<ItemInfo> gear, int[][] townFrames, Tally tally)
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

        // S-4:整库原因直方图。上面"能穿"是按本职业筛过的;真服下发的时装不一定在这个集合里,所以这里把时装部位 0 到 9 的全部装备都问一遍诊断
        // (OnlineLook.DiagnoseAvatar:每件卡在哪一关),按部位与原因数件数,"没有本职业块"的再按"哪些职业有块"分组。
        // 同时核对"诊断说画得出来 ⇔ OnlineLook.TryReadAvatar 读得出"整库一件也不会对不上。只有部位、原因词与件数,不打印名字与路径。
        AvatarSkipHistogram why = LibraryReasons(assets, wardrobe, gear);
        foreach (string line in why.Lines())
        {
            Console.WriteLine(line);
        }
        string? mismatch = MismatchFailure(job, why);
        tally.Check(mismatch == null, mismatch ?? string.Empty);
    }

    /// <summary>
    /// 整库原因直方图的取数(S-4,从 <see cref="ScanItems"/> 里拆出来,好用合成数据直接测):<paramref name="gear"/> 里时装部位 0 到 9 的装备(武器与别的部位的装备不算,
    /// 也不限这个职业能穿的)逐件问 <see cref="OnlineLook.DiagnoseAvatar"/> 卡在哪一关,并核对它与 <see cref="OnlineLook.TryReadAvatar"/> 的结论一致。
    /// </summary>
    internal static AvatarSkipHistogram LibraryReasons(DnfAssets assets, AvatarWardrobe wardrobe, IEnumerable<ItemInfo> gear)
    {
        var avatars = new List<(int Part, string Path)>();
        foreach (ItemInfo item in gear)
        {
            if (EquipmentParts.IsAvatar(item.Part))
            {
                avatars.Add((item.Part, item.Path));
            }
        }
        return AvatarSkipHistogram.Scan(assets, wardrobe, avatars);
    }

    /// <summary>诊断与 <see cref="OnlineLook.TryReadAvatar"/> 有对不上的件时的失败说明(只有职业号与件数);整库一致返回 null。</summary>
    internal static string? MismatchFailure(int job, AvatarSkipHistogram why)
    {
        return why.Mismatches == 0
            ? null
            : "职业 " + job + " 的时装诊断(DiagnoseAvatar)与 TryReadAvatar 在 " + why.Offered + " 件里有 " + why.Mismatches + " 件结论不一致";
    }

    // ------------------------------------------------------------------ 枪手(2)与女枪手(5):基础外观 / 槽 0..9 各一件真实时装 / 一把武器 / 全套

    /// <summary>槽位的叫法(只用在终端输出里;槽 8 是皮肤:换皮肤号而不是穿一件;槽 9 是灵气:没有换装图层)。</summary>
    private static readonly string[] PartNames = { "帽子", "头发", "脸", "上衣", "裤子", "鞋", "胸(项链)", "腰带", "皮肤", "灵气", "武器" };

    private const int SheetColumns = 5;
    private const int CellWidth = 140;
    private const int CellHeight = 180;
    private const int CellScale = 2;
    private const int CellGap = 6;

    /// <summary>某一槽挑出来的一件(<see cref="Item"/> 为 null 表示数据里这个职业这个槽没有能读通的)。</summary>
    private sealed class PartPick
    {
        public PartPick(int part, ItemInfo? item, int candidates, int tried, string note, bool visible)
        {
            Part = part;
            Item = item;
            Candidates = candidates;
            Tried = tried;
            Note = note;
            Visible = visible;
        }

        public int Part { get; }
        public ItemInfo? Item { get; }
        public int Candidates { get; }
        public int Tried { get; }
        public string Note { get; }

        /// <summary>穿上后站立画面真有变化(皮肤、武器按读通算);为 false 时只是第一件读得通的。</summary>
        public bool Visible { get; }
    }

    private static void DressedJob(DnfAssets assets, List<ItemInfo> gear, int job, string name, string outDir, Tally tally)
    {
        JobLook look = JobLook.For(job)!;
        AvatarOutfit baseOutfit = look.CreateBase(assets);
        var wardrobe = new AvatarWardrobe(assets, baseOutfit);
        AvatarClass cls = baseOutfit.Class;
        Console.WriteLine("---- 职业 " + job + " 穿搭样张(" + name + ")");

        // 渲染用的主角:与宿主同一个入口造出来的城镇主角
        var world = new AtlasTownWorld(assets, TownAtlas.Open(assets), FlowCheck.DefaultTown, withSplashes: false);
        tally.Check(world.UseJobLook(look), "职业 " + job + " 的城镇世界不接受职业外观");
        TownHero hero = world.Create(world.Start).Hero;
        var projection = new TownProjection(0, 0);

        // 武器先挑(第一把读得通的):站立动画里武器图片大多数帧是占位小图,取第一次真有武器像素的那一刻,所有格子用同一个时刻对比
        PartPick weaponPick = ChoosePart(assets, gear, job, baseOutfit, wardrobe, EquipmentParts.Weapon, null);
        long restMs = 0;
        if (weaponPick.Item != null && OnlineLook.TryReadWeapon(assets, cls, weaponPick.Item.Path, out AvatarItem weaponItem))
        {
            hero.Place(70, 150, false, HeroMotion.Rest, 0);
            restMs = WeaponVisibleAtMs(assets, weaponItem, hero.CurrentAnimationPath);
        }
        Console.WriteLine("  样张用站立动画的第 " + restMs + " 毫秒(0 表示动画里没有武器像素,或第一帧就有)");
        Shot baseShot = Take(assets, hero, projection, baseOutfit, restMs);
        var cells = new List<RgbaCanvas> { baseShot.Canvas };

        // 每个槽(0 到 10)取编号最小的、读得通的一件;时装优先挑"穿上后站立画面真有变化"的(挑不到就取第一件读得通且图片与基础外观不同的)
        var picks = new List<PartPick>();
        for (int part = 0; part <= EquipmentParts.Weapon; part++)
        {
            PartPick pick = part == EquipmentParts.Weapon
                ? weaponPick
                : ChoosePart(assets, gear, job, baseOutfit, wardrobe, part, item =>
                {
                    AvatarOutfit trial = OnlineLook.Dress(assets, baseOutfit, job, new[] { item }, out _);
                    return DiffPixels(baseShot.Canvas, Take(assets, hero, projection, trial, restMs).Canvas) > 0;
                });
            picks.Add(pick);
            Console.WriteLine("  槽 " + part + " " + PartNames[part] + ":" + (pick.Item != null ? "选到(" + pick.Candidates + " 件候选里试到第 " + pick.Tried + " 件" + (pick.Visible ? ",穿上后画面有变化" : ",穿上后画面无变化") + ")" : "没选到(" + pick.Candidates + " 件候选)") + (pick.Note.Length > 0 ? ";" + pick.Note : string.Empty));
        }
        PartPick auraPick = picks[EquipmentParts.AuroraAvatar];
        PartPick skinPick = picks[AvatarWardrobe.SkinPart];
        for (int part = 0; part < AvatarWardrobe.SkinPart; part++)
        {
            tally.Check(picks[part].Item != null, "职业 " + job + " 槽 " + part + "(" + PartNames[part] + ")找不到一件读得通的时装");
        }
        tally.Check(skinPick.Item != null, "职业 " + job + " 找不到一件能换肤色的皮肤");
        tally.Check(auraPick.Candidates > 0, "职业 " + job + " 数据里没有灵气");
        if (job == 2)
        {
            tally.Check(weaponPick.Item != null, "枪手找不到一把画得出来的武器");
        }

        // 逐槽单独穿:对账、与基础外观的图层与画面差异
        foreach (PartPick pick in picks)
        {
            if (pick.Item == null)
            {
                continue;
            }
            AvatarOutfit single = OnlineLook.Dress(assets, baseOutfit, job, new[] { pick.Item }, out OnlineLookReport one);
            Shot shot = Take(assets, hero, projection, single, restMs);
            int diff = DiffPixels(baseShot.Canvas, shot.Canvas);
            bool layersChanged = !LayerPaths(single).SequenceEqual(LayerPaths(baseOutfit)) || single.SkinNumber != baseOutfit.SkinNumber;
            bool drawn = diff > 0 || shot.Sprites != baseShot.Sprites;   // 进了精灵列表(被更靠前的图层完全盖住时画面不变,但精灵多了)
            Console.WriteLine("  单独穿槽 " + pick.Part + " " + PartNames[pick.Part] + ":对账 " + one + ",图层 " + baseOutfit.Layers.Count + "→" + single.Layers.Count + ",皮肤号 " + baseOutfit.SkinNumber + "→" + single.SkinNumber
                + ",精灵 " + baseShot.Sprites + "→" + shot.Sprites + ",与基础外观相差 " + diff + " 像素" + (layersChanged && diff == 0 ? "(这一件在站立画面上被别的图层盖住或只有很小的底层)" : string.Empty));
            if (pick.Part == EquipmentParts.Weapon)
            {
                tally.Check(one.Weapon == OnlineWeaponLook.Shown, "职业 " + job + " 单独穿武器没穿上:" + OnlineLookReport.WeaponToken(one.Weapon));
                tally.Check(diff > 0, "职业 " + job + " 单独穿武器后画面没有变化");
            }
            else if (pick.Part == EquipmentParts.AuroraAvatar)
            {
                // 灵气脚本没有 [variation]:衣柜整件跳过并计数,画面与图层都不该变
                tally.Check(one.AvatarsWanted == 1 && one.AvatarsShown == 0 && one.AvatarsSkipped == 1, "职业 " + job + " 灵气没有按“跳过并计数”处理:" + one);
                tally.Check(!layersChanged && diff == 0, "职业 " + job + " 灵气跳过后画面还是变了(" + diff + " 像素)");
            }
            else
            {
                tally.Check(one.AvatarsWanted == 1 && one.AvatarsShown == 1, "职业 " + job + " 槽 " + pick.Part + " 单独穿没穿上:" + one);
                tally.Check(layersChanged, "职业 " + job + " 槽 " + pick.Part + " 穿上后图层没有变化");
                tally.Check(drawn, "职业 " + job + " 槽 " + pick.Part + " 穿上后站立画面上没有这一件(精灵数与像素都没变)");
                if (pick.Part == AvatarWardrobe.SkinPart)
                {
                    // 皮肤:换的是皮肤号,身体图跟着换(不是多一个图层)
                    tally.Check(single.SkinNumber != baseOutfit.SkinNumber && single.Layers.Count == baseOutfit.Layers.Count && diff > 0, "职业 " + job + " 皮肤没有只换皮肤号:" + baseOutfit.SkinNumber + "→" + single.SkinNumber);
                }
            }
            cells.Add(shot.Canvas);
        }

        // 全套:槽 0..9 与武器一起穿(= 联网城镇里主角真会穿的)
        var all = new List<ItemInfo>();
        foreach (PartPick pick in picks)
        {
            if (pick.Item != null)
            {
                all.Add(pick.Item);
            }
        }
        AvatarOutfit dressed = OnlineLook.Dress(assets, baseOutfit, job, all, out OnlineLookReport full);
        int avatarPicked = all.Count(i => i.Part != EquipmentParts.Weapon);
        int auraSkipped = auraPick.Item != null && !OnlineLook.TryReadAvatar(assets, wardrobe, auraPick.Item.Path, EquipmentParts.AuroraAvatar, out _) ? 1 : 0;
        Console.WriteLine("  全套对账:" + full + "(时装 " + avatarPicked + " 件,其中灵气按设计跳过 " + auraSkipped + " 件)");
        tally.Check(full.AvatarsWanted == avatarPicked, "职业 " + job + " 全套的时装件数对不上:" + full);
        tally.Check(full.AvatarsSkipped == auraSkipped, "职业 " + job + " 全套跳过的件数不是灵气那一件:" + full);
        tally.Check(weaponPick.Item == null ? full.Weapon == OnlineWeaponLook.None : full.Weapon == OnlineWeaponLook.Shown, "职业 " + job + " 全套的武器去向不对:" + OnlineLookReport.WeaponToken(full.Weapon));
        Shot fullShot = Take(assets, hero, projection, dressed, restMs);
        cells.Add(fullShot.Canvas);
        int fullDiff = DiffPixels(baseShot.Canvas, fullShot.Canvas);
        tally.Check(fullDiff >= MinHeroPixels / 4, "职业 " + job + " 全套与基础外观几乎没有差别(" + fullDiff + " 像素)");

        WriteSheet(Path.Combine(outDir, name + "-parts.png"), cells);
        Console.WriteLine("  已写 out/job-look/" + name + "-parts.png(" + cells.Count + " 格,每行 " + SheetColumns + " 格,2 倍放大;顺序:基础外观"
            + string.Concat(picks.Where(p => p.Item != null).Select(p => "、" + PartNames[p.Part])) + "、全套)");

        // 一对对照图(基础外观 / 全套),与上一版同名同尺寸
        WritePair(assets, hero, projection, baseOutfit, dressed, restMs, Path.Combine(outDir, name + "-dressed.png"), job, tally);

        // 宿主城镇的路径(进度 + 装扮会话)与"一次性穿搭"是不是同一个结果
        InTownPath(assets, look, hero, projection, all, dressed, restMs, job, tally);

        SelectScreenJob(assets, job, name, all, outDir, tally);
    }

    // visible 不为空时:时装优先取"穿上后画面有变化"的第一件;没有就退回第一件读得通且图片与基础外观不同的
    private static PartPick ChoosePart(DnfAssets assets, List<ItemInfo> gear, int job, AvatarOutfit baseOutfit, AvatarWardrobe wardrobe, int part, Func<ItemInfo, bool>? visible)
    {
        AvatarClass cls = baseOutfit.Class;
        int candidates = 0;
        int tried = 0;
        int firstTried = 0;
        ItemInfo? firstCandidate = null;   // 该槽的第一件物品(灵气用)
        ItemInfo? firstReadable = null;    // 第一件读得通(且与基础外观不同)的
        foreach (ItemInfo item in gear)
        {
            if (item.Part != part || !EquipRules.UsableBy(item, job))
            {
                continue;
            }
            candidates++;
            tried++;
            firstCandidate ??= item;
            if (part == EquipmentParts.Weapon)
            {
                if (OnlineLook.TryReadWeapon(assets, cls, item.Path, out _))
                {
                    return new PartPick(part, item, candidates, tried, string.Empty, true);
                }
                continue;
            }
            if (!OnlineLook.TryReadAvatar(assets, wardrobe, item.Path, part, out AvatarItem candidate))
            {
                continue;
            }
            if (part == AvatarWardrobe.SkinPart)
            {
                // 皮肤没有图层:要换了皮肤号才看得出
                if (candidate.AvatarNumber != baseOutfit.SkinNumber)
                {
                    return new PartPick(part, item, candidates, tried, "皮肤号 " + baseOutfit.SkinNumber + "→" + candidate.AvatarNumber, true);
                }
                continue;
            }
            if (!candidate.Layers.Any(l => baseOutfit.Layers.All(b => b.ImagePath != l.ImagePath)))
            {
                continue;
            }
            if (firstReadable == null)
            {
                firstReadable = item;
                firstTried = tried;
            }
            if (visible == null || visible(item))
            {
                return new PartPick(part, item, candidates, tried, string.Empty, true);
            }
        }
        if (firstReadable != null)
        {
            return new PartPick(part, firstReadable, candidates, firstTried, "没有一件穿上后站立画面有变化,取第一件读得通的", false);
        }
        if (part == EquipmentParts.AuroraAvatar && firstCandidate != null)
        {
            // 灵气脚本没有换装块:取第一件,期望"读不通、被跳过并计数"
            return new PartPick(part, firstCandidate, candidates, tried, "灵气脚本没有 [variation],按设计跳过并计数", false);
        }
        return new PartPick(part, null, candidates, tried, candidates == 0 ? "数据里这个职业这个槽没有物品" : "候选都读不通或与基础外观画面相同", false);
    }

    private static IEnumerable<string?> LayerPaths(AvatarOutfit outfit)
    {
        return outfit.Layers.Select(l => l.ImagePath);
    }

    /// <summary>一格画面:单人画布与它用到的精灵个数。</summary>
    private readonly struct Shot
    {
        public Shot(RgbaCanvas canvas, int sprites)
        {
            Canvas = canvas;
            Sprites = sprites;
        }

        public RgbaCanvas Canvas { get; }
        public int Sprites { get; }
    }

    // 一个格子:这套外观在站立动画 ms 时刻的单人画面
    private static Shot Take(DnfAssets assets, TownHero hero, TownProjection projection, AvatarOutfit outfit, long ms)
    {
        var canvas = new RgbaCanvas(CellWidth, CellHeight);
        ClearCard(canvas);
        hero.Outfit = outfit;
        hero.Place(CellWidth / 2, CellHeight - 30, false, HeroMotion.Rest, ms);
        List<SceneSprite> sprites = hero.Sprites(assets, projection);
        TownScene.Render(canvas, sprites);
        return new Shot(canvas, sprites.Count);
    }

    private static int DiffPixels(RgbaCanvas a, RgbaCanvas b)
    {
        int count = 0;
        for (int o = 0; o + 3 < a.Pixels.Length && o + 3 < b.Pixels.Length; o += 4)
        {
            if (a.Pixels[o] != b.Pixels[o] || a.Pixels[o + 1] != b.Pixels[o + 1] || a.Pixels[o + 2] != b.Pixels[o + 2])
            {
                count++;
            }
        }
        return count;
    }

    // 把若干格子 2 倍放大排成一张图(每行 SheetColumns 格)
    private static void WriteSheet(string path, List<RgbaCanvas> cells)
    {
        int rows = (cells.Count + SheetColumns - 1) / SheetColumns;
        int pitchX = CellWidth * CellScale + CellGap;
        int pitchY = CellHeight * CellScale + CellGap;
        var sheet = new RgbaCanvas(pitchX * SheetColumns + CellGap, pitchY * rows + CellGap);
        sheet.Clear(96, 96, 96, 255);
        for (int i = 0; i < cells.Count; i++)
        {
            int ox = CellGap + (i % SheetColumns) * pitchX;
            int oy = CellGap + (i / SheetColumns) * pitchY;
            RgbaCanvas cell = cells[i];
            for (int y = 0; y < cell.Height * CellScale; y++)
            {
                for (int x = 0; x < cell.Width * CellScale; x++)
                {
                    int s = ((y / CellScale) * cell.Width + x / CellScale) * 4;
                    int d = ((oy + y) * sheet.Width + ox + x) * 4;
                    Buffer.BlockCopy(cell.Pixels, s, sheet.Pixels, d, 4);
                }
            }
        }
        PngWriter.Write(path, sheet.Width, sheet.Height, sheet.Pixels);
    }

    // 对照图:左基础外观、右穿搭(480×260,与上一版同名)
    private static void WritePair(DnfAssets assets, TownHero hero, TownProjection projection, AvatarOutfit baseOutfit, AvatarOutfit dressed, long restMs, string path, int job, Tally tally)
    {
        var canvas = new RgbaCanvas(480, 260);
        ClearCard(canvas);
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
        PngWriter.Write(path, 480, 260, canvas.Pixels);
        Console.WriteLine("  已写 out/job-look/" + Path.GetFileName(path) + "(左基础外观 " + basePixels + " 像素/" + baseSprites.Count + " 个精灵,右全套共 " + (bothPixels - basePixels) + " 像素/" + dressedSprites.Count + " 个精灵)");
        tally.Check(bothPixels - basePixels >= MinHeroPixels, "职业 " + job + " 全套后的像素太少");
        tally.Check(dressedSprites.Count > baseSprites.Count, "职业 " + job + " 全套后站立画面的精灵数没有比基础外观多:" + dressedSprites.Count + " 对 " + baseSprites.Count);
    }

    // 宿主城镇的路径:联网主角进度(服务端的槽 10 武器与槽 0..9 时装)→ 职业装扮会话 → 同步到城镇主角,与一次性穿搭(OnlineLook.Dress)逐像素一致
    private static void InTownPath(DnfAssets assets, JobLook look, TownHero hero, TownProjection projection, List<ItemInfo> all, AvatarOutfit expected, long restMs, int job, Tally tally)
    {
        var worn = new List<OnlineItemSlotEntry>();
        var avatars = new List<OnlineItemSlotEntry>();
        foreach (ItemInfo item in all)
        {
            var entry = new OnlineItemSlotEntry((ushort)item.Part, (uint)item.Code);
            if (item.Part == EquipmentParts.Weapon)
            {
                worn.Add(entry);
            }
            else
            {
                avatars.Add(entry);
            }
        }
        var sync = new OnlineItemSyncData(false, 0, null, null, worn, false, true, wornAvatars: avatars);
        OnlineHeroProfile profile = OnlineHeroProfile.FromEntry(Entry(job, null), 0);
        HeroProgress progress = HeroProgress.CreateForOnlineHero(assets, profile, sync);
        tally.Check(progress != null, "职业 " + job + " 的联网主角进度没造出来");
        if (progress == null)
        {
            return;
        }
        AvatarSession session = AvatarSession.ForJob(assets, progress, look);
        tally.Check(session.Ready, "职业 " + job + " 的装扮会话没就绪");
        if (!session.Ready)
        {
            return;
        }
        session.Sync(hero);
        OnlineLookReport report = session.LookReport ?? default;
        Console.WriteLine("  城镇路径对账:" + report + ";装备栏里的武器 " + (progress.WornWeaponPath != null ? "有" : "没有") + ",时装清单 " + progress.OnlineAvatarItems.Count + " 件");
        RgbaCanvas viaTown = Take(assets, hero, projection, hero.Outfit, restMs).Canvas;
        RgbaCanvas viaDress = Take(assets, hero, projection, expected, restMs).Canvas;
        int diff = DiffPixels(viaTown, viaDress);
        Console.WriteLine("  城镇路径与一次性穿搭相差 " + diff + " 像素,图层 " + hero.Outfit.Layers.Count + " 对 " + expected.Layers.Count);
        tally.Check(diff == 0, "职业 " + job + " 城镇路径的画面与一次性穿搭不同(" + diff + " 像素)");
        tally.Check(LayerPaths(hero.Outfit).SequenceEqual(LayerPaths(expected)), "职业 " + job + " 城镇路径的图层与一次性穿搭不同");
        tally.Check(hero.Outfit.SkinNumber == expected.SkinNumber, "职业 " + job + " 城镇路径的皮肤号与一次性穿搭不同");
    }

    // 选角界面:同一个职业,服务端角色列表里带这些装备记录 → 头像穿上它们(CharacterSelectScene.ForOnline)
    private static void SelectScreenJob(DnfAssets assets, int job, string name, List<ItemInfo> items, string outDir, Tally tally)
    {
        var equips = new List<OnlineCharacterEquip>();
        foreach (ItemInfo item in items)
        {
            equips.Add(new OnlineCharacterEquip((byte)item.Part, (uint)item.Code, 0, 0, 0, 0));
        }
        CharacterSlot bare = OnlineCharacterRoster.SlotOf(Entry(job, null), 0);
        CharacterSlot dressed = OnlineCharacterRoster.SlotOf(Entry(job, equips), 1);
        CharacterSelectScene scene = CharacterSelectScene.ForOnline(assets);
        var canvas = new RgbaCanvas(480, 260);
        ClearCard(canvas);
        IReadOnlyList<SceneSprite> bareSprites = scene.Avatars.Pose(bare, 0, 120, 220);
        IReadOnlyList<SceneSprite> dressedSprites = scene.Avatars.Pose(dressed, 0, 360, 220);
        TownScene.Render(canvas, bareSprites);
        int barePixels = CountHeroPixels(canvas);
        TownScene.Render(canvas, dressedSprites);
        int bothPixels = CountHeroPixels(canvas);
        PngWriter.Write(Path.Combine(outDir, name + "-select.png"), 480, 260, canvas.Pixels);
        Console.WriteLine("  选角头像:基础外观精灵 " + bareSprites.Count + "(" + barePixels + " 像素),穿搭后精灵 " + dressedSprites.Count + "(" + (bothPixels - barePixels) + " 像素)");
        Console.WriteLine("  已写 out/job-look/" + name + "-select.png(左没有装备记录、右带 " + equips.Count + " 条装备记录)");
        tally.Check(bareSprites.Count > 0, "选角头像:没有装备记录的职业 " + job + " 没有头像");
        tally.Check(dressedSprites.Count > bareSprites.Count, "选角头像:职业 " + job + " 穿搭后精灵数没有变多(" + dressedSprites.Count + " 对 " + bareSprites.Count + ")");
        tally.Check(bothPixels - barePixels >= MinHeroPixels, "选角头像:职业 " + job + " 穿搭后的像素太少");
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
