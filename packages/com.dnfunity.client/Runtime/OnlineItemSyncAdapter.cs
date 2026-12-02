using System;
using System.Collections.Generic;
using Dnf.Net.Session;
using Dnf.Play;

namespace Dnf.Client
{
    /// <summary>
    /// 纯适配器:把 Net 层的 <see cref="ItemSyncSnapshot"/> 转成 Play 层中立的 <see cref="OnlineItemSyncData"/>,
    /// 不接触本地存档,也不引用 <c>Dnf.Game</c>。
    /// </summary>
    public static class OnlineItemSyncAdapter
    {
        public const ushort QuickSlotFirst = 3;
        public const ushort QuickSlotLast = 8;
        public const ushort BagItemSlotFirst = 9;
        public const ushort WornEquipSlotFirst = 10;
        public const ushort WornEquipSlotLast = 21;

        /// <summary>身上穿着的时装槽(部位 0 到 9:帽子、头发、脸、上衣、裤子、鞋、胸饰、腰饰、皮肤、灵气);只管外观,不进装备栏。</summary>
        public const ushort AvatarSlotFirst = 0;
        public const ushort AvatarSlotLast = 9;

        public static OnlineItemSyncData ToPlayData(ItemSyncSnapshot snapshot, ushort? selfUid = null)
        {
            if (snapshot == null)
            {
                return new OnlineItemSyncData(false, 0L, null, null, null, false, false);
            }

            bool hasGold = snapshot.Currency != null && snapshot.Currency.Gold.HasValue;
            long gold = hasGold ? snapshot.Currency.Gold.Value : 0L;

            bool hasBagData = snapshot.Bag != null;
            var quickEntries = new List<OnlineItemSlotEntry>();
            var bagEntries = new List<OnlineItemSlotEntry>();
            if (snapshot.Bag != null)
            {
                IReadOnlyList<ItemEntry> entries = snapshot.Bag.Entries;
                for (int i = 0; i < entries.Count; i++)
                {
                    ItemEntry entry = entries[i];
                    if (entry == null)
                    {
                        continue;
                    }
                    if (entry.Slot >= QuickSlotFirst && entry.Slot <= QuickSlotLast)
                    {
                        quickEntries.Add(ToSlotEntry(entry, isEquip: false));
                    }
                    else if (entry.Slot >= BagItemSlotFirst)
                    {
                        bagEntries.Add(ToSlotEntry(entry, isEquip: false));
                    }
                }
            }

            bool hasEquipData = snapshot.SelfView != null || snapshot.BodyEquip != null;
            var wornBySlot = new Dictionary<ushort, OnlineItemSlotEntry>();
            var avatarBySlot = new Dictionary<ushort, OnlineItemSlotEntry>();
            if (snapshot.SelfView != null)
            {
                IReadOnlyList<ItemEntry> equips = snapshot.SelfView.DetailedEquips;
                for (int i = 0; i < equips.Count; i++)
                {
                    ItemEntry entry = equips[i];
                    if (entry != null && IsWornEquipSlot(entry.Slot))
                    {
                        wornBySlot[entry.Slot] = ToSlotEntry(entry, isEquip: true);
                    }
                    else if (entry != null && IsAvatarEquipSlot(entry.Slot))
                    {
                        avatarBySlot[entry.Slot] = ToSlotEntry(entry, isEquip: true);
                    }
                }
            }
            if (snapshot.BodyEquip != null)
            {
                IReadOnlyList<ItemEntry> body = snapshot.BodyEquip.Entries;
                for (int i = 0; i < body.Count; i++)
                {
                    ItemEntry entry = body[i];
                    if (entry != null && IsWornEquipSlot(entry.Slot))
                    {
                        wornBySlot[entry.Slot] = ToSlotEntry(entry, isEquip: true);
                    }
                    else if (entry != null && IsAvatarEquipSlot(entry.Slot))
                    {
                        // 身上装备增量盖过同槽的详细记录:同物品沿用详细记录里的"清除装扮号"(增量形没有这个字段),换了物品清零
                        avatarBySlot.TryGetValue(entry.Slot, out OnlineItemSlotEntry detailed);
                        avatarBySlot[entry.Slot] = CarryClearAvatar(ToSlotEntry(entry, isEquip: true), detailed);
                    }
                }
            }

            OnlineItemSlotEntry[] wornEquips = SortedEntries(wornBySlot);

            return new OnlineItemSyncData(
                hasGold,
                gold,
                bagEntries,
                quickEntries,
                wornEquips,
                hasBagData,
                hasEquipData,
                unmodeledAvatarBagCount: snapshot.AvatarBag != null ? snapshot.AvatarBag.Count : 0,
                unmodeledCargoCount: snapshot.Cargo != null ? snapshot.Cargo.Count : 0,
                unmodeledPetBagCount: snapshot.PetBag != null ? snapshot.PetBag.Count : 0,
                unmodeledAccountCargoCount: snapshot.AccountCargo != null ? snapshot.AccountCargo.Count : 0,
                unmodeledExpandEquipCount: CountExpandEquips(snapshot.ExpandEquips, selfUid),
                wornAvatars: SortedEntries(avatarBySlot));
        }

