using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace SmallArena.Tools.Latency
{
    public sealed class UdpImpairmentStats
    {
        public long ClientToServerReceived { get; set; }
        public long ClientToServerForwarded { get; set; }
        public long ClientToServerDropped { get; set; }
        public long ServerToClientReceived { get; set; }
        public long ServerToClientForwarded { get; set; }
        public long ServerToClientDropped { get; set; }
        public long ObservedDelaySamples { get; set; }
        public double ObservedDelayAvgMs { get; set; }
        public double ObservedDelayMinMs { get; set; }
        public double ObservedDelayMaxMs { get; set; }
        public int ActiveClientSessions { get; set; }
    }

    /// <summary>
    /// Bidirectional localhost UDP datagram impairment proxy.
    /// Applies one-way delay, jitter, packet drop, and out-of-order delay to ALL UDP datagrams
    /// (both KCP reliable and KCP unreliable channels). When forwarding both directions, symmetric RTT is 2x OneWayDelayMs.
    /// </summary>
    public sealed class UdpImpairmentProxy : IDisposable
    {
        private sealed class PendingPacket
        {
            public UdpClient Sender;
            public IPEndPoint Destination;
            public byte[] Payload;
            public long EnqueuedTicks;
            public long DeliverTicks;
            public long Sequence;
            public bool ClientToServer;
        }

        private sealed class ClientSession
        {
            public IPEndPoint ClientEndpoint;
            public UdpClient UpstreamSocket;
            public Thread ReceiveThread;
        }

        private const int SioUdpConnReset = -1744830452;

        private readonly IPEndPoint targetEndpoint;
        private readonly double oneWayDelayMs;
        private readonly double jitterMs;
        private readonly double dropPercent;
        private readonly double reorderPercent;
        private readonly Random random;
        private readonly object sync = new object();
        private readonly Dictionary<IPEndPoint, ClientSession> sessions = new Dictionary<IPEndPoint, ClientSession>();
        private readonly List<PendingPacket> queue = new List<PendingPacket>();
        private readonly AutoResetEvent queueSignal = new AutoResetEvent(false);
        private readonly UdpClient listener;
        private readonly Thread listenThread;
        private readonly Thread dispatchThread;

        private volatile bool disposed;
        private volatile bool partitioned;

        private long nextSequence;
        private long c2sReceived;
        private long c2sForwarded;
        private long c2sDropped;
        private long s2cReceived;
        private long s2cForwarded;
        private long s2cDropped;
        private long delaySamples;
        private double delaySumMs;
        private double delayMinMs = double.PositiveInfinity;
        private double delayMaxMs;

        public int ListenPort { get; private set; }
        public string TargetHost { get; private set; }
        public int TargetPort { get; private set; }
        public double OneWayDelayMs { get { return oneWayDelayMs; } }
        public double SymmetricRttMs { get { return oneWayDelayMs * 2.0; } }
        public double JitterMs { get { return jitterMs; } }
        public double DropPercent { get { return dropPercent; } }
        public double ReorderPercent { get { return reorderPercent; } }
        public bool IsPartitioned { get { return partitioned; } }

        public UdpImpairmentProxy(
            int listenPort,
            string targetHost,
            int targetPort,
            double oneWayDelayMs,
            double jitterMs,
            double dropPercent,
            double reorderPercent,
            int seed)
        {
            if (listenPort < 0 || listenPort > 65535) throw new ArgumentOutOfRangeException("listenPort");
            if (string.IsNullOrEmpty(targetHost)) throw new ArgumentException("Target host is required.", "targetHost");
            if (targetPort < 1 || targetPort > 65535) throw new ArgumentOutOfRangeException("targetPort");
            ValidateFiniteRange(oneWayDelayMs, 0.0, 2000.0, "oneWayDelayMs");
            ValidateFiniteRange(jitterMs, 0.0, 500.0, "jitterMs");
            ValidateFiniteRange(dropPercent, 0.0, 50.0, "dropPercent");
            ValidateFiniteRange(reorderPercent, 0.0, 50.0, "reorderPercent");

            IPAddress targetIp;
            if (!IPAddress.TryParse(targetHost, out targetIp))
            {
                IPAddress[] resolved = Dns.GetHostAddresses(targetHost);
                for (int i = 0; i < resolved.Length; i++)
                {
                    if (resolved[i].AddressFamily == AddressFamily.InterNetwork)
                    {
                        targetIp = resolved[i];
                        break;
                    }
                }
                if (targetIp == null) throw new ArgumentException("Unable to resolve IPv4 target host: " + targetHost, "targetHost");
            }

            TargetHost = targetIp.ToString();
            TargetPort = targetPort;
            targetEndpoint = new IPEndPoint(targetIp, targetPort);
            this.oneWayDelayMs = oneWayDelayMs;
            this.jitterMs = jitterMs;
            this.dropPercent = dropPercent;
            this.reorderPercent = reorderPercent;
            random = seed == 0 ? new Random() : new Random(seed);

            listener = new UdpClient(new IPEndPoint(IPAddress.Loopback, listenPort));
            DisableUdpConnReset(listener);
            ListenPort = ((IPEndPoint)listener.Client.LocalEndPoint).Port;

            listenThread = new Thread(ListenLoop) { IsBackground = true, Name = "UdpImpairmentProxy-Listen" };
            dispatchThread = new Thread(DispatchLoop) { IsBackground = true, Name = "UdpImpairmentProxy-Dispatch" };
            listenThread.Start();
            dispatchThread.Start();
        }

        private static void ValidateFiniteRange(double value, double min, double max, string name)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < min || value > max)
                throw new ArgumentOutOfRangeException(name, value, name + " must be finite and within [" + min + ", " + max + "].");
        }

        private static void DisableUdpConnReset(UdpClient client)
        {
            try
            {
                client.Client.IOControl((IOControlCode)SioUdpConnReset, new byte[] { 0, 0, 0, 0 }, null);
            }
            catch
            {
                // Non-Windows platforms do not use SIO_UDP_CONNRESET.
            }
        }

        public void SetPartitioned(bool active)
        {
            partitioned = active;
        }

        public UdpImpairmentStats GetStats()
        {
            lock (sync)
            {
                return new UdpImpairmentStats
                {
                    ClientToServerReceived = c2sReceived,
                    ClientToServerForwarded = c2sForwarded,
                    ClientToServerDropped = c2sDropped,
                    ServerToClientReceived = s2cReceived,
                    ServerToClientForwarded = s2cForwarded,
                    ServerToClientDropped = s2cDropped,
                    ObservedDelaySamples = delaySamples,
                    ObservedDelayAvgMs = delaySamples > 0 ? delaySumMs / delaySamples : 0.0,
                    ObservedDelayMinMs = delaySamples > 0 ? delayMinMs : 0.0,
                    ObservedDelayMaxMs = delaySamples > 0 ? delayMaxMs : 0.0,
                    ActiveClientSessions = sessions.Count
                };
            }
        }

        private void ListenLoop()
        {
            while (!disposed)
            {
                try
                {
                    IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    byte[] payload = listener.Receive(ref remote);
                    if (disposed) break;

                    ClientSession session = GetOrCreateSession(remote);
                    if (session == null) break;
                    SchedulePacket(session.UpstreamSocket, targetEndpoint, payload, true);
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException)
                {
                    if (disposed) break;
                }
            }
        }

        private ClientSession GetOrCreateSession(IPEndPoint clientEndpoint)
        {
            lock (sync)
            {
                if (disposed) return null;

                ClientSession existing;
                if (sessions.TryGetValue(clientEndpoint, out existing)) return existing;

                UdpClient upstream = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                DisableUdpConnReset(upstream);
                ClientSession created = new ClientSession
                {
                    ClientEndpoint = clientEndpoint,
                    UpstreamSocket = upstream
                };
                created.ReceiveThread = new Thread(delegate() { UpstreamReceiveLoop(created); })
                {
                    IsBackground = true,
                    Name = "UdpImpairmentProxy-Upstream-" + clientEndpoint.Port
                };
                sessions[clientEndpoint] = created;
                created.ReceiveThread.Start();
                return created;
            }
        }

        private void UpstreamReceiveLoop(ClientSession session)
        {
            while (!disposed)
            {
                try
                {
                    IPEndPoint sender = new IPEndPoint(IPAddress.Any, 0);
                    byte[] payload = session.UpstreamSocket.Receive(ref sender);
                    if (disposed) break;

                    SchedulePacket(listener, session.ClientEndpoint, payload, false);
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException)
                {
                    if (disposed) break;
                }
            }
        }

        private void SchedulePacket(UdpClient sender, IPEndPoint destination, byte[] payload, bool clientToServer)
        {
            long now = Stopwatch.GetTimestamp();
            double delayMs;

            lock (sync)
            {
                if (disposed) return;

                if (clientToServer) c2sReceived++;
                else s2cReceived++;

                if (partitioned || (dropPercent > 0.0 && random.NextDouble() * 100.0 < dropPercent))
                {
                    if (clientToServer) c2sDropped++;
                    else s2cDropped++;
                    return;
                }

                delayMs = oneWayDelayMs;
                if (jitterMs > 0.0) delayMs += random.NextDouble() * jitterMs;
                if (reorderPercent > 0.0 && random.NextDouble() * 100.0 < reorderPercent)
                {
                    double extra = Math.Max(5.0, jitterMs > 0.0 ? jitterMs : 15.0);
                    delayMs += extra;
                }

                if (delayMs <= 0.0)
                {
                    SendImmediate(sender, destination, payload, clientToServer, 0.0);
                    return;
                }

                long deliverTicks = now + (long)(delayMs * Stopwatch.Frequency / 1000.0);
                long sequence = ++nextSequence;
                queue.Add(new PendingPacket
                {
                    Sender = sender,
                    Destination = destination,
                    Payload = payload,
                    EnqueuedTicks = now,
                    DeliverTicks = deliverTicks,
                    Sequence = sequence,
                    ClientToServer = clientToServer
                });
                queueSignal.Set();
            }
        }

        private void SendImmediate(UdpClient sender, IPEndPoint destination, byte[] payload, bool clientToServer, double observedMs)
        {
            try
            {
                sender.Send(payload, payload.Length, destination);
                if (clientToServer) c2sForwarded++;
                else s2cForwarded++;
                delaySamples++;
                delaySumMs += observedMs;
                if (observedMs < delayMinMs) delayMinMs = observedMs;
                if (observedMs > delayMaxMs) delayMaxMs = observedMs;
            }
            catch (ObjectDisposedException)
            {
            }
            catch (SocketException)
            {
            }
        }

        private void DispatchLoop()
        {
            List<PendingPacket> due = new List<PendingPacket>();
            while (!disposed)
            {
                int waitMs = 25;
                due.Clear();

                lock (sync)
                {
                    if (disposed) break;
                    long now = Stopwatch.GetTimestamp();
                    long nextTicks = long.MaxValue;
                    for (int i = queue.Count - 1; i >= 0; i--)
                    {
                        PendingPacket packet = queue[i];
                        if (packet.DeliverTicks <= now)
                        {
                            due.Add(packet);
                            queue.RemoveAt(i);
                        }
                        else if (packet.DeliverTicks < nextTicks)
                        {
                            nextTicks = packet.DeliverTicks;
                        }
                    }

                    if (nextTicks != long.MaxValue)
                    {
                        double remainingMs = (nextTicks - now) * 1000.0 / Stopwatch.Frequency;
                        waitMs = remainingMs <= 1.0 ? 1 : (int)Math.Min(25.0, Math.Ceiling(remainingMs));
                    }
                }

                if (due.Count > 0)
                {
                    if (due.Count > 1)
                    {
                        due.Sort(delegate(PendingPacket a, PendingPacket b)
                        {
                            int cmp = a.DeliverTicks.CompareTo(b.DeliverTicks);
                            return cmp != 0 ? cmp : a.Sequence.CompareTo(b.Sequence);
                        });
                    }
                    long sentNow = Stopwatch.GetTimestamp();
                    for (int i = 0; i < due.Count; i++)
                    {
                        PendingPacket packet = due[i];
                        double observedMs = (sentNow - packet.EnqueuedTicks) * 1000.0 / Stopwatch.Frequency;
                        lock (sync)
                        {
                            if (!disposed)
                                SendImmediate(packet.Sender, packet.Destination, packet.Payload, packet.ClientToServer, observedMs);
                        }
                    }
                }
                else
                {
                    queueSignal.WaitOne(waitMs);
                }
            }
        }

        public void Dispose()
        {
            List<ClientSession> snapshot;
            lock (sync)
            {
                if (disposed) return;
                disposed = true;
                queue.Clear();
                snapshot = new List<ClientSession>(sessions.Values);
                sessions.Clear();
            }

            queueSignal.Set();
            try { listener.Close(); } catch { }

            for (int i = 0; i < snapshot.Count; i++)
            {
                try { snapshot[i].UpstreamSocket.Close(); } catch { }
            }

            try { if (listenThread.IsAlive) listenThread.Join(1000); } catch { }
            try { if (dispatchThread.IsAlive) dispatchThread.Join(1000); } catch { }
            for (int i = 0; i < snapshot.Count; i++)
            {
                try { if (snapshot[i].ReceiveThread != null && snapshot[i].ReceiveThread.IsAlive) snapshot[i].ReceiveThread.Join(1000); } catch { }
            }

            try { queueSignal.Dispose(); } catch { }
        }
    }

    /// <summary>Lightweight localhost UDP echo endpoint for deterministic proxy probing without PowerShell runspace threads.</summary>
    public sealed class UdpEchoServer : IDisposable
    {
        private readonly UdpClient socket;
        private readonly Thread thread;
        private volatile bool disposed;
        private long echoedCount;

        public int Port { get; private set; }
        public long EchoedCount { get { return Interlocked.Read(ref echoedCount); } }

        public UdpEchoServer(int port)
        {
            socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
            try
            {
                socket.Client.IOControl((IOControlCode)(-1744830452), new byte[] { 0, 0, 0, 0 }, null);
            }
            catch { }
            Port = ((IPEndPoint)socket.Client.LocalEndPoint).Port;
            thread = new Thread(Loop) { IsBackground = true, Name = "UdpEchoServer" };
            thread.Start();
        }

        private void Loop()
        {
            while (!disposed)
            {
                try
                {
                    IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    byte[] data = socket.Receive(ref remote);
                    if (disposed) break;
                    socket.Send(data, data.Length, remote);
                    Interlocked.Increment(ref echoedCount);
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException)
                {
                    if (disposed) break;
                }
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { socket.Close(); } catch { }
            try { if (thread.IsAlive) thread.Join(1000); } catch { }
        }
    }
}
