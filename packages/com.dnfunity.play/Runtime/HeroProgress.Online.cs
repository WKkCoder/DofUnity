using System;
using System.Collections.Generic;
using Dnf.Game;
using Dnf.Render;
using Dnf.Script;

namespace Dnf.Play
{
    public sealed partial class HeroProgress
    {
        private string _heroName = CharacterRoster.LocalName;
        private bool _isOnline;
        private ItemCatalog _onlineCatalog;

        /// <summary>主角头顶名牌展示的名称;默认 <see cref="CharacterRoster.LocalName"/>,联网进城时写入选中角色名。</summary>
        public string HeroName
        {
            get => _heroName;
            set => _heroName = string.IsNullOrEmpty(value) ? CharacterRoster.LocalName : value;
        }

        /// <summary>是否是通过 <see cref="CreateOnline"/> 建立的联网主角(绝不读写离线存档)。</summary>
        public bool IsOnline => _isOnline;

        /// <summary>是否因为服务端职业非鬼剑士而显式退回了鬼剑士外观与技能。</summary>
        public bool IsJobFallback { get; private set; }

        /// <summary>
        /// 联网主角在服务端档案里的真实职业号(<see cref="OnlineHeroProfile.Job"/>);离线主角是 0。
        /// 与 <see cref="Job"/> 无关:<see cref="CreateOnline"/> 仍把 <see cref="Job"/> 写成鬼剑士的 0(进度、装备规则都按鬼剑士算;成长也是,
        /// 只有联网枪手系读到自己职业的角色脚本时例外,见 <see cref="GrowthFromJob"/>),
        /// 这个只读属性只给"要不要走职业自己的战斗路径"的选择器(<see cref="JobCombatGate"/>)用(G-1)。
        /// </summary>
        public int OnlineJob { get; private set; }

        /// <summary>
        /// 成长(<see cref="BaseStats"/>)是不是取自联网主角<b>自己职业</b>的角色脚本(神枪手线 M2):联网枪手系(职业 2、5,<see cref="JobCombatProfile.IsGunner"/>)
        /// 读到了自己职业 .chr 的 [initial value] 块时为真;读不到自己的角色脚本、或脚本没有 [initial value](这时退回鬼剑士的成长曲线,不抛异常),
        /// 以及鬼剑士、其它非鬼剑士职业与离线主角,都是假。
        /// 只读观察:不改变 <see cref="IsJobFallback"/>(仍真:技能、装备规则、外观还是鬼剑士那一套)、<see cref="Job"/>、<see cref="Growtype"/>、<see cref="Awakening"/> 的含义。
        /// </summary>
        public bool GrowthFromJob { get; private set; }

        private int _growthGrowtype;
        private int _growthAwakening;

        /// <summary>
        /// 取成长块用的成长类型下标:<see cref="GrowthFromJob"/> 为真时是联网档案里的成长类型(不小于 0),否则就是 <see cref="Growtype"/>。
        /// 与 <see cref="Growtype"/> 分开,是因为后者同时决定主技能簿的白送技能与技能窗口——枪手仍按鬼剑士的技能表走(<see cref="IsJobFallback"/>),不能跟着档案值变。
        /// </summary>
        public int GrowthGrowtype => GrowthFromJob ? _growthGrowtype : Growtype;

        /// <summary>取成长块用的觉醒号:<see cref="GrowthFromJob"/> 为真时是联网档案里的觉醒(夹在 0 到 2),否则就是 <see cref="Awakening"/>。</summary>
        public int GrowthAwakening => GrowthFromJob ? _growthAwakening : Awakening;

        private Func<ItemInfo, bool> _combatWeaponFilter;
        private ItemInfo _combatWeaponChecked;
        private bool _combatWeaponAllowed;

        /// <summary>
        /// 服务端穿着的武器的脚本路径(规范化的小写 PVF 路径),不受 <see cref="RestrictCombatWeapon"/> 限制;没穿武器返回 null。
        /// 联网按职业显示外观时,城镇里主角的外观用它(<see cref="AvatarSession"/>);没有装筛子时与 <see cref="WeaponPath"/> 完全相同。
        /// 还没收到过装备数据(<see cref="ApplyOnlineItems"/> 带装备数据的包)时,用角色列表紧凑记录里的那把(<see cref="SeedOnlineLook"/>),只做外观。
        /// </summary>
        public string WornWeaponPath => Worn.Get(EquipmentParts.Weapon)?.Path ?? (_equipDataSeen ? null : _seedWeapon?.Path);

