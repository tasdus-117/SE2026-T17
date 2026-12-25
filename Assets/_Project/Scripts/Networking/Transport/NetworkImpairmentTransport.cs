using System;
using System.Collections;
using System.Reflection;
using Mirror;
using SmallArena.Domain;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SmallArena.Networking
{
    /// <summary>
    /// Opt-in lifecycle wrapper around Mirror.LatencySimulation that preserves the locked 7-assembly boundary,
    /// avoids LatencySimulation.Awake() null-wrap exceptions, maintains PortTransport compatibility,
    /// and restores the underlying transport symmetrically on detach/teardown.
    /// </summary>
    public sealed class NetworkImpairmentTransport
    {
        private const string SimulationTypeName = "Mirror.LatencySimulation";
        private const string SimulationQualifiedName = "Mirror.LatencySimulation, Mirror.Transports";

        private static Type cachedType;
        private static FieldInfo wrapField;
        private static FieldInfo latencyField;
        private static FieldInfo jitterField;
        private static FieldInfo unreliableLossField;
        private static FieldInfo unreliableScrambleField;
        private static FieldInfo clientToServerField;
        private static FieldInfo serverToClientField;

        private readonly NetworkManager manager;
        private readonly GameObject proxyObject;
        private bool detached;

        public NetworkImpairmentOptions Options { get; }
        public Transport UnderlyingTransport { get; }
        public Transport WrapperTransport { get; }
        public bool IsAttached => !detached && WrapperTransport != null && proxyObject != null;

        private NetworkImpairmentTransport(
            NetworkManager manager,
            Transport underlyingTransport,
            Transport wrapperTransport,
            GameObject proxyObject,
            NetworkImpairmentOptions options)
        {
            this.manager = manager;
            UnderlyingTransport = underlyingTransport;
            WrapperTransport = wrapperTransport;
            this.proxyObject = proxyObject;
            Options = options;
        }

        public static NetworkImpairmentTransport Attach(NetworkManager manager, NetworkImpairmentOptions options)
        {
            if (manager == null) throw new ArgumentNullException(nameof(manager));
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (!options.IsEnabled) return null;
            if (NetworkServer.active || NetworkClient.active)
                throw new InvalidOperationException("Cannot attach latency simulation while server or client is active.");

            var underlying = manager.transport;
            if (underlying == null)
                throw new InvalidOperationException("NetworkManager requires an underlying transport before enabling latency simulation.");

            EnsureReflectionBound(underlying);
            if (cachedType.IsInstanceOfType(underlying))
                throw new InvalidOperationException("Transport is already wrapped by Mirror.LatencySimulation.");

            var proxy = new GameObject("NetworkImpairmentProxy");
            try
            {
                // Keep inactive during AddComponent so LatencySimulation.Awake() runs only after wrap is assigned.
                proxy.SetActive(false);
                proxy.transform.SetParent(manager.transform, false);

                var wrapper = proxy.AddComponent(cachedType) as Transport;
                if (wrapper == null)
                    throw new InvalidOperationException("Mirror.LatencySimulation did not initialize as a Mirror.Transport.");
                if (underlying is PortTransport && !(wrapper is PortTransport))
                    throw new InvalidOperationException("Mirror.LatencySimulation must implement PortTransport.");

                wrapField.SetValue(wrapper, underlying);
                latencyField.SetValue(wrapper, (float)options.OneWayLatencyMs);
                jitterField.SetValue(wrapper, (float)options.JitterSeconds);
                unreliableLossField.SetValue(wrapper, (float)options.LossPercent);
                unreliableScrambleField.SetValue(wrapper, (float)options.ScramblePercent);

                proxy.SetActive(true);
                manager.transport = wrapper;
                if (Transport.active == null || ReferenceEquals(Transport.active, underlying) || ReferenceEquals(NetworkManager.singleton, manager))
                    Transport.active = wrapper;

                return new NetworkImpairmentTransport(manager, underlying, wrapper, proxy, options);
            }
            catch
            {
                if (proxy != null) Object.Destroy(proxy);
                if (underlying != null) underlying.enabled = true;
                throw;
            }
        }

        public void Detach()
        {
            if (detached) return;
            detached = true;

            ClearPendingQueues();

            if (manager != null && ReferenceEquals(manager.transport, WrapperTransport))
                manager.transport = UnderlyingTransport;
            if (ReferenceEquals(Transport.active, WrapperTransport))
                Transport.active = UnderlyingTransport;

            if (proxyObject != null)
            {
                proxyObject.SetActive(false);
                Object.Destroy(proxyObject);
            }

            // LatencySimulation.OnDisable() sets wrap.enabled = false; restore the underlying transport cleanly.
            if (UnderlyingTransport != null)
                UnderlyingTransport.enabled = true;
        }

        public void ClearPendingQueues()
        {
            ClearClientPendingQueue();
            ClearServerPendingQueue();
        }

        public void ClearClientPendingQueue()
        {
            if (WrapperTransport == null) return;
            if (clientToServerField?.GetValue(WrapperTransport) is IList clientQueue) clientQueue.Clear();
        }

        public void ClearServerPendingQueue()
        {
            if (WrapperTransport == null) return;
            if (serverToClientField?.GetValue(WrapperTransport) is IList serverQueue) serverQueue.Clear();
        }

        private static void EnsureReflectionBound(Transport underlying)
        {
            if (cachedType != null) return;

            var type = ResolveSimulationType(underlying);
            if (type == null || !typeof(Transport).IsAssignableFrom(type))
                throw new InvalidOperationException("Unable to locate Mirror.LatencySimulation in Mirror.Transports.");

            const BindingFlags publicInstance = BindingFlags.Instance | BindingFlags.Public;
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

            var wrap = type.GetField("wrap", publicInstance);
            var latency = type.GetField("latency", publicInstance);
            var jitter = type.GetField("jitter", publicInstance);
            var loss = type.GetField("unreliableLoss", publicInstance);
            var scramble = type.GetField("unreliableScramble", publicInstance);
            if (wrap == null || latency == null || jitter == null || loss == null || scramble == null)
                throw new InvalidOperationException("Mirror.LatencySimulation fields do not match the expected contract.");

            wrapField = wrap;
            latencyField = latency;
            jitterField = jitter;
            unreliableLossField = loss;
            unreliableScrambleField = scramble;
            clientToServerField = type.GetField("clientToServer", privateInstance);
            serverToClientField = type.GetField("serverToClient", privateInstance);
            cachedType = type;
        }

        private static Type ResolveSimulationType(Transport underlying)
        {
            var type = Type.GetType(SimulationQualifiedName, false);
            if (type != null) return type;

            type = underlying?.GetType().Assembly.GetType(SimulationTypeName, false);
            if (type != null) return type;

            type = typeof(Transport).Assembly.GetType(SimulationTypeName, false);
            if (type != null) return type;

            try
            {
                return Assembly.Load("Mirror.Transports")?.GetType(SimulationTypeName, false);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
