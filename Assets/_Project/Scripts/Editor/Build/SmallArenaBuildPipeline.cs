#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine.SceneManagement;
using UnityEngine;

namespace SmallArena.Tools
{
    public static class SmallArenaBuildPipeline
    {
        private static readonly string[] RequiredScenes =
        {
            "Assets/_Project/Scenes/Bootstrap.unity",
            "Assets/_Project/Scenes/AuthMenu.unity",
            "Assets/_Project/Scenes/MainMenu.unity",
            "Assets/_Project/Scenes/Arena_MVP.unity"
        };

        [Serializable]
        private sealed class BuildManifest
        {
            public string UnityVersion;
            public string Target;
            public string Result;
            public string Backend;
            public string Subtarget;
            public int Errors;
            public int Warnings;
            public ulong Bytes;
            public int ProtocolVersion;
            public string BuiltAtUtc;
            public string GitCommit;
            public string Configuration;
            public string ExecutableName;
            public long ExecutableBytes;
            public string[] Scenes;
        }

        private static string ReadGitCommit(string root, bool requireReleaseProvenance)
        {
            try
            {
                using (var process = new System.Diagnostics.Process())
                {
                    process.StartInfo = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = requireReleaseProvenance ? "/bin/sh" : "git",
                        Arguments = requireReleaseProvenance ? "tools/production/read-build-commit.sh" : "rev-parse --short HEAD",
                        WorkingDirectory = root,
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        CreateNoWindow = true
                    };
                    if (!process.Start()) throw new InvalidOperationException("Could not start Git provenance check.");
                    var stdout = process.StandardOutput.ReadToEndAsync();
                    if (!process.WaitForExit(5000))
                    {
                        process.Kill();
                        throw new TimeoutException("Git provenance check timed out.");
                    }
                    var output = stdout.GetAwaiter().GetResult().Trim();
                    if (process.ExitCode != 0 || output.Length == 0
                        || (requireReleaseProvenance && (output.Length != 40
                            || output != Environment.GetEnvironmentVariable("GITHUB_SHA"))))
                        throw new InvalidOperationException("Could not verify build Git HEAD. See the provenance check output above.");
                    return output;
                }
            }
            catch when (!requireReleaseProvenance) { return "unknown"; }
        }

        public static void BuildWindowsStandalone()
        {
            BuildStandalone(false);
        }

        public static void BuildLinuxDedicatedServer()
        {
            var previous = EditorUserBuildSettings.standaloneBuildSubtarget;
            try
            {
                EditorUserBuildSettings.standaloneBuildSubtarget = StandaloneBuildSubtarget.Server;
                BuildStandalone(true);
            }
            finally { EditorUserBuildSettings.standaloneBuildSubtarget = previous; }
        }

