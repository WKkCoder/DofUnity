using Dnf.Data;
using Dnf.Game;
using Dnf.Play;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Cli.Analysis;

/// <summary>
/// skill-check 的第 11 项检查(阶段 2a 跨职业状态族配方与作用域隔离):
/// - 验证 <see cref="SkillRecipes.AllJobBuffs"/>、<see cref="SkillRecipes.AllJobGuards"/>、<see cref="SkillRecipes.AllJobThrows"/>
///   覆盖到的全部职业在真实 PVF 中的角色脚本、技能目录、动作帧(无攻击框/有攻击框)、被动对象、逐级 [static data] 与 [level info] 列、
///   以及 <see cref="HeroSkills.Create(GameData, CharacterDef, int, SkillBook, SkillRecipes)"/> 建槽与阶段机参数完全读得通;
/// - 验证全职业间编号碰撞隔离:非首职业不误继承首职业专属手写技与首职业局部配方表,但全职业均共享 5 项基类能力(后跳/倒地起身/3 个基类增益);
///   "这个职业自己登记过的号"包括增益、防御姿态、投掷三张作用域表、神枪手线 M5a 起的普通配方表 <see cref="SkillRecipes.AllJobRecipes"/>
///   与 M5c-1 起的单发特殊射击表 <see cref="SkillRecipes.AllJobShots"/>。
/// 输出只打印汇总计数,不打印任何技能号、职业名或路径。
/// </summary>
internal static partial class SkillCheck
{
    private static void ReportCrossJobRecipes(DnfAssets assets, GameData data, Action<bool, string> report)
    {
        var problems = new List<string>();
        var jobsSeen = new HashSet<int>();
        var chrCache = new Dictionary<int, CharacterDef?>();
        var catCache = new Dictionary<int, SkillCatalog>();

        CharacterDef? ChrOf(int job)
        {
            if (!chrCache.TryGetValue(job, out CharacterDef? c))
            {
                c = data.GetCharacter(job);
                chrCache[job] = c;
            }
            return c;
        }

        SkillCatalog CatOf(int job)
        {
            if (!catCache.TryGetValue(job, out SkillCatalog? cat))
            {
                cat = SkillCatalog.Load(data, job);
                catCache[job] = cat;
            }
            return cat;
        }

        bool HasPvfEntry(string? path) => !string.IsNullOrEmpty(path) && assets.Pvf.TryGetEntry(path, out _);

        int buffChecked = 0;
        int buffLevels = 0;
        int buffExtras = 0;
        foreach (JobBuffEntry entry in SkillRecipes.Default.AllJobBuffs)
        {
            buffChecked++;
            jobsSeen.Add(entry.Job);
            string label = "跨职业增益 #" + buffChecked;
            CharacterDef? chr = ChrOf(entry.Job);
            if (chr == null)
            {
                problems.Add(label + ":角色脚本读不到");
                continue;
            }
            string? buffMotionPath = chr.MotionPath("[buff motion]");
            AniFile? buffAni = buffMotionPath == null ? null : assets.LoadAni(buffMotionPath);
            if (buffAni == null || buffAni.Frames.Length == 0 || buffAni.Frames.Any(fr => fr.Boxes.Any(b => b.Type == AniBoxType.Attack)))
            {
                problems.Add(label + ":角色 [buff motion] 读不到、没有帧或含攻击框");
            }
            SkillCatalog cat = CatOf(entry.Job);
            BuffRecipe recipe = entry.Recipe;
            SkillDef? def = cat.Find(recipe.SkillId);
            if (def == null || !def.IsActive)
            {
                problems.Add(label + ":技能不在目录里或不是主动技能");
                continue;
            }
            int needCols = Math.Max(recipe.DurationColumn, recipe.AmountStaticIndex >= 0 ? 0 : recipe.AmountColumn) + 1;
            int maxStatic = recipe.AmountStaticIndex;
            foreach (BuffStatEntry ex in recipe.ExtraStats)
            {
                if (ex.AmountStaticIndex >= 0)
                {
                    maxStatic = Math.Max(maxStatic, ex.AmountStaticIndex);
                }
                else
                {
                    needCols = Math.Max(needCols, ex.AmountColumn + 1);
                }
            }
            if (def.LevelInfo.Columns < needCols || !def.LevelInfo.IsConsistent || def.LevelInfo.Levels < def.MaximumLevel)
            {
                problems.Add(label + ":[level info] 列数或行数不够");
            }
            if (maxStatic >= 0 && def.StaticData.Length <= maxStatic)
            {
                problems.Add(label + ":[static data] 不够长");
            }
            int learnable = def.GrowtypeMaxLevels.Length > 0 ? Math.Min(def.GrowtypeMaxLevels.Max(), def.MaximumLevel) : def.MaximumLevel;
            // 神枪手线 M4 的登记(带匿名号):有的只登记持续时间(没有主属性取数列),有的列值在个别等级上可以是 0,只要求持续时间是正数;
            // 它们各列的取数由 gunner-check buffs 逐项核对
            bool labeled = recipe.Label.Length > 0;
            for (int lv = 1; lv <= learnable; lv++)
            {
                buffLevels++;
                int dur = def.GetLevel(lv, recipe.DurationColumn, false);
                int amt = recipe.AmountStaticIndex >= 0 ? def.GetStatic(recipe.AmountStaticIndex, false) : def.GetLevel(lv, recipe.AmountColumn, false);
                if (dur <= 0 || (!labeled && amt <= 0))
                {
                    problems.Add(label + " " + lv + " 级:持续时间或主属性数值不是正数");
                }
                if ((recipe.Stat == BuffStat.SuperArmorChance || recipe.Stat == BuffStat.AutoGuardChance) && amt * recipe.AmountScale > 1.0)
                {
                    problems.Add(label + " " + lv + " 级:概率超过 100%");
                }
                foreach (BuffStatEntry ex in recipe.ExtraStats)
                {
                    buffExtras++;
                    if (!labeled && ex.Evaluate(def, lv) == 0.0)
                    {
                        problems.Add(label + " " + lv + " 级:额外属性修正读出来为 0");
                    }
                }
            }
            if (recipe.Stat == BuffStat.AutoGuardChance)
            {
                SkillDef? guardDef = cat.Find(recipe.GuardSkillId);
                if (SkillRecipes.Default.FindGuard(entry.Job, recipe.GuardSkillId) == null || guardDef == null || !guardDef.IsActive)
                {
                    problems.Add(label + ":借用的同职业防御姿态不在配方表或目录里");
                }
                else if (!def.PreRequired.Any(pr => pr.SkillId == recipe.GuardSkillId))
                {
                    problems.Add(label + ":借用的同职业防御姿态不在前置要求里");
                }
            }

            var book = new SkillBook(cat);
            book.GrantGiven(new[] { new SkillGrant(recipe.SkillId, 1) });
            book.AssignQuick(0, recipe.SkillId);
            HeroSkills heroSkills = HeroSkills.Create(data, chr, entry.Job, book);
            HeroSkillSlot? slot = heroSkills.SlotOfSkill(recipe.SkillId);
            if (!HeroSkills.IsImplemented(entry.Job, recipe.SkillId) || heroSkills.Job != entry.Job
                || slot?.Buff != recipe || slot.BuffDurationMs <= 0 || (!labeled && slot.BuffAmount <= 0.0)
                || slot.BuffExtraAmounts.Count != recipe.ExtraStats.Count)
            {
                problems.Add(label + ":HeroSkills 按职业建槽失败或增益参数为空");
            }
        }

        int guardChecked = 0;
        int guardLevels = 0;
        foreach (JobGuardEntry entry in SkillRecipes.Default.AllJobGuards)
        {
            guardChecked++;
            jobsSeen.Add(entry.Job);
            string label = "跨职业姿态 #" + guardChecked;
            CharacterDef? chr = ChrOf(entry.Job);
            if (chr == null)
            {
                problems.Add(label + ":角色脚本读不到");
                continue;
            }
            SkillCatalog cat = CatOf(entry.Job);
            GuardRecipe recipe = entry.Recipe;
            SkillDef? def = cat.Find(recipe.SkillId);
            if (def == null || !def.IsActive)
            {
                problems.Add(label + ":技能不在目录里或不是主动技能");
                continue;
            }
            int needCols = Math.Max(Math.Max(recipe.RecoilSpeedColumn, recipe.RecoilMsColumn), Math.Max(recipe.PhysicalColumn, recipe.MagicalColumn)) + 1;
            if (def.LevelInfo.Columns < needCols || !def.LevelInfo.IsConsistent || def.LevelInfo.Levels < def.MaximumLevel || def.StaticData.Length <= recipe.MinHoldStaticIndex)
            {
                problems.Add(label + ":[static data] 或 [level info] 不够长");
            }
            int learnable = def.GrowtypeMaxLevels.Length > 0 ? Math.Min(def.GrowtypeMaxLevels.Max(), def.MaximumLevel) : def.MaximumLevel;
            for (int lv = 1; lv <= learnable; lv++)
            {
                guardLevels++;
                int recoilMs = def.GetLevel(lv, recipe.RecoilMsColumn, false);
                int phys = def.GetLevel(lv, recipe.PhysicalColumn, false);
                int mag = def.GetLevel(lv, recipe.MagicalColumn, false);
                if (recoilMs <= 0 || phys < 0 || phys > 100 || mag < 0 || mag > 100)
                {
                    problems.Add(label + " " + lv + " 级:后滑时长或减伤百分比越界");
                }
            }
            string? posePath = chr.CustomAnimationPath(recipe.MotionIndex);
            AniFile? pose = posePath == null ? null : assets.LoadAni(posePath);
            if (pose == null || pose.Frames.Length < 2 || pose.Frames.Any(fr => fr.Boxes.Any(b => b.Type == AniBoxType.Attack)))
            {
                problems.Add(label + ":[etc motion] 动作读不到、不足两帧或带攻击框");
            }
            var book = new SkillBook(cat);
            book.GrantGiven(new[] { new SkillGrant(recipe.SkillId, 1) });
            book.AssignQuick(0, recipe.SkillId);
            HeroSkills heroSkills = HeroSkills.Create(data, chr, entry.Job, book);
            HeroSkillSlot? slot = heroSkills.SlotOfSkill(recipe.SkillId);
            if (!HeroSkills.IsImplemented(entry.Job, recipe.SkillId) || slot?.Guard != recipe || slot.GuardMinHoldMs <= 0)
            {
                problems.Add(label + ":HeroSkills 按职业建槽失败");
            }
        }

        int throwChecked = 0;
        int throwLevels = 0;
        int throwObjects = 0;
        foreach (JobThrowEntry entry in SkillRecipes.Default.AllJobThrows)
        {
            throwChecked++;
            jobsSeen.Add(entry.Job);
            string label = "跨职业投掷 #" + throwChecked;
            CharacterDef? chr = ChrOf(entry.Job);
            if (chr == null)
            {
                problems.Add(label + ":角色脚本读不到");
                continue;
            }
            SkillCatalog cat = CatOf(entry.Job);
            ThrowRecipe recipe = entry.Recipe;
            SkillDef? def = cat.Find(recipe.SkillId);
            if (def == null || !def.IsActive)
            {
                problems.Add(label + ":技能不在目录里或不是主动技能");
                continue;
            }
            // 神枪手线 M4 的弹药制登记(带持有物规格):没有伤害对象;阶段 0 取施法时间(按等级取,要求每个可学等级都是正数)、阶段 1 取 [static data] 的第 ShootStaticIndex 位(0 = 马上到时,允许);
            // 持有物取的列与静态位由 gunner-check buffs 逐项核对,这里只核对流程所需的静态位与列够不够长
            bool holding = recipe.Holding != null;
            int needStatic = new[] { recipe.ChargeStaticIndex, recipe.ShootStaticIndex, recipe.ArmorStaticIndex }.Max() + 1;
            int holdingCols = 0;
            if (holding)
            {
                GunnerHoldingSpec spec = recipe.Holding!;
                holdingCols = new[] { spec.AmmoColumn, spec.ColumnA, spec.ColumnB }.Concat(spec.List.Select(c => c.Index)).Max() + 1;
                foreach (UnwiredColumn u in spec.Unwired.Where(c => c.IsStatic))
                {
                    needStatic = Math.Max(needStatic, u.Index + 1);
                }
            }
            bool chargeBad = holding ? def.CastingTime.Length == 0 : !recipe.UsesZeroChargeFallback && def.GetStatic(recipe.ChargeStaticIndex, false) <= 0;
            int shootStatic = def.GetStatic(recipe.ShootStaticIndex, false);
            if (def.StaticData.Length < needStatic || chargeBad || (holding ? shootStatic < 0 : shootStatic <= 0))
            {
                problems.Add(label + ":[static data] 阶段时长无效");
            }
            int needCols = holding ? holdingCols : recipe.Objects.Max(o => o.DamageRateColumn) + 1;
            if (def.LevelInfo.Columns < needCols || !def.LevelInfo.IsConsistent || def.LevelInfo.Levels < def.MaximumLevel)
            {
                problems.Add(label + ":[level info] 列数或行数不够");
            }
            else
            {
                int learnable = def.GrowtypeMaxLevels.Length > 0 ? Math.Min(def.GrowtypeMaxLevels.Max(), def.MaximumLevel) : def.MaximumLevel;
                for (int lv = 1; lv <= learnable; lv++)
                {
                    throwLevels++;
                    if (recipe.Objects.Any(o => def.GetLevel(lv, o.DamageRateColumn, false) <= 0))
                    {
                        problems.Add(label + " " + lv + " 级:对象伤害列不是正数");
                    }
                }
            }
            foreach (string tag in new[] { recipe.ChargePoseTag, recipe.ShootPoseTag })
            {
                string? posePath = chr.MotionPath(tag);
                AniFile? pose = posePath == null ? null : assets.LoadAni(posePath);
                if (pose == null || pose.Frames.Length == 0)
                {
                    problems.Add(label + ":角色脚本的 " + tag + " 读不到或没有帧");
                }
            }
            for (int i = 0; i < recipe.Objects.Count; i++)
            {
                throwObjects++;
                Dnf.Game.PassiveObjectDef? objDef = data.GetPassiveObject(recipe.Objects[i].ObjectId);
                AniFile? objAni = objDef?.BasicMotionPath == null ? null : assets.LoadAni(objDef.BasicMotionPath);
                if (objDef == null || objDef.BasicActionPath != null || objAni == null || objAni.Frames.Length == 0
                    || !objAni.Frames.Any(fr => fr.Boxes.Any(b => b.Type == AniBoxType.Attack)) || !HasPvfEntry(objDef.AttackInfoPath))
                {
                    problems.Add(label + " 对象 " + i + ":老式被动对象动画、攻击框或攻击信息无效");
                }
            }

            var book = new SkillBook(cat);
            book.GrantGiven(new[] { new SkillGrant(recipe.SkillId, 1) });
            book.AssignQuick(0, recipe.SkillId);
            HeroSkills heroSkills = HeroSkills.Create(data, chr, entry.Job, book);
            HeroSkillSlot? slot = heroSkills.SlotOfSkill(recipe.SkillId);
            ThrowRun? run = slot?.NewThrowRun();
            int expectedCharge = recipe.UsesZeroChargeFallback ? ThrowRun.ZeroChargeFallbackMs : def.GetStatic(recipe.ChargeStaticIndex, false);
            if (holding)
            {
                // 授予 1 级:阶段 0 取施法时间按 1 级的值;为 0 时走 70 毫秒兜底(同 ThrowRun)
                expectedCharge = Math.Max(0, def.Interpolate(def.CastingTime, 1));
                if (expectedCharge == 0)
                {
                    expectedCharge = ThrowRun.ZeroChargeFallbackMs;
                }
            }
            int expectedShoot = def.GetStatic(recipe.ShootStaticIndex, false);
            if (!HeroSkills.IsImplemented(entry.Job, recipe.SkillId) || slot?.Throw != recipe || slot.ThrowPoses == null
                || slot.ObjectStrikes.Count != recipe.Objects.Count || run == null
                || run.ChargeMs != expectedCharge || run.ShootMs != expectedShoot || run.ArmorActive != slot.ThrowArmor)
            {
                problems.Add(label + ":HeroSkills 按职业建槽或 ThrowRun 阶段机参数不对");
            }
        }

        // 职业作用域隔离自检:对角色表全部职业逐一核对共享基类项与非首职业碰撞隔离(判定逻辑在 CheckJobScopeIsolation,不读游戏数据,有单元测试)
        IReadOnlyDictionary<int, string>? charList = data.ReadList(GameData.CharacterListPath);
        int isolationJobsChecked = 0;
        int isolationViolations = 0;
        if (charList != null)
        {
            (isolationJobsChecked, isolationViolations) = CheckJobScopeIsolation(charList.Keys.OrderBy(k => k), SkillRecipes.Default, HeroSkills.IsImplemented);
        }
        if (isolationViolations > 0)
        {
            problems.Add("跨职业编号碰撞隔离存在 " + isolationViolations + " 处越界泄漏");
        }

        foreach (string line in problems)
        {
            Console.WriteLine("    " + line);
        }
        int totalEntries = SkillRecipes.Default.JobBuffCount + SkillRecipes.Default.JobGuardCount + SkillRecipes.Default.JobThrowCount;
        report(totalEntries > 0 && buffChecked == SkillRecipes.Default.JobBuffCount && guardChecked == SkillRecipes.Default.JobGuardCount
            && throwChecked == SkillRecipes.Default.JobThrowCount && isolationJobsChecked > 1 && isolationViolations == 0 && problems.Count == 0,
            "跨职业状态族配方(阶段 2a):覆盖 " + jobsSeen.Count + " 个职业、共 " + totalEntries + " 条(增益 " + buffChecked + " 条/" + buffLevels + " 级/额外属性 " + buffExtras
            + " 项、防御姿态 " + guardChecked + " 条/" + guardLevels + " 级、投掷 " + throwChecked + " 条/" + throwLevels + " 级/对象 " + throwObjects
            + " 个)在真实 PVF 与按职业建槽中全部读得通;全 " + isolationJobsChecked + " 个职业的基类共享与编号碰撞隔离违例 " + isolationViolations + " 处(问题 " + problems.Count + " 条)");
    }

