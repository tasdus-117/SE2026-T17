using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using kcp2k;

// Wire format follows Mirror Batcher, NetworkMessages and LobbyAdmissionSerialization.
// Fail closed if a future protocol changes; never print packets or credentials.
static class Probe
{
    const int ProbeSchema = 1;
    const int SupportedProtocol = 13;
    const int SupportedDirectoryProtocol = 5;
    const int SupportedOwnerClaim = 2;
    const string SupportedDirectoryApi = "v1";

    sealed class AllocationUnavailableException : Exception { }

    static string ContractJson() => JsonSerializer.Serialize(new
    {
        probe_schema = ProbeSchema,
        protocols = new[] { SupportedProtocol },
        directory_protocols = new[] { SupportedDirectoryProtocol },
        owner_claims = new[] { SupportedOwnerClaim },
        directory_api = SupportedDirectoryApi
    });

    static ushort Id(string name)
    {
        uint hash = 0x811c9dc5;
        foreach (char c in "SmallArena.Networking." + name)
            hash = unchecked((hash ^ (byte)c) * 0x1000193);
        return (ushort)((hash >> 16) ^ hash);
    }

    static void Var(BinaryWriter writer, ulong value)
    {
        if (value <= 240) writer.Write((byte)value);
        else if (value <= 2287) { writer.Write((byte)(241 + ((value - 240) >> 8))); writer.Write((byte)(value - 240)); }
        else if (value <= 67823) { writer.Write((byte)249); writer.Write((byte)((value - 2288) >> 8)); writer.Write((byte)(value - 2288)); }
        else
        {
            int count = 3;
            while (count < 8 && value >= (1UL << (count * 8))) count++;
            writer.Write((byte)(247 + count));
            for (int i = 0; i < count; i++) writer.Write((byte)(value >> (i * 8)));
        }
    }

    static ulong Var(BinaryReader reader)
    {
        int a = reader.ReadByte();
        if (a <= 240) return (ulong)a;
        if (a <= 248) return (ulong)(240 + 256 * (a - 241) + reader.ReadByte());
        if (a == 249) return (ulong)(2288 + 256 * reader.ReadByte() + reader.ReadByte());
        ulong n = 0;
        for (int i = 0; i < a - 247; i++) n |= (ulong)reader.ReadByte() << (i * 8);
        return n;
    }

    static void String(BinaryWriter writer, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        writer.Write(checked((ushort)(bytes.Length + 1)));
        writer.Write(bytes);
    }

    static string String(BinaryReader reader)
    {
        int n = reader.ReadUInt16();
        if (n == 0) return "";
        byte[] bytes = reader.ReadBytes(n - 1);
        if (bytes.Length != n - 1) throw new EndOfStreamException();
        return Encoding.UTF8.GetString(bytes);
    }

    static byte[] Batch(string name, Action<BinaryWriter> payload = null)
    {
        using var message = new MemoryStream();
        using var body = new BinaryWriter(message);
        body.Write(Id(name));
        payload?.Invoke(body);
        using var batch = new MemoryStream();
        using var writer = new BinaryWriter(batch);
        writer.Write(0d);
        Var(writer, (ulong)message.Length);
        writer.Write(message.ToArray());
        return batch.ToArray();
    }

    static byte[] Admission(int protocol, int owner, string room, string request, string ownerKey, string ticket, ulong generation)
        => Batch("DedicatedRoomAdmissionRequest", w =>
        {
            Var(w, checked((ulong)protocol * 2)); Var(w, checked((ulong)owner * 2));
            String(w, room); String(w, request); String(w, ownerKey); String(w, ticket);
            Var(w, generation);
        });

    static TimeSpan Remaining(TimeSpan budget, Stopwatch clock, TimeSpan cap)
    {
        TimeSpan left = budget - clock.Elapsed;
        if (left <= TimeSpan.Zero) throw new TimeoutException("Probe deadline exceeded");
        return left < cap ? left : cap;
    }

