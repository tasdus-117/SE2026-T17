using System;
using System.Threading;
using Mirror;
using SmallArena.Domain;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SmallArena.Networking
{
    public sealed partial class ArenaNetworkManager
    {
        public bool IsDedicatedServer { get; private set; }
        private bool dedicatedDraining;
        private bool dedicatedClosingNotified;
        private double dedicatedDrainDeadline;
        public event Action ServerDedicatedDraining;
        public bool IsDedicatedDraining => IsDedicatedServer && (dedicatedDraining || Volatile.Read(ref dedicatedShutdownRequested) != 0);
        private int dedicatedShutdownRequested;
        private bool dedicatedShutdownRegistered;

        public void StartDedicatedServer(DedicatedServerOptions options)
        {
            if (options == null || !options.Enabled) throw new ArgumentException("Dedicated server options are required.");
            if (!roomEnabled) throw new InvalidOperationException("Use the production ArenaNetworkRoot, not the debug Bootstrap root.");
            if (NetworkServer.active || NetworkClient.active) throw new InvalidOperationException("Stop the current session before starting a dedicated server.");
            if (!Application.CanStreamedLevelBeLoaded(arenaScenePath)) throw new InvalidOperationException("Arena_MVP must be enabled in build settings.");
            if (!(transport is PortTransport portTransport)) throw new InvalidOperationException("A port-based production transport is required.");
            ConfigureDedicatedDirectory(options.Directory);
            ConfigureRoom();
            IsDedicatedServer = true;
            dedicatedAllowGuest = options.AllowGuest;
            ConfigureTicketAdmission(options.Directory);
            dedicatedDraining = false;
            dedicatedClosingNotified = false;
            portTransport.Port = options.Port;
            maxConnections = options.MaxPlayers;
            defaultDedicatedRoomName = hostedRoomName = CurrentRoomName = options.RoomName;
            assignedRoomCode = options.RoomCode; IsRoomPublic = true;
            offlineScene = "";
            onlineScene = arenaScenePath;
            autoCreatePlayer = false;
            // No local client is created. Scene readiness/AddPlayer remains governed by the production lobby.
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
                if (root != gameObject) root.SetActive(false);
            Interlocked.Exchange(ref dedicatedShutdownRequested, 0);
            RegisterDedicatedShutdown();
            try { StartServer(); }
            catch { UnregisterDedicatedShutdown(); throw; }
        }

        public void RequestDedicatedShutdown() => Interlocked.Exchange(ref dedicatedShutdownRequested, 1);

        private void RegisterDedicatedShutdown()
        {
            if (dedicatedShutdownRegistered) return;
            // shortcut: verify Linux Mono SIGTERM delivery to quitting in M5-02 before container deployment.
            Application.quitting += ShutdownDedicatedServer;
            Application.wantsToQuit += DedicatedWantsToQuit;
            Console.CancelKeyPress += DedicatedCancelKeyPress;
            dedicatedShutdownRegistered = true;
        }
        private void DedicatedCancelKeyPress(object sender, ConsoleCancelEventArgs args)
        {
            args.Cancel = true;
            RequestDedicatedShutdown(); // Console callbacks must never call Unity or transport APIs.
        }
        private bool ProcessDedicatedShutdown()
        {
            if (!IsDedicatedServer) return false;
            if (Interlocked.Exchange(ref dedicatedShutdownRequested, 0) != 0 && !dedicatedDraining)
            {
                dedicatedDraining = true;
                dedicatedDrainDeadline = Time.realtimeSinceStartupAsDouble + 25;
                roomDirectory?.RemoveRoom(RoomInstanceId);
                NotifyDedicatedServerClosing();
                ServerDedicatedDraining?.Invoke();
            }
            if (!dedicatedDraining) return false;
            // Allow reliable close notices/voluntary ACKs to flush before disposing the UDP listener.
            if ((NetworkServer.connections.Count > 0 || DirectoryShutdownPending) && Time.realtimeSinceStartupAsDouble < dedicatedDrainDeadline) return true;
            ShutdownDedicatedServer();
            Application.Quit();
            return true;
        }
        private bool DedicatedWantsToQuit()
        {
            if (!IsDedicatedServer || !NetworkServer.active) return true;
            RequestDedicatedShutdown(); return false;
        }
        private void ShutdownDedicatedServer()
        {
            dedicatedDraining = true;
            if (IsDedicatedServer && NetworkServer.active) StopServer();
            UnregisterDedicatedShutdown();
        }
        private void NotifyDedicatedServerClosing()
        {
            if (!IsDedicatedServer || dedicatedClosingNotified) return;
            dedicatedClosingNotified = true;
            foreach (var peer in NetworkServer.connections.Values)
                if (peer.isAuthenticated) peer.Send(new HostedRoomClosedMessage());
        }
        private void UnregisterDedicatedShutdown()
        {
            if (!dedicatedShutdownRegistered) return;
            Application.quitting -= ShutdownDedicatedServer;
            Application.wantsToQuit -= DedicatedWantsToQuit;
            Console.CancelKeyPress -= DedicatedCancelKeyPress;
            dedicatedShutdownRegistered = false;
        }
    }
}
