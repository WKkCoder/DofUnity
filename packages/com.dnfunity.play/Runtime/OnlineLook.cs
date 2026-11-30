using System;
using System.Collections.Generic;
using System.Globalization;
using Dnf.Data;
using Dnf.Game;
using Dnf.Render;

// 本项目自己的设计(T-E):联网主角的外观要跟服务端下发的职业、武器与时装走。服务端的物品不一定都"画得出来"(脚本不在、没有本职业的图层、图片缺),
// 画不出来的件整件跳过并计数,不抛异常、也不画缺一块的部位(与 AvatarWardrobe.CanShow 的约定一致)。这里放两样东西:
// ① 对账结果(OnlineLookReport:只有计数与枚举,没有物品编号与路径,可以直接写日志);② 读一件服务端武器、一件服务端时装并判断画不画得出来的纯函数,
// 以及"一次性给一套基础形象穿上一组服务端装备"(选角界面用,Dress)。
namespace Dnf.Play
{
    /// <summary>服务端下发的武器在外观上的结果。</summary>
    public enum OnlineWeaponLook
    {
        /// <summary>服务端没有给武器(外观上是基础形象自带的,鬼剑士是起手武器,别的职业没有)。</summary>
        None = 0,

        /// <summary>外观上穿的就是服务端那一把。</summary>
        Shown = 1,

        /// <summary>服务端给了武器,但画不出来(脚本不在、没有本职业的图层、图片缺),已跳过。</summary>
        Skipped = 2,
    }