        private ItemInfo _seedWeapon;
        private bool _equipDataSeen;

        /// <summary>
        /// 城镇外观的起点(T-D 的降险办法:外观不依赖进城后"自己的详细视图"能不能解开):选中角色在角色列表里的紧凑记录(槽 0 到 9 时装、槽 10 武器)。
        /// 只管外观:时装记进 <see cref="OnlineAvatarItems"/>(与 <see cref="ApplyOnlineItems"/> 写的是同一份清单),武器只让 <see cref="WornWeaponPath"/> 有值,
        /// 不进装备栏(<see cref="Worn"/>)、不影响属性与副本战斗用的 <see cref="WeaponPath"/>。编号查不到、不是装备或部位对不上的件整件忽略;同一槽后一条为准。
        /// 一旦 <see cref="ApplyOnlineItems"/> 收到带装备数据的包(自己的视图或身上装备增量),就以那个包为准、这里的起点作废;
        /// 此后再调用本方法什么也不做。只给联网主角用。返回记下的件数。
        /// </summary>
        public int SeedOnlineLook(IEnumerable<OnlineItemSlotEntry> entries)
        {
            if (!_isOnline)
            {
                throw new InvalidOperationException("只有联网主角才能设置外观的起点");
            }
            if (entries == null || _equipDataSeen)
            {
                return 0;
            }
            var avatars = new List<OnlineItemSlotEntry>();
            ItemInfo weapon = null;
            int unknownItemCount = 0;
            int invalidEquipSlotCount = 0;
            foreach (OnlineItemSlotEntry entry in entries)
            {
                if (entry == null)
                {
                    continue;
                }
                if (entry.Slot != EquipmentParts.Weapon)
                {
                    avatars.Add(entry);
                    continue;
                }
                ItemInfo info = LookupOnlineItem(entry.ItemCode);
                if (info != null && info.IsEquipment && info.Part == EquipmentParts.Weapon)
                {
                    weapon = info;
                }
            }
            int applied = ApplyOnlineAvatars(avatars, ref unknownItemCount, ref invalidEquipSlotCount);
            _seedWeapon = weapon;
            return applied + (weapon != null ? 1 : 0);
        }

        /// <summary>
        /// 给"战斗用的武器"装一个筛子:装上之后,<see cref="WeaponPath"/>(副本里的战斗会话、副本房间读它)在服务端那把武器不合筛子(<paramref name="canFight"/> 返回 false 或抛异常)时返回 null,
        /// 战斗这一侧就退回起手武器——联网非鬼剑士在副本里仍按鬼剑士战斗,拿别的职业的武器配鬼剑士的外观会没有图层与攻击框、打不到怪。
        /// 对同一把武器只问一次(记住上一把的答案);穿上别的武器才重新问。不装筛子(默认)时 <see cref="WeaponPath"/> 与以前一模一样。传 null 摘掉筛子。
        /// </summary>
        public void RestrictCombatWeapon(Func<ItemInfo, bool> canFight)
        {
            _combatWeaponFilter = canFight;
            _combatWeaponChecked = null;
            _combatWeaponAllowed = false;
        }

        private bool AllowsCombatWeapon(ItemInfo weapon)
        {
            if (_combatWeaponFilter == null)
            {
                return true;
            }
            if (!ReferenceEquals(weapon, _combatWeaponChecked))
            {
                bool allowed;
                try
                {
                    allowed = _combatWeaponFilter(weapon);
                }
                catch (Exception)
                {
                    allowed = false;
                }
                _combatWeaponChecked = weapon;
                _combatWeaponAllowed = allowed;
            }
            return _combatWeaponAllowed;
        }

        private readonly ItemInfo[] _onlineAvatarByPart = new ItemInfo[EquipmentParts.AuroraAvatar + 1];
        private readonly uint[] _onlineAvatarClearByPart = new uint[EquipmentParts.AuroraAvatar + 1];
        private IReadOnlyList<ItemInfo> _onlineAvatarItems = Array.AsReadOnly(new ItemInfo[0]);
        private IReadOnlyList<OnlineAvatarClone> _onlineAvatarClones = Array.AsReadOnly(new OnlineAvatarClone[0]);

