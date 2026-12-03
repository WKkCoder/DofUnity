using System;
using System.Collections.Generic;

namespace Dnf.Play
{
    /// <summary>
    /// 城镇宿主"这一帧要写哪几行外观日志"的判定(S-9;纯逻辑,不碰任何引擎类型,所以命令行测试能直接跑)。宿主每帧调一次 <see cref="Poll"/>、把返回的行逐行写进日志;
    /// 进副本或回城重建会话时调 <see cref="Reset"/>。
    /// <para>
    /// 为什么要有它:<c>event=lookclone</c> 原来只跟着外观与服务端数据的对账(<see cref="OnlineLookReport"/>)走——对账变了才连着 <c>event=look</c>、<c>lookwhy</c> 一起写。
    /// 可是进城的头一组往往是"种子阶段"(角色列表的紧凑记录起步,没有清除装扮号,每个容器都是 <c>clear=zero</c>),之后自己的详细装备视图到了、号码有了,
    /// 对账的计数可以一个字都没变(几件时装、画上几件),而克隆记录已经变了(例如 <c>zero</c> 变成 <c>absent</c>、<c>used</c>)——只看对账会漏掉这一次,
    /// 日志里就只剩那组过期的 <c>zero</c>,分不清"服务端真的没给号"还是"号还没到"。
    /// </para>
    /// <para>
    /// 判定(<paramref name="session"/> 是宿主的装扮会话;离线、没同步过时 <see cref="AvatarSession.LookReport"/> 是 null,什么也不写):
    /// ① 对账与上次写过的不同(第一次也算)→ 写整组:<c>look</c>、<c>lookwhy</c>、<c>lookclone</c>(逐字节同三参数的 <see cref="OnlineTownLog.LookLines(OnlineLookReport, IEnumerable{AvatarSkip}, IEnumerable{AvatarCloneLook})"/>),
    /// 并把"已写过的克隆表"记成现在这一张;② 对账没变、克隆表变了(<see cref="AvatarSession.LookCloneVersion"/> 比已写过的大)→ 只补写 <c>lookclone</c> 行
    /// (<see cref="OnlineTownLog.LookCloneLines(IEnumerable{AvatarCloneLook})"/>,整张当前表、每个部位一行),不重复 <c>look</c> 与 <c>lookwhy</c>;③ 其余什么也不写。
    /// </para>
    /// <para>
    /// 已知局限:克隆表<b>变成空表</b>的那一次不写任何行(与"没有这样的部位就一行都不写"一致),所以日志里"从有 lookclone 行回到没有"没有对应的一行;
    /// 之后同一份非空表再出现会再写。
    /// </para>
    /// <para>
    /// 每帧调用,所以没有要写的时候零分配:返回同一个静态空表,不去读 <see cref="AvatarSession.LookWhy"/> 与 <see cref="AvatarSession.LookClone"/>(它们每次调用都新建一张表);
    /// 宿主取行请用下标循环(不要 <c>foreach</c>:接口枚举器会装箱)。
    /// </para>
    /// </summary>
    public sealed class OnlineLookLogPoller
    {
        private static readonly IReadOnlyList<string> NoLines = Array.AsReadOnly(new string[0]);

        private OnlineLookReport? _reported;     // 上一次写整组行时的对账;null:还没写过(或刚 Reset)
        private int _cloneVersionLogged;         // 已经写出去的克隆表对应的 AvatarSession.LookCloneVersion

        /// <summary>这一帧该写的行(按写出的先后);没有就是空表(永远不是 null)。<paramref name="session"/> 为 null 也是空表。</summary>
        public IReadOnlyList<string> Poll(AvatarSession session)
        {
            OnlineLookReport? report = session?.LookReport;
            if (!report.HasValue)
            {
                return NoLines;
            }
            int version = session.LookCloneVersion;
            if (!_reported.HasValue || !_reported.Value.Equals(report.Value))
            {
                _reported = report;
                _cloneVersionLogged = version;
                return OnlineTownLog.LookLines(report.Value, session.LookWhy, session.LookClone);
            }
            if (version > _cloneVersionLogged)
            {
                _cloneVersionLogged = version;
                return OnlineTownLog.LookCloneLines(session.LookClone);
            }
            return NoLines;
        }

        /// <summary>忘掉写过什么(进副本、回城重建装扮会话时调):下一次有对账就从头写整组。</summary>
        public void Reset()
        {
            _reported = null;
            _cloneVersionLogged = 0;
        }
    }
}
