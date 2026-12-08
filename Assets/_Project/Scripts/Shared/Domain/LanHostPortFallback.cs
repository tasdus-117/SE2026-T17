using System.Collections.Generic;
using System.Net.Sockets;

namespace SmallArena.Domain
{
    public static class LanHostPortFallback
    {
        public const ushort FirstPort = 7777, LastPort = 7784;
        public const int MaxAttempts = 8;
        public const string ExhaustedError = "Cannot host LAN room: UDP ports 7777-7784 are all in use. Close another local host or choose an explicit port.";

        public static bool IsEnabled(ushort preferred, bool interactive, bool explicitPort)
            => interactive && !explicitPort && preferred >= FirstPort && preferred <= LastPort;

        public static IEnumerable<ushort> Candidates(ushort preferred, bool fallback)
        {
            if (!fallback) { yield return preferred; yield break; }
            for (var port = FirstPort; port <= LastPort; port++) yield return port;
        }

        public static bool ShouldRetry(SocketError error, bool fallback, int attempt)
            => fallback && error == SocketError.AddressAlreadyInUse && attempt >= 0 && attempt < MaxAttempts - 1;
    }
}