        /// <summary>
        /// 服务端下发的、身上穿着的时装(槽 0 到 9,按部位号从小到大,认得出且部位对得上的件)。只管"外观",不进装备栏(<see cref="Worn"/>)、不影响属性;
        /// 联网主角由 <see cref="ApplyOnlineItems"/> 写入,离线与没同步过时是空表。
        /// </summary>
        public IReadOnlyList<ItemInfo> OnlineAvatarItems => _onlineAvatarItems;

        /// <summary>
        /// 外观清单里每个时装槽的"清除装扮号"(服务端详细装备记录里每个时装槽带的 u32,<see cref="OnlineItemSlotEntry.ClearAvatarCode"/>)在物品目录里解析成什么(S-7),
        /// 与 <see cref="OnlineAvatarItems"/> 一一对应、同样按部位号从小到大:进了清单的槽各一项,没进清单的槽(编号认不得、不是装备、部位对不上)没有。
        /// 假设 H(未验证):这个号是被克隆那件时装的物品编号;容器自己画不出来时,<see cref="AvatarSession"/> 用 <see cref="AvatarCloneState.Resolved"/> 的那一件顶上。
        /// 纯读:不影响 <see cref="OnlineItemSyncReport"/> 的任何计数(清除装扮号解析失败不算未知物品也不算槽位无效)。联网主角由 <see cref="ApplyOnlineItems"/> 写入,离线与没同步过时是空表。
        /// </summary>
        public IReadOnlyList<OnlineAvatarClone> OnlineAvatarClones => _onlineAvatarClones;

        /// <summary>
        /// 服务端时装清单的变化次数(哪个部位穿哪件变了、或哪个部位的"清除装扮号"变了才加一;只是换了强化等级之类不算):宿主据此重新同步主角外观。
        /// </summary>
        public int OnlineAvatarVersion { get; private set; }

