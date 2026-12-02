using System;
using System.Collections.Generic;
using Dnf.Net.Session;
using Dnf.Play;
using Dnf.Render;
using UnityEngine;

namespace Dnf.Client
{
    /// <summary>
    /// <see cref="TownDemo"/> 的在线副本流接线(r18-dungeonflow):
    /// 仅在 <c>-dnfonline</c> 且已进入在线城镇(<c>_shell != null &amp;&amp; _onlineTown != null &amp;&amp; !_netDungeon</c>)时挂载
    /// <see cref="OnlineDungeonFlowController"/>;离线、<c>-dnfnetdungeon</c> 与无字体截图路径零改动。
    /// </summary>
    public sealed partial class TownDemo
    {
        private OnlineDungeonPermissionTable _onlineDungeonPermissions;
        private OnlineDungeonFlowController _onlineDungeon;

        private void AttachOnlineDungeonFlow(string worldMapPath, TownAtlas atlas, ITownWorld townWorld)
        {
            DisposeOnlineDungeon();
            if (_shell == null || _shell.Session == null || _onlineTown == null || _flow == null || _netDungeon)
            {
                return;
            }

            _onlineDungeonPermissions = new OnlineDungeonPermissionTable();
            OnlineDungeonSelectPolicy policy = OnlineDungeonSelectPolicy.Create(
                _onlineDungeonPermissions,
                _assets,
                texts: WorldTexts.Shared,
                worldMapPath: worldMapPath);

            TownPlace? returnPlace = townWorld != null ? (TownPlace?)townWorld.Return : null;
            TownAtlas usedAtlas = _onlineAtlas ?? atlas;

            var options = new OnlineDungeonFlowOptions
            {
                Atlas = usedAtlas,
                ReturnPlace = returnPlace,
                Fonts = _fonts ?? OverlayArt.SharedFonts,
                Log = line => Debug.Log(line),
                NetLog = line => Debug.Log(line),
                OnDisconnected = () => _shell?.Flow?.NotifyDisconnected(),
                // S-1:本端发了 1/45 却没等到回城判据(服务端很可能仍把玩家放在副本里):关连接、回登录页并提示,不在本地假装已回城
                OnLeaveUnconfirmed = () => _shell?.Flow?.NotifyDisconnected(ShellDisconnectCause.LeaveUnconfirmed),
                // S-1:战斗里本端没发 1/45 就看到完整回城串 = 服务端先把人送回了城镇,直接回城镇(不再等放弃超时)
                // S-3:校准日志(结算两段到达的毫秒、回城串到达情况、怪记录步长对账)跟着真服运行一起写,只含布尔与计数
                CombatOptions = new OnlineDungeonCombatOptions { StopOnServerReturn = true, CalibrationLog = true },
                CurrentArea = () =>
                {
                    if (usedAtlas == null || _flow == null || !_flow.Place.HasValue)
                    {
                        return null;
                    }
                    TownPlace place = _flow.Place.Value;
                    return usedAtlas.GetArea(place.Town, place.Area);
                },
                HeroLevel = () => _onlineTown?.Profile?.Level ?? _progress?.Level ?? 1,
                // S-2:每局时限。-dnfonlinemaxdungeonseconds 给了就用它;没给时,带 -dnfonlineauto 缺省 90 秒,手动游玩不限
                MaxDungeonDuration = OnlineRunBounds.ResolveMaxDungeonDuration(_onlineMaxDungeonSeconds, _onlineAutoOptions != null),
            };

            _onlineDungeon = OnlineDungeonFlowController.Create(
                _shell.Session,
                _shell.DungeonPermissions,
                _flow,
                policy,
                ctx => BuildOnlineDungeonRoom(ctx),
                options);
            AttachOnlineSettlement(usedAtlas);
        }

        private OnlineDungeonRoomBuildResult BuildOnlineDungeonRoom(OnlineDungeonRoomBuildContext context)
        {
            HeroProgress progress = HeroProgressForRun();
            int combatJob = JobCombatForRun();   // G-1:-dnfjobcombat 开着且联网主角是枪手系才是职业号,否则 None(原样走鬼剑士路径)
            OnlineDungeonRoomBuildResult result = OnlineDungeonRoomBuilder.Build(
                context,
                _assets,
                progress,
                _seed,
                !_noDamage,
                DungeonSession.SettlementDelayMs,
                line => Debug.Log(line),
                combatJob,
                calibrationLog: true);      // S-3:起始格在不在候选迷宫里、起始地图号在不在地图池里,真服运行时多写一行
            _onlineJobCombatOn = NoteOnlineJobCombat(result, combatJob);
            if (result.Succeeded)
            {
                _heroInput = true;
                if (!_onlineJobCombatOn && _onlineTown?.Profile != null && !_onlineTown.Profile.CombatSupported)
                {
                    Debug.Log(OnlineTownLog.CombatFallback(_onlineTown.Profile));   // 非鬼剑士进副本:战斗仍按鬼剑士(界面左上角也有同一句提示)
                }
            }
            return result;
        }

        private void PollOnlineDungeon()
        {
            if (_onlineDungeon == null)
            {
                return;
            }
            if (_onlineTown == null || _flow == null || !ReferenceEquals(_onlineDungeon.Flow, _flow))
            {
                DisposeOnlineDungeon();
                return;
            }
            _onlineDungeon.Poll(OnlineNowMs());
        }

        private List<SceneSprite> BuildOnlineDungeonOverlay()
        {
            if (_onlineDungeon == null || _flow == null || _flow.Stage == GameStage.DungeonSelect)
            {
                return null;
            }
            List<SceneSprite> notice = OnlineDungeonOverlay.Build(
                _menuArt,
                _onlineDungeon.ActiveNotice,
                (long)_clockMs,
                _flow.Stage == GameStage.Town);
            // 非鬼剑士在副本里仍按鬼剑士战斗:副本阶段左上角常驻一条"战斗暂按鬼剑士"(鬼剑士与没有档案时没有这条,下面原样返回)
            // G-1:这一局确实按职业档案造出来了(-dnfjobcombat 开着的联网枪手系)时战斗不再是鬼剑士的,也没有这条提示
            List<SceneSprite> combat = _flow.Stage == GameStage.Dungeon && !_onlineJobCombatOn
                ? OnlineCombatNotice.Build(_menuArt, _onlineTown?.Profile, (long)_clockMs)
                : null;
            if (combat == null)
            {
                return notice;
            }
            if (notice == null)
            {
                return combat;
            }
            notice.AddRange(combat);
            return notice;
        }

        private void PrepareOnlineDungeonForQuit()
        {
            _onlineDungeon?.PrepareForQuit();
        }

        private void DisposeOnlineDungeon()
        {
            DisposeOnlineSettlement();
            if (_onlineDungeon != null)
            {
                _onlineDungeon.Dispose();
                _onlineDungeon = null;
            }
            _onlineDungeonPermissions = null;
        }
    }
}
