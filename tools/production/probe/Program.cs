using System.Diagnostics;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using kcp2k;

// Wire format follows Mirror Batcher, NetworkMessages and LobbyAdmissionSerialization.
// Fail closed if a future protocol changes; never print packets or credentials.
static class Probe
{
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

    static async Task<JsonElement> Post(HttpClient http, string path, object payload)
    {
        using var response = await http.PostAsJsonAsync(path, payload);
        response.EnsureSuccessStatusCode();
        if (response.StatusCode == System.Net.HttpStatusCode.NoContent) return default;
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    static void Need(bool result)
    {
        if (!result) throw new InvalidOperationException("Probe contract failed");
    }

    static async Task Exchange(string host, ushort port, string roomId, string code, string userId, byte[] admission, Action tickServer = null)
    {
        bool admitted = false, left = false, failed = false;
        KcpClient client = null;
        void Send(byte[] data) => client.Send(new ArraySegment<byte>(data), KcpChannel.Reliable);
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
                        Send(Batch("VoluntaryLeaveMessage"));
                    }
                    else if (id == Id("VoluntaryLeaveAck") && admitted) left = true;
                    else if (id == Id("LobbyRejection")) failed = true;
                    stream.Position = end;
                }
            }
            catch { failed = true; }
        }, () => { if (!left) failed = true; }, (_, _) => failed = true,
            new KcpConfig(SendWindowSize: 4096, ReceiveWindowSize: 4096, Timeout: 10000));
        try
        {
            client.Connect(host, port);
            var clock = Stopwatch.StartNew();
            while (!left && !failed && clock.Elapsed < TimeSpan.FromSeconds(12))
            {
                tickServer?.Invoke(); client.TickIncoming(); client.TickOutgoing();
                await Task.Delay(10);
            }
            Need(admitted && left && !failed);
        }
        finally { client.Disconnect(); }
    }

    static async Task SelfTest()
    {
        byte[] admission = Admission(13, 2, "room-id", "request", "owner", "ticket", 7);
        Need(Convert.ToHexString(admission) == "000000000000000026ABC01A040800726F6F6D2D696408007265717565737406006F776E657207007469636B657407");
        foreach (int mode in new[] { 0, 1, 2 })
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
                    await Exchange("127.0.0.1", (ushort)((System.Net.IPEndPoint)server.LocalEndPoint).Port,
                        "room-id", "ABC234", "user-id", admission, server.Tick);
                    passed = true;
                }
                catch (InvalidOperationException) when (reject) {}
                Need(received && passed == !reject && leave == !reject);
            }
            finally { server.Stop(); }
        }
        Console.WriteLine("KCP loopback admission, rejection and leave vectors verified");
    }

    static async Task Run(string configPath, string manifestPath)
    {
        var config = JsonDocument.Parse(File.ReadAllText(configPath)).RootElement;
        var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath)).RootElement;
        var url = new Uri(config.GetProperty("url").GetString());
        Need(url.Scheme == "https" && string.IsNullOrEmpty(url.UserInfo));
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            { BaseAddress = url, Timeout = TimeSpan.FromSeconds(10) };
        var auth = await Post(http, "/v1/auth/login", new {
            username = config.GetProperty("username").GetString(),
            password = config.GetProperty("password").GetString(),
            clientFingerprint = "production-readiness-probe"
        });
        http.DefaultRequestHeaders.Authorization = new("Bearer", auth.GetProperty("accessToken").GetString());
        try
        {
            int directory = manifest.GetProperty("directory_protocol").GetInt32();
            var allocation = await Post(http, "/v1/rooms/allocate", new { protocolVersion = directory, visibility = "private", roomName = "Readiness Probe" });
            var room = allocation;
            string roomId = room.GetProperty("roomId").GetString();
            string code = room.GetProperty("roomCode").GetString();
            Need(room.GetProperty("protocolVersion").GetInt32() == directory &&
                 room.GetProperty("currentPlayers").GetInt32() == 0 &&
                 room.GetProperty("visibility").GetString() == "private");
            // Pin endpoint to the operator's expected dedicated server, even if Directory responds differently.
            Need(room.GetProperty("host").GetString() == config.GetProperty("gameHost").GetString() &&
                 room.GetProperty("port").GetInt32() == config.GetProperty("gamePort").GetInt32());
            int protocol = manifest.GetProperty("protocol").GetInt32();
            int owner = manifest.GetProperty("owner_claim").GetInt32();
            var admission = Admission(protocol, owner, roomId, Guid.NewGuid().ToString("N"),
                allocation.GetProperty("ownerKey").GetString(), allocation.GetProperty("admissionTicket").GetString(),
                allocation.GetProperty("allocationGeneration").GetUInt64());
            await Exchange(config.GetProperty("gameHost").GetString(), config.GetProperty("gamePort").GetUInt16(), roomId, code, auth.GetProperty("user").GetProperty("id").GetString(), admission);
            // The server acknowledges voluntary leave; verify old code is no longer joinable.
            var cleanup = Stopwatch.StartNew();
            bool released = false;
            while (cleanup.Elapsed < TimeSpan.FromSeconds(12))
            {
                using var response = await http.GetAsync("/v1/rooms/code/" + Uri.EscapeDataString(code));
                if (response.StatusCode == System.Net.HttpStatusCode.NotFound) { released = true; break; }
                await Task.Delay(1000);
            }
            Need(released);
        }
        finally { await Post(http, "/v1/auth/logout", new {}); }
    }

    static async Task<int> Main(string[] args)
    {
        Log.Info = Log.Warning = Log.Error = _ => {};
        try
        {
            if (args.Length == 1 && args[0] == "--self-test") { await SelfTest(); return 0; }
            if (args.Length == 1 && args[0] == "--wire-vector")
            {
                Console.WriteLine(Convert.ToHexString(Admission(13, 2, "room-id", "request", "owner", "ticket", 7)));
                return 0;
            }
            Need(args.Length == 2);
            await Run(args[0], args[1]);
            Console.WriteLine("Authenticated admission and voluntary leave verified");
            return 0;
        }
        catch { Console.Error.WriteLine("Authenticated readiness probe failed"); return 1; }
    }
}
