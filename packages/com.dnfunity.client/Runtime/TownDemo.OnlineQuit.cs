using System;
using System.Collections.Generic;
using Dnf.Play;
using Dnf.Render;
using UnityEngine;

namespace Dnf.Client
{
    /// <summary>
    /// <see cref="TownDemo"/> 的联网退出收尾一侧(S-03):在联网副本、结算页或进图握手里退出时,先放弃/选返回城镇、等联网副本控制器回到空闲,再断开连接;
    /// 不再是直接断 TCP。判断、日志、退出码都在不碰引擎的 <see cref="OnlineQuitDriver"/> 与 <see cref="OnlineQuitCoordinator"/> 里(有测试),
    /// 这里只做引擎的活:接 <c>Application.wantsToQuit</c>(Cmd+Q、窗口红叉、编辑器停止播放)、每帧推进(含暂停中)、冻结输入、解除暂停、
    /// 叠"正在退出…"、吃掉输入事件,以及收尾结束后走原来的直接断开(<see cref="PrepareOnlineDungeonForQuit"/> + <see cref="QuitOnlineAware"/>)。
    /// <para>
    /// 只在有联网副本控制器(<c>_onlineDungeon</c>)时才动:离线、选角、外壳里所有入口都原样放行;联网城镇里(控制器空闲)也不收尾,照原来的直接断开。
    /// 收尾期间再触发一次退出(Cmd+Q 或红叉再按一次)就是强制:立刻放行 Unity 的退出,走原来的直接断开。不发 1/3 登出。
    /// </para>
    /// </summary>
    public sealed partial class TownDemo
    {
        private OnlineQuitDriver _onlineQuit;
        private bool _onlineQuitMenuTaken;       // 系统菜单的退出已经由收尾接管(菜单标志是粘性的,之后每帧都要跳过原来的直接退出)

        /// <summary>退出收尾的驱动器(第一次用到时才造;读的是当前的联网副本控制器与结算控制器,所以控制器换了也跟着换)。</summary>
        private OnlineQuitDriver OnlineQuit
        {
            get
            {
                if (_onlineQuit == null)
                {
                    _onlineQuit = new OnlineQuitDriver(
                        () => OnlineQuitSnapshot.From(_onlineDungeon, _onlineSettlement),
                        step => OnlineQuitCoordinator.Execute(step, _onlineDungeon, _onlineSettlement),
                        OnlineNowMs,
                        line => Debug.Log(line));
                }
                return _onlineQuit;
            }
        }

        /// <summary>宿主此刻能做退出收尾:在运行状态、画面在、有联网副本控制器(没有就没有可放弃的)。失败屏(<see cref="Fail"/>)之后一律放行。</summary>
        private bool OnlineQuitHostReady
        {
            get { return _state == State.Running && _view != null && _onlineDungeon != null; }
        }

        private void OnEnable()
        {
            Application.wantsToQuit += OnWantsToQuit;
        }

        private void OnDisable()
        {
            Application.wantsToQuit -= OnWantsToQuit;
        }

        /// <summary>
        /// Unity 问"能不能退出":Cmd+Q、窗口红叉、编辑器停止播放,以及程序自己调的 <c>Application.Quit</c> 都会来问。
        /// 在副本、结算、进图握手里:取消这一次,先放弃/回城(返回 false);收尾进行中再来一次:强制放行;收尾走完之后宿主自己的退出:放行。
        /// 出了意外一律放行,绝不让一个坏掉的收尾卡住退出。
        /// </summary>
        private bool OnWantsToQuit()
        {
            if (!OnlineQuitHostReady)
            {
                return true;
            }
            try
            {
                bool winding = OnlineQuit.Active;
                bool allow = OnlineQuit.AllowWindowQuit();
                if (!allow && !winding)
                {
                    HoldOnlineQuitFrozen();      // 刚接管:关窗、解除暂停、冻住主角
                }
                return allow;
            }
            catch (Exception e)
            {
                Debug.Log(OnlineQuitLog.Error(e.GetType().Name));
                OnlineQuit.Abandon();
                return true;
            }
        }

        /// <summary>
        /// 程序触发的退出(系统菜单、无人值守的自动收尾、<c>-dnfquitafter</c> 到点)问一下要不要先收尾。
        /// 返回 true:收尾进行中(刚开始或早就开始了),调用方这一次不要退出,收尾结束后 <see cref="PumpOnlineQuit"/> 会替它退;
        /// 返回 false:不需要(离线、城镇、选角、外壳、已断线),或收尾早已走完,调用方照原来的直接退出走。
        /// </summary>
        private bool BeginOnlineQuit(string source, int exitCode)
        {
            if (!OnlineQuitHostReady)
            {
                return false;
            }
            bool winding = OnlineQuit.Active;
            if (!OnlineQuit.TryBegin(source, exitCode))
            {
                return false;
            }
            if (!winding)
            {
                HoldOnlineQuitFrozen();
            }
            return true;
        }

