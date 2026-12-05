#if UNITY_EDITOR
namespace SmallArena.Tools
{
    // Final UI-only upgrade after historical content builders; does not rebuild gameplay.
    public static class PocketArenaUIUpgrade
    {
        public static void Build() => PocketArenaUIBuilder.Build();
    }
}
#endif