        /// <summary>
        /// 按联网选中角色在内存中建立主角进度(绝不读写离线 <see cref="HeroSave"/>):
        /// 仅鬼剑士(<see cref="EquipRules.SwordmanJob"/>)套用真实一转与觉醒成长增量;其他职业显式退回鬼剑士基础数据并标记 <see cref="IsJobFallback"/>。
        /// 例外只在"成长"一件事上(神枪手线 M2):联网枪手系(职业 2、5,<see cref="JobCombatProfile.IsGunner"/>)的属性曲线取自<b>自己职业</b>的 .chr
        /// (<c>[initial value]</c> 与成长块、觉醒块,成长类型与觉醒按档案值夹取:<see cref="GrowthGrowtype"/>、<see cref="GrowthAwakening"/>,<see cref="GrowthFromJob"/> 为真);
        /// 自己的角色脚本读不到或没有 <c>[initial value]</c> 时退回鬼剑士曲线(<see cref="GrowthFromJob"/> 为假)。
        /// 其余一概不变:<see cref="Job"/>、<see cref="Growtype"/>、<see cref="Awakening"/>、技能目录与白送技能、装备规则、外观、<see cref="IsJobFallback"/> 都还是退回鬼剑士那一套。
        /// </summary>
        public static HeroProgress CreateOnline(GameData data, MobRewardTable rewards, OnlineHeroProfile profile)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }
            if (profile == null)
            {
                throw new ArgumentNullException(nameof(profile));
            }
            bool fallback = profile.Job != EquipRules.SwordmanJob;
            CharacterDef chr = data.GetCharacter(EquipRules.SwordmanJob);
            if (chr == null)
            {
                return null;
            }
            int pickedGrowtype = Math.Max(0, profile.GrowType);                       // 档案里的成长类型与觉醒按这个夹取:鬼剑士的进度与枪手的成长块共用这两个值
            int pickedAwakening = Math.Max(0, Math.Min(2, profile.Awakening));
            int growtype = fallback ? DefaultGrowtype : pickedGrowtype;
            int awakening = fallback ? 0 : pickedAwakening;
            CharacterGrowth growth = data.GetGrowth(chr);
            bool growthFromJob = false;
            if (JobCombatProfile.IsGunner(profile.Job))                               // 神枪手线 M2:枪手系的成长取自己职业的 .chr;读不到或没有 [initial value] 就留着鬼剑士的曲线
            {
                CharacterDef jobChr = data.GetCharacter(profile.Job);
                CharacterGrowth jobGrowth = jobChr == null ? null : data.GetGrowth(jobChr);
                if (jobGrowth != null && jobGrowth.HasInitial)
                {
                    growth = jobGrowth;
                    growthFromJob = true;
                }
            }
            ExpTable table = data.ExpTable;
            var progress = new HeroProgress(
                table,
                data.SpTable,
                growth,
                rewards ?? MobRewardTable.Placeholder(table),
                data.ExpRates,
                profile.Level < 1 ? 1 : profile.Level,
                exp: -1,
                growtype: growtype,
                awakening: awakening);
            progress._isOnline = true;
            progress._onlineCatalog = new ItemCatalog(data);
            progress._onlineData = data;            // 非鬼剑士的联网技能视图按真实职业读技能目录(HeroProgress.OnlineSkills.cs)
            progress._onlineJob = profile.Job;
            progress.HeroName = profile.Name;
            progress.Job = chr.Job;
            progress.IsJobFallback = fallback;
            progress.OnlineJob = profile.Job;
            if (growthFromJob)
            {
                progress.GrowthFromJob = true;                // 成长块的下标另存,不写进 Growtype/Awakening(它们还决定主技能簿的白送技能,枪手仍按鬼剑士的技能表走)
                progress._growthGrowtype = pickedGrowtype;
                progress._growthAwakening = pickedAwakening;
            }
            progress.AttachSkills(SkillCatalog.Load(data, chr.Job), chr.Tags.Lines, grantTotalPoints: true);
            progress.SeedOnlineLook(profile.AppearanceSeed);   // 外观先以角色列表里的紧凑记录起步;进城后收到装备数据再以它为准(T-D)
            return progress;
        }

        /// <summary>
        /// 宿主入口(公开签名不引用 <c>Dnf.Game</c>,保证无传递引用的客户端程序集在 Unity 下不产生 CS0012):
        /// 按联网角色档案从数据资源建立不落盘的在线 <see cref="HeroProgress"/>,可选直接应用进城物品同步数据与技能同步数据
        /// (<paramref name="skills"/> 没有数据时不调 <see cref="ApplyOnlineSkills"/>,主角与以前一模一样)。
        /// </summary>
        public static HeroProgress CreateForOnlineHero(DnfAssets assets, OnlineHeroProfile profile, OnlineItemSyncData items = null, OnlineSkillSyncData skills = null)
        {
            if (assets == null)
            {
                throw new ArgumentNullException(nameof(assets));
            }
            if (profile == null)
            {
                throw new ArgumentNullException(nameof(profile));
            }
            var data = new GameData(new PvfScriptSource(assets.Pvf));
            HeroProgress progress = CreateOnline(data, MobRewards.Load(assets, data.ExpTable), profile);
            if (progress != null && items != null)
            {
                progress.ApplyOnlineItems(items);
            }
            if (progress != null && skills != null && skills.HasData)
            {
                progress.ApplyOnlineSkills(skills);
            }
            return progress;
        }

        /// <summary>
        /// 把线上物品同步数据应用到内存中的联网主角(只给 <see cref="IsOnline"/> 为真的实例用,绝不读写 <see cref="HeroSave"/>,
        /// 也不改动 <see cref="GoldGained"/> 与 <see cref="ItemsGained"/>)。
        /// </summary>
        public OnlineItemSyncReport ApplyOnlineItems(OnlineItemSyncData data)
        {
            if (!_isOnline)
            {
                throw new InvalidOperationException("只有联网主角才能应用线上物品同步数据");
            }
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            bool goldSynced = false;
            bool inventorySynced = false;
            bool equipsSynced = false;
            int bagApplied = 0;
            int quickApplied = 0;
            int equipsApplied = 0;
            int unknownItemCount = 0;
            long overflowItemCount = 0;
            int invalidEquipSlotCount = 0;
            int avatarsApplied = 0;

            if (data.HasGold)
            {
                Gold = data.Gold < 0L ? 0L : data.Gold;
                goldSynced = true;
            }

            if (data.HasBagData)
            {
                Bag.Clear();
                Quick.ClearAll();
                inventorySynced = true;

                IReadOnlyList<OnlineItemSlotEntry> quickEntries = data.QuickEntries;
                for (int i = 0; i < quickEntries.Count; i++)
                {
                    OnlineItemSlotEntry entry = quickEntries[i];
                    if (entry == null)
                    {
                        continue;
                    }
                    ItemInfo info = LookupOnlineItem(entry.ItemCode);
                    if (info == null)
                    {
                        unknownItemCount++;
                        continue;
                    }
                    ItemInfo resolved = WithOnlineEquipInstance(info, entry);
                    int count = resolved.IsEquipment ? 1 : Math.Max(1, entry.Count);
                    int put = Bag.Add(resolved, count);
                    if (put < count)
                    {
                        overflowItemCount += (long)count - put;
                    }
                    int quickSlot = entry.Slot - 3;
                    if (quickSlot >= 0 && quickSlot < QuickSlots.Count && Quick.Set(quickSlot, resolved))
                    {
                        quickApplied++;
                    }
                }

                IReadOnlyList<OnlineItemSlotEntry> bagEntries = data.BagEntries;
                for (int i = 0; i < bagEntries.Count; i++)
                {
                    OnlineItemSlotEntry entry = bagEntries[i];
                    if (entry == null)
                    {
                        continue;
                    }
                    ItemInfo info = LookupOnlineItem(entry.ItemCode);
                    if (info == null)
                    {
                        unknownItemCount++;
                        continue;
                    }
                    ItemInfo resolved = WithOnlineEquipInstance(info, entry);
                    int count = resolved.IsEquipment ? 1 : Math.Max(1, entry.Count);
                    int put = Bag.Add(resolved, count);
                    if (put > 0)
                    {
                        bagApplied++;
                    }
                    if (put < count)
                    {
                        overflowItemCount += (long)count - put;
                    }
                }
            }

            if (data.HasEquipData)
            {
                equipsSynced = true;
                _equipDataSeen = true;   // 装备数据到了,以它为准:角色列表紧凑记录的起点作废(SeedOnlineLook)
                _seedWeapon = null;
                var desired = new ItemInfo[EquipmentSlots.Count];
                IReadOnlyList<OnlineItemSlotEntry> wornEquips = data.WornEquips;
                for (int i = 0; i < wornEquips.Count; i++)
                {
                    OnlineItemSlotEntry entry = wornEquips[i];
                    if (entry == null)
                    {
                        continue;
                    }
                    int part = entry.Slot;
                    if (!EquipmentSlots.IsSlot(part))
                    {
                        invalidEquipSlotCount++;
                        continue;
                    }
                    ItemInfo info = LookupOnlineItem(entry.ItemCode);
                    if (info == null || !info.IsEquipment)
                    {
                        unknownItemCount++;
                        continue;
                    }
                    ItemInfo resolved = WithOnlineEquipInstance(info, entry);
                    ItemInfo existing = Worn.Get(part);
                    if (existing != null
                        && ReferenceEquals(existing.Definition, resolved.Definition)
                        && Equals(existing.Instance, resolved.Instance))
                    {
                        resolved = existing;
                    }
                    desired[part - EquipmentSlots.First] = resolved;
                }
                for (int offset = 0; offset < EquipmentSlots.Count; offset++)
                {
                    int part = EquipmentSlots.First + offset;
                    ItemInfo next = desired[offset];
                    if (next == null)
                    {
                        Worn.Take(part);
                    }
                    else
                    {
                        Worn.Restore(part, next);
                    }
                }
                equipsApplied = Worn.EquippedCount;
                avatarsApplied = ApplyOnlineAvatars(data.WornAvatars, ref unknownItemCount, ref invalidEquipSlotCount);
            }

            int clampedOverflow = overflowItemCount > int.MaxValue ? int.MaxValue : (int)overflowItemCount;
            return new OnlineItemSyncReport(
                goldSynced,
                inventorySynced,
                equipsSynced,
                bagApplied,
                quickApplied,
                equipsApplied,
                unknownItemCount,
                clampedOverflow,
                invalidEquipSlotCount,
                data.UnmodeledAvatarBagCount,
                data.UnmodeledCargoCount,
                data.UnmodeledPetBagCount,
                data.UnmodeledAccountCargoCount,
                data.UnmodeledExpandEquipCount,
                avatarsApplied);
        }

        /// <summary>
        /// 把服务端的时装槽(0 到 9)记成外观清单:槽号越界、物品的部位与槽号对不上的算槽位无效,编号查不到或不是装备的算未知,都不记;
        /// 同一槽给了多条时后一条为准(它带的"清除装扮号"也跟着它)。清单(按部位)与上一次不同、或某个部位的"清除装扮号"与上一次不同,才让 <see cref="OnlineAvatarVersion"/> 加一。
        /// "清除装扮号"只记不数:解析失败不进 <paramref name="unknownItemCount"/>、<paramref name="invalidEquipSlotCount"/>(见 <see cref="OnlineAvatarClones"/>)。返回记下的件数。
        /// </summary>
        private int ApplyOnlineAvatars(IReadOnlyList<OnlineItemSlotEntry> entries, ref int unknownItemCount, ref int invalidEquipSlotCount)
        {
            var desired = new ItemInfo[_onlineAvatarByPart.Length];
            var desiredClear = new uint[desired.Length];
            for (int i = 0; entries != null && i < entries.Count; i++)
            {
                OnlineItemSlotEntry entry = entries[i];
                if (entry == null)
                {
                    continue;
                }
                int part = entry.Slot;
                if (part < 0 || part >= desired.Length)
                {
                    invalidEquipSlotCount++;
                    continue;
                }
                ItemInfo info = LookupOnlineItem(entry.ItemCode);
                if (info == null || !info.IsEquipment)
                {
                    unknownItemCount++;
                    continue;
                }
                if (info.Part != part)
                {
                    invalidEquipSlotCount++;
                    continue;
                }
                desired[part] = info;
                desiredClear[part] = entry.ClearAvatarCode;
            }
            bool changed = false;
            var list = new List<ItemInfo>(desired.Length);
            for (int part = 0; part < desired.Length; part++)
            {
                ItemInfo before = _onlineAvatarByPart[part];
                ItemInfo next = desired[part];
                uint clearBefore = _onlineAvatarClearByPart[part];
                uint clearNext = next != null ? desiredClear[part] : 0u;
                if ((before == null) != (next == null) || (before != null && before.Code != next.Code) || clearBefore != clearNext)
                {
                    changed = true;
                }
                _onlineAvatarByPart[part] = next;
                _onlineAvatarClearByPart[part] = clearNext;
                if (next != null)
                {
                    list.Add(next);
                }
            }
            if (changed)
            {
                _onlineAvatarItems = Array.AsReadOnly(list.ToArray());
                var clones = new List<OnlineAvatarClone>(list.Count);
                for (int part = 0; part < desired.Length; part++)
                {
                    if (desired[part] != null)
                    {
                        clones.Add(ResolveAvatarClone(part, _onlineAvatarClearByPart[part]));
                    }
                }
                _onlineAvatarClones = Array.AsReadOnly(clones.ToArray());
                OnlineAvatarVersion++;
            }
            return list.Count;
        }

        /// <summary>
        /// 一个时装槽的"清除装扮号"解析成什么:0 与 0xFFFFFFFF 是没有克隆;号码有效但目录里查不到(包括比 int 最大值还大的)是 <see cref="AvatarCloneState.Absent"/>;
        /// 查到了但不是装备是 <see cref="AvatarCloneState.NotEquipment"/>;查到装备但部位不是这个槽是部位对不上;部位一致就是它(假设 H:被克隆那件时装的物品编号)。
        /// </summary>
        private OnlineAvatarClone ResolveAvatarClone(int part, uint code)
        {
            if (code == 0 || code == uint.MaxValue)
            {
                return new OnlineAvatarClone(part, code, AvatarCloneState.NotCloned, null);
            }
            ItemInfo donor = LookupOnlineItem(code);
            if (donor == null)
            {
                return new OnlineAvatarClone(part, code, AvatarCloneState.Absent, null);
            }
            if (!donor.IsEquipment)
            {
                return new OnlineAvatarClone(part, code, AvatarCloneState.NotEquipment, null);
            }
            if (donor.Part != part)
            {
                return new OnlineAvatarClone(part, code, AvatarCloneState.WrongPart, null);
            }
            return new OnlineAvatarClone(part, code, AvatarCloneState.Resolved, donor);
        }

        private ItemInfo LookupOnlineItem(uint itemCode)
        {
            if (_onlineCatalog == null || itemCode > int.MaxValue)
            {
                return null;
            }
            return _onlineCatalog.Get((int)itemCode);
        }

        private static ItemInfo WithOnlineEquipInstance(ItemInfo info, OnlineItemSlotEntry entry)
        {
            if (!info.IsEquipment)
            {
                return info;
            }
            int upgrade = entry.UpgradeLevel < 0 ? 0 : (entry.UpgradeLevel > 255 ? 255 : entry.UpgradeLevel);
            int enchant = entry.EnchantCode <= int.MaxValue ? (int)entry.EnchantCode : 0;
            int grade = Math.Max(0, entry.GradeValue);
            if (upgrade == 0 && !entry.IsAmplified && entry.IsIdentified && enchant == 0 && grade == 0)
            {
                return info;
            }
            return info.WithInstance(new EquipInstance(upgrade, entry.IsAmplified, entry.IsIdentified, enchant, grade));
        }
    }
}
