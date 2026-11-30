using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace Dnf.Client
{
    /// <summary>
    /// 窗口内截图的 Unity 胶水:命令行 <c>-dnfshotdir &lt;目录&gt;</c> 打开,<c>-dnfshotauto</c> 再加自动截图,<c>-dnfshotevery &lt;秒&gt;</c> 再加定时截图;只在开发构建与编辑器里挂上
    /// (条件与 <c>-dnfnetroot</c> 相同),发布构建里这个组件根本不会被创建。
    /// 按 F10 或 Ctrl+Shift+O 把当前整帧(含 OnGUI 画的控件)存成 <c>shot-&lt;序号&gt;-&lt;阶段&gt;-&lt;时分秒&gt;.png</c>。
    /// 这里只做引擎的活:读键、等帧尾、抓屏、编码、写盘、打日志;文件名、阶段标签、配额、自动判定都在纯逻辑里(DevShotCore 等,有单测)。
    /// "最新阶段"来自进程内的日志回调(<see cref="Application.logMessageReceivedThreaded"/>),不解析日志文件,也不改任何日志出口。
    /// 任何失败只打一行 <c>DNF_SHOT result=fail reason=...</c>,不抛异常、不影响游戏进程。
    /// </summary>
    public sealed class DevShotCapture : MonoBehaviour
    {
        private DevShotCore _core;
        private string _dir;
        private bool _hooked;
        private bool _dead;

        /// <summary>
        /// 给 <paramref name="host"/> 挂上截图组件:仅当开发构建或编辑器、且命令行给了 <c>-dnfshotdir</c> 才会挂;参数写错只打一行说明。
        /// 任何异常都吞掉(截图是开发辅助,不许影响游戏)。
        /// </summary>
        public static void AttachIfWanted(GameObject host)
        {
            try
            {
                if (host == null || !(Application.isEditor || Debug.isDebugBuild))
                {
                    return;
                }
                DevShotOptions options = DevShotOptions.Parse(Environment.GetCommandLineArgs(), true, out string note);
                if (note != null)
                {
                    Debug.Log(note);
                }
                if (options != null)
                {
                    host.AddComponent<DevShotCapture>().Begin(options);
                }
            }
            catch (Exception)
            {
                // 吞掉:见上
            }
        }

        private void Begin(DevShotOptions options)
        {
            _core = new DevShotCore(options.Auto, options.EverySeconds);
            try
            {
                _dir = Path.GetFullPath(options.Directory);
                Directory.CreateDirectory(_dir);       // 只有给了 -dnfshotdir 才会走到这里
            }
            catch (Exception e)
            {
                Debug.Log(DevShotLog.Fail(DevShotLog.WriteFailureReason(e)));
            }
            Application.logMessageReceivedThreaded += OnLogMessage;
            _hooked = true;
            Debug.Log(DevShotLog.Enabled(options.Auto, options.EverySeconds));
        }

        private void OnDestroy()
        {
            if (_hooked)
            {
                Application.logMessageReceivedThreaded -= OnLogMessage;
                _hooked = false;
            }
        }

        /// <summary>日志回调(可能在任意线程):只把联网行里的阶段交给核心,自己绝不打日志。</summary>
        private void OnLogMessage(string condition, string stackTrace, LogType type)
        {
            try
            {
                _core?.ObserveLogLine(condition);
            }
            catch (Exception)
            {
                // 吞掉:日志回调里出异常会被引擎再打成日志,绕一圈没有意义
            }
        }

        private void Update()
        {
            if (_core == null || _dead)
            {
                return;
            }
            try
            {
                DateTime now = DateTime.Now;
                bool manual = DevShotHotkeys.IsTriggered(
                    Input.GetKeyDown(KeyCode.F10),
                    Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl),
                    Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift),
                    Input.GetKeyDown(KeyCode.O));
                // 同一帧最多一个判定:这一帧按了键就先给手动,自动的下一帧还会到点
                DevShotDecision decision = manual
                    ? _core.RequestManual(now)
                    : _core.PollAuto((long)(Time.realtimeSinceStartupAsDouble * 1000.0), now);
                if (decision.Action == DevShotAction.Limit)
                {
                    Debug.Log(DevShotLog.LimitLine);
                }
                else if (decision.Action == DevShotAction.Capture)
                {
                    StartCoroutine(CaptureRoutine(decision));
                }
            }
            catch (Exception e)
            {
                _dead = true;                          // 出过一次异常就停用,免得每帧刷同一行
                Debug.Log(DevShotLog.Fail(DevShotLog.WriteFailureReason(e)));
            }
        }

        /// <summary>
        /// 等这一帧画完(含 OnGUI)再抓屏,编码成 PNG 写盘,最后销毁抓来的贴图(不泄漏)。
        /// 抓屏要在 <c>WaitForEndOfFrame</c> 之后调(引擎文档的要求);所以不用 <c>ScreenCapture.CaptureScreenshot</c>——
        /// 它不返回结果,这里就拿不到尺寸,也没法在失败时给出原因。
        /// </summary>
        private IEnumerator CaptureRoutine(DevShotDecision decision)
        {
            yield return new WaitForEndOfFrame();
            Texture2D tex = null;
            string reason = null;
            int width = 0;
            int height = 0;
            try
            {
                tex = ScreenCapture.CaptureScreenshotAsTexture();
                if (tex == null)
                {
                    reason = DevShotLog.ReasonCaptureFailed;
                }
                else
                {
                    width = tex.width;
                    height = tex.height;
                    byte[] png = tex.EncodeToPNG();
                    if (png == null || png.Length == 0)
                    {
                        reason = DevShotLog.ReasonEncodeFailed;
                    }
                    else
                    {
                        Directory.CreateDirectory(_dir);
                        File.WriteAllBytes(Path.Combine(_dir, decision.FileName), png);
                    }
                }
            }
            catch (Exception e)
            {
                reason = DevShotLog.WriteFailureReason(e);
            }
            finally
            {
                UnityObjects.Destroy(tex);
            }
            Debug.Log(reason == null
                ? DevShotLog.Saved(decision.FileName, width, height, decision.StageLabel)
                : DevShotLog.Fail(reason));
        }
    }
}
