using System;
using System.Collections.Generic;
using System.Threading;
using Dnf.Play;
using Dnf.Render;
using UnityEngine;

namespace Dnf.Client
{
    /// <summary>
    /// TownDemo 的在线城镇一侧(r18-onlinetown):
    /// 把 <see cref="OnlineTownController"/> 接到 Unity 生命周期与 <see cref="TownDemo"/> 流程上,
    /// 不改离线存档/单机流程(<c>_shell == null</c> 或未进在线城镇时所有钩子都是空操作)。
    /// </summary>
    public sealed partial class TownDemo
    {
        private bool _onlineAreaSync = true;                  // -dnfonlineareas on|off(默认开):停掉服务端 1/38 切区同步时的应急退回开关
        private OnlineCharacterSelectOptions _onlineSelectOptions;
        private TownAtlas _onlineAtlas;
        private OnlineTownController _onlineTown;
        private JobLook _onlineJobLook;                       // 非鬼剑士按服务端职业显示外观时的职业(T-E);null 是老行为(鬼剑士外观)
        private readonly OnlineLookLogPoller _onlineLookLog = new OnlineLookLogPoller();   // 外观日志行"这一帧写哪几行"的判定(S-9):对账变了写整组,只有克隆表变了只补写 lookclone
        private int _onlineSkillRefusalsLogged;               // 技能窗口(联网非鬼剑士不打开)已写进日志的拒绝次数(I-2)

        private static long OnlineNowMs()
        {
            return (long)(Time.realtimeSinceStartupAsDouble * 1000.0);
        }

