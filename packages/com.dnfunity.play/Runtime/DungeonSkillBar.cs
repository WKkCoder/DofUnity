using System.Collections.Generic;
using Dnf.Game;

namespace Dnf.Play
{
    /// <summary>
    /// 联网主角进副本之后,副本底栏的"技能显示来源"(I-6):战斗会话造出来时按主角的等级进度与职业档案分类,决定底栏上的技能表、SP 数字与扩展行从哪来。
    /// 分四类(<see cref="For"/> 返回 null 的是 B、D 两类,会话照旧走以前的路,一个字节不变):
    /// <list type="bullet">
    /// <item><b>A 类(<see cref="IsJobView"/> 为真)</b>:有职业档案(开关开的联网枪手)、并且等级进度里有同一个职业的技能视图(<see cref="HeroProgress.OnlineSkillView"/>,
    /// 服务端技能树落下之后才有)——技能表按视图簿排(<see cref="CreateSkills"/>,与城镇底栏同一个排法:第 n 格进第 n 个键),底栏显示的与按键放的是同一张表;
    /// SP 取视图簿的剩余点数;再画扩展行。技能表在会话创建时排一次,之后簿子变了不重排(与鬼剑士的主簿一样,会话里的槽与冷却是一整局的)。
    /// 没有放法的格画灰(<see cref="HeroSkills.IsSlotImplemented"/>,会话的 <c>SkillSlotStates</c> 里做),按键只会得到 <see cref="SkillCastResult.NotImplemented"/>。</item>
    /// <item><b>B 类</b>:有职业档案但没有这个职业的视图(服务端技能没同步、读不通,或视图的职业与档案不一致):维持 G-1 的老样子——初始技能表,不画扩展行,SP 不变。</item>
    /// <item><b>C 类(<see cref="IsJobView"/> 为假)</b>:联网鬼剑士(没有档案,技能数据已经落进主簿):技能表与 SP 不变,只多画一排扩展行(格子按主簿的目录认)。</item>
    /// <item><b>D 类</b>:其余(离线、联网但没有技能数据、联网的非鬼剑士没开职业战斗等):与没有这个功能时逐个相同。</item>
    /// </list>
    /// 扩展行(服务端槽 198..203,热键 Q W E R T Y)只是显示:画法同城镇底栏(<see cref="HudStates.IdleExtensionSlots"/>,能放、没有冷却、小字不灰),
    /// 没有按键、点击、拖拽与悬停;至少认得一格才画(与城镇一致)。状态按"技能簿引用、簿的变化次数、六格数据的引用"缓存,三者都没变就复用同一份列表,逐帧不分配。
    /// 簿子与六格数据都是现取等级进度里的(服务端技能同步重新落下之后,下一帧就跟着变);分类本身在创建时定下,不随之改变。
    /// </summary>
    internal sealed class DungeonSkillBar
    {
        private readonly HeroProgress _progress;
        private readonly int _viewJob;

        private List<HudSkillState> _extension;
        private SkillBook _builtFor;
        private int _builtVersion = -1;
        private IReadOnlyList<int> _builtCells;

        private DungeonSkillBar(HeroProgress progress, int viewJob)
        {
            _progress = progress;
            _viewJob = viewJob;
        }

        /// <summary>
        /// 按职业档案(<paramref name="profile"/>,没有为 null)与等级进度(<paramref name="progress"/>,没有为 null)分类:
        /// A 类(有档案、有同职业的视图)与 C 类(没有档案、联网鬼剑士、技能数据已落进主簿)返回一个来源对象,B、D 类返回 null。
        /// </summary>
        public static DungeonSkillBar For(JobCombatProfile profile, HeroProgress progress)
        {
            if (progress == null || !progress.IsOnline)
            {
                return null;
            }
            if (profile != null)
            {
                OnlineSkillView view = progress.OnlineSkillView;
                return view != null && view.Job == profile.Job ? new DungeonSkillBar(progress, profile.Job) : null;
            }
            return !progress.IsJobFallback && progress.HasSkillData ? new DungeonSkillBar(progress, -1) : null;
        }

        /// <summary>A 类:技能表、SP 与灰显都按联网职业的视图簿来。C 类为假(技能表还是主簿的)。</summary>
        public bool IsJobView => _viewJob >= 0;

        /// <summary>测试用:扩展行的状态一共重排过几次(缓存命中不算)。</summary>
        internal int ExtensionRebuildCount { get; private set; }

        /// <summary>等级进度里此刻的视图;不是 A 类、视图没了或职业对不上时为 null。</summary>
        private OnlineSkillView LiveView()
        {
            OnlineSkillView view = _viewJob >= 0 ? _progress.OnlineSkillView : null;
            return view != null && view.Job == _viewJob ? view : null;
        }

        /// <summary>
        /// A 类:按视图簿排出这一局的技能表(第 n 格的技能进第 n 个键,等级取视图簿,读不到技能定义的格跳过,与城镇底栏同一个排法);
        /// <paramref name="chr"/> 是档案职业的角色脚本。不是 A 类(或视图没了)返回 null。
        /// </summary>
        public HeroSkills CreateSkills(GameData data, CharacterDef chr)
        {
            OnlineSkillView view = LiveView();
            return view == null ? null : HeroSkills.Create(data, chr, _viewJob, view.Skills);
        }

        /// <summary>A 类:视图簿的剩余技能点(底栏 SP 框画它);不是 A 类为 null(SP 照旧取等级进度的)。</summary>
        public int? SkillPoints
        {
            get
            {
                OnlineSkillView view = LiveView();
                return view == null ? (int?)null : view.Skills.Sp;
            }
        }

        /// <summary>
        /// 扩展行此刻要画的状态:有扩展行数据(<see cref="HeroProgress.OnlineExtensionCells"/>),并且至少一格的技能号在所属簿的目录里认得时返回;
        /// 否则返回 null(底栏不画扩展行)。所属簿:A 类取视图簿,C 类取主簿。簿的引用、变化次数或六格数据换了才重排,否则原样返回上一份。
        /// </summary>
        public IReadOnlyList<HudSkillState> ExtensionStates()
        {
            IReadOnlyList<int> cells = _progress.OnlineExtensionCells;
            SkillBook book;
            if (_viewJob >= 0)
            {
                OnlineSkillView view = LiveView();
                book = view == null ? null : view.Skills;
            }
            else
            {
                book = _progress.Skills;
            }
            if (cells == null || book == null)
            {
                return null;
            }
            if (!ReferenceEquals(_builtFor, book) || _builtVersion != book.Version || !ReferenceEquals(_builtCells, cells))
            {
                List<HudSkillState> states = HudStates.IdleExtensionSlots(cells, book);
                _extension = states.Count == 0 ? null : states;
                _builtFor = book;
                _builtVersion = book.Version;
                _builtCells = cells;
                ExtensionRebuildCount++;
            }
            return _extension;
        }
    }
}