        internal static bool IsWornEquipSlot(ushort slot)
        {
            return slot >= WornEquipSlotFirst && slot <= WornEquipSlotLast;
        }

        internal static bool IsAvatarEquipSlot(ushort slot)
        {
            return slot >= AvatarSlotFirst && slot <= AvatarSlotLast;
        }

        /// <summary>
        /// 一条线上条目 → 中立槽位记录。装备(<paramref name="isEquip"/> 为真)且这个形状带"清除装扮"字段(只有装备详细记录形带,见 <see cref="ItemEntry.HasClearAvatar"/>)时,
        /// 把那个 u32 原样带进 <see cref="OnlineItemSlotEntry.ClearAvatarCode"/>;其余(身上装备增量形、背包、非装备)恒为 0。
        /// </summary>
        internal static OnlineItemSlotEntry ToSlotEntry(ItemEntry entry, bool isEquip)
        {
            int dataClamped = entry.Data > int.MaxValue ? int.MaxValue : (int)entry.Data;
            int count = isEquip ? 1 : dataClamped;
            int gradeValue = !entry.DataIsRemainingTime ? dataClamped : 0;
            return new OnlineItemSlotEntry(
                entry.Slot,
                entry.ItemId,
                count,
                entry.UpgradeLevel,
                entry.IsAmplified,
                entry.IsIdentified,
                entry.EnchantIndex,
                gradeValue,
                isEquip && entry.HasClearAvatar ? entry.ClearAvatar : 0u);
        }

        /// <summary>
        /// 时装槽的更新沿用"清除装扮号":身上装备增量形(NOTI/14 空间 3)没有这个字段,所以它写进来的记录号码是 0;
        /// 同一个槽上前面已经有记录、并且物品编号相同(还是同一件时装,只是服务端又刷了一遍)就把前一条记录的号带过来,
        /// 换了物品(旧号属于旧物品)或前面没有记录就保持新记录原样(0)。新记录自己带了号(别的形状)时以它自己的为准。
        /// </summary>
        internal static OnlineItemSlotEntry CarryClearAvatar(OnlineItemSlotEntry entry, OnlineItemSlotEntry previous)
        {
            if (entry.ClearAvatarCode != 0 || previous == null || previous.ItemCode != entry.ItemCode)
            {
                return entry;
            }
            return new OnlineItemSlotEntry(
                entry.Slot,
                entry.ItemCode,
                entry.Count,
                entry.UpgradeLevel,
                entry.IsAmplified,
                entry.IsIdentified,
                entry.EnchantCode,
                entry.GradeValue,
                previous.ClearAvatarCode);
        }

        internal static OnlineItemSlotEntry[] SortedEntries(Dictionary<ushort, OnlineItemSlotEntry> bySlot)
        {
            if (bySlot.Count == 0)
            {
                return Array.Empty<OnlineItemSlotEntry>();
            }
            ushort[] keys = new ushort[bySlot.Count];
            bySlot.Keys.CopyTo(keys, 0);
            Array.Sort(keys);
            var sorted = new OnlineItemSlotEntry[keys.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                sorted[i] = bySlot[keys[i]];
            }
            return sorted;
        }

        internal static int CountExpandEquips(IReadOnlyList<ExpandEquipNotice> notices, ushort? selfUid)
        {
            if (notices == null || notices.Count == 0)
            {
                return 0;
            }
            int count = 0;
            for (int i = 0; i < notices.Count; i++)
            {
                ExpandEquipNotice notice = notices[i];
                if (notice == null)
                {
                    continue;
                }
                if (selfUid.HasValue && notice.Uid != selfUid.Value)
                {
                    continue;
                }
                IReadOnlyList<ExpandEquipGroup> groups = notice.Groups;
                for (int g = 0; g < groups.Count; g++)
                {
                    ExpandEquipGroup group = groups[g];
                    if (group != null)
                    {
                        count += group.Entries.Count;
                    }
                }
            }
            return count;
        }
    }
}
