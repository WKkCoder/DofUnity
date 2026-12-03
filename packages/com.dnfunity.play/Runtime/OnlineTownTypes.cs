using System;
using System.Collections.Generic;
using System.Globalization;
using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play
{
    /// <summary>选中角色字段与进城快照之间的比对单项结果。</summary>
    public enum OnlineSnapshotMatch
    {
        /// <summary>进城快照没带这一项。</summary>
        NotProvided = 0,

        /// <summary>角色列表与进城快照一致。</summary>
        Matched = 1,

        /// <summary>角色列表与进城快照不一致。</summary>
        Mismatch = 2,
    }

    /// <summary>
    /// 选中角色与进城快照(<c>TownEntrySnapshot</c>)的逐项核对结果。
    /// 只暴露比对结论枚举,不存、不打印任何账号、UID、等级数字或坐标。
    /// </summary>
    public readonly struct OnlineTownSnapshotCheck
    {
        public OnlineTownSnapshotCheck(bool hasSnapshot, OnlineSnapshotMatch slotMatch, OnlineSnapshotMatch levelMatch,
            OnlineSnapshotMatch jobMatch, OnlineSnapshotMatch growTypeMatch)
        {
            HasSnapshot = hasSnapshot;
            SlotMatch = slotMatch;
            LevelMatch = levelMatch;
            JobMatch = jobMatch;
            GrowTypeMatch = growTypeMatch;
        }

        public bool HasSnapshot { get; }
        public OnlineSnapshotMatch SlotMatch { get; }
        public OnlineSnapshotMatch LevelMatch { get; }
        public OnlineSnapshotMatch JobMatch { get; }
        public OnlineSnapshotMatch GrowTypeMatch { get; }

        public bool HasMismatch =>
            SlotMatch == OnlineSnapshotMatch.Mismatch
            || LevelMatch == OnlineSnapshotMatch.Mismatch
            || JobMatch == OnlineSnapshotMatch.Mismatch
            || GrowTypeMatch == OnlineSnapshotMatch.Mismatch;

        /// <summary>格式化为不含具体数值的诊断片段。</summary>
        public string FormatDiagnostic()
        {
            return "snap=" + (HasSnapshot ? "present" : "none")
                + " slot=" + Token(SlotMatch)
                + " level=" + Token(LevelMatch)
                + " job=" + Token(JobMatch)
                + " grow=" + Token(GrowTypeMatch);
        }

        private static string Token(OnlineSnapshotMatch match)
        {
            switch (match)
            {
                case OnlineSnapshotMatch.Matched: return "match";
                case OnlineSnapshotMatch.Mismatch: return "mismatch";
                default: return "na";
            }
        }
    }

    /// <summary>
    /// 联网选角进城时从服务端角色条目拆出来的只读主角档案(纯内存,不触碰离线存档)。
    /// 包含显式的退回标记(<see cref="JobFallback"/>)与未同步能力声明,不虚构服务端数据。
    /// </summary>
    public sealed class OnlineHeroProfile
    {
        public const int SwordmanJobId = EquipRules.SwordmanJob;

        public OnlineHeroProfile(
            int slot,
            uint characterUid,
            ushort serverUniqueId,
            int job,
            byte growTypeByte,
            int growType,
            int awakening,
            int level,
            string name,
            string className,
            int appearanceEquipCount,
            int? serverVillage,
            OnlineTownSnapshotCheck snapshotCheck,
            int? dungeonPermissionCount,
            bool isSyncedSession = true,
            IEnumerable<OnlineItemSlotEntry> appearanceSeed = null)
        {
            Slot = slot;
            CharacterUid = characterUid;
            ServerUniqueId = serverUniqueId;
            Job = job;
            GrowTypeByte = growTypeByte;
            GrowType = growType;
            Awakening = awakening;
            Level = level < 1 ? 1 : level;
            Name = string.IsNullOrEmpty(name) ? CharacterRoster.LocalName : name;
            ClassName = string.IsNullOrEmpty(className) ? CharacterRoster.LocalJob : className;
            AppearanceEquipCount = appearanceEquipCount < 0 ? 0 : appearanceEquipCount;
            ServerVillage = serverVillage;
            SnapshotCheck = snapshotCheck;
            DungeonPermissionCount = dungeonPermissionCount;
            IsSyncedSession = isSyncedSession;
            JobFallback = job != SwordmanJobId;
            LookSupported = JobLook.IsSupported(job);
            CombatSupported = job == SwordmanJobId;
            AppearanceSeed = appearanceSeed == null
                ? Array.AsReadOnly(new OnlineItemSlotEntry[0])
                : new List<OnlineItemSlotEntry>(appearanceSeed).AsReadOnly();
        }

        public int Slot { get; }
        public uint CharacterUid { get; }
        public ushort ServerUniqueId { get; }
        public int Job { get; }
        public byte GrowTypeByte { get; }
        public int GrowType { get; }
        public int Awakening { get; }
        public int Level { get; }
        public string Name { get; }
        public string ClassName { get; }
        public int AppearanceEquipCount { get; }

        /// <summary>
        /// 选中角色在角色列表里的紧凑装备记录里与外观有关的部分(槽 0 到 9 时装、槽 10 武器,编号不为 0 的,按记录顺序;称号等其它槽不要):
        /// 城镇外观的起点(<see cref="HeroProgress.SeedOnlineLook"/>)。它在进城前就有、不依赖进城后"自己的详细视图"能不能解开(T-D 的降险办法)。
        /// 只是物品编号与槽号,不含名字与路径。
        /// </summary>
        public IReadOnlyList<OnlineItemSlotEntry> AppearanceSeed { get; }

        public int? ServerVillage { get; }
        public OnlineTownSnapshotCheck SnapshotCheck { get; }
        public int? DungeonPermissionCount { get; }
        public bool IsSyncedSession { get; }

        /// <summary>服务端职业不是鬼剑士时为 true:外显与技能退回鬼剑士并在界面与日志中明确声明。</summary>
        public bool JobFallback { get; }

        /// <summary>
        /// 服务端职业有对应的外观(职业号 0 到 10,<see cref="JobLook.IsSupported"/>):城镇里的主角可以按这个职业画(T-E)。
        /// 与 <see cref="JobFallback"/> 无关,也不代表宿主已经这么做了(那是 <see cref="LookByJob"/>)。
        /// </summary>
        public bool LookSupported { get; }

        /// <summary>
        /// 副本里的战斗与技能有这个职业的实现:目前只有鬼剑士。为 false 时副本仍按鬼剑士战斗(界面与日志要明说),
        /// 底栏在城镇里不画鬼剑士的技能图标。恒等于 <c>!JobFallback</c>,单列出来是为了不让"外观能按职业"与"战斗只有鬼剑士"绑在一起。
        /// </summary>
        public bool CombatSupported { get; }

        /// <summary>
        /// 宿主已经让主角按服务端职业显示外观(默认 false:界面与日志用旧文案"暂按鬼剑士显示")。只有宿主确认外观工厂造成功之后才置位(<see cref="ApplyLookState"/>);
        /// 置位后状态条改成"外观按职业显示,副本战斗与技能暂按鬼剑士";技能树也已落下(<see cref="SkillsSynced"/>)时改成"外观与城镇技能栏按职业显示,副本战斗暂按鬼剑士"
        /// (副本战斗按职业档案打时,即 <see cref="JobCombat"/>,后一句改说"副本战斗为近战占位")。
        /// </summary>
        public bool LookByJob { get; private set; }

        /// <summary>宿主在主角外观按职业造成功(或退回)之后置位;只影响文案,不影响别的标志。</summary>
        public void ApplyLookState(bool lookByJob)
        {
            LookByJob = lookByJob;
        }

        /// <summary>物品/装备/金币同步状态(默认 false,同步落地后按实际写入置位)。</summary>
        public bool InventorySynced { get; private set; }
        public bool EquipsSynced { get; private set; }
        public bool GoldSynced { get; private set; }

        /// <summary>
        /// 进城技能树已落到主角(I-2:鬼剑士落主技能簿、其它职业落显示视图;<see cref="ApplySkillSyncState"/> 置位)。
        /// 没收到、读不通、这个主角没有可落的技能目录时保持 false。默认 false。
        /// </summary>
        public bool SkillsSynced { get; private set; }

        /// <summary>更新技能同步标志:宿主在技能树真的落下数据之后传 true;不影响金币、背包、装备栏标志。</summary>
        public void ApplySkillSyncState(bool skillsSynced)
        {
            SkillsSynced = skillsSynced;
        }

        /// <summary>
        /// 这一局副本战斗按职业档案打(I-6:宿主的 -dnfjobcombat 开着且职业是枪手系,即 <see cref="JobCombatGate.Select"/> 的结果不是 <see cref="JobCombatGate.None"/>)。默认 false:
        /// 文案与以前一字不变。只在按职业显示外观(<see cref="LookByJob"/>)且技能树已落下(<see cref="SkillsSynced"/>)时才影响状态条:"副本战斗暂按鬼剑士" 改说 "副本战斗为近战占位"。
        /// </summary>
        public bool JobCombat { get; private set; }

        /// <summary>宿主在知道这一局会不会按职业档案战斗之后置位;只影响文案,不影响别的标志。</summary>
        public void ApplyJobCombatState(bool jobCombat)
        {
            JobCombat = jobCombat;
        }

        /// <summary>更新金币、背包、装备栏同步标志(不影响技能标志)。</summary>
        public void ApplyItemSyncState(bool goldSynced, bool inventorySynced, bool equipsSynced)
        {
            GoldSynced = goldSynced;
            InventorySynced = inventorySynced;
            EquipsSynced = equipsSynced;
        }

        /// <summary>当职业退回鬼剑士时返回明确提示文案;否则返回 null。</summary>
        public string JobFallbackMessage(bool hasFonts)
        {
            if (!JobFallback)
            {
                return null;
            }
            if (LookByJob)
            {
                return OnlineTownOverlay.LookByJobMessage(hasFonts, SkillsSynced, JobCombat);
            }
            return hasFonts ? "当前仅支持鬼剑士外观与技能，暂按鬼剑士显示" : "ONLY SWORDMAN LOOK/SKILLS SUPPORTED; FALLBACK ACTIVE";
        }

        /// <summary>从选中的角色条目、进城加载信息与进城快照核对构建联网角色档案。</summary>
        public static OnlineHeroProfile FromEntry(
            OnlineCharacterEntry entry,
            int slot,
            ICharacterTitles titles = null,
            ushort? serverUniqueId = null,
            int? serverVillage = null,
            OnlineTownSnapshotCheck snapshotCheck = default,
            int? dungeonPermissionCount = null,
            bool isSyncedSession = true)
        {
            if (entry == null)
            {
                throw new ArgumentNullException(nameof(entry));
            }
            ICharacterTitles source = titles ?? PlaceholderTitles.Instance;
            string defaultName = string.IsNullOrEmpty(source.DefaultName) ? CharacterRoster.LocalName : source.DefaultName;
            string name = CharacterNames.Decode(entry.NameBytes, defaultName, out _);
            if (string.IsNullOrEmpty(name))
            {
                name = defaultName;
            }
            int growType = entry.GrowTypeByte & 0x0F;
            int awakening = (entry.GrowTypeByte >> 4) & 0x07;
            string className = source.ClassName(entry.Job, growType, awakening)
                ?? OnlineCharacterRoster.PlaceholderClassName(entry.Job, growType, awakening);
            var seed = new List<OnlineItemSlotEntry>();
            if (entry.Equips != null)
            {
                foreach (OnlineCharacterEquip equip in entry.Equips)
                {
                    // 槽号等于部位号:0 到 9 是时装、10 是武器(E-411);编号 0 是空槽;11 是称号等,与外观无关
                    if (equip != null && equip.ItemId != 0 && equip.Slot <= EquipmentParts.Weapon)
                    {
                        seed.Add(new OnlineItemSlotEntry(equip.Slot, equip.ItemId));
                    }
                }
            }
            return new OnlineHeroProfile(
                slot,
                entry.Uid,
                serverUniqueId ?? unchecked((ushort)entry.Uid),
                entry.Job,
                entry.GrowTypeByte,
                growType,
                awakening,
                entry.Level < 1 ? 1 : entry.Level,
                name,
                className,
                entry.Equips != null ? entry.Equips.Count : 0,
                serverVillage,
                snapshotCheck,
                dungeonPermissionCount,
                isSyncedSession,
                seed);
        }

        /// <summary>按原始选中条目字段核对进城快照中的基础槽位/等级/职业/一转信息。</summary>
        public static OnlineTownSnapshotCheck CompareSnapshot(
            OnlineCharacterEntry entry,
            int selectedSlot,
            bool hasSnapshot,
            int? snapSlot,
            int? snapLevel,
            int? snapJob,
            int? snapGrowType)
        {
            if (entry == null)
            {
                throw new ArgumentNullException(nameof(entry));
            }
            if (!hasSnapshot)
            {
                return new OnlineTownSnapshotCheck(false, OnlineSnapshotMatch.NotProvided, OnlineSnapshotMatch.NotProvided,
                    OnlineSnapshotMatch.NotProvided, OnlineSnapshotMatch.NotProvided);
            }
            int growType = entry.GrowTypeByte & 0x0F;
            return new OnlineTownSnapshotCheck(
                true,
                CompareInt(selectedSlot, snapSlot),
                CompareInt(entry.Level, snapLevel),
                CompareInt(entry.Job, snapJob),
                CompareInt(growType, snapGrowType));
        }

        private static OnlineSnapshotMatch CompareInt(int expected, int? actual)
        {
            if (!actual.HasValue)
            {
                return OnlineSnapshotMatch.NotProvided;
            }
            return expected == actual.Value ? OnlineSnapshotMatch.Matched : OnlineSnapshotMatch.Mismatch;
        }
    }

    /// <summary>
    /// 联网城镇的起点落点、局部图号到服务端 <c>village/area</c> 映射及切区完成判定规则(静态 RE 证据见 NOTES)。
    /// </summary>
    public static class OnlineTownAreaRules
    {
        public const int DefaultFallbackTownId = 1;

        /// <summary>按服务端 <c>SelectCharacterLoadInfo.Village</c> 选起始城镇;图册里找不到时退回默认城镇 1(或图册第一座城镇)。</summary>
        public static int ResolveStartTown(TownAtlas atlas, int? serverVillage, out bool usedFallback)
        {
            if (atlas == null)
            {
                throw new ArgumentNullException(nameof(atlas));
            }
            if (serverVillage.HasValue && atlas.GetTown(serverVillage.Value) != null)
            {
                usedFallback = false;
                return serverVillage.Value;
            }
            usedFallback = true;
            if (atlas.GetTown(DefaultFallbackTownId) != null)
            {
                return DefaultFallbackTownId;
            }
            foreach (int townId in atlas.TownIds)
            {
                return townId;
            }
            throw new InvalidOperationException("城镇图册里没有任何城镇");
        }

        /// <summary>校验本地 <see cref="TownPlace"/> 是否能映射到线上的 byte 编号并在图册中有登记。</summary>
        public static bool TryMapToServerArea(TownAtlas atlas, TownPlace place, out byte village, out byte area)
        {
            if (atlas != null
                && place.Town >= 0 && place.Town <= byte.MaxValue
                && place.Area >= 0 && place.Area <= byte.MaxValue
                && atlas.GetArea(place.Town, place.Area) != null)
            {
                village = (byte)place.Town;
                area = (byte)place.Area;
                return true;
            }
            village = 0;
            area = 0;
            return false;
        }

        /// <summary>
        /// 服务端 <c>Area::insert_user</c> 的分支特征:
        /// <see cref="TownAreaKind.Gate"/> 只收 <c>0/24 AREA_USERS</c>(跳过 <c>0/23</c>),非 Gate 区域需同时收到 <c>0/23</c> 与 <c>0/24</c>。
        /// </summary>
        public static bool IsAreaComplete(TownAreaInfo areaInfo, bool receivedUserArea, bool receivedAreaUsers)
        {
            if (areaInfo != null && areaInfo.Kind == TownAreaKind.Gate)
            {
                return receivedAreaUsers;
            }
            return receivedUserArea && receivedAreaUsers;
        }

        /// <summary>服务端 <c>GameWorld::isDungeonEntranceArea</c>(等级不高于 1 或区域种类为 <see cref="TownAreaKind.DungeonGate"/>)。</summary>
        public static bool IsDungeonEntranceArea(TownAreaInfo areaInfo, int level)
        {
            return level <= 1 || (areaInfo != null && areaInfo.Kind == TownAreaKind.DungeonGate);
        }

        /// <summary>把世界浮点坐标夹成协议里的 16 位无符号像素坐标(1/38 里的目标落点 x、y):非数、无穷、不大于 0 的取 0,四舍五入,超过 65535 取 65535。</summary>
        public static ushort FormatCoordinate(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0.0)
            {
                return 0;
            }
            double rounded = Math.Round(value);
            return rounded >= ushort.MaxValue ? ushort.MaxValue : (ushort)rounded;
        }
    }

    /// <summary>
    /// 联网城镇阶段的脱敏日志行格式:严格不写角色名、UID、坐标、城镇与区域编号、IP、端口或凭据。
    /// </summary>
    public static class OnlineTownLog
    {
        public static string Enter(OnlineHeroProfile profile, bool townFallback, bool areaSyncEnabled)
        {
            bool synced = profile != null && profile.IsSyncedSession;
            bool jobFallback = profile != null && profile.JobFallback;
            OnlineTownSnapshotCheck snap = profile != null ? profile.SnapshotCheck : default;
            return "DNF_ONLINE stage=town event=enter"
                + " mode=" + (synced ? "online" : "offline")
                + " unsynced=" + UnsyncedToken(profile)
                + " jobfallback=" + BoolToken(jobFallback)
                + " townfallback=" + BoolToken(townFallback)
                + " areasync=" + (areaSyncEnabled ? "on" : "off")
                + " perms=" + (profile != null && profile.DungeonPermissionCount.HasValue ? "present" : "none")
                + " " + snap.FormatDiagnostic();
        }

        private static string UnsyncedToken(OnlineHeroProfile profile)
        {
            bool invSynced = profile != null && profile.InventorySynced;
            bool eqSynced = profile != null && profile.EquipsSynced;
            bool goldSynced = profile != null && profile.GoldSynced;
            bool skillsSynced = profile != null && profile.SkillsSynced;
            if (!invSynced && !eqSynced && !goldSynced)
            {
                return "inventory,equips,gold";
            }
            var parts = new List<string>(4);
            if (!invSynced) parts.Add("inventory");
            if (!eqSynced) parts.Add("equips");
            if (!goldSynced) parts.Add("gold");
            if (!skillsSynced) parts.Add("skills");
            return parts.Count == 0 ? "none" : string.Join(",", parts);
        }

        /// <summary>
        /// 主角外观与服务端数据对账的日志行(T-E):职业号、武器去向、服务端下发的时装件数与跳过数;只有计数与枚举,不含物品编号、名字、路径。
        /// 对账结果变了才写(宿主比较 <see cref="OnlineLookReport"/>)。
        /// </summary>
        public static string Look(OnlineLookReport report)
        {
            return "DNF_ONLINE stage=town event=look " + report.ToString();
        }

        /// <summary>
        /// 外观对账里一件没画出来的服务端时装或武器"为什么"的日志行(S-4):<c>DNF_ONLINE stage=town event=lookwhy part=&lt;0..9|weapon&gt; reason=&lt;词&gt;</c>,
        /// 再按原因追加字段(见 <see cref="AvatarSkip.ToString"/>:<c>image</c>、<c>nolayers</c> 追加图层数与缺图数,<c>part</c> 追加脚本的实际部位,<c>novariation</c> 追加有变体的职业号)。
        /// 只有枚举词与整数,不含物品编号、路径、层名、名字;不含 <c> event=fail</c>、<c> result=fail </c>、<c>Exception:</c>、<c>Exception at</c>(联网验收脚本的日志校验把它们当失败)。
        /// </summary>
        public static string LookWhy(AvatarSkip skip)
        {
            return LookWhyLine("town", skip);
        }

        /// <summary>
        /// 一次对账里每件没画出来的服务端时装与武器各一行(<see cref="LookWhy(AvatarSkip)"/>),顺序照给的(会话给的是部位号升序、武器最后,至多 11 行);
        /// 原因是 <see cref="AvatarSkipReason.None"/>(没跳过)的不写;没有跳过就是空表(一行都不写)。宿主在写完 <see cref="Look"/> 之后逐行写,触发条件与 <see cref="Look"/> 相同。
        /// </summary>
        public static IReadOnlyList<string> LookWhyLines(IEnumerable<AvatarSkip> why)
        {
            return LookWhyLines("town", why);
        }

        /// <summary>
        /// 副本一侧的同一种日志行(S-4):<c>DNF_ONLINE stage=dungeon event=lookwhy part=… reason=…</c>,成组写法与取舍规则同 <see cref="LookWhyLines(IEnumerable{AvatarSkip})"/>
        /// (没跳过的不写、给 null 是空表),只是行首是 <c>stage=dungeon</c>;宿主在写完 <c>event=joblook</c> 之后逐行写。
        /// </summary>
        public static IReadOnlyList<string> DungeonLookWhyLines(IEnumerable<AvatarSkip> why)
        {
            return LookWhyLines("dungeon", why);
        }

        /// <summary>
        /// "克隆时装"这条线上一个部位的日志行(S-7,假设 H 待真服验证):<c>DNF_ONLINE stage=town event=lookclone part=&lt;0..9&gt; clear=&lt;词&gt;</c>。
        /// 词:<c>zero</c>(号码是 0 或全 1,没有克隆)、<c>absent</c>(号码有效但目录里查不到:没登记、或登记了脚本读不出,含大于 int 最大值的;S-9 起,原来的 <c>unknown</c> 拆成这一个与下一个)、
        /// <c>notequip</c>(目录里查到了物品,但它不是装备)、<c>part</c>(查到了装备但部位对不上这个槽)、
        /// <c>used</c>(号码指向的那件已经改画上了)、<c>skipped</c>(解析成了、但被指向的那件没画上;后面追加 <c> why=&lt;词&gt;</c>,词表同 <see cref="AvatarSkip.ReasonToken"/>)。
        /// 不认识的状态取值(防御分支,正常不会出现)仍写 <c>unknown</c>。
        /// 只有枚举词与整数,<b>不含清除装扮号、物品编号、路径、层名、名字</b>;不含 <c> event=fail</c>、<c> result=fail </c>、<c>Exception:</c>、<c>Exception at</c>(联网验收脚本的日志校验把它们当失败)。
        /// </summary>
        public static string LookClone(AvatarCloneLook clone)
        {
            return LookCloneLine("town", clone);
        }

        /// <summary>
        /// 一次对账里"容器自己没画出来"的每个部位各一行(<see cref="LookClone(AvatarCloneLook)"/>),顺序照给的(会话给的是部位号升序,至多 10 行);
        /// 给 null 或空表就是空表(一行都不写)。宿主在写完 <see cref="Look"/> 与 <c>lookwhy</c> 之后逐行写,触发条件与 <see cref="Look"/> 相同。
        /// </summary>
        public static IReadOnlyList<string> LookCloneLines(IEnumerable<AvatarCloneLook> clones)
        {
            return LookCloneLines("town", clones);
        }

        /// <summary>副本一侧的同一种日志行(S-7):<c>DNF_ONLINE stage=dungeon event=lookclone part=… clear=…</c>,成组写法同 <see cref="LookCloneLines(IEnumerable{AvatarCloneLook})"/>,只是行首是 <c>stage=dungeon</c>;宿主在写完 <c>event=joblook</c> 与 <c>lookwhy</c> 之后逐行写。</summary>
        public static IReadOnlyList<string> DungeonLookCloneLines(IEnumerable<AvatarCloneLook> clones)
        {
            return LookCloneLines("dungeon", clones);
        }

        /// <summary>
        /// 外观对账变了之后要写的全部日志行:先是 <see cref="Look"/> 那一行(与以前逐字相同),再是 <see cref="LookWhyLines(IEnumerable{AvatarSkip})"/> 的每一行;
        /// 没有跳过就只有 <see cref="Look"/> 一行。宿主(城镇的 <c>LogOnlineLookIfChanged</c>)逐行写。
        /// </summary>
        public static IReadOnlyList<string> LookLines(OnlineLookReport report, IEnumerable<AvatarSkip> why)
        {
            return LookLines(report, why, null);
        }

        /// <summary>
        /// 同上,最后再加"克隆时装"的 <c>lookclone</c> 行(<see cref="LookCloneLines(IEnumerable{AvatarCloneLook})"/>,每个容器没画出来的部位一行);
        /// <paramref name="clones"/> 是 null 或空表时与两个参数的写法逐字相同(既有的日志一个字不变)。
        /// </summary>
        public static IReadOnlyList<string> LookLines(OnlineLookReport report, IEnumerable<AvatarSkip> why, IEnumerable<AvatarCloneLook> clones)
        {
            var lines = new List<string> { Look(report) };
            lines.AddRange(LookWhyLines("town", why));
            lines.AddRange(LookCloneLines("town", clones));
            return lines;
        }

        private static string LookWhyLine(string stage, AvatarSkip skip)
        {
            return "DNF_ONLINE stage=" + stage + " event=lookwhy " + skip.ToString();
        }

        private static string LookCloneLine(string stage, AvatarCloneLook clone)
        {
            string word;
            switch (clone.State)
            {
                case AvatarCloneState.NotCloned:
                    word = "zero";
                    break;
                case AvatarCloneState.Absent:
                    word = "absent";
                    break;
                case AvatarCloneState.NotEquipment:
                    word = "notequip";
                    break;
                case AvatarCloneState.WrongPart:
                    word = "part";
                    break;
                case AvatarCloneState.Resolved:
                    word = clone.Used ? "used" : "skipped";
                    break;
                default:
                    word = "unknown";                                                         // 不认识的取值(防御分支,枚举里已没有 Unknown)
                    break;
            }
            string line = "DNF_ONLINE stage=" + stage + " event=lookclone part=" + clone.Part.ToString(CultureInfo.InvariantCulture) + " clear=" + word;
            if (clone.State == AvatarCloneState.Resolved && !clone.Used)
            {
                line += " why=" + AvatarSkip.ReasonToken(clone.DonorReason);
            }
            return line;
        }

        private static IReadOnlyList<string> LookCloneLines(string stage, IEnumerable<AvatarCloneLook> clones)
        {
            var lines = new List<string>();
            if (clones == null)
            {
                return lines;
            }
            foreach (AvatarCloneLook clone in clones)
            {
                lines.Add(LookCloneLine(stage, clone));
            }
            return lines;
        }

        private static IReadOnlyList<string> LookWhyLines(string stage, IEnumerable<AvatarSkip> why)
        {
            var lines = new List<string>();
            if (why == null)
            {
                return lines;
            }
            foreach (AvatarSkip skip in why)
            {
                if (skip.Reason != AvatarSkipReason.None)
                {
                    lines.Add(LookWhyLine(stage, skip));
                }
            }
            return lines;
        }

        /// <summary>主角没能按服务端职业显示外观(退回鬼剑士外观)的日志行:<paramref name="reason"/> 是 unsupported_job、base_unavailable 一类的枚举词。</summary>
        public static string LookUnavailable(int job, string reason)
        {
            return "DNF_ONLINE stage=town event=look outcome=unavailable job=" + job.ToString(CultureInfo.InvariantCulture)
                + " reason=" + (string.IsNullOrEmpty(reason) ? "unknown" : reason);
        }

        /// <summary>
        /// 进联网副本时写一行:非鬼剑士的主角在副本里仍按鬼剑士战斗(外观 <c>look=job</c> 表示城镇外观按职业画、<c>look=swordman</c> 表示城镇外观也退回了鬼剑士)。
        /// 末尾的 note 就是界面提示的那句话。
        /// </summary>
        public static string CombatFallback(OnlineHeroProfile profile)
        {
            int job = profile != null ? profile.Job : EquipRules.SwordmanJob;
            bool lookByJob = profile != null && profile.LookByJob;
            return "DNF_ONLINE stage=dungeon event=combatfallback job=" + job.ToString(CultureInfo.InvariantCulture)
                + " combat=swordman look=" + (lookByJob ? "job" : "swordman")
                + " note=" + OnlineCombatNotice.Text(true);
        }

        public static string AreaChange(string outcome, int? errorCode = null, int? minutes = null)
        {
            string line = "DNF_ONLINE stage=town event=areachange outcome=" + (string.IsNullOrEmpty(outcome) ? "unknown" : outcome);
            if (errorCode.HasValue && errorCode.Value != 0)
            {
                line += " code=" + errorCode.Value.ToString(CultureInfo.InvariantCulture);
            }
            if (minutes.HasValue && minutes.Value > 0)
            {
                line += " minutes=" + minutes.Value.ToString(CultureInfo.InvariantCulture);
            }
            return line;
        }

        /// <summary>
        /// 一次切区有了结局时 <see cref="AreaChange"/> 的 <c>outcome=</c> 词(S-3 C(d)):确认 ok、被禁止 forbidden、被拒/回退 rejected、发送失败 send_failed、超时 timeout;
        /// 不是"有了结局"的状态(没有在途、在途中、被开关挡下、映射不了)返回 null。与 <see cref="OnlineTownWorld.Poll"/> 写 <c>areachange</c> 行用的是同一套词。
        /// </summary>
        public static string AreaChangeOutcome(AreaChangeStatus status)
        {
            switch (status)
            {
                case AreaChangeStatus.Confirmed:
                    return "ok";
                case AreaChangeStatus.Forbidden:
                    return "forbidden";
                case AreaChangeStatus.RolledBack:
                    return "rejected";
                case AreaChangeStatus.SendFailed:
                    return "send_failed";
                case AreaChangeStatus.Timeout:
                    return "timeout";
                default:
                    return null;
            }
        }

        /// <summary>
        /// 切区校准日志的一行(S-3 C(d);纯函数):<c>DNF_ONLINE stage=town calib areachange seq=&lt;n&gt; outcome=&lt;词&gt; townfallback=&lt;布尔&gt; townfallbackafter=&lt;布尔&gt; crosstown=&lt;布尔&gt;</c>。
        /// <c>seq</c>:本次进城以来第几次有了结局的切区(从 1 起);<c>outcome</c>:同 <see cref="AreaChange"/> 的词(<see cref="AreaChangeOutcome"/>);
        /// <c>townfallback</c>:这次切区发命令时"起始城镇是否是退回来的"(进城行同名字段的当前值——进城时服务端报的村不在本地图册里则为 true,此时命令里的来源区取的是本地的、可能与服务端不符);
        /// <c>townfallbackafter</c>:这次结局之后的值(确认了就变 false:服务端按本地区号收了我们,两边对上了;其余结局不变);
        /// <c>crosstown</c>:来源区与目标区是否属于不同城镇(村号变了)。只含序号、枚举词与布尔,没有村号、区号、坐标、唯一号或分钟数。
        /// 这一行写在 <c>areachange</c> 行之后;<paramref name="result"/> 不是有了结局的状态时返回 null。
        /// </summary>
        public static string AreaChangeCalibration(int seq, AreaChangeResult result, bool townFallback, bool townFallbackAfter)
        {
            string outcome = AreaChangeOutcome(result.Status);
            if (outcome == null)
            {
                return null;
            }
            return "DNF_ONLINE stage=town calib areachange seq=" + seq.ToString(CultureInfo.InvariantCulture)
                + " outcome=" + outcome
                + " townfallback=" + BoolToken(townFallback)
                + " townfallbackafter=" + BoolToken(townFallbackAfter)
                + " crosstown=" + BoolToken(result.From.Town != result.To.Town);
        }

        public static string Disconnect(string reason, int? code = null)
        {
            string line = "DNF_ONLINE stage=town event=disconnect reason=" + (string.IsNullOrEmpty(reason) ? "connection_lost" : reason);
            if (code.HasValue)
            {
                line += " code=" + code.Value.ToString(CultureInfo.InvariantCulture);
            }
            return line;
        }

        public static string Exit(string target, string outcome)
        {
            return "DNF_ONLINE stage=town event=exit target=" + (string.IsNullOrEmpty(target) ? "unknown" : target)
                + " outcome=" + (string.IsNullOrEmpty(outcome) ? "unknown" : outcome);
        }

        private static string BoolToken(bool value) => value ? "true" : "false";
    }
}