    /// <summary>
    /// 一次外观对账的结果:职业、武器的去向,以及服务端下发的时装件数、真画出来的件数。只有计数与枚举,不含物品编号、名字与路径。
    /// </summary>
    public readonly struct OnlineLookReport : IEquatable<OnlineLookReport>
    {
        public OnlineLookReport(int job, OnlineWeaponLook weapon, int avatarsWanted, int avatarsShown)
        {
            Job = job;
            Weapon = weapon;
            AvatarsWanted = avatarsWanted < 0 ? 0 : avatarsWanted;
            AvatarsShown = avatarsShown < 0 ? 0 : (avatarsShown > AvatarsWanted ? AvatarsWanted : avatarsShown);
        }

        /// <summary>外观按哪个职业画(职业号)。</summary>
        public int Job { get; }

        /// <summary>服务端那把武器的去向。</summary>
        public OnlineWeaponLook Weapon { get; }

        /// <summary>服务端下发了几件时装(部位 0 到 9 里有物品的)。</summary>
        public int AvatarsWanted { get; }

        /// <summary>其中真穿在外观上的几件。</summary>
        public int AvatarsShown { get; }

        /// <summary>画不出来而跳过的时装件数。</summary>
        public int AvatarsSkipped => AvatarsWanted - AvatarsShown;

        public bool Equals(OnlineLookReport other)
        {
            return Job == other.Job && Weapon == other.Weapon && AvatarsWanted == other.AvatarsWanted && AvatarsShown == other.AvatarsShown;
        }

        public override bool Equals(object obj) => obj is OnlineLookReport other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = Job;
                hash = hash * 31 + (int)Weapon;
                hash = hash * 31 + AvatarsWanted;
                hash = hash * 31 + AvatarsShown;
                return hash;
            }
        }

        /// <summary>武器去向的日志写法:<c>none</c>、<c>shown</c>、<c>skipped</c>。</summary>
        public static string WeaponToken(OnlineWeaponLook weapon)
        {
            switch (weapon)
            {
                case OnlineWeaponLook.Shown: return "shown";
                case OnlineWeaponLook.Skipped: return "skipped";
                default: return "none";
            }
        }

        public override string ToString()
        {
            return "job=" + Job.ToString(CultureInfo.InvariantCulture)
                + " weapon=" + WeaponToken(Weapon)
                + " avatars=" + AvatarsWanted.ToString(CultureInfo.InvariantCulture)
                + " shown=" + AvatarsShown.ToString(CultureInfo.InvariantCulture)
                + " skipped=" + AvatarsSkipped.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>读一件服务端武器、一件服务端时装并判断画不画得出来;以及给一套基础形象一次性穿上一组服务端装备(选角界面用)。</summary>
    public static class OnlineLook
    {
        /// <summary>
        /// 读一把武器:脚本读得出、是武器、按 <paramref name="cls"/> 这个职业有图层、每个图层的图片都读得出(<see cref="HeroLook.HasShowableLayers"/>)。
        /// 画不出来返回 false(<paramref name="weapon"/> 为 null),永不抛异常(脚本损坏也算画不出来)。
        /// </summary>
        public static bool TryReadWeapon(DnfAssets assets, AvatarClass cls, string equPath, out AvatarItem weapon)
        {
            weapon = null;
            if (assets == null)
            {
                throw new ArgumentNullException(nameof(assets));
            }
            if (cls == null || string.IsNullOrEmpty(equPath))
            {
                return false;
            }
            AvatarItem read;
            try
            {
                read = AvatarItem.Read(assets, cls, equPath.Replace('\\', '/'));
            }
            catch (DnfFormatException)
            {
                return false;
            }
            if (!HeroLook.HasShowableLayers(assets, read))
            {
                return false;
            }
            weapon = read;
            return true;
        }

        /// <summary>
        /// 读一件时装:脚本读得出、是装扮部位 <paramref name="part"/> 的装备、衣柜(<see cref="AvatarWardrobe.CanShow"/>:本职业有 [variation]、图层与图片齐全)穿得出来。
        /// 画不出来返回 false(<paramref name="item"/> 为 null),永不抛异常。
        /// </summary>
        public static bool TryReadAvatar(DnfAssets assets, AvatarWardrobe wardrobe, string equPath, int part, out AvatarItem item)
        {
            item = null;
            if (assets == null)
            {
                throw new ArgumentNullException(nameof(assets));
            }
            if (wardrobe == null || string.IsNullOrEmpty(equPath))
            {
                return false;
            }
            AvatarItem read;
            try
            {
                read = AvatarItem.Read(assets, wardrobe.Base.Class, equPath.Replace('\\', '/'));
            }
            catch (DnfFormatException)
            {
                return false;
            }
            if (read == null || AvatarWardrobe.PartOf(read) != part || !wardrobe.CanShow(read))
            {
                return false;
            }
            item = read;
            return true;
        }

        /// <summary>
        /// 给基础形象 <paramref name="baseOutfit"/> 穿上一组服务端装备:部位 10 的武器换掉底座上的武器,部位 0 到 9 的时装按部位替换,其余物品忽略;
        /// 武器、时装画不出来就整件跳过(武器跳过时底座上的武器也脱掉:宁可空手,也不拿别的武器冒充),计数在 <paramref name="report"/> 里。永不抛异常。
        /// 同一部位给了多件时取最后一件。<paramref name="job"/> 只写进对账结果。
        /// </summary>
        public static AvatarOutfit Dress(DnfAssets assets, AvatarOutfit baseOutfit, int job, IEnumerable<ItemInfo> items, out OnlineLookReport report)
        {
            if (assets == null)
            {
                throw new ArgumentNullException(nameof(assets));
            }
            if (baseOutfit == null)
            {
                throw new ArgumentNullException(nameof(baseOutfit));
            }
            var wardrobe = new AvatarWardrobe(assets, baseOutfit);
            ItemInfo weaponInfo = null;
            var avatarInfos = new ItemInfo[AvatarWardrobe.PartCount];
            if (items != null)
            {
                foreach (ItemInfo info in items)
                {
                    if (info == null || !info.IsEquipment)
                    {
                        continue;
                    }
                    if (info.Part == EquipmentParts.Weapon)
                    {
                        weaponInfo = info;
                    }
                    else if (EquipmentParts.IsAvatar(info.Part))
                    {
                        avatarInfos[info.Part] = info;
                    }
                }
            }
            OnlineWeaponLook weaponLook = OnlineWeaponLook.None;
            if (weaponInfo != null)
            {
                if (TryReadWeapon(assets, baseOutfit.Class, weaponInfo.Path, out AvatarItem weapon))
                {
                    wardrobe.SetWeapon(weapon);
                    weaponLook = OnlineWeaponLook.Shown;
                }
                else
                {
                    wardrobe.SetWeapon(null);
                    weaponLook = OnlineWeaponLook.Skipped;
                }
            }
            int wanted = 0;
            int shown = 0;
            for (int part = 0; part < AvatarWardrobe.PartCount; part++)
            {
                if (avatarInfos[part] == null)
                {
                    continue;
                }
                wanted++;
                if (TryReadAvatar(assets, wardrobe, avatarInfos[part].Path, part, out AvatarItem avatar) && wardrobe.Wear(avatar))
                {
                    shown++;
                }
            }
            report = new OnlineLookReport(job, weaponLook, wanted, shown);
            return wardrobe.Current;
        }
    }
}