    static async Task<JsonElement> Post(HttpClient http, string path, object payload, TimeSpan budget, Stopwatch clock,
        TimeSpan cap, CancellationToken outer, bool allowUnavailable = false)
    {
        TimeSpan timeout = Remaining(budget, clock, cap);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(outer);
        linked.CancelAfter(timeout);
        using var response = await http.PostAsJsonAsync(path, payload, linked.Token);
        if (allowUnavailable && response.StatusCode == HttpStatusCode.ServiceUnavailable)
        {
            var error = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: linked.Token);
            if (error.TryGetProperty("code", out var code) && code.GetString() == "no_available_rooms")
                throw new AllocationUnavailableException();
        }
        response.EnsureSuccessStatusCode();
        if (response.StatusCode == HttpStatusCode.NoContent) return default;
        return await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: linked.Token);
    }

    static void Need(bool result)
    {
        if (!result) throw new InvalidOperationException("Probe contract failed");
    }

    static async Task Exchange(string host, ushort port, string roomId, string code, string userId, byte[] admission,
        TimeSpan budget, Stopwatch clock, CancellationToken ct, Action onAdmitted = null, Action onLeft = null, Action tickServer = null)
    {
        bool admitted = false, left = false, failed = false;
        KcpClient client = null;
        void Send(byte[] data) => client.Send(new ArraySegment<byte>(data), KcpChannel.Reliable);
        TimeSpan exchangeCap = Remaining(budget, clock, TimeSpan.FromSeconds(12));
        int kcpTimeoutMs = Math.Clamp((int)exchangeCap.TotalMilliseconds, 1000, 10000);
        client = new KcpClient(() => Send(admission), (data, channel) =>
        {
            try
            {
                using var stream = new MemoryStream(data.ToArray());
                using var reader = new BinaryReader(stream);
                reader.ReadDouble();
                while (stream.Position < stream.Length)
                {
                    ulong length = Var(reader);
                    Need(length >= 2 && length <= (ulong)(stream.Length - stream.Position));
                    long end = stream.Position + (long)length;
                    ushort id = reader.ReadUInt16();
                    if (id == Id("LobbySnapshot") && !admitted)
                    {
                        Need(String(reader) == code && String(reader) == roomId && !string.IsNullOrEmpty(String(reader)));
                        Need(!reader.ReadBoolean() && reader.ReadBoolean() && reader.ReadByte() == 1);
                        ulong localConnection = Var(reader);
                        reader.ReadBoolean(); // CanStart
                        ulong arrayLength = Var(reader); // Mirror arrays encode count + 1.
                        Need(arrayLength > 1 && arrayLength <= 5);
                        bool ownMember = false;
                        for (ulong i = 1; i < arrayLength; i++)
                        {
                            ulong connection = Var(reader);
                            Var(reader); // SlotIndex
                            reader.ReadBoolean(); reader.ReadBoolean();
                            String(reader); // PlayerSessionId
                            string memberUser = String(reader);
                            String(reader); String(reader);
                            bool disconnected = reader.ReadBoolean();
                            if (connection == localConnection && memberUser == userId && !disconnected)
                                ownMember = true;
                        }
                        Need(ownMember && stream.Position == end);
                        admitted = true;
                        onAdmitted?.Invoke();
                        Send(Batch("VoluntaryLeaveMessage"));
                    }
                    else if (id == Id("VoluntaryLeaveAck") && admitted)
                    {
                        left = true;
                        Send(Batch("VoluntaryLeaveConfirm"));
                        onLeft?.Invoke();
                    }
                    else if (id == Id("LobbyRejection")) failed = true;
                    stream.Position = end;
                }
            }
            catch { failed = true; }
        }, () => { if (!left) failed = true; }, (_, _) => failed = true,
            new KcpConfig(SendWindowSize: 4096, ReceiveWindowSize: 4096, Timeout: kcpTimeoutMs));
        try
        {
            client.Connect(host, port);
            var step = Stopwatch.StartNew();
            while (!left && !failed && !ct.IsCancellationRequested && step.Elapsed < exchangeCap && clock.Elapsed < budget)
            {
                tickServer?.Invoke(); client.TickIncoming(); client.TickOutgoing();
                await Task.Delay(10);
            }
            if (admitted && !left && client.connected)
            {
                // Best-effort voluntary leave before disconnecting an admitted session.
                Send(Batch("VoluntaryLeaveMessage"));
                var leaveRetry = Stopwatch.StartNew();
                while (!left && client.connected && leaveRetry.Elapsed < TimeSpan.FromMilliseconds(500))
                {
                    tickServer?.Invoke(); client.TickIncoming(); client.TickOutgoing();
                    await Task.Delay(10);
                }
            }
            if (!admitted || !left || failed)
            {
                Console.Error.WriteLine(!admitted ? "Probe did not verify the authenticated lobby snapshot"
                    : !left ? "Probe did not receive the voluntary leave acknowledgement"
                    : "Probe detected an invalid network exchange after acknowledgement");
                throw new InvalidOperationException("Probe exchange contract failed");
            }
            // Flush VoluntaryLeaveConfirm reliably before closing KCP.
            var confirmFlush = Stopwatch.StartNew();
            while (client.connected && confirmFlush.Elapsed < TimeSpan.FromMilliseconds(60))
            {
                tickServer?.Invoke(); client.TickIncoming(); client.TickOutgoing();
                await Task.Delay(10);
            }
        }
        finally { client.Disconnect(); }
    }

    static async Task Run(string configPath, string manifestPath, TimeSpan totalBudget, bool allowLoopbackHttp)
    {
        var totalClock = Stopwatch.StartNew();
        TimeSpan cleanupReserve = TimeSpan.FromSeconds(Math.Clamp(totalBudget.TotalSeconds * 0.2, 1.5, 5.0));
        TimeSpan workBudget = totalBudget - cleanupReserve;
        Need(workBudget >= TimeSpan.FromSeconds(1));

        var config = JsonDocument.Parse(File.ReadAllText(configPath)).RootElement;
        var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath)).RootElement;
        var url = new Uri(config.GetProperty("url").GetString());
        Need(string.IsNullOrEmpty(url.UserInfo) && (url.Scheme == "https" || (allowLoopbackHttp && url.IsLoopback && url.Scheme == "http")));

        int protocol = manifest.GetProperty("protocol").GetInt32();
        int directory = manifest.GetProperty("directory_protocol").GetInt32();
        int owner = manifest.GetProperty("owner_claim").GetInt32();
        string directoryApi = manifest.GetProperty("directory_api").GetString();
        Need(protocol == SupportedProtocol && directory == SupportedDirectoryProtocol
            && owner == SupportedOwnerClaim && directoryApi == SupportedDirectoryApi);

        using var workCts = new CancellationTokenSource(workBudget);
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            { BaseAddress = url, Timeout = Timeout.InfiniteTimeSpan };
        var auth = await Post(http, "/v1/auth/login", new
        {
            username = config.GetProperty("username").GetString(),
            password = config.GetProperty("password").GetString(),
            clientFingerprint = "production-readiness-probe"
        }, workBudget, totalClock, TimeSpan.FromSeconds(10), workCts.Token);
        http.DefaultRequestHeaders.Authorization = new("Bearer", auth.GetProperty("accessToken").GetString());

        bool allocated = false, admitted = false, released = false, completed = false;
        string code = null;
        int leaseSeconds = 30;
        try
        {
            var allocation = await Post(http, "/v1/rooms/allocate", new
            {
                protocolVersion = directory,
                visibility = "private",
                roomName = "Readiness Probe"
            }, workBudget, totalClock, TimeSpan.FromSeconds(10), workCts.Token, allowUnavailable: true);
            allocated = true;
            var room = allocation;
            string roomId = room.GetProperty("roomId").GetString();
            code = room.GetProperty("roomCode").GetString();
            if (room.TryGetProperty("leaseExpiresInSeconds", out var leaseProp) && leaseProp.TryGetInt32(out int parsedLease) && parsedLease > 0)
                leaseSeconds = parsedLease;
            Need(room.GetProperty("protocolVersion").GetInt32() == directory &&
                 room.GetProperty("currentPlayers").GetInt32() == 0 &&
                 room.GetProperty("visibility").GetString() == "private");
            // Pin endpoint to the operator's expected dedicated server, even if Directory responds differently.
            Need(room.GetProperty("host").GetString() == config.GetProperty("gameHost").GetString() &&
                 room.GetProperty("port").GetInt32() == config.GetProperty("gamePort").GetInt32());
            var admission = Admission(protocol, owner, roomId, Guid.NewGuid().ToString("N"),
                allocation.GetProperty("ownerKey").GetString(), allocation.GetProperty("admissionTicket").GetString(),
                allocation.GetProperty("allocationGeneration").GetUInt64());
            await Exchange(config.GetProperty("gameHost").GetString(), config.GetProperty("gamePort").GetUInt16(),
                roomId, code, auth.GetProperty("user").GetProperty("id").GetString(), admission,
                workBudget, totalClock, workCts.Token, () => admitted = true);
            // The server acknowledges voluntary leave; verify old code is no longer joinable.
            var cleanup = Stopwatch.StartNew();
            while (cleanup.Elapsed < TimeSpan.FromSeconds(12) && totalClock.Elapsed < workBudget && !workCts.IsCancellationRequested)
            {
                TimeSpan stepCap = Remaining(workBudget, totalClock, TimeSpan.FromSeconds(5));
                using var reqCts = CancellationTokenSource.CreateLinkedTokenSource(workCts.Token);
                reqCts.CancelAfter(stepCap);
                using var response = await http.GetAsync("/v1/rooms/code/" + Uri.EscapeDataString(code), reqCts.Token);
                if (response.StatusCode == HttpStatusCode.NotFound) { released = true; break; }
                TimeSpan wait = workBudget - totalClock.Elapsed;
                if (wait <= TimeSpan.Zero) break;
                await Task.Delay(wait < TimeSpan.FromSeconds(1) ? wait : TimeSpan.FromSeconds(1), workCts.Token);
            }
            Need(released);
            completed = true;
        }
        finally
        {
            TimeSpan remainingTotal = totalBudget - totalClock.Elapsed;
            TimeSpan cleanupBudget = remainingTotal > TimeSpan.FromSeconds(1)
                ? (remainingTotal < cleanupReserve ? remainingTotal : cleanupReserve)
                : TimeSpan.FromSeconds(1);
            var cleanupClock = Stopwatch.StartNew();
            using var cleanupCts = new CancellationTokenSource(cleanupBudget);
            if (admitted && !released && !string.IsNullOrEmpty(code))
            {
                try
                {
                    using var reqCts = CancellationTokenSource.CreateLinkedTokenSource(cleanupCts.Token);
                    reqCts.CancelAfter(Remaining(cleanupBudget, cleanupClock, TimeSpan.FromSeconds(2)));
                    using var response = await http.GetAsync("/v1/rooms/code/" + Uri.EscapeDataString(code), reqCts.Token);
                    if (response.StatusCode == HttpStatusCode.NotFound) released = true;
                }
                catch { }
            }
            if (allocated && !admitted)
            {
                // Directory has no client cancel API; unclaimed private leases expire server-side at lease.expires (30s).
                Console.Error.WriteLine($"Probe allocation failed before admission; server lease TTL <= {leaseSeconds}s");
            }
            try
            {
                var logout = await Post(http, "/v1/auth/logout", new { }, cleanupBudget, cleanupClock, TimeSpan.FromSeconds(3), cleanupCts.Token);
                Need(logout.ValueKind == JsonValueKind.Undefined);
            }
            catch when (!completed) { }
        }
    }

    static async Task SelfTest()
    {
        // 1) Contract metadata and wire-vector compatibility.
        var contract = JsonDocument.Parse(ContractJson()).RootElement;
        Need(contract.GetProperty("probe_schema").GetInt32() == ProbeSchema);
        Need(contract.GetProperty("protocols")[0].GetInt32() == SupportedProtocol);
        Need(contract.GetProperty("directory_protocols")[0].GetInt32() == SupportedDirectoryProtocol);
        Need(contract.GetProperty("owner_claims")[0].GetInt32() == SupportedOwnerClaim);
        Need(contract.GetProperty("directory_api").GetString() == SupportedDirectoryApi);

        byte[] admission = Admission(13, 2, "room-id", "request", "owner", "ticket", 7);
        Need(Convert.ToHexString(admission) == "000000000000000026ABC01A040800726F6F6D2D696408007265717565737406006F776E657207007469636B657407");

        // 2) KCP loopback vectors: valid admission, rejection, forged user, and wire-evolution extra trailing byte.
        foreach (int mode in new[] { 0, 1, 2, 3 })
        {
            bool reject = mode != 0;
            KcpServer server = null;
            bool received = false, leave = false;
            server = new KcpServer((_, _) => {}, (id, data, _) =>
            {
                if (data.SequenceEqual(admission))
                {
                    received = true;
                    byte[] reply = mode == 1 ? Batch("LobbyRejection") : Batch("LobbySnapshot", w =>
                    {
                        String(w, "ABC234"); String(w, "room-id"); String(w, "session");
                        w.Write(false); w.Write(true); w.Write((byte)1);
                        Var(w, 2); w.Write(false); Var(w, 2);
                        Var(w, 2); Var(w, 0); w.Write(false); w.Write(true);
                        String(w, "player-session"); String(w, mode == 2 ? "forged" : "user-id"); String(w, "probe"); String(w, "Probe"); w.Write(false);
                        if (mode == 3) w.Write((byte)0x99); // Simulated wire-format evolution.
                    });
                    if (mode == 0) Need(Convert.ToHexString(reply) == "00000000000000004E729507004142433233340800726F6F6D2D6964080073657373696F6E000101020002020000010F00706C617965722D73657373696F6E0800757365722D6964060070726F6265060050726F626500");
                    server.Send(id, new ArraySegment<byte>(reply), KcpChannel.Reliable);
                }
                else if (data.SequenceEqual(Batch("VoluntaryLeaveMessage")))
                {
                    leave = true;
                    server.Send(id, new ArraySegment<byte>(Batch("VoluntaryLeaveAck")), KcpChannel.Reliable);
                }
            }, _ => {}, (_, _, _) => {}, new KcpConfig());
            server.Start(0);
            try
            {
                bool passed = false;
                try
                {
                    await Exchange("127.0.0.1", (ushort)((IPEndPoint)server.LocalEndPoint).Port,
                        "room-id", "ABC234", "user-id", admission, TimeSpan.FromSeconds(10), Stopwatch.StartNew(), CancellationToken.None, tickServer: server.Tick);
                    passed = true;
                }
                catch (InvalidOperationException) when (reject) {}
                Need(received && passed == !reject && leave == !reject);
            }
            finally { server.Stop(); }
        }

        // 3) Real KCP UDP impairment test: 120ms latency + dropping first 2 VoluntaryLeaveAck datagrams.
        await SelfTestImpairedKcpVoluntaryLeave(admission);

        // 4) End-to-end Run failure cleanup, bounded deadlines, and protocol mismatch tests on loopback.
        await SelfTestRunPaths();
        Console.WriteLine("KCP loopback, wire evolution, impaired leave confirmation, failure cleanup and deadline budgets verified");
    }

    static async Task SelfTestImpairedKcpVoluntaryLeave(byte[] admission)
    {
        bool confirmed = false, leaveSeen = false;
        int droppedServerDatagrams = 0;
        KcpServer server = null;
        server = new KcpServer((_, _) => {}, (id, data, _) =>
        {
            if (data.SequenceEqual(admission))
            {
                byte[] reply = Batch("LobbySnapshot", w =>
                {
                    String(w, "ABC234"); String(w, "room-id"); String(w, "session");
                    w.Write(false); w.Write(true); w.Write((byte)1);
                    Var(w, 2); w.Write(false); Var(w, 2);
                    Var(w, 2); Var(w, 0); w.Write(false); w.Write(true);
                    String(w, "player-session"); String(w, "user-id"); String(w, "probe"); String(w, "Probe"); w.Write(false);
                });
                server.Send(id, new ArraySegment<byte>(reply), KcpChannel.Reliable);
            }
            else if (data.SequenceEqual(Batch("VoluntaryLeaveMessage")))
            {
                leaveSeen = true;
                server.Send(id, new ArraySegment<byte>(Batch("VoluntaryLeaveAck")), KcpChannel.Reliable);
            }
            else if (data.SequenceEqual(Batch("VoluntaryLeaveConfirm")))
            {
                confirmed = true;
                server.Disconnect(id);
            }
        }, _ => {}, (_, _, _) => {}, new KcpConfig(SendWindowSize: 4096, ReceiveWindowSize: 4096, Timeout: 10000));
        server.Start(0);
        var serverEp = new IPEndPoint(IPAddress.Loopback, ((IPEndPoint)server.LocalEndPoint).Port);
        using var clientFacing = new System.Net.Sockets.UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var serverFacing = new System.Net.Sockets.UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        ushort proxyPort = (ushort)((IPEndPoint)clientFacing.Client.LocalEndPoint).Port;
        IPEndPoint clientEp = null;
        using var cts = new CancellationTokenSource();
        var c2s = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                try
                {
                    var rx = await clientFacing.ReceiveAsync(cts.Token);
                    clientEp = rx.RemoteEndPoint;
                    byte[] buf = rx.Buffer;
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(60, cts.Token);
                        await serverFacing.SendAsync(buf, buf.Length, serverEp);
                    });
                }
                catch { break; }
            }
        });
        var s2c = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                try
                {
                    var rx = await serverFacing.ReceiveAsync(cts.Token);
                    if (clientEp == null) continue;
                    // Drop the first 2 server datagrams after VoluntaryLeaveMessage so KCP must retransmit beyond 250ms.
                    if (Volatile.Read(ref leaveSeen) && Interlocked.Increment(ref droppedServerDatagrams) <= 2) continue;
                    byte[] buf = rx.Buffer;
                    var dest = clientEp;
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(60, cts.Token);
                        await clientFacing.SendAsync(buf, buf.Length, dest);
                    });
                }
                catch { break; }
            }
        });
        var pump = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested) { server.Tick(); await Task.Delay(10); }
        });
        try
        {
            var sw = Stopwatch.StartNew();
            await Exchange("127.0.0.1", proxyPort, "room-id", "ABC234", "user-id", admission,
                TimeSpan.FromSeconds(10), Stopwatch.StartNew(), CancellationToken.None);
            sw.Stop();
            Need(leaveSeen && droppedServerDatagrams >= 2 && sw.Elapsed > TimeSpan.FromMilliseconds(250));
            var waitConfirm = Stopwatch.StartNew();
            while (!confirmed && waitConfirm.Elapsed < TimeSpan.FromSeconds(2)) await Task.Delay(10);
            Need(confirmed);
        }
        finally
        {
            cts.Cancel();
            clientFacing.Close();
            serverFacing.Close();
            server.Stop();
            await Task.WhenAll(c2s, s2c, pump);
        }
    }

    static async Task SelfTestRunPaths()
    {
        foreach (string scenario in new[] { "ok", "protocol-mismatch", "endpoint-mismatch", "kcp-reject", "no-ack-timeout", "slow-http",
                                            "no_available_rooms", "allocation_not_ready", "logout-failed" })
        {
            using var listener = new HttpListener();
            int httpPort = FreeTcpPort();
            listener.Prefixes.Add($"http://127.0.0.1:{httpPort}/");
            listener.Start();

            int kcpConnects = 0, leaveCount = 0, logoutCount = 0;
            KcpServer kcp = null;
            kcp = new KcpServer((_, _) => kcpConnects++, (id, data, _) =>
            {
                if (data.SequenceEqual(Batch("VoluntaryLeaveConfirm")))
                {
                    kcp.Disconnect(id);
                    return;
                }
                if (data.SequenceEqual(Batch("VoluntaryLeaveMessage")))
                {
                    leaveCount++;
                    if (scenario != "no-ack-timeout")
                        kcp.Send(id, new ArraySegment<byte>(Batch("VoluntaryLeaveAck")), KcpChannel.Reliable);
                    return;
                }
                byte[] reply = scenario == "kcp-reject" ? Batch("LobbyRejection") : Batch("LobbySnapshot", w =>
                {
                    String(w, "ABC234"); String(w, "room-id"); String(w, "session");
                    w.Write(false); w.Write(true); w.Write((byte)1);
                    Var(w, 2); w.Write(false); Var(w, 2);
                    Var(w, 2); Var(w, 0); w.Write(false); w.Write(true);
                    String(w, "player-session"); String(w, "user-1"); String(w, "probe"); String(w, "Probe"); w.Write(false);
                });
                kcp.Send(id, new ArraySegment<byte>(reply), KcpChannel.Reliable);
            }, _ => {}, (_, _, _) => {}, new KcpConfig());
            kcp.Start(0);
            ushort gamePort = (ushort)((IPEndPoint)kcp.LocalEndPoint).Port;

            using var pumpCts = new CancellationTokenSource();
            var kcpTask = Task.Run(async () =>
            {
                while (!pumpCts.IsCancellationRequested) { kcp.Tick(); await Task.Delay(5); }
            });
            var httpTask = Task.Run(async () =>
            {
                while (!pumpCts.IsCancellationRequested)
                {
                    HttpListenerContext ctx;
                    try { ctx = await listener.GetContextAsync(); }
                    catch { break; }
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            string path = ctx.Request.Url.AbsolutePath;
                            if (path == "/v1/auth/login")
                            {
                                byte[] body = Encoding.UTF8.GetBytes("{\"accessToken\":\"tok\",\"user\":{\"id\":\"user-1\"}}");
                                ctx.Response.StatusCode = 200; ctx.Response.ContentType = "application/json";
                                await ctx.Response.OutputStream.WriteAsync(body);
                            }
                            else if (path == "/v1/rooms/allocate")
                            {
                                if (scenario is "no_available_rooms" or "allocation_not_ready")
                                {
                                    ctx.Response.StatusCode = 503;
                                    ctx.Response.ContentType = "application/json";
                                    await ctx.Response.OutputStream.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(new { code = scenario }));
                                    ctx.Response.Close();
                                    return;
                                }
                                if (scenario == "slow-http") await Task.Delay(TimeSpan.FromSeconds(15), pumpCts.Token);
                                int advertisedPort = scenario == "endpoint-mismatch" ? gamePort + 1 : gamePort;
                                string json = $"{{\"roomId\":\"room-id\",\"roomCode\":\"ABC234\",\"host\":\"127.0.0.1\",\"port\":{advertisedPort},\"protocolVersion\":5,\"currentPlayers\":0,\"visibility\":\"private\",\"ownerKey\":\"owner\",\"admissionTicket\":\"ticket\",\"allocationGeneration\":7,\"leaseExpiresInSeconds\":30}}";
                                byte[] body = Encoding.UTF8.GetBytes(json);
                                ctx.Response.StatusCode = 200; ctx.Response.ContentType = "application/json";
                                await ctx.Response.OutputStream.WriteAsync(body);
                            }
                            else if (path.StartsWith("/v1/rooms/code/"))
                            {
                                ctx.Response.StatusCode = 404;
                            }
                            else if (path == "/v1/auth/logout")
                            {
                                Interlocked.Increment(ref logoutCount);
                                ctx.Response.StatusCode = scenario == "logout-failed" ? 500 : 204;
                            }
                            else ctx.Response.StatusCode = 404;
                            ctx.Response.Close();
                        }
                        catch { try { ctx.Response.Abort(); } catch { } }
                    });
                }
            });

            string tempDir = Path.Combine(Path.GetTempPath(), "probe-selftest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string cfgPath = Path.Combine(tempDir, "probe.json");
                string manifestPath = Path.Combine(tempDir, "manifest.json");
                File.WriteAllText(cfgPath, JsonSerializer.Serialize(new
                {
                    url = $"http://127.0.0.1:{httpPort}",
                    username = "probe",
                    password = "synthetic-password-15",
                    gameHost = "127.0.0.1",
                    gamePort
                }));
                File.WriteAllText(manifestPath, JsonSerializer.Serialize(new
                {
                    protocol = scenario == "protocol-mismatch" ? SupportedProtocol + 1 : SupportedProtocol,
                    directory_protocol = SupportedDirectoryProtocol,
                    owner_claim = SupportedOwnerClaim,
                    directory_api = SupportedDirectoryApi
                }));

                var sw = Stopwatch.StartNew();
                bool ok = false;
                bool noRoom = false;
                try
                {
                    await Run(cfgPath, manifestPath, TimeSpan.FromSeconds(4), allowLoopbackHttp: true);
                    ok = true;
                }
                catch (AllocationUnavailableException) { noRoom = true; }
                catch (Exception) when (scenario != "ok") { }
                sw.Stop();

                Need(ok == (scenario == "ok"));
                Need(noRoom == (scenario == "no_available_rooms"));
                if (scenario == "logout-failed") Need(leaveCount == 1 && logoutCount == 1);
                Need(sw.Elapsed < TimeSpan.FromSeconds(7)); // Bounded end-to-end including cleanup.
                if (scenario == "protocol-mismatch") Need(logoutCount == 0 && kcpConnects == 0);
                else Need(logoutCount == 1);
                if (scenario == "endpoint-mismatch") Need(kcpConnects == 0);
                if (scenario == "no-ack-timeout") Need(leaveCount >= 2); // Initial leave + bounded best-effort retry.
            }
            finally
            {
                pumpCts.Cancel();
                listener.Stop();
                kcp.Stop();
                await Task.WhenAll(kcpTask, httpTask);
                Directory.Delete(tempDir, true);
            }
        }
    }

    static int FreeTcpPort()
    {
        using var tcp = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        return ((IPEndPoint)tcp.LocalEndpoint).Port;
    }

    static async Task<int> Main(string[] args)
    {
        Log.Info = Log.Warning = Log.Error = _ => {};
        try
        {
            if (args.Length == 1 && args[0] == "--self-test") { await SelfTest(); return 0; }
            if (args.Length == 1 && args[0] == "--contract") { Console.WriteLine(ContractJson()); return 0; }
            if (args.Length == 1 && args[0] == "--wire-vector")
            {
                Console.WriteLine(Convert.ToHexString(Admission(13, 2, "room-id", "request", "owner", "ticket", 7)));
                return 0;
            }
            TimeSpan timeout = TimeSpan.FromSeconds(55);
            bool allowLoopbackHttp = false;
            var positional = new List<string>();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--allow-loopback-http") allowLoopbackHttp = true;
                else if (args[i] == "--timeout" && i + 1 < args.Length)
                {
                    Need(int.TryParse(args[++i], out int seconds) && seconds >= 5 && seconds <= 60);
                    timeout = TimeSpan.FromSeconds(seconds);
                }
                else positional.Add(args[i]);
            }
            Need(positional.Count == 2);
            await Run(positional[0], positional[1], timeout, allowLoopbackHttp);
            Console.WriteLine("Authenticated admission and voluntary leave verified");
            return 0;
        }
        catch (AllocationUnavailableException)
        {
            Console.Error.WriteLine("Authenticated readiness probe: no available rooms");
            return 2;
        }
        catch
        {
            Console.Error.WriteLine("Authenticated readiness probe failed");
            return 1;
        }
    }
}
