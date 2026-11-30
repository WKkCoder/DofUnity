using System.Collections.Generic;
using Dnf.Game;
using Dnf.Render;
using Dnf.Script;

// 证据:E-088、E-111、E-112、E-120 的底栏(基线城镇帧与副本帧是同一条底栏:血蓝球、等级牌、经验条、SP、物品快捷槽、菜单与商城按钮、技能槽与热键字母;
// 比较用的是同一套帧号与位置,逐像素对过的是副本帧)。城镇里没有战斗,所以这里只给"站着的主角"的状态:血蓝满、技能槽都亮、没有冷却。
// 回城后血蓝是不是总是满的没有读到证据(进副本时 RoomCombatSession 给的是满的),这里按满画,是推断。
namespace Dnf.Play
{
    /// <summary>底栏各槽的显示状态(城镇与副本共用)。</summary>
    public static class HudStates
    {
        /// <summary>
        /// 物品快捷槽此刻的显示状态(证据 E-120):快捷栏里每个放了药水的格子——图标、背包里这种药水的件数、冷却还剩的比例。
        /// 没有等级进度(没有背包)时返回空表。
        /// </summary>
        public static List<HudItemState> ItemSlots(HeroProgress progress)
        {
            var states = new List<HudItemState>(QuickSlots.Count);
            if (progress == null)
            {
                return states;
            }
            for (int i = 0; i < QuickSlots.Count; i++)
            {
                ItemInfo item = progress.Quick[i];
                if (item != null)
                {
                    states.Add(new HudItemState(i, item.IconKey, item.IconFrame, progress.Bag.CountOf(item.Code), progress.Cooldowns.Fraction(item)));
                }
            }
            return states;
        }

        /// <summary>
        /// 技能槽的显示状态:每个槽都亮(能放)、没有冷却、小字不变灰,带上技能的等级。<paramref name="skills"/> 为 null 时返回空表。
        /// 副本里的状态(冷却、魔法够不够、主角腾不腾得出手)由战斗会话自己算(<c>RoomCombatSession.SkillSlotStates</c>)。
        /// </summary>
        public static List<HudSkillState> IdleSkillSlots(HeroSkills skills)
        {
            var states = new List<HudSkillState>(skills == null ? 0 : skills.Slots.Count);
            if (skills == null)
            {
                return states;
            }
            for (int i = 0; i < skills.Slots.Count; i++)
            {
                HeroSkillSlot s = skills.Slots[i];
                states.Add(new HudSkillState(s.Position, s.Def, true, 0.0, s.Level, false));
            }
            return states;
        }

        /// <summary>
        /// 扩展技能栏(服务端槽 198..203,热键 Q W E R T Y;I-5)的显示状态:<paramref name="cells"/> 是六格各放的技能号(0 为空格),
        /// 技能号在技能簿的目录里认得(<see cref="SkillCatalog.Find"/>)才出状态,等级取技能簿(<see cref="SkillBook.LevelOf"/>,没学会的是 0,不画小字)。
        /// 画法同主行的 <see cref="IdleSkillSlots"/>:能放、没有冷却、小字不变灰;<see cref="HudSkillState.Slot"/> 是格号 0 到 5,按格号从小到大。
        /// 技能号为 0 或目录里找不到的格没有状态(那一格只画底);<paramref name="cells"/> 或 <paramref name="book"/> 为 null 时返回空表,多出六格的部分忽略。
        /// </summary>
        public static List<HudSkillState> IdleExtensionSlots(IReadOnlyList<int> cells, SkillBook book)
        {
            var states = new List<HudSkillState>(HudArt.ExtensionSlotCount);
            if (cells == null || book == null)
            {
                return states;
            }
            int count = cells.Count < HudArt.ExtensionSlotCount ? cells.Count : HudArt.ExtensionSlotCount;
            for (int i = 0; i < count; i++)
            {
                int skillId = cells[i];
                SkillDef def = skillId == 0 ? null : book.Catalog.Find(skillId);
                if (def != null)
                {
                    states.Add(new HudSkillState(i, def, true, 0.0, book.LevelOf(skillId), false));
                }
            }
            return states;
        }
    }

