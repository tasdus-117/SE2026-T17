using System.Globalization;

namespace SmallArena.Domain
{
    public readonly struct AuthFormValidation
    {
        public readonly string UsernameError, DisplayNameError, PasswordError;
        public bool IsValid => UsernameError.Length == 0 && DisplayNameError.Length == 0 && PasswordError.Length == 0;
        public AuthFormValidation(string username, string displayName, string password)
        { UsernameError = username; DisplayNameError = displayName; PasswordError = password; }
    }
    public static class AuthInputValidator
    {
        public static AuthFormValidation ValidateForm(string username, string displayName, string password, bool register)
        {
            if (!register) return new AuthFormValidation(ValidateLogin(username, "present"), "", ValidateLogin("present", password));
            var count = PassphraseLength(password);
            return new AuthFormValidation(Validate(username, "Player", "a valid long passphrase", true),
                Validate("player", displayName, "a valid long passphrase", true),
                count < 0 ? "Password contains invalid text." : count < 15 || count > 128
                    ? "Password must be 15-128 characters (currently " + count + "/" + (count < 15 ? 15 : 128) + ")." : "");
        }
        public static string ValidateLogin(string username, string password)
        {
            if (string.IsNullOrWhiteSpace(username)) return "Enter your username.";
            if (string.IsNullOrEmpty(password)) return "Enter your password.";
            return "";
        }
        public static int PassphraseLength(string value) => ScalarCount(value, false);
        public static string Validate(string username, string displayName, string password, bool register)
        {
            if (!ValidUsername(username)) return "Username must have 3-20 letters, digits or underscores.";
            var length = ScalarCount(password, false);
            if (length < 15 || length > 128) return "Use a passphrase of 15-128 characters.";
            if (register)
            {
                length = ScalarCount(displayName?.Trim(), true);
                if (length < 2 || length > 20) return "Display name must have 2-20 printable characters.";
            }
            return "";
        }
        public static bool IsValidProfile(string userId, string username, string displayName)
        {
            if (userId == null || userId.Length != 43 || !ValidUsername(username) || displayName == null || displayName != displayName.Trim()) return false;
            foreach (var c in userId) if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '-' || c == '_')) return false;
            var count = ScalarCount(displayName, true); return count >= 2 && count <= 20;
        }
        private static bool ValidUsername(string value)
        {
            if (value == null || value.Length < 3 || value.Length > 20) return false;
            foreach (var c in value) if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '_')) return false;
            return true;
        }
        private static int ScalarCount(string value, bool printable)
        {
            if (value == null) return -1;
            var count = 0;
            for (var i = 0; i < value.Length; i++, count++)
            {
                if (char.IsSurrogate(value[i]) && (!char.IsHighSurrogate(value[i]) || i + 1 == value.Length || !char.IsLowSurrogate(value[i + 1]))) return -1;
                var category = CharUnicodeInfo.GetUnicodeCategory(value, i);
                if (printable && (category == UnicodeCategory.Control || category == UnicodeCategory.Format || category == UnicodeCategory.Surrogate
                    || category == UnicodeCategory.OtherNotAssigned || category == UnicodeCategory.PrivateUse || category == UnicodeCategory.LineSeparator
                    || category == UnicodeCategory.ParagraphSeparator || category == UnicodeCategory.SpaceSeparator && value[i] != ' ')) return -1;
                if (char.IsHighSurrogate(value[i])) i++;
            }
            return count;
        }
    }
}
