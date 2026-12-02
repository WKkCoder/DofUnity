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
        /// <summary>"跳过原因"日志里武器的部位写法(时装部位写部位号 0 到 9,武器排在后面,写这个词)。</summary>
        public const string WeaponPartToken = "weapon";

        /// <summary>
        /// 读一把武器:脚本读得出、是武器、按 <paramref name="cls"/> 这个职业有图层、每个图层的图片都读得出(<see cref="HeroLook.HasShowableLayers"/>)。
        /// 画不出来返回 false(<paramref name="weapon"/> 为 null),永不抛异常(脚本损坏也算画不出来)。
        /// 画不出来的原因见 <see cref="DiagnoseWeapon"/>(同一个核心、同一个判据)。
        /// </summary>
        public static bool TryReadWeapon(DnfAssets assets, AvatarClass cls, string equPath, out AvatarItem weapon)
        {
            weapon = null;
            if (assets == null)
            {
                throw new ArgumentNullException(nameof(assets));
            }
            if (!ReadWeapon(assets, cls, equPath, out AvatarItem read))
            {
                return false;
            }
            weapon = read;
            return true;
        }

        /// <summary>
        /// 读一件时装:脚本读得出、是装扮部位 <paramref name="part"/> 的装备、衣柜(<see cref="AvatarWardrobe.CanShow"/>:本职业有 [variation]、图层与图片齐全)穿得出来。
        /// 画不出来返回 false(<paramref name="item"/> 为 null),永不抛异常。
        /// 画不出来的原因见 <see cref="DiagnoseAvatar"/>(同一个核心、同一个判据)。
        /// </summary>
        public static bool TryReadAvatar(DnfAssets assets, AvatarWardrobe wardrobe, string equPath, int part, out AvatarItem item)
        {
            item = null;
            if (assets == null)
            {
                throw new ArgumentNullException(nameof(assets));
            }
            if (!ReadAvatar(assets, wardrobe, equPath, part, out AvatarItem read))
            {
                return false;
            }
            item = read;
            return true;
        }

        /// <summary>
        /// <see cref="TryReadWeapon"/> 的"诊断版":同一个读取核心、同一个过关判据;画得出来返回 <see cref="AvatarSkipReason.None"/>,
        /// 画不出来时多回答一句"卡在哪一关"(<see cref="AvatarSkip"/>:部位固定是 <see cref="AvatarSkip.WeaponPart"/>)。
        /// 关的先后:读失败 → 不是武器(<see cref="AvatarSkipReason.WrongPart"/>,<c>ActualPart</c> 是脚本的实际装扮部位或 -1)→ 没有 [variation] → 图层为 0 → 有图层的图片读不出。
        /// 武器没有"皮肤"那一关,也不新增任何检查。永不抛异常(任何异常都记成 <see cref="AvatarSkipReason.ReadFailed"/>);只读,不改任何状态。
        /// </summary>
        public static AvatarSkip DiagnoseWeapon(DnfAssets assets, AvatarClass cls, string equPath)
        {
            try
            {
                if (assets == null)
                {
                    return new AvatarSkip(AvatarSkip.WeaponPart, AvatarSkipReason.ReadFailed);
                }
                bool shows = ReadWeapon(assets, cls, equPath, out AvatarItem read);
                if (read == null)
                {
                    return new AvatarSkip(AvatarSkip.WeaponPart, AvatarSkipReason.ReadFailed);
                }
                if (shows)
                {
                    return new AvatarSkip(AvatarSkip.WeaponPart, AvatarSkipReason.None, read.Layers.Count);
                }
                return ClassifyWeapon(assets, read, equPath.Replace('\\', '/'));
            }
            catch (Exception)
            {
                return new AvatarSkip(AvatarSkip.WeaponPart, AvatarSkipReason.ReadFailed);
            }
        }

        /// <summary>
        /// <see cref="TryReadAvatar"/> 的"诊断版":同一个读取核心、同一个过关判据(脚本读得出、部位对、<see cref="AvatarWardrobe.CanShow"/> 过);
        /// 画得出来返回 <see cref="AvatarSkipReason.None"/>,画不出来时多回答一句"卡在哪一关"(<see cref="AvatarSkip"/>)。
        /// 关的先后:读失败(没有衣柜、路径为空、脚本不在或读坏)→ 部位不符(<see cref="AvatarSkipReason.WrongPart"/>,<c>ActualPart</c> 是脚本的实际部位或 -1)
        /// → 本职业没有 [variation](<c>VariationJobs</c> 列出哪些职业有)→ 皮肤部位的皮肤图读不出 → 图层为 0 → 有图层的图片读不出(<c>MissingLayers</c> 数全部缺的)。
        /// 这里不会出现 <see cref="AvatarSkipReason.RuleRejected"/> 与 <see cref="AvatarSkipReason.WearRefused"/>(那是 <see cref="AvatarSession"/> 在规则与穿戴两关记的)。
        /// 永不抛异常(任何异常都记成 <see cref="AvatarSkipReason.ReadFailed"/>);只读,不改任何状态。
        /// </summary>
        public static AvatarSkip DiagnoseAvatar(DnfAssets assets, AvatarWardrobe wardrobe, string equPath, int part)
        {
            try
            {
                if (assets == null)
                {
                    return new AvatarSkip(part, AvatarSkipReason.ReadFailed);
                }
                bool shows = ReadAvatar(assets, wardrobe, equPath, part, out AvatarItem read);
                if (read == null)
                {
                    return new AvatarSkip(part, AvatarSkipReason.ReadFailed);
                }
                if (shows)
                {
                    return new AvatarSkip(part, AvatarSkipReason.None, read.Layers.Count);
                }
                return ClassifyAvatar(assets, read, equPath.Replace('\\', '/'), part);
            }
            catch (Exception)
            {
                return new AvatarSkip(part, AvatarSkipReason.ReadFailed);
            }
        }

        // TryReadWeapon 与 DiagnoseWeapon 共用的"读 + 过关":返回 true = 画得出来。read:读出来的脚本(读失败时为 null;过不了关时也带着,给诊断分类用)。
        // 过关判据就是原来 TryReadWeapon 里的那几步,一个字没改。
        private static bool ReadWeapon(DnfAssets assets, AvatarClass cls, string equPath, out AvatarItem read)
        {
            read = null;
            if (cls == null || string.IsNullOrEmpty(equPath))
            {
                return false;
            }
            try
            {
                read = AvatarItem.Read(assets, cls, equPath.Replace('\\', '/'));
            }
            catch (DnfFormatException)
            {
                read = null;
                return false;
            }
            return HeroLook.HasShowableLayers(assets, read);
        }

        // TryReadAvatar 与 DiagnoseAvatar 共用的"读 + 过关"(同上):原来的 `read == null || PartOf(read) != part || !CanShow(read)` 取反。
        private static bool ReadAvatar(DnfAssets assets, AvatarWardrobe wardrobe, string equPath, int part, out AvatarItem read)
        {
            read = null;
            if (wardrobe == null || string.IsNullOrEmpty(equPath))
            {
                return false;
            }
            try
            {
                read = AvatarItem.Read(assets, wardrobe.Base.Class, equPath.Replace('\\', '/'));
            }
            catch (DnfFormatException)
            {
                read = null;
                return false;
            }
            return read != null && AvatarWardrobe.PartOf(read) == part && wardrobe.CanShow(read);
        }

        // 只在 ReadWeapon 没过关时调用:按过关判据的先后,找出卡在哪一关。最后一关(有图层但图片读不出)就是剩下的唯一情形。
        private static AvatarSkip ClassifyWeapon(DnfAssets assets, AvatarItem read, string path)
        {
            int part = AvatarSkip.WeaponPart;
            int layers = read.Layers.Count;
            if (!string.Equals(read.EquipmentType, "[weapon]", StringComparison.OrdinalIgnoreCase))
            {
                return new AvatarSkip(part, AvatarSkipReason.WrongPart, layers, 0, AvatarWardrobe.PartOf(read));
            }
            if (layers == 0)
            {
                return read.HasVariation
                    ? new AvatarSkip(part, AvatarSkipReason.NoLayers)
                    : new AvatarSkip(part, AvatarSkipReason.NoVariation, 0, 0, AvatarSkip.NotApplicable, VariationJobsOf(assets, path));
            }
            return new AvatarSkip(part, AvatarSkipReason.MissingImage, layers, CountMissingLayers(assets, read));
        }

        // 只在 ReadAvatar 没过关时调用:按过关判据的先后(PartOf、CanShow 里的各关),找出卡在哪一关。
        // 部位号为负时 CanShow 自己会拒绝(它先看 part < 0),所以"部位不符"一关把 part < 0 也算进来;皮肤部位的最后一关是皮肤图,其余部位的最后一关是图层图片,都是各自剩下的唯一情形。
        private static AvatarSkip ClassifyAvatar(DnfAssets assets, AvatarItem read, string path, int part)
        {
            int layers = read.Layers.Count;
            int actual = AvatarWardrobe.PartOf(read);
            if (part < 0 || actual != part)
            {
                return new AvatarSkip(part, AvatarSkipReason.WrongPart, layers, 0, actual);
            }
            if (!read.HasVariation)
            {
                return new AvatarSkip(part, AvatarSkipReason.NoVariation, layers, 0, AvatarSkip.NotApplicable, VariationJobsOf(assets, path));
            }
            if (part == AvatarWardrobe.SkinPart)
            {
                return new AvatarSkip(part, AvatarSkipReason.MissingSkinImage, layers);
            }
            if (layers == 0)
            {
                return new AvatarSkip(part, AvatarSkipReason.NoLayers);
            }
            return new AvatarSkip(part, AvatarSkipReason.MissingImage, layers, CountMissingLayers(assets, read));
        }

        // 一件脚本里第 0 帧读不出的图层数(数全部缺的:没有图片路径的、图片读不出的)。
        private static int CountMissingLayers(DnfAssets assets, AvatarItem item)
        {
            int missing = 0;
            foreach (AvatarLayer layer in item.Layers)
            {
                if (layer.ImagePath == null || !assets.TryGetFrame(layer.ImagePath, 0, out _))
                {
                    missing++;
                }
            }
            return missing;
        }

        // 本机各职业(0 到 EquipRules.JobCount - 1)的外观类逐个读这件脚本,有 [variation] 的职业号(升序)。某个职业的外观类读不出或这件脚本读不出,就当它没有。
        // 代价:脚本有缓存,同一份只解析一次;武器在别的职业有 [variation] 时会为那个职业的类建一次图片文件名表(扫一遍图包索引),每件被拒的件只诊断一次,可以接受。
        private static List<int> VariationJobsOf(DnfAssets assets, string path)
        {
            var jobs = new List<int>();
            for (int job = 0; job < EquipRules.JobCount; job++)
            {
                try
                {
                    AvatarItem other = AvatarItem.Read(assets, JobOutfits.ClassOf(assets, job), path);
                    if (other != null && other.HasVariation)
                    {
                        jobs.Add(job);
                    }
                }
                catch (Exception)
                {
                    // 这个职业的外观类读不出(角色脚本不在)或这件脚本在它那里读不出:不算它有
                }
            }
            return jobs;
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
