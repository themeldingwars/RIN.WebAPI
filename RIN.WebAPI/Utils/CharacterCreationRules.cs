using RIN.Core;
using RIN.Core.Utils;

namespace RIN.WebAPI.Utils
{
    /// <summary>
    /// What a new character has to pass. The client asks validate_name and counts its slots before it creates a character, but the
    /// server can't rely on that.
    /// </summary>
    public static class CharacterCreationRules
    {
        /// <summary>
        /// The slots the client can unlock on top of the account's limit. Unlocking one isn't stored yet, so creating a character
        /// allows for all of them.
        /// </summary>
        public const int UnlockableSlots = 3;

        public static bool HasFreeSlot(int existingCharacters, int accountLimit, int defaultLimit)
        {
            var limit = accountLimit != -1 ? accountLimit : defaultLimit;

            return existingCharacters < limit + UnlockableSlots;
        }

        /// <summary>
        /// The error codes for a name that breaks the rules, empty for a valid one. Whether it is taken is up to the caller.
        /// </summary>
        public static List<string> GetNameErrors(string? name, int minLength, int maxLength)
        {
            if (string.IsNullOrEmpty(name))
                return [Error.Codes.ERR_NAME_TOO_SHORT];

            var errors = new List<string>();

            if (name.Length > maxLength) errors.Add(Error.Codes.ERR_NAME_TOO_LONG);
            if (name.Length < minLength) errors.Add(Error.Codes.ERR_NAME_TOO_SHORT);

            if (errors.Count == 0 && char.IsDigit(name[0]))
                errors.Add(Error.Codes.ERR_NAME_STARTS_WITH_NUMBER);

            if (errors.Count == 0 && CharacterUtil.IsInvalidCharactersInName(name))
                errors.Add(Error.Codes.ERR_INVALID_CHARACTER);

            return errors;
        }
    }
}