        private static void BuildStandalone(bool server)
        {
            var target = server ? BuildTarget.StandaloneLinux64 : BuildTarget.StandaloneWindows64;
            var folder = server ? "LinuxDedicatedServer" : "WindowsStandalone";
            var root = Directory.GetParent(Application.dataPath).FullName;
            var builds = Path.GetFullPath(Path.Combine(root, "Builds"));
            var output = Path.GetFullPath(Path.Combine(builds, folder));
            if (!output.StartsWith(builds + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Build output must remain inside this project's Builds folder.");
            var log = Path.Combine(root, "Logs", folder, "build.log");
            Directory.CreateDirectory(Path.GetDirectoryName(log));
            File.WriteAllText(log, $"Unity {Application.unityVersion}; {target}; server={server}\n");
            try
            {
                var requireReleaseProvenance = server && Environment.GetCommandLineArgs().Contains("-requireReleaseProvenance");
                var gitCommit = ReadGitCommit(root, requireReleaseProvenance);
                var scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).ToArray();
                var paths = scenes.Select(scene => scene.path).ToArray();
                if (!paths.SequenceEqual(RequiredScenes))
                    throw new InvalidOperationException("Enabled scenes must be Bootstrap (0), AuthMenu (1), MainMenu (2), Arena_MVP (3), in that order.");
                foreach (var scene in scenes)
                {
                    if (!File.Exists(scene.path) || AssetDatabase.LoadAssetAtPath<SceneAsset>(scene.path) == null ||
                        AssetDatabase.AssetPathToGUID(scene.path) != scene.guid.ToString())
                        throw new InvalidOperationException("Missing scene or mismatched build-settings GUID: " + scene.path);
                }
                if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, target))
                    throw new InvalidOperationException("Install " + (server ? "Linux Dedicated Server (Mono)" : "Windows") + " Build Support for this Unity Editor.");
                if (server)
                {
                    var support = Path.Combine(EditorApplication.applicationContentsPath, "PlaybackEngines/LinuxStandaloneSupport/Variations/linux64_server_nondevelopment_mono");
                    if (!Directory.Exists(Path.Combine(support, "Data"))
                        || !File.Exists(Path.Combine(support, "LinuxPlayer"))
                        || !File.Exists(Path.Combine(support, "UnityPlayer.so")))
                        throw new InvalidOperationException("Install Linux Dedicated Server Build Support (Mono) for " + Application.unityVersion + "; require LinuxPlayer, UnityPlayer.so and Data in " + support);
                }
                var backend = PlayerSettings.GetScriptingBackend(server ? NamedBuildTarget.Server : NamedBuildTarget.Standalone);
                if (backend != ScriptingImplementation.Mono2x)
                    throw new InvalidOperationException("This build requires Mono2x for its target; build settings will not be changed automatically.");

                // Only the fixed generated output below this project's Builds folder is cleared.
                if (Directory.Exists(output)) Directory.Delete(output, true);
                Directory.CreateDirectory(output);
                var exeName = server ? "SmallArenaServer.x86_64" : "SmallArena.exe";
                var exePath = Path.Combine(output, exeName);
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = paths,
                    target = target,
                    subtarget = (int)(server ? StandaloneBuildSubtarget.Server : StandaloneBuildSubtarget.Player),
                    locationPathName = exePath,
                    options = BuildOptions.StrictMode
                });
                if (report == null) throw new InvalidOperationException("BuildPipeline returned no BuildReport.");
                var summary = report.summary;
                var manifest = new BuildManifest
                {
                    UnityVersion = Application.unityVersion,
                    Target = summary.platform.ToString(),
                    Result = summary.result.ToString(),
                    Backend = backend.ToString(),
                    Subtarget = server ? StandaloneBuildSubtarget.Server.ToString() : StandaloneBuildSubtarget.Player.ToString(),
                    Errors = summary.totalErrors,
                    Warnings = summary.totalWarnings,
                    Bytes = summary.totalSize,
                    ProtocolVersion = SmallArena.Protocol.ReconnectProtocol.Version,
                    BuiltAtUtc = DateTime.UtcNow.ToString("O"),
                    GitCommit = gitCommit,
                    Configuration = (summary.options & BuildOptions.Development) != 0 ? "Development" : "Release",
                    ExecutableName = exeName,
                    ExecutableBytes = File.Exists(exePath) ? new FileInfo(exePath).Length : 0,
                    Scenes = paths
                };
                File.WriteAllText(Path.Combine(output, "build-report.json"), JsonUtility.ToJson(manifest, true));
                File.AppendAllLines(log, report.steps.SelectMany(step => step.messages)
                    .Select(message => message.type + ": " + message.content));
                var result = $"{summary.result}; errors={summary.totalErrors}; warnings={summary.totalWarnings}; bytes={summary.totalSize}";
                File.AppendAllText(log, result + "\n");
                Debug.Log(result);
                if (summary.platform != target || summary.result != BuildResult.Succeeded || summary.totalErrors != 0 || summary.totalSize == 0)
                    throw new InvalidOperationException("Standalone build did not succeed. See " + log);
            }
            catch (Exception error)
            {
                File.AppendAllText(log, error + "\n");
                Debug.LogException(error);
                if (Application.isBatchMode) EditorApplication.Exit(1);
                throw;
            }
        }
    }

    // Build-time scene copies only: never save these changes back to MainMenu.unity or its prefab.
    public sealed class DedicatedServerSceneProcessor : IProcessSceneWithReport
    {
        public int callbackOrder => 0;
        public void OnProcessScene(Scene scene, BuildReport report)
        {
            if (report == null || report.summary.platform != BuildTarget.StandaloneLinux64
                || EditorUserBuildSettings.standaloneBuildSubtarget != StandaloneBuildSubtarget.Server || scene.name != "MainMenu") return;
            var roots = scene.GetRootGameObjects();
            var managers = roots.Where(root => root.GetComponent<SmallArena.Networking.ArenaNetworkManager>() != null).ToArray();
            if (managers.Length != 1 || !managers[0].GetComponent<SmallArena.Networking.ArenaNetworkManager>().RoomEnabled)
                throw new BuildFailedException("Dedicated entry scene requires exactly one production ArenaNetworkRoot.");
            foreach (var root in roots)
                if (root != managers[0]) UnityEngine.Object.DestroyImmediate(root);
        }
    }
}
#endif
