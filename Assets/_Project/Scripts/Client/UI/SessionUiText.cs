using SmallArena.Domain;

namespace SmallArena.Client.UI
{
    internal static class SessionUiText
    {
        public static string LeaveHint(RoomSessionMode mode, bool lanHost, bool inMatch = false, bool dedicatedServer = false)
        {
            if (mode == RoomSessionMode.Offline) return "Leaving ends this solo match and returns to Main Menu.";
            if (!dedicatedServer && mode == RoomSessionMode.Lan && lanHost) return "Leaving closes the room for everyone.";
            var destination = inMatch ? "Main Menu" : "the Hub";
            return dedicatedServer || mode == RoomSessionMode.Online
                ? $"Leaving returns to {destination}. The dedicated room stays open for remaining players."
                : $"Leaving returns to {destination}. The host keeps the room open.";
        }
    }
}