        /// <summary>
        /// 系统菜单选了"退出游戏"(<c>GameFlow.QuitRequested</c> 是粘性的,之后每帧都为真):在联网副本、结算、进图握手里接管,返回 true。
        /// 接管的那一帧写一行与原来同样的 <c>DNF_FLOW quit from system menu</c>;接管之后每帧都返回 true(包括收尾走完、已经替它退出之后),
        /// 不重复写日志、不重复退出。
        /// </summary>
        private bool DeferMenuQuit()
        {
            if (_onlineQuitMenuTaken)
            {
                return true;
            }
            if (!BeginOnlineQuit(OnlineQuitDriver.SourceMenu, 0))
            {
                return false;
            }
            _onlineQuitMenuTaken = true;
            Debug.Log("DNF_FLOW quit from system menu");
            return true;
        }

        /// <summary>
        /// 每帧一次(Update 里,暂停闸之前,与 <see cref="PumpOnlineShell"/> 同一层):收尾进行中就把输入冻住、推进一步;
        /// 收尾结束(控制器回到空闲、已断线或到了总上限)的那一帧,走原来的直接断开。没在收尾里什么也不做。
        /// </summary>
        private void PumpOnlineQuit()
        {
            if (_onlineQuit == null || !_onlineQuit.Active)
            {
                return;
            }
            bool finished;
            try
            {
                HoldOnlineQuitFrozen();
                finished = _onlineQuit.Pump();
            }
            catch (Exception e)
            {
                Debug.Log(OnlineQuitLog.Error(e.GetType().Name));
                _onlineQuit.Abandon();
                finished = true;
            }
            if (finished)
            {
                PrepareOnlineDungeonForQuit();
                QuitOnlineAware(_onlineQuit.ExitCode);
            }
        }

        /// <summary>
        /// 收尾期间每帧守住的规矩(纯判断在 <see cref="OnlineQuitGate"/>):主角不再受操作(进图握手完成时 BuildOnlineDungeonRoom 会把它重新打开,所以每帧关一次)、
        /// 开着的窗口关上(窗口开着时流程不处理阶段结果,放弃与回城永远收不了尾)、暂停着就解除(StepFlow 里推进联网控制器的几处在暂停时不跑)。
        /// </summary>
        private void HoldOnlineQuitFrozen()
        {
            bool active = _onlineQuit != null && _onlineQuit.Active;
            if (OnlineQuitGate.FreezesInput(active))
            {
                _heroInput = false;
                CloseOnlineQuitWindows();
            }
            if (OnlineQuitGate.ShouldReleasePause(active, _paused))
            {
                TogglePause();
            }
        }

        private void CloseOnlineQuitWindows()
        {
            if (_flow == null)
            {
                return;
            }
            if (_flow.Menu.Open)
            {
                _flow.Menu.Close();
            }
            if (_flow.Bag.Open)
            {
                _flow.Bag.Close();
            }
            if (_flow.Shop.Open)
            {
                _flow.Shop.Close();
            }
            if (_flow.Quests.Open)
            {
                _flow.Quests.Close();
            }
            if (_flow.Skills.Open)
            {
                _flow.Skills.Close();
            }
        }

        /// <summary>收尾期间吃掉这个键盘、鼠标、滚轮事件(OnGUI 里调,在输入处理之前):菜单打不开、结算热键与点击不响应、点一下也不会暂停。</summary>
        private void ConsumeOnlineQuitInput(Event e)
        {
            if (_onlineQuit == null || !_onlineQuit.Active || e == null)
            {
                return;
            }
            EventType type = e.type;
            bool isKey = type == EventType.KeyDown || type == EventType.KeyUp;
            bool isMouse = type == EventType.MouseDown || type == EventType.MouseUp || type == EventType.MouseDrag;
            if (OnlineQuitGate.ShouldConsumeEvent(true, isKey, isMouse, type == EventType.ScrollWheel))
            {
                e.Use();
            }
        }

        /// <summary>收尾期间在叠加层最上面再叠一条"正在退出…"(城镇、副本、结算页都一样);没在收尾里原样返回。不改传进来的列表。</summary>
        private List<SceneSprite> WithOnlineQuitOverlay(List<SceneSprite> overlay)
        {
            if (_onlineQuit == null || !_onlineQuit.Active)
            {
                return overlay;
            }
            List<SceneSprite> notice = OnlineQuitOverlay.Build(_menuArt, (long)_clockMs);
            if (notice == null || notice.Count == 0)
            {
                return overlay;
            }
            if (overlay == null || overlay.Count == 0)
            {
                return notice;
            }
            var merged = new List<SceneSprite>(overlay.Count + notice.Count);
            merged.AddRange(overlay);
            merged.AddRange(notice);
            return merged;
        }
    }
}
