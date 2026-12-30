using System.Security.Cryptography;
using System.Text;
using RIN.Core.DB;

namespace RIN.WebAPI.Security
{
    /// <summary>
    /// The PCs that gave a code. The client has all of this built in: when the login answers ERR_INVALID_COOKIE it asks for the
    /// code and trades it at accounts/get_cookie for a cookie. From then on its signature header has a fourth part, the third part
    /// signed with that cookie.
    /// </summary>
    public sealed class TrustedDevices
    {
        public const string UNKNOWN_PC_MESSAGE = "This PC is not known yet";

        // The client takes 40 lowercase hex characters
        private const int COOKIE_BYTES = 20;

        // A PC is trusted for this long after its last use, but never longer than MaxTrust after its code
        private static readonly TimeSpan TrustAfterUse = TimeSpan.FromDays(30);
        private static readonly TimeSpan MaxTrust      = TimeSpan.FromDays(90);

        // So a PC doesn't write to the database on every call
        private static readonly TimeSpan TouchInterval = TimeSpan.FromHours(1);

        private readonly DB            Db;
        private readonly TwoStepCrypto Crypto;
        private readonly TwoStep       TwoStep;

        public TrustedDevices(DB db, TwoStepCrypto crypto, TwoStep twoStep)
        {
            Db      = db;
            Crypto  = crypto;
            TwoStep = twoStep;
        }

        /// <summary>True when two-step is on and the request isn't signed with the cookie of one of the account's trusted PCs.</summary>
        public async Task<bool> NeedsCode(LoginResult login, string? signatureHeader)
        {
            if (!login.two_step_on)
                return false;

            var parts = (signatureHeader ?? "").Split(' ');
            if (parts.Length < 4 || parts[3].Length == 0)
                return true;

            foreach (var device in await List(login.account_id))
            {
                if (Crypto.Decrypt(device.Cookie) is not { } cookie || !IsSignedWith(cookie, parts[2], parts[3]))
                    continue;

                if (device.LastUsedAt < DateTimeOffset.UtcNow - TouchInterval)
                    await Db.TouchTrustedDevice(device.Id);

                return false;
            }

            return true;
        }

        /// <summary>Trades a right code for a new PC's cookie.</summary>
        public async Task<(CodeResult Result, string? Cookie)> Trade(long accountId, string? code, string address)
        {
            var result = await TwoStep.Check(accountId, code, address);
            if (result != CodeResult.Ok)
                return (result, null);

            var cookie = Convert.ToHexString(RandomNumberGenerator.GetBytes(COOKIE_BYTES)).ToLowerInvariant();
            await Db.AddTrustedDevice(accountId, Crypto.Encrypt(cookie));

            return (CodeResult.Ok, cookie);
        }

        public Task<IReadOnlyList<TrustedDeviceRow>> List(long accountId)
            => Db.GetTrustedDevices(accountId, DateTimeOffset.UtcNow - TrustAfterUse, DateTimeOffset.UtcNow - MaxTrust);

        private static bool IsSignedWith(string cookie, string request, string token)
        {
            var expected = Convert.ToHexString(HMACSHA1.HashData(Encoding.UTF8.GetBytes(cookie), Encoding.UTF8.GetBytes(request))).ToLowerInvariant();

            return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(token));
        }
    }
}
