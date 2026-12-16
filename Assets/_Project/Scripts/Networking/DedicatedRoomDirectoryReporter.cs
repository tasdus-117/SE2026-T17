using System;
using System.Collections.Generic;
using SmallArena.Domain;
using UnityEngine;

namespace SmallArena.Networking
{
    public sealed class DedicatedRoomDirectoryReporter : IDisposable
    {
        private readonly DirectoryHttpClient http;
        private readonly Func<bool> available, ownerPending;
        private readonly Func<byte[], double, bool> armOwner;
        private readonly Func<double> now;
        private readonly string publicHost;
        private readonly Action<string, ulong> allocationChanged;
        private readonly Action<string, bool, string> allocationMetadataChanged;
        private DirectoryRegistrationDto desired;
        private string lastJson, armedVerifier;
        private bool registered, busy, stopped;
        private readonly List<DirectoryAdmissionReleaseDto> releases = new List<DirectoryAdmissionReleaseDto>();
        public void ReleaseAdmission(DirectoryAdmissionReleaseDto receipt) { releases.Add(receipt); next = 0; }
        private double next;
        public int PendingReleaseCount => releases.Count;
        public bool ShutdownPending => stopped && http.Busy;
        public DedicatedRoomDirectoryReporter(DirectoryConnectionOptions options, Func<bool> available, Func<bool> ownerPending,
            Func<byte[], double, bool> armOwner, Func<double> clock = null, DirectoryExchange exchange = null, Action<string, ulong> allocationChanged = null,
            Action<string, bool, string> allocationMetadataChanged = null)
        {
            http = new DirectoryHttpClient(options.Url, options.Token, exchange); publicHost = options.PublicHost;
            this.allocationChanged = allocationChanged; this.allocationMetadataChanged = allocationMetadataChanged;
            this.available = available; this.ownerPending = ownerPending; this.armOwner = armOwner;
            now = clock ?? (() => Time.realtimeSinceStartupAsDouble);
        }
        public void Publish(RoomListingInfo room, RoomResolvedEndpoint endpoint)
        {
            if (stopped) { stopped = false; registered = false; busy = false; desired = null; armedVerifier = null; lastJson = null; next = 0; }
            if (desired != null && desired.roomId != endpoint.RoomInstanceId)
            {
                http.Dispose(); http.Send("DELETE", "/v1/rooms/" + desired.roomId, null, (_, __) => { });
                registered = false; busy = false; armedVerifier = null; releases.Clear();
            }
            desired = new DirectoryRegistrationDto { roomId = endpoint.RoomInstanceId, roomCode = room.RoomCode, roomName = room.RoomName,
                host = publicHost, port = endpoint.Port, currentPlayers = room.CurrentPlayers,
                state = room.Phase == RoomDirectoryPhase.InMatch ? "InProgress" : "WaitingForPlayers",
                visibility = room.IsPublic ? "public" : "private", ownerPending = ownerPending() };
            if (desired.currentPlayers == 0 && !desired.ownerPending && !available()) desired.state = "Starting";
            var json = JsonUtility.ToJson(desired);
            if (json != lastJson) { lastJson = json; next = 0; }
        }
        public void Tick()
        {
            http.Tick();
            if (stopped || desired == null || busy || now() < next) return;
            busy = true; var id = desired.roomId;
            var path = registered ? "/v1/rooms/" + id + "/heartbeat" : "/v1/rooms/register";
            var sentReleases = releases.GetRange(0, Math.Min(16, releases.Count)).ToArray();
            var json = registered ? JsonUtility.ToJson(new HeartbeatBody { currentPlayers = desired.currentPlayers, state = desired.state, ownerPending = ownerPending(), releasedAdmissions = sentReleases }) : JsonUtility.ToJson(desired);
            var sentVersion = lastJson;
            http.Send("POST", path, json, (status, text) =>
            {
                busy = false; next = sentVersion == lastJson ? now() + 5 : 0;
                if (status == 404) { registered = false; next = 0; return; }
                if (status != 200) return;
                if (!registered) { registered = true; next = 0; return; }
                foreach (var receipt in sentReleases) releases.Remove(receipt);
                if (releases.Count > 0) next = 0;
                try
                {
                    var assignment = JsonUtility.FromJson<DirectoryHeartbeatDto>(text);
                    if (desired?.roomId != id) return;
                    allocationChanged?.Invoke(id, assignment?.allocationGeneration ?? 0);
                    if (assignment?.allocated != true) return;
                    var isPublic = !string.Equals(assignment.visibility, "private", StringComparison.OrdinalIgnoreCase);
                    allocationMetadataChanged?.Invoke(id, isPublic, assignment.roomName);
                    var seconds = Math.Min(60, (assignment.leaseExpiresAtUtc - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) / 1000.0 - 2);
                    if (seconds <= 0 || assignment.ownerKeyVerifier == null || assignment.ownerKeyVerifier.Length != 64) return;
                    if (armedVerifier != assignment.ownerKeyVerifier)
                    {
                        var bytes = new byte[32];
                        for (var i = 0; i < bytes.Length; i++) bytes[i] = Convert.ToByte(assignment.ownerKeyVerifier.Substring(i * 2, 2), 16);
                        if (!armOwner(bytes, seconds)) return;
                        armedVerifier = assignment.ownerKeyVerifier;
                    }
                    busy = true;
                    http.Send("POST", "/v1/rooms/" + id + "/allocation-ack", JsonUtility.ToJson(new DirectoryAckDto { ownerKeyVerifier = armedVerifier }),
                        (_, __) => { busy = false; });
                }
                catch (Exception error) when (error is ArgumentException || error is FormatException || error is OverflowException) { }
            });
        }
        [Serializable] private sealed class HeartbeatBody { public int currentPlayers; public string state; public bool ownerPending; public DirectoryAdmissionReleaseDto[] releasedAdmissions; }
        public void Remove(string id)
        {
            if (stopped || desired?.roomId != id) return;
            stopped = true; http.Dispose(); busy = false;
            http.Send("DELETE", "/v1/rooms/" + id, null, (_, __) => { });
        }
        public void Dispose() { http.Dispose(); }
    }
}
