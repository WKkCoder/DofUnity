using System;
using System.IO;
using Dnf.Data;
using Dnf.Game;
using Dnf.Render;

namespace Dnf.Play
{
    /// <summary>
    /// 联网枪手(职业 2、5)在副本里没有武器时,攻击面板"装备加成"的占位(G-1c,神枪手线)。
    /// <para>
    /// 为什么要有:枪手档案(<see cref="JobCombatProfile"/>)造的是不带武器的基础外观,联网时装备栏又没有同步,面板的装备加成(<see cref="HeroPanel.Equipment"/>,
    /// 交给伤害公式的"附加基础值" <see cref="AttackerPanel.PhysicalBonusBase"/>)是 0,普攻的公式只剩"等级成长",一击落到下限 1 点,怪物打不死;
    /// 鬼剑士的外观带起手武器,所以有一份武器的攻击数值。这里给没有武器的枪手补一份"与同级鬼剑士持平"的占位:取鬼剑士起手武器
    /// (<see cref="PlaceholderWeaponPath"/>)的四项装备数值(物理攻击、魔法攻击、物理暴击、魔法暴击),加在 <see cref="HeroPanel.WornEquipment(DnfAssets, TownHero, HeroProgress)"/> 算出来的数之上。
    /// </para>
    /// <para>
    /// 只在三条同时满足时给:(a)会话有职业档案;(b)档案是枪手系(<see cref="JobCombatProfile.PlaceholderWeapon"/> 非空,即档案没有起手武器);
    /// (c)主角此刻没有穿任何武器——外观(<see cref="TownHero.Outfit"/>)里没有 <c>[weapon]</c> 件,装备栏(<see cref="HeroProgress.Worn"/>)的武器格也是空的(没有进度时只看外观)。
    /// 其余情形(鬼剑士、没有档案、离线、穿着武器的枪手)面板与没有这一层时逐项相同:穿上真枪之后真枪的 .equ 数值自然由 <see cref="HeroPanel.WornEquipment(DnfAssets, TownHero, HeroProgress)"/> 加进来,占位就让位。
    /// </para>
    /// <para>
    /// 占位只进战斗会话的攻击面板(<see cref="RoomCombatSession.Create"/> 造面板处与装备栏变了重算处),<b>不进</b> <see cref="HeroPanel.WornEquipment(DnfAssets, TownHero, HeroProgress)"/>:
    /// 背包窗口用它显示"实际穿戴的数值",占位不是穿戴的东西。占位读不出(脚本读不到、四个数全零、读脚本抛数据格式或读文件异常)按 0 算,不抛异常,战斗照常。
    /// 这不是"真实攻击面板"(按服务端数据算攻击力,是后面的步骤),也不去物品目录里挑枪的数值,只是让没有武器的枪手不至于每击 1 点。
    /// </para>
    /// </summary>
    public static class JobCombatPanel
    {
        /// <summary>
        /// 占位件:鬼剑士起手武器的装备脚本(完整的 PVF 路径:鬼剑士装备根目录 + "/" + <see cref="DemoHero.StarterWeapon"/>,与 <see cref="HeroLook"/> 补全相对路径的规则一致)。
        /// 枪手档案的 <see cref="JobCombatProfile.PlaceholderWeapon"/> 取这个值。
        /// </summary>
        public const string PlaceholderWeaponPath = DemoHero.SwordmanEquipRoot + "/" + DemoHero.StarterWeapon;

        /// <summary>
        /// 主角此刻有没有穿着武器:外观里有 <c>[weapon]</c> 件(与 <see cref="HeroPanel.WornEquipment(DnfAssets, TownHero, HeroProgress)"/> 认外观武器的写法一致,忽略大小写),
        /// 或装备栏的武器格(<see cref="EquipmentParts.Weapon"/>)里有东西。没有主角、没有外观、没有进度的那一半不算。
        /// </summary>
        public static bool WeaponWorn(TownHero hero, HeroProgress progress)
        {
            if (progress != null && progress.Worn.Get(EquipmentParts.Weapon) != null)
            {
                return true;
            }
            if (hero?.Outfit != null)
            {
                foreach (AvatarItem item in hero.Outfit.Items)
                {
                    if (string.Equals(item.EquipmentType, "[weapon]", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>这个档案、这个主角、这份进度现在要不要给占位:(a)有档案、(b)档案有占位件(枪手系)、(c)没穿武器,三条同时满足。</summary>
        public static bool GivesPlaceholder(JobCombatProfile profile, TownHero hero, HeroProgress progress)
        {
            if (profile == null)
            {
                return false;
            }
            if (profile.PlaceholderWeapon == null)
            {
                return false;
            }
            return !WeaponWorn(hero, progress);
        }

        /// <summary>
        /// 在 <paramref name="worn"/>(<see cref="HeroPanel.WornEquipment(DnfAssets, TownHero, HeroProgress)"/> 的结果)之上按需加占位;不在范围内原样返回 <paramref name="worn"/>。
        /// 单件装备的数值由 <paramref name="assets"/> 读(<see cref="EquipmentStats.Read"/>)。
        /// </summary>
        public static EquipmentStats WithPlaceholder(EquipmentStats worn, DnfAssets assets, JobCombatProfile profile, TownHero hero, HeroProgress progress)
        {
            if (assets == null)
            {
                throw new ArgumentNullException(nameof(assets));
            }
            return WithPlaceholder(worn, path => EquipmentStats.Read(assets, path), profile, hero, progress);
        }

        /// <summary>同上,单件装备的数值由 <paramref name="read"/> 读(测试里用合成的)。</summary>
        public static EquipmentStats WithPlaceholder(EquipmentStats worn, Func<string, EquipmentStats> read, JobCombatProfile profile, TownHero hero, HeroProgress progress)
        {
            if (read == null)
            {
                throw new ArgumentNullException(nameof(read));
            }
            if (!GivesPlaceholder(profile, hero, progress))
            {
                return worn;
            }
            return worn.Plus(ReadPlaceholder(read, profile.PlaceholderWeapon));
        }

        /// <summary>读占位件的四项数值;读不出(数据格式异常、读文件异常)按全零算,不往外抛。</summary>
        private static EquipmentStats ReadPlaceholder(Func<string, EquipmentStats> read, string path)
        {
            try
            {
                return read(path);
            }
            catch (Exception e) when (e is DnfFormatException || e is IOException)
            {
                return default;
            }
        }
    }
}