        private static bool TryParseOnlineSwitch(string value, out bool enabled)
        {
            switch ((value ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "1":
                case "on":
                case "true":
                    enabled = true;
                    return true;
                case "0":
                case "off":
                case "false":
                    enabled = false;
                    return true;
                default:
                    enabled = true;
                    return false;
            }
        }

        /// <summary>进在线城镇(<see cref="StartOnlineGame"/> 或 <see cref="ResumeOnlineGame"/>):每次按新会话、新选中角色重建流程与控制器。</summary>
        private void BeginOnlineTownController()
        {
            DisposeOnlineTown();
            if (_shell == null || _shell.Flow == null || _shell.Flow.SelectedCharacter == null)
            {
                return;
            }
            if (_onlineAtlas == null && !_legacyTown && _assets != null)
            {
                _onlineAtlas = TownAtlas.Open(_assets);
            }
            if (_onlineAtlas != null)
            {
                _onlineTown = OnlineTownController.Create(
                    _shell,
                    _onlineAtlas,
                    _onlineSelectOptions?.Titles,
                    _onlineAreaSync,
                    line => Debug.Log(line),
                    calibrationLog: true);      // S-3:每次切区有了结局多写一行 townfallback 前后值的校准日志
            }
        }

        /// <summary>造完旧流程、清理上一段角色残余状态后开跑在线城镇流程。</summary>
        private void ResetOnlineTownGameState()
        {
            _frozenFlow = null;
            _frozenBot = null;
            _frozenPaused = false;
            _paused = false;
            _flow = null;
            _flowBot = null;
            _session = null;
            _progress = null;
            _avatars = null;
            _onlineJobLook = null;
            _onlineLookLog.Reset();                          // 会话重建了:外观日志从头写(S-9:连同已写过的克隆表一并忘掉)
            _onlineSkillRefusalsLogged = 0;
            _questBook = null;
            _questTried = false;
            _questHud = null;
            _townHud = null;
            _townHudTried = false;
            _bagWorn = default;
            _bagWornVersion = -1;
            _bagWornHero = null;
            _shownSerial = -1;
            _townHudSerial = -1;
            _questSeenSerial = -1;
            _questMarksSerial = -1;
            _platesSerial = -1;
            _shopSeenSerial = -1;
        }

        private ITownWorld WrapOnlineTownWorld(ITownWorld townWorld)
        {
            return _onlineTown != null ? _onlineTown.WrapWorld(townWorld) : townWorld;
        }

        private HeroProgress CreateOnlineHeroProgress()
        {
            if (_onlineTown == null || _assets == null)
            {
                return null;
            }
            OnlineItemSyncData initialItems = _onlineTown.BuildInitialItemSyncData();
            OnlineSkillSyncData initialSkills = _onlineTown.BuildInitialSkillSyncData();
            HeroProgress progress = HeroProgress.CreateForOnlineHero(_assets, _onlineTown.Profile, initialItems, initialSkills);
            if (progress != null)
            {
                _progress = progress;
                _onlineTown.BindOnlineItems(progress, _assets, OnOnlineEquipsChanged, applyInitial: false);
                _onlineTown.BindOnlineSkills(progress, applyInitial: false);   // 技能树已由 CreateForOnlineHero 落下:这里记同步状态并写一行日志
                if (!TryCreateOnlineJobAvatars(progress))
                {
                    CreateAvatars();
                }
                // I-6:这一局副本战斗按职业档案打(与 JobCombatForRun / 建房同一个判断)时,状态条把"副本战斗暂按鬼剑士"改说"副本战斗按枪手射击";只影响文案
                _onlineTown.Profile.ApplyJobCombatState(JobCombatGate.Select(_jobCombat, progress.OnlineJob) != JobCombatGate.None);
            }
            return progress;
        }

        /// <summary>
        /// 联网的非鬼剑士:装扮会话按服务端职业造(<see cref="AvatarSession.ForJob"/>:职业的基础形象,服务端的武器与时装在每次同步时穿上),
        /// 并让副本里战斗用的武器仍限定为鬼剑士穿得出来的(<see cref="HeroLook.RestrictCombatToSwordman"/>)。
        /// 成功返回 true(状态条改成"外观按职业显示,副本战斗与技能暂按鬼剑士");职业没有外观、老城镇、基础形象读不出来时返回 false,
        /// 调用方照旧造鬼剑士的装扮会话(旧行为),日志写一行 event=look outcome=unavailable。鬼剑士与离线不进这里。
        /// </summary>
        private bool TryCreateOnlineJobAvatars(HeroProgress progress)
        {
            _onlineJobLook = null;
            OnlineHeroProfile profile = _onlineTown?.Profile;
            if (profile == null || progress == null || _assets == null || !profile.JobFallback)
            {
                return false;
            }
            if (_legacyTown)
            {
                Debug.Log(OnlineTownLog.LookUnavailable(profile.Job, "legacy_town"));
                return false;
            }
            JobLook look = JobLook.For(profile.Job);
            if (look == null || !profile.LookSupported)
            {
                Debug.Log(OnlineTownLog.LookUnavailable(profile.Job, "unsupported_job"));
                return false;
            }
            try
            {
                AvatarSession session = AvatarSession.ForJob(_assets, progress, look);
                if (!session.Ready)
                {
                    Debug.Log(OnlineTownLog.LookUnavailable(profile.Job, "base_unavailable"));
                    return false;
                }
                _avatars = session;
                _onlineJobLook = look;
                HeroLook.RestrictCombatToSwordman(_assets, progress);
                profile.ApplyLookState(true);
                Debug.Log("DNF_AVATAR session ready=" + session.Ready + " joblook=true");
                return true;
            }
            catch (Exception e)
            {
                _avatars = null;
                _onlineJobLook = null;
                Debug.Log(OnlineTownLog.LookUnavailable(profile.Job, "problem_" + e.GetType().Name));
                return false;
            }
        }

        /// <summary>造好城镇世界(<see cref="AtlasTownWorld"/>)之后调:按服务端职业显示外观时,让它造主角用这个职业的角色脚本与基础形象;其余情况原样返回。</summary>
        private ITownWorld ApplyOnlineJobLook(ITownWorld townWorld)
        {
            if (_onlineJobLook != null && townWorld is AtlasTownWorld atlasWorld && !atlasWorld.UseJobLook(_onlineJobLook))
            {
                Debug.Log(OnlineTownLog.LookUnavailable(_onlineJobLook.Job, "town_base_unavailable"));
            }
            return townWorld;
        }

        /// <summary>服务端装备或时装变了:城镇里的主角立刻换上(<see cref="SyncHeroLook"/>),外观对账有变化就写一行日志。</summary>
        private void OnOnlineEquipsChanged()
        {
            SyncHeroLook();
            LogOnlineLookIfChanged();
        }

        /// <summary>
        /// 外观与服务端数据的对账(武器去向、时装件数与跳过数,只有计数)变了就写一行 <c>DNF_ONLINE stage=town event=look</c>;第一次造出城镇主角之后也会写一次。
        /// 紧接着,没画出来的每件时装、武器各写一行 <c>event=lookwhy</c>(部位与原因,只有枚举与整数,<see cref="OnlineTownLog.LookLines(OnlineLookReport, System.Collections.Generic.IEnumerable{AvatarSkip}, System.Collections.Generic.IEnumerable{AvatarCloneLook})"/>);没有跳过就只有 <c>event=look</c> 那一行。
        /// 再接着,"克隆时装"(S-7:容器自己读不出的部位)每个部位一行 <c>event=lookclone</c>(号码解析成什么的枚举词,不含号码);没有这样的部位就一行都不写。
        /// S-9:对账没变、只有克隆表变了(<see cref="AvatarSession.LookCloneVersion"/> 增加;典型的是种子阶段之后详细装备视图到了、号码有了)时,只补写 <c>lookclone</c> 那几行
        /// (整张当前表、每部位一行),不重复 look 与 lookwhy。写什么由 <see cref="OnlineLookLogPoller"/> 判定(那里有命令行测试),这里只管逐行写进日志;
        /// 每帧都会调到,所以用下标循环取行(不用 <c>foreach</c>:接口枚举器会装箱)。
        /// </summary>
        private void LogOnlineLookIfChanged()
        {
            IReadOnlyList<string> lines = _onlineLookLog.Poll(_avatars);
            for (int i = 0; i < lines.Count; i++)
            {
                Debug.Log(lines[i]);
            }
        }

        private void RecordOnlineSafePosition()
        {
            if (_flow != null && _flow.Stage == GameStage.Town)
            {
                _onlineTown?.RecordBeforeStep();
            }
        }

        private bool IsOnlineAreaChangePending()
        {
            return _flow != null && _flow.Stage == GameStage.Town && _onlineTown != null && _onlineTown.IsAreaChangePending;
        }

        private void PollOnlineTown()
        {
            if (_onlineTown != null && _flow != null && _flow.Stage == GameStage.Town)
            {
                _onlineTown.Poll(OnlineNowMs());
                LogOnlineLookIfChanged();
                LogOnlineSkillWindowRefusals();
            }
        }

        /// <summary>联网的非鬼剑士按 K、技能窗口拒绝打开(<see cref="SkillWindow.UnsupportedRefusals"/> 增加)时,写一行 <c>DNF_ONLINE stage=town event=skillwindow</c>。</summary>
        private void LogOnlineSkillWindowRefusals()
        {
            int refused = _flow.Skills.UnsupportedRefusals;
            if (refused > _onlineSkillRefusalsLogged)
            {
                _onlineSkillRefusalsLogged = refused;
                Debug.Log(OnlineSkillTownLog.WindowRefused(refused));
            }
        }

        private List<SceneSprite> BuildOnlineTownOverlay()
        {
            if (_onlineTown == null || _flow == null || _flow.Stage != GameStage.Town)
            {
                return null;
            }
            return OnlineTownOverlay.Build(_menuArt, _onlineTown.Profile, _onlineTown.CurrentPrompt, (long)_clockMs);
        }

        private void ReturnToOnlineCharacterSelect()
        {
            if (_onlineTown != null)
            {
                _onlineTown.ReturnToCharacterSelect();
            }
            else
            {
                _shell?.ReturnToCharacterSelect();
            }
        }

        private void QuitOnlineAware(int exitCode = 0)
        {
            if (_onlineTown != null)
            {
                try
                {
                    using (var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(800)))
                    {
                        _onlineTown.QuitGameAsync(cts.Token).Wait(900);
                    }
                }
                catch (Exception)
                {
                }
                DisposeOnlineTown();
            }
            else if (_shell != null)
            {
                try
                {
                    using (var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(800)))
                    {
                        _shell.DisconnectForQuitAsync(cts.Token).Wait(900);
                    }
                }
                catch (Exception)
                {
                }
            }
            Quit(exitCode);
        }

        private void DisposeOnlineTown()
        {
            if (_onlineTown != null)
            {
                _onlineTown.Dispose();
                _onlineTown = null;
            }
        }
    }
}
