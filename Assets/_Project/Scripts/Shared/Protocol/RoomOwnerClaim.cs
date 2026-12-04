namespace SmallArena.Protocol
{
    /// <summary>Opt-in dedicated admission envelope; LAN admission and reconnect v5 payloads stay unchanged.</summary>
    public struct RoomOwnerClaim
    {
        public const int ContractVersion = 2;
        public int Version;
        public string RoomInstanceId;
        public string RequestId;
        public string RoomOwnerKey;
    }
}
