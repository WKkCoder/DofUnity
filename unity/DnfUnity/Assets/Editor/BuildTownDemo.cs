using System;
using System.IO;
using Dnf.Client;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DnfUnity.Editor
{
    /// <summary>
    /// 批处理构建入口:构建"城镇演示"播放器(<see cref="TownDemo"/>:运行时读取用户自备的 Script.pvf 与 ImagePacks2)。
    /// 用法见 tools/unity-build-town.sh。输出在 unity/DnfUnity/Builds/(已 gitignore)。
    /// 构建过程中临时改的 PlayerSettings 在结束时还原,不留在 ProjectSettings 里。
    /// </summary>
    public static class BuildTownDemo
    {
        private const string ScenePath = "Assets/Demo/TownDemo.unity";
        private const string ProductName = "DnfTownDemo";

        public static void BuildMacOS()
        {
            Build(BuildTarget.StandaloneOSX, NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x,
                "macos/" + ProductName + ".app", mobile: false);
        }

        public static void BuildMacOSDev()
        {
            Build(BuildTarget.StandaloneOSX, NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x,
                "macos/" + ProductName + ".app", mobile: false, development: true);
        }

        public static void BuildWindows()
        {
            Build(BuildTarget.StandaloneWindows64, NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x,
                "windows/" + ProductName + ".exe", mobile: false);
        }

        public static void BuildWindowsDev()
        {
            Build(BuildTarget.StandaloneWindows64, NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x,
                "windows/" + ProductName + ".exe", mobile: false, development: true);
        }

        public static void BuildAndroid()
        {
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            Build(BuildTarget.Android, NamedBuildTarget.Android, ScriptingImplementation.IL2CPP,
                "android/" + ProductName + ".apk", mobile: true);
        }

        public static void BuildAndroidDev()
        {
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            Build(BuildTarget.Android, NamedBuildTarget.Android, ScriptingImplementation.IL2CPP,
                "android/" + ProductName + ".apk", mobile: true, development: true);
        }

        private static void EnsureScene()
        {
            if (File.Exists(ScenePath))
            {
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var go = new GameObject("TownDemo");
            go.AddComponent<TownDemo>();
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
        }

        private static void Build(BuildTarget target, NamedBuildTarget named, ScriptingImplementation backend,
            string relativeOutput, bool mobile, bool development = false)
        {
            EnsureScene();

            string oldProduct = PlayerSettings.productName;
            int oldWidth = PlayerSettings.defaultScreenWidth;
            int oldHeight = PlayerSettings.defaultScreenHeight;
            FullScreenMode oldMode = PlayerSettings.fullScreenMode;
            bool oldResizable = PlayerSettings.resizableWindow;
            bool oldBackground = PlayerSettings.runInBackground;
            UIOrientation oldOrientation = PlayerSettings.defaultInterfaceOrientation;
            bool oldPortrait = PlayerSettings.allowedAutorotateToPortrait;
            bool oldPortraitUpsideDown = PlayerSettings.allowedAutorotateToPortraitUpsideDown;
            bool oldLandscapeLeft = PlayerSettings.allowedAutorotateToLandscapeLeft;
            bool oldLandscapeRight = PlayerSettings.allowedAutorotateToLandscapeRight;
            try
            {
                PlayerSettings.productName = ProductName;
                PlayerSettings.SetApplicationIdentifier(named, "com.dnfunity.client");
                PlayerSettings.SetScriptingBackend(named, backend);
                PlayerSettings.runInBackground = true;
                if (mobile)
                {
                    PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
                    PlayerSettings.allowedAutorotateToPortrait = false;
                    PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
                    PlayerSettings.allowedAutorotateToLandscapeLeft = true;
                    PlayerSettings.allowedAutorotateToLandscapeRight = true;
                }
                else
                {
                    // 窗口默认 1280×960(4:3,逻辑屏 800×600 的 1.6 倍;屏幕放不下时系统会把窗口压到可见区域里),可以拖大、可以点绿色按钮全屏;
                    // 画面等比填满窗口(TownDemo.LateUpdate 与 ScreenFit;-dnfscale int 才改回整数倍)。
                    // 此前默认 800×600 且只取整数倍:窗口小,拖大到 2 倍以前画面不变、只多出黑边,玩起来"太小"。
                    PlayerSettings.defaultScreenWidth = 1280;
                    PlayerSettings.defaultScreenHeight = 960;
                    PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
                    PlayerSettings.resizableWindow = true;
                }

                string output = Path.GetFullPath(Path.Combine("Builds", relativeOutput));
                Directory.CreateDirectory(Path.GetDirectoryName(output));

                BuildOptions buildOptions = development || string.Equals(Environment.GetEnvironmentVariable("DNF_DEV_BUILD"), "1", StringComparison.Ordinal)
                    ? BuildOptions.Development
                    : BuildOptions.None;

                var options = new BuildPlayerOptions
                {
                    scenes = new[] { ScenePath },
                    locationPathName = output,
                    target = target,
                    options = buildOptions,
                };

                Debug.Log("DNF_BUILD start demo target=" + target + " backend=" + backend + " dev=" + (buildOptions == BuildOptions.Development) + " out=" + output);
                BuildReport report = BuildPipeline.BuildPlayer(options);
                BuildSummary s = report.summary;
                Debug.Log("DNF_BUILD result=" + s.result + " errors=" + s.totalErrors + " warnings=" + s.totalWarnings +
                          " size=" + s.totalSize + " seconds=" + s.totalTime.TotalSeconds.ToString("F1"));
                if (s.result != BuildResult.Succeeded)
                {
                    EditorApplication.Exit(1);
                }
            }
            finally
            {
                PlayerSettings.productName = oldProduct;
                PlayerSettings.defaultScreenWidth = oldWidth;
                PlayerSettings.defaultScreenHeight = oldHeight;
                PlayerSettings.fullScreenMode = oldMode;
                PlayerSettings.resizableWindow = oldResizable;
                PlayerSettings.runInBackground = oldBackground;
                PlayerSettings.defaultInterfaceOrientation = oldOrientation;
                PlayerSettings.allowedAutorotateToPortrait = oldPortrait;
                PlayerSettings.allowedAutorotateToPortraitUpsideDown = oldPortraitUpsideDown;
                PlayerSettings.allowedAutorotateToLandscapeLeft = oldLandscapeLeft;
                PlayerSettings.allowedAutorotateToLandscapeRight = oldLandscapeRight;
            }
        }
    }
}