    /// <summary>
    /// 职业作用域隔离自检的判定逻辑(只读 <paramref name="recipes"/> 与 <paramref name="isImplemented"/>,不读任何游戏数据,所以能脱离本机数据单测):
    /// 对 <paramref name="jobs"/> 里的每个职业——
    /// (1)基类共享项:后跳、倒地起身与 <paramref name="recipes"/> 里全部基类增益都必须"已实现",缺任何一项该职业记一处违例(一个职业最多记一处);
    /// (2)首职业(<see cref="EquipRules.SwordmanJob"/>)之外的职业不得误继承首职业专属号。首职业专属号 = 手写的两个技能,加上 <paramref name="recipes"/> 里的
    ///    全部普通配方、基类增益、防御姿态与投掷;这个职业自己登记过的号(增益、防御姿态、投掷三张作用域表,神枪手线 M5a 起的普通配方表
    ///    <see cref="SkillRecipes.AllJobRecipes"/>,以及 M5c-1 起的单发特殊射击表 <see cref="SkillRecipes.AllJobShots"/> 里 <c>Job</c> 等于该职业的条目)不算,
    ///    其余的号只要 <paramref name="isImplemented"/> 答"已实现"就记一处越界泄漏。
    /// 返回核对过的职业个数与违例总处数。
    /// </summary>
    internal static (int JobsChecked, int Violations) CheckJobScopeIsolation(IEnumerable<int> jobs, SkillRecipes recipes, Func<int, int, bool> isImplemented)
    {
        var job0ExclusiveIds = new HashSet<int> { SkillIds.HardAttack, SkillIds.UpperSlash };
        foreach (SkillRecipe r in recipes.All)
        {
            job0ExclusiveIds.Add(r.SkillId);
        }
        foreach (BuffRecipe r in recipes.AllClassBuffs)
        {
            job0ExclusiveIds.Add(r.SkillId);
        }
        foreach (GuardRecipe r in recipes.AllGuards)
        {
            job0ExclusiveIds.Add(r.SkillId);
        }
        foreach (ThrowRecipe r in recipes.AllThrows)
        {
            job0ExclusiveIds.Add(r.SkillId);
        }
        int jobsChecked = 0;
        int violations = 0;
        foreach (int job in jobs)
        {
            jobsChecked++;
            if (!isImplemented(job, SkillIds.BackStep) || !isImplemented(job, SkillIds.QuickStand)
                || recipes.AllBuffs.Any(b => !isImplemented(job, b.SkillId)))
            {
                violations++;
            }
            if (job == EquipRules.SwordmanJob)
            {
                continue;
            }
            var scopedIds = new HashSet<int>();
            foreach (JobBuffEntry b in recipes.AllJobBuffs)
            {
                if (b.Job == job) scopedIds.Add(b.Recipe.SkillId);
            }
            foreach (JobGuardEntry g in recipes.AllJobGuards)
            {
                if (g.Job == job) scopedIds.Add(g.Recipe.SkillId);
            }
            foreach (JobThrowEntry t in recipes.AllJobThrows)
            {
                if (t.Job == job) scopedIds.Add(t.Recipe.SkillId);
            }
            // 神枪手线 M5a:按职业作用域登记的普通(多段 / 身体命中 / 放对象)配方也是"这个职业自己登记过的号"。
            // 漏了它,枪手系登记的号只要与首职业专属号撞号,就会被这里误报成越界泄漏(黄金命令比对时 skill-check 正是这样失败的)。
            foreach (JobRecipeEntry r in recipes.AllJobRecipes)
            {
                if (r.Job == job) scopedIds.Add(r.Recipe.SkillId);
            }
            // 神枪手线 M5c-1:第五类作用域登记(单发特殊射击)同理:登记的号与首职业专属号撞号时不算越界泄漏。
            foreach (JobShotEntry s in recipes.AllJobShots)
            {
                if (s.Job == job) scopedIds.Add(s.Spec.SkillId);
            }
            foreach (int exId in job0ExclusiveIds)
            {
                if (scopedIds.Contains(exId))
                {
                    continue;
                }
                if (isImplemented(job, exId))
                {
                    violations++;
                }
            }
        }
        return (jobsChecked, violations);
    }
}
