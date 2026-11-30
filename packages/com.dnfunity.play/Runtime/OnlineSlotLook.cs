using System;
using System.Collections.Generic;
using Dnf.Data;
using Dnf.Game;
using Dnf.Render;
using Dnf.Script;

// 本项目自己的设计(T-E):联网选角界面的头像也要穿服务端角色列表里给的武器与时装(E-411:紧凑记录只含槽 0 到 11,槽号等于部位号,0 到 9 是时装、10 是武器)。
// 选角界面是 Play 层的(CharacterSelectScene.ForOnline),物品目录与外观读取都在 Play 里完成,宿主不用动。
namespace Dnf.Play
{
    /// <summary>
    /// 给选角界面里的联网角色穿上服务端列表给的武器与时装(<see cref="OnlineLook.Dress"/>):按角色(服务端条目)缓存结果,同一个角色只穿一次;
    /// 物品按编号从游戏数据的物品目录里取(第一次要用时才建目录)。读不出的物品、画不出来的件整件跳过,永不抛异常;没有装备记录的角色原样用基础形象。
    /// 紧凑记录里的"清除装扮号"(<see cref="OnlineCharacterEquip.ClearAvatar"/>)语义没验证(见 Net 层的注释),这里不用。
    /// </summary>
    public sealed class OnlineSlotLook
    {
        private sealed class Result
        {
            public AvatarOutfit Outfit;
            public OnlineLookReport Report;
        }

        private readonly DnfAssets _assets;
        private readonly Func<int, ItemInfo> _lookup;
        private readonly Dictionary<OnlineCharacterEntry, Result> _cache = new Dictionary<OnlineCharacterEntry, Result>();
        private ItemCatalog _catalog;

        /// <param name="assets">游戏数据。</param>
        /// <param name="lookup">按物品编号取物品的函数;没给就用游戏数据的物品目录(测试里换成合成的)。</param>
        public OnlineSlotLook(DnfAssets assets, Func<int, ItemInfo> lookup = null)
        {
            _assets = assets ?? throw new ArgumentNullException(nameof(assets));
            _lookup = lookup ?? LookupInCatalog;
        }

        /// <summary>
        /// 角色 <paramref name="slot"/> 穿好服务端装备的外观(以 <paramref name="baseOutfit"/> 为底座);不是联网角色、没有装备记录、一件也穿不上都返回 <paramref name="baseOutfit"/> 本身。
        /// </summary>
        public AvatarOutfit Dress(CharacterSlot slot, AvatarOutfit baseOutfit)
        {
            if (baseOutfit == null || slot == null || slot.Online == null || slot.Online.Equips.Count == 0)
            {
                return baseOutfit;
            }
            Result result = Resolve(slot.Online, baseOutfit);
            return result.Outfit;
        }

        /// <summary>角色 <paramref name="slot"/> 最近一次穿装备的对账(计数);没穿过(不是联网角色、没有装备记录)返回 null。</summary>
        public OnlineLookReport? ReportOf(CharacterSlot slot)
        {
            if (slot?.Online != null && _cache.TryGetValue(slot.Online.Entry, out Result result))
            {
                return result.Report;
            }
            return null;
        }

        private Result Resolve(CharacterSlotOnline online, AvatarOutfit baseOutfit)
        {
            if (_cache.TryGetValue(online.Entry, out Result cached))
            {
                return cached;
            }
            var items = new List<ItemInfo>(online.Equips.Count);
            foreach (OnlineCharacterEquip equip in online.Equips)
            {
                if (equip == null || equip.ItemId == 0 || equip.ItemId > int.MaxValue)
                {
                    continue;
                }
                ItemInfo info = SafeLookup((int)equip.ItemId);
                if (info != null && info.IsEquipment && info.Part == equip.Slot)
                {
                    items.Add(info);
                }
            }
            AvatarOutfit dressed;
            OnlineLookReport report;
            try
            {
                dressed = OnlineLook.Dress(_assets, baseOutfit, online.Job, items, out report);
            }
            catch (Exception e) when (e is DnfFormatException || e is System.IO.IOException || e is KeyNotFoundException || e is InvalidOperationException)
            {
                dressed = baseOutfit;
                report = new OnlineLookReport(online.Job, OnlineWeaponLook.None, 0, 0);
            }
            var result = new Result { Outfit = dressed, Report = report };
            _cache[online.Entry] = result;
            return result;
        }

        private ItemInfo SafeLookup(int code)
        {
            try
            {
                return _lookup(code);
            }
            catch (Exception e) when (e is DnfFormatException || e is System.IO.IOException || e is KeyNotFoundException || e is InvalidOperationException)
            {
                return null;
            }
        }

        private ItemInfo LookupInCatalog(int code)
        {
            if (_catalog == null)
            {
                _catalog = new ItemCatalog(new GameData(new PvfScriptSource(_assets.Pvf)));
            }
            return _catalog.Get(code);
        }
    }
}