    /// <summary>
    /// 城镇里的原版底栏(M30):和副本里同一条(<see cref="HudArt"/>),只是状态是"站在城镇里"的——血球魔法球是满的、技能槽亮着、没有冷却;
    /// 等级、经验条、SP 与物品快捷槽取自等级进度(<see cref="HeroProgress"/>),所以在副本里打到的经验、买的药水回城后就看得见。
    /// 技能槽里的图标与等级:等级进度接了技能数据时取它的技能簿(M35,学会的技能、等级与六格快捷栏,技能簿一变就重排);否则取角色脚本 [initial value] 里的初始技能表(同 <see cref="HeroSkills.Create(GameData, CharacterDef, int)"/>)。
    /// 联网的非鬼剑士:收到服务端技能树、有技能视图(<see cref="HeroProgress.OnlineSkillView"/>)时按视图的真实职业、视图的技能簿画,SP 数字取视图技能簿的剩余点数(I-2);没有视图时槽位留空(T-E)。
    /// 联网主角有服务端的扩展技能栏数据(<see cref="HeroProgress.OnlineExtensionCells"/>)、并且至少一格的技能号在所属技能簿(鬼剑士的主簿、非鬼剑士的视图簿)的目录里认得时,
    /// 主行上方再画一排扩展行(I-5,Q W E R T Y);否则底栏与没有这个功能时逐个相同。
    /// 画的位置在屏幕最下面 91 行,盖住城镇画面底部那条没有地图的暗带。取不到底栏的图包时 <see cref="TryCreate"/> 返回 null,城镇照旧不画底栏。
    /// </summary>
    public sealed class TownHud
    {
        private readonly HudArt _hud;
        private readonly GameData _data;
        private readonly CharacterDef _chr;
        private HeroSkills _skills;
        private SkillBook _builtFor;
        private int _builtVersion = -1;
        private int _vitalsLevel = -1;
        private HeroVitals _vitals;
        // 联网非鬼剑士的技能视图(I-2):按视图的真实职业与技能簿排出来的技能槽,技能簿一变就重排
        private HeroSkills _viewSkills;
        private SkillBook _viewBuiltFor;
        private int _viewBuiltVersion = -1;
        // 扩展技能栏(I-5):按"技能簿引用、技能簿变化次数、六格数据的引用"缓存排好的状态,三者都没变就复用(不逐帧分配);没有可画的格时缓存的是 null
        private List<HudSkillState> _extension;
        private SkillBook _extensionBuiltFor;
        private int _extensionBuiltVersion = -1;
        private IReadOnlyList<int> _extensionBuiltCells;

        public TownHud(HudArt hud, HeroSkills skills)
            : this(hud, skills, null, null)
        {
        }

        /// <summary>给了 <paramref name="data"/> 与 <paramref name="chr"/> 时,<see cref="Build"/> 会按等级进度的技能簿重排技能槽。</summary>
        public TownHud(HudArt hud, HeroSkills skills, GameData data, CharacterDef chr)
        {
            _hud = hud ?? throw new System.ArgumentNullException(nameof(hud));
            _skills = skills ?? new HeroSkills(new HeroSkillSlot[0]);
            _data = data;
            _chr = chr;
        }

        /// <summary>技能表(槽的个数与等级;日志与测试用)。</summary>
        public HeroSkills Skills => _skills;

        /// <summary>技能簿变了就按它重排技能槽(没有数据或进度没接技能数据时不动)。</summary>
        private void SyncSkills(HeroProgress progress)
        {
            if (_data == null || _chr == null || progress == null || !progress.HasSkillData)
            {
                return;
            }
            if (!ReferenceEquals(_builtFor, progress.Skills) || _builtVersion != progress.SkillsVersion)
            {
                _skills = HeroSkills.Create(_data, _chr, _chr.Job, progress.Skills);
                _builtFor = progress.Skills;
                _builtVersion = progress.SkillsVersion;
            }
        }

        /// <summary>
        /// 联网非鬼剑士主角带技能视图(<see cref="HeroProgress.OnlineSkillView"/>)时,底栏技能槽按视图重排:角色脚本取视图的真实职业的(不是角色 0 的),
        /// 技能簿取视图里的那本,技能簿一变(引用或变化次数)才重排。没给数据或读不到这个职业的角色脚本时槽位是空的。
        /// </summary>
        private void SyncViewSkills(OnlineSkillView view)
        {
            SkillBook book = view.Skills;
            if (!ReferenceEquals(_viewBuiltFor, book) || _viewBuiltVersion != book.Version)
            {
                CharacterDef chr = _data == null ? null : _data.GetCharacter(view.Job);
                _viewSkills = HeroSkills.Create(_data, chr, view.Job, book);
                _viewBuiltFor = book;
                _viewBuiltVersion = book.Version;
            }
        }

