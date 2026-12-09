using System;

namespace SmallArena.Domain
{
    /// <summary>Non-secret service configuration. Explicit CLI values override environment values.</summary>
    public sealed class DedicatedServerOptions
    {
        public bool Enabled { get; private set; }
        public bool AllowGuest { get; private set; }
        public ushort Port { get; private set; } = 7777;
        public int MaxPlayers { get; private set; } = 4;
        public string RoomName { get; private set; } = "Small Arena";
        public string RoomCode { get; private set; }
        public DirectoryConnectionOptions Directory { get; private set; }

        public static DedicatedServerOptions Read(string[] arguments, Func<string, string> environment = null)
        {
            if (arguments == null) throw new ArgumentNullException(nameof(arguments));
            var result = new DedicatedServerOptions();
            var enabled = environment?.Invoke("SMALLARENA_DEDICATED_SERVER");
            result.Enabled = enabled == "1" || string.Equals(enabled, "true", StringComparison.OrdinalIgnoreCase);
            foreach (var argument in arguments) if (argument == "--dedicated-server") result.Enabled = true;
            if (!result.Enabled) return result; // Ordinary GUI/legacy CLI startup does not consume service configuration.
            var guest = environment?.Invoke("SMALLARENA_ALLOW_GUEST") ?? "false";
            for (var i = 0; i < arguments.Length; i++)
                if (arguments[i] == "--allow-guest")
                    guest = i + 1 < arguments.Length && !arguments[i + 1].StartsWith("--", StringComparison.Ordinal) ? arguments[++i] : "true";
            if (guest == "1") guest = "true";
            if (guest == "0") guest = "false";
            if (!bool.TryParse(guest, out var allowGuest)) throw new ArgumentException("--allow-guest / SMALLARENA_ALLOW_GUEST must be boolean.");
            result.AllowGuest = allowGuest;
            result.Directory = DirectoryConnectionOptions.Read(arguments, environment);
            string Value(string flag, string variable, string fallback)
            {
                var value = environment?.Invoke(variable) ?? fallback;
                for (var i = 0; i < arguments.Length; i++)
                    if (arguments[i] == flag)
                    {
                        if (++i >= arguments.Length || string.IsNullOrWhiteSpace(arguments[i]) || arguments[i].StartsWith("--", StringComparison.Ordinal))
                            throw new ArgumentException(flag + " requires a value.");
                        value = arguments[i];
                    }
                return value;
            }
            if (!ushort.TryParse(Value("--port", "SMALLARENA_PORT", "7777"), out var port) || port == 0)
                throw new ArgumentException("--port / SMALLARENA_PORT must be between 1 and 65535.");
            result.Port = port;
            if (!int.TryParse(Value("--max-players", "SMALLARENA_MAX_PLAYERS", "4"), out var players) || players != 4)
                throw new ArgumentException("M5-01 preserves the four-player room contract: --max-players must be 4.");
            result.MaxPlayers = players;
            result.RoomName = Value("--room-name", "SMALLARENA_ROOM_NAME", "Small Arena").Trim();
            if (result.RoomName.Length == 0 || result.RoomName.Length > 64)
                throw new ArgumentException("Room name must contain 1 to 64 characters.");
            var code = Value("--room-code", "SMALLARENA_ROOM_CODE", null);
            if (code != null)
            {
                result.RoomCode = RoomCodeGenerator.Normalize(code);
                if (!RoomCodeGenerator.IsValid(result.RoomCode)) throw new ArgumentException("Room code must contain six unambiguous letters/digits.");
            }
            return result;
        }
    }
}
