namespace Dnf.Play
{
    /// <summary>
    /// 辅助施放的交接缝(神枪手线 M5b-1,E-595、E-622 的 N-13):带保持阶段的技能(<see cref="SkillRecipe.Hold"/>)打中了东西、保持满了最短时间之后,
    /// 会话在这里问一次"有没有人接手"。名字与签名里都不出现具体技能:缝是中性的,谁来接、接了做什么,由接手方定。
    /// <para>
    /// 返回 <c>true</c>:接手方已接手,调用方<b>不</b>结束技能、也不让主角回站立(收尾由接手方负责:主角还按着,见 <see cref="Dnf.Render.TownHero.SkillHeld"/>,接手方用 <see cref="Dnf.Render.TownHero.ReleaseSkill"/> 或别的状态切换收掉);
    /// 返回 <c>false</c>:调用方走默认——结束技能、主角回到站立。
    /// </para>
    /// <para>
    /// 现状:默认实现 <see cref="AuxCastHandovers.EndDirectly"/> 恒返回 false,与原版"无目标或目标无效时不交接而是直接结束"等价。
    /// M5e-1(状态 0x1a 的连射)接管时:若 <see cref="AuxCastHandoverContext.TrackedPresent"/> 就起连射状态(参数是 <see cref="AuxCastHandoverContext.Mode"/> 与 0)并返回 true,否则返回 false。
    /// </para>
    /// 调用恰好一次:一次施放的保持阶段里,会话只在"保持时间到了"的那一步调用一次;保持中被打断(受击、倒地、腾空、被强制切换)不调用。
    /// <para>
    /// 接手(返回 <c>true</c>)之后会话的口径:保持阶段记为 <see cref="AuxHoldPhase.TakenOver"/>,但<b>仍然</b>每一步检查主角是否还被按着——主角被打断、倒地、腾空或被换成别的状态
    /// (<see cref="Dnf.Render.TownHero.SkillHeld"/> 变假)就清账、回到 <see cref="AuxHoldPhase.None"/>,不再调用这条缝;同时本体攻击框的命中结算(会话的 <c>EvaluateFrame</c>)<b>继续被跳过</b>
    /// (含可破坏物件的判定),不会再有新的命中。接手方若需要别的口径(例如接手后主角的攻击框重新起效),要改的是会话里这两处,这条缝本身不管。
    /// </para>
    /// </summary>
    public interface IAuxCastHandover
    {
        /// <summary>问一次"有没有人接手";见类型说明。<paramref name="ctx"/> 只读、只在这次调用里有效。</summary>
        bool TryHandOver(in AuxCastHandoverContext ctx);
    }

    /// <summary>交接缝的上下文:保持阶段此刻的账(只读值)。</summary>
    public readonly struct AuxCastHandoverContext
    {
        public AuxCastHandoverContext(JobSkillKey mode, bool trackedPresent, int trackedMonsterId, long elapsedMs)
        {
            Mode = mode;
            TrackedPresent = trackedPresent;
            TrackedMonsterId = trackedMonsterId;
            ElapsedMs = elapsedMs;
        }

        /// <summary>进入模式:是哪个职业的哪个技能进的保持阶段(项目既有的"职业加技能号"键)。</summary>
        public JobSkillKey Mode { get; }

        /// <summary>被跟踪的对象此刻是否仍在场且有效:保持阶段记下的怪物此刻血量仍大于 0。</summary>
        public bool TrackedPresent { get; }

        /// <summary>被跟踪的怪物在房间里的序号(<see cref="MonsterActor.Index"/>);没有被跟踪的怪物为 -1。</summary>
        public int TrackedMonsterId { get; }

        /// <summary>保持阶段已经过去的毫秒数(会话墙钟,含命中停顿的时间);交接缝在 <see cref="SkillHoldSpec.MinHoldMs"/> 到点的那一步被调用,所以它不小于最短保持。</summary>
        public long ElapsedMs { get; }
    }

    /// <summary>交接缝的现成实现。</summary>
    public static class AuxCastHandovers
    {
        /// <summary>默认实现:谁也不接手,恒返回 false——保持满了就直接结束技能、回站立(与原版"无目标或目标无效时直接结束"等价)。</summary>
        public static IAuxCastHandover EndDirectly { get; } = new EndDirectlyHandover();

        private sealed class EndDirectlyHandover : IAuxCastHandover
        {
            public bool TryHandOver(in AuxCastHandoverContext ctx)
            {
                return false;
            }
        }
    }
}
