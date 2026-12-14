namespace SmallArena.Protocol
{
    // The server derives origin, range and damage. Zero AimDistance retains direction-only callers.
    public struct ShotIntent
    {
        public float AimX, AimZ, AimY;
        public double Timestamp;
        public ulong Sequence;
        public long LifeId;
        public uint BindingGeneration;
        public float AimDistance;
        public bool IsSecondarySlap;
    }
}