        /// <summary>测试用:扩展行的状态一共重排过几次(缓存命中不算)。</summary>
        internal int ExtensionRebuildCount { get; private set; }

        /// <summary>
        /// 扩展行此刻要画的状态(I-5):联网主角有扩展行数据(<see cref="HeroProgress.OnlineExtensionCells"/>),并且至少一格的技能号能在所属技能簿的目录里找到时返回;
        /// 否则返回 null(底栏不画扩展行,逐个同没有这个功能时)。所属技能簿:非鬼剑士取视图的簿(<paramref name="view"/>),鬼剑士取主簿;
        /// 非鬼剑士没有视图时没有这个职业的目录(主簿是退回用的鬼剑士目录,不能拿来认技能号),不画。技能簿的引用、变化次数或六格数据换了才重排。
        /// </summary>
        private IReadOnlyList<HudSkillState> ExtensionStates(HeroProgress progress, OnlineSkillView view)
        {
            IReadOnlyList<int> cells = progress.OnlineExtensionCells;
            SkillBook book = view != null ? view.Skills : (progress.IsJobFallback ? null : progress.Skills);
            if (cells == null || book == null)
            {
                return null;
            }
            if (!ReferenceEquals(_extensionBuiltFor, book) || _extensionBuiltVersion != book.Version || !ReferenceEquals(_extensionBuiltCells, cells))
            {
                List<HudSkillState> states = HudStates.IdleExtensionSlots(cells, book);
                _extension = states.Count == 0 ? null : states;
                _extensionBuiltFor = book;
                _extensionBuiltVersion = book.Version;
                _extensionBuiltCells = cells;
                ExtensionRebuildCount++;
            }
            return _extension;
        }

        /// <summary>
        /// 从数据目录造一个:底栏图取自图包,技能槽按角色 0 的初始技能表排。读不到底栏的图时返回 null;读不到角色或技能时底栏照画,只是技能槽是空的。
        /// </summary>
        public static TownHud TryCreate(DnfAssets assets)
        {
            if (assets == null)
            {
                return null;
            }
            HudArt hud = HudArt.For(assets);
            if (hud == null)
            {
                return null;
            }
            var data = new GameData(new PvfScriptSource(assets.Pvf));
            CharacterDef chr = data.GetCharacter(0);
            return new TownHud(hud, HeroSkills.Create(data, chr, 0), data, chr);
        }

        /// <summary>
        /// 把底栏的精灵加进 <paramref name="into"/>(<paramref name="order"/> 一路递增);<paramref name="progress"/> 为 null 时什么也不画,返回 false。
        /// </summary>
        public bool Build(List<SceneSprite> into, ref int order, HeroProgress progress)
        {
            if (into == null || progress == null)
            {
                return false;
            }
            SyncSkills(progress);
            if (_vitals == null || _vitalsLevel != progress.Level)
            {
                _vitals = HeroVitals.FromStats(progress.Level, progress.Stats);
                _vitalsLevel = progress.Level;
            }
            HudExp exp = new HudExp(progress.ExpInLevel, progress.LevelSpan, progress.Level == Leveling.MaxLevel);
            List<HudSkillState> skillStates;
            int skillPoints;
            OnlineSkillView view = progress.OnlineSkillView;
            if (view != null)
            {
                // 联网非鬼剑士收到了服务端的技能树(I-2):画他自己职业的技能(视图的技能簿),技能点数也取服务端的那一份
                SyncViewSkills(view);
                skillStates = HudStates.IdleSkillSlots(_viewSkills);
                skillPoints = view.Skills.Sp;
            }
            else
            {
                // 联网的非鬼剑士(HeroProgress.IsJobFallback)没有视图(没收到或读不通):技能表是鬼剑士的,不是这个职业的——底栏上不画技能图标(槽位留空),免得把鬼剑士的 A/S/D 当成他的技能
                skillStates = progress.IsJobFallback ? new List<HudSkillState>() : HudStates.IdleSkillSlots(_skills);
                skillPoints = progress.SkillPoints;
            }
            _hud.Build(into, ref order, _vitals.Level, _vitals.HpMax, _vitals.HpMax, _vitals.MpMax, _vitals.MpMax, skillStates, exp,
                skillPoints, HudStates.ItemSlots(progress), ExtensionStates(progress, view));
            return true;
        }
    }
}
