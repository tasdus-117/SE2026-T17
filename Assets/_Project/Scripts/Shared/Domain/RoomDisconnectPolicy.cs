namespace SmallArena.Domain
{
    public static class RoomDisconnectPolicy
    {
        public static bool ShowConnectionLost(bool admitted, MatchLifecyclePhase phase,
            bool voluntaryLeave = false, bool postMatchClosure = false)
            => admitted && !voluntaryLeave && !postMatchClosure && phase != MatchLifecyclePhase.Ended;
    }
}
