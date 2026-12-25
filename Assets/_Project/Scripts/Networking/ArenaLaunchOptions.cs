using System;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;
using SmallArena.Domain;

namespace SmallArena.Networking
{
    public enum ArenaNetworkRole { None, Server, Client, Host }

    /// <summary>Explicit network entry point for standalone clients/servers; ordinary menu startup is unchanged.</summary>
    public sealed class ArenaLaunchOptions
    {
        public ArenaNetworkRole Role { get; private set; }
        public string Address { get; private set; } = "localhost";
        public ushort Port { get; private set; }
        public bool HasExplicitPort { get; private set; }
        public ushort DiscoveryPort { get; private set; } = LanRoomDirectoryService.DefaultDiscoveryPort;
        public string RoomCode { get; private set; }
        public bool RangedCombat { get; private set; }
        public DedicatedServerOptions DedicatedServer { get; private set; }
        public DirectoryConnectionOptions Directory { get; private set; }
        public NetworkImpairmentOptions NetworkImpairment { get; private set; } = NetworkImpairmentOptions.Disabled;

        public static ArenaLaunchOptions Read(string[] arguments, Func<string, string> environment = null)
        {
            var result = new ArenaLaunchOptions();
            result.Directory = DirectoryConnectionOptions.Read(arguments, environment);
            result.DedicatedServer = DedicatedServerOptions.Read(arguments, environment);
            result.NetworkImpairment = NetworkImpairmentOptions.Read(arguments, environment);
            for (var index = 0; index < arguments.Length; index++)
            {
                var argument = arguments[index];
                var role = argument == "--arena-server" ? ArenaNetworkRole.Server
                    : argument == "--arena-client" ? ArenaNetworkRole.Client
                    : argument == "--arena-host" ? ArenaNetworkRole.Host : ArenaNetworkRole.None;
                if (role != ArenaNetworkRole.None)
                {
                    if (result.Role != ArenaNetworkRole.None) throw new ArgumentException("Choose only one --arena-server, --arena-client or --arena-host role.");
                    result.Role = role;
                }
                else if (argument == "--arena-ranged-combat") result.RangedCombat = true;
                else if (argument == "--arena-address")
                {
                    if (++index >= arguments.Length || string.IsNullOrWhiteSpace(arguments[index])) throw new ArgumentException("--arena-address requires a host address.");
                    result.Address = arguments[index];
                }
                else if (argument == "--arena-port" || argument == "--port")
                {
                    if (++index >= arguments.Length || !ushort.TryParse(arguments[index], out var port) || port == 0) throw new ArgumentException(argument + " requires a port between 1 and 65535.");
                    result.Port = port; result.HasExplicitPort = true;
                }
                else if (argument == "--arena-discovery-port")
                {
                    if (++index >= arguments.Length || !ushort.TryParse(arguments[index], out var port) || port == 0)
                        throw new ArgumentException("--arena-discovery-port requires a port between 1 and 65535.");
                    result.DiscoveryPort = port;
                }
                else if (argument == "--arena-room-code")
                {
                    if (++index >= arguments.Length || !RoomCodeGenerator.IsValid(RoomCodeGenerator.Normalize(arguments[index])))
                        throw new ArgumentException("--arena-room-code requires six unambiguous letters/digits.");
                    result.RoomCode = RoomCodeGenerator.Normalize(arguments[index]);
                }
            }
            if (result.DedicatedServer.Enabled)
            {
                if (result.Role != ArenaNetworkRole.None)
                    throw new ArgumentException("--dedicated-server cannot be combined with legacy --arena-* roles.");
                result.Role = ArenaNetworkRole.Server;
                result.Port = result.DedicatedServer.Port;
                result.RoomCode = result.DedicatedServer.RoomCode;
            }
            return result;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnterBootstrap()
        {
            var options = ReadProcessOptions();
            if (options.DedicatedServer.Enabled) return; // Production MainMenu root survives the server's Arena_MVP load.
            if (options.Role != ArenaNetworkRole.None && SceneManager.GetActiveScene().name != "Bootstrap")
                SceneManager.LoadSceneAsync("Bootstrap");
        }

        [Serializable] private sealed class ClientDirectorySettings { public string directoryUrl = ""; }
        public static string ReadClientDirectoryUrl(string json)
        {
            try
            {
                var settings = JsonUtility.FromJson<ClientDirectorySettings>(json);
                return DirectoryConnectionOptions.Read(Array.Empty<string>(), defaultUrl: settings?.directoryUrl ?? "").Url;
            }
            catch (ArgumentException) { return ""; }
        }
        public static ArenaLaunchOptions ReadProcessOptions()
        {
            var arguments = Environment.GetCommandLineArgs();
#if UNITY_SERVER
            var serverArguments = new string[arguments.Length + 1];
            Array.Copy(arguments, serverArguments, arguments.Length);
            serverArguments[arguments.Length] = "--dedicated-server";
            arguments = serverArguments;
#endif
            return ReadProcessOptions(arguments, Environment.GetEnvironmentVariable, Application.streamingAssetsPath);
        }
        public static ArenaLaunchOptions ReadProcessOptions(string[] arguments, Func<string, string> environment, string streamingAssetsPath)
        {
            var options = Read(arguments, environment);
            // The legacy transport harness cannot authenticate users. Production clients always start at the account gate.
            if (!options.DedicatedServer.Enabled && !ArenaNetworkManager.EditorFixture) options.Role = ArenaNetworkRole.None;
            // Server configuration is separate. An explicit empty URL environment override disables the client fallback.
            if (!options.DedicatedServer.Enabled && options.Directory.Url == ""
                && environment?.Invoke("SMALLARENA_DIRECTORY_URL") == null
                && !string.IsNullOrEmpty(streamingAssetsPath))
            {
                try
                {
                    var path = Path.Combine(streamingAssetsPath, "ClientDirectory.json");
                    if (File.Exists(path)) options.Directory = DirectoryConnectionOptions.Read(Array.Empty<string>(), defaultUrl: ReadClientDirectoryUrl(File.ReadAllText(path)));
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { /* AuthMenu reports missing configuration. */ }
            }
            return options;
        }
    }
}
