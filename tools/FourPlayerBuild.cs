#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace SmallArena.Tools
{
    public static class FourPlayerBuild
    {
        [Serializable] private sealed class Report
        { public string UnityVersion, Target, Result, Backend; public int Errors, Warnings; public ulong Bytes; public string[] Scenes; }
        public static void Build()
        {
            if (Environment.GetEnvironmentVariable("SMALL_ARENA_FOUR_PLAYER_BUILD") != "1")
                throw new InvalidOperationException("Explicit instrumented build opt-in is required.");
            var root = Directory.GetParent(Application.dataPath).FullName;
            var output = Path.Combine(root, "Builds/WindowsStandalone"); var log = Path.Combine(root, "Logs/WindowsStandalone/build.log");
            Directory.CreateDirectory(Path.GetDirectoryName(log)); File.WriteAllText(log, "Instrumented four-player build; product settings unchanged.\n");
            try
            {
                // A previous long-path import may have cached failed package
                // resources. Reimport packages through the short validation drive.
                foreach (var cache in Directory.GetDirectories(Path.Combine(root, "Library/PackageCache")))
                {
                    var package = Path.GetFileName(cache).Split('@')[0];
                    AssetDatabase.ImportAsset("Packages/" + package, ImportAssetOptions.ImportRecursive
                        | ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                }
                AssetDatabase.ImportAsset("Assets", ImportAssetOptions.ImportRecursive
                    | ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                foreach (var name in new[] { "ArenaNetworkManager", "NetworkPlayer", "ArenaObstacles", "ArenaTerrainSurface" })
                {
                    var path = "Assets/_Project/Scripts/Networking/" + name + ".cs";
                    var script = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
                    var type = script != null ? script.GetClass() : null;
                    Debug.Log("[FOUR_PLAYER_SCRIPT] " + path + " -> " + (type != null ? type.FullName : "MISSING"));
                    if (type == null || !typeof(MonoBehaviour).IsAssignableFrom(type))
                        throw new InvalidOperationException("Validation MonoScript has no runtime component class: " + path);
                }
                var paths = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
                if (!paths.SequenceEqual(new[] { "Assets/_Project/Scenes/Bootstrap.unity", "Assets/_Project/Scenes/AuthMenu.unity", "Assets/_Project/Scenes/MainMenu.unity", "Assets/_Project/Scenes/Arena_MVP.unity" }))
                    throw new InvalidOperationException("Unexpected scene order.");
                if (PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone) != ScriptingImplementation.Mono2x)
                    throw new InvalidOperationException("Existing Mono backend required; settings will not be changed.");
                if (Directory.Exists(output)) Directory.Delete(output, true);
                Directory.CreateDirectory(output);
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes = paths, target = BuildTarget.StandaloneWindows64,
                    locationPathName = Path.Combine(output, "SmallArena.exe"), options = BuildOptions.StrictMode,
                    extraScriptingDefines = new[] { "SMALL_ARENA_FOUR_PLAYER_HARNESS" } });
                if (report == null) throw new InvalidOperationException("Missing BuildReport.");
                var s = report.summary;
                File.WriteAllText(Path.Combine(output, "build-report.json"), JsonUtility.ToJson(new Report { UnityVersion = Application.unityVersion,
                    Target = s.platform.ToString(), Result = s.result.ToString(), Backend = "Mono2x", Errors = s.totalErrors,
                    Warnings = s.totalWarnings, Bytes = s.totalSize, Scenes = paths }, true));
                File.AppendAllLines(log, report.steps.SelectMany(step => step.messages).Select(m => m.type + ": " + m.content));
                File.AppendAllText(log, $"{s.result}; errors={s.totalErrors}; warnings={s.totalWarnings}; bytes={s.totalSize}\n");
                if (s.result != BuildResult.Succeeded || s.totalErrors != 0 || s.totalSize == 0) throw new InvalidOperationException("Instrumented build failed.");
                if (report.steps.SelectMany(step => step.messages).Any(m => m.content.Contains("is missing or no valid script is attached")))
                    throw new InvalidOperationException("Instrumented build contains missing component scripts; runtime acceptance is blocked.");
            }
            catch (Exception error) { File.AppendAllText(log, error + "\n"); Debug.LogException(error); EditorApplication.Exit(1); }
        }
    }
}
#endif
