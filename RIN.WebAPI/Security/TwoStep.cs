using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using RIN.Core.DB;
using RIN.Core.Security;
using RIN.WebAPI.Models.Config;

namespace RIN.WebAPI.Security
{
    public enum CodeResult
    {
        Ok,
        Wrong,

        // The code wasn't looked at
        TooMany,
    }

    /// <summary>
    /// Two-step login with an authenticator app: setting it up, checking codes and turning it off. Nothing here checks who is
    /// asking, the caller has to know that the account is theirs.
    /// </summary>
    public sealed class TwoStep
    {
        // 32 characters without I, O, 0 and 1. A power of two, so each one is as likely.
        private const string BACKUP_CODE_CHARS  = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        private const int    BACKUP_CODE_COUNT  = 8;
        private const int    BACKUP_CODE_LENGTH = 10;

        private readonly DB              Db;
        private readonly TwoStepCrypto   Crypto;
        private readonly TwoStepTries    Tries;
        private readonly TwoStepSettings Settings;

        public TwoStep(DB db, TwoStepCrypto crypto, TwoStepTries tries, IOptions<TwoStepSettings> settings)
        {
            Db       = db;
            Crypto   = crypto;
            Tries    = tries;
            Settings = settings.Value;
        }

        public async Task<bool> IsOn(long accountId) => (await Db.GetTwoStep(accountId))?.EnabledAt != null;

        /// <summary>
        /// Makes a new secret, two-step stays off until <see cref="ConfirmSetup"/>. The uri is what the QR code holds, the secret is
        /// for typing it in by hand. Asking again replaces the secret. Null when two-step is already on.
        /// </summary>
        public async Task<(string Secret, string Uri)?> BeginSetup(long accountId, string accountLabel)
        {
            var secret = Totp.NewSecret();
            if (!await Db.SavePendingTwoStep(accountId, Crypto.Encrypt(secret)))
                return null;

            return (secret, Totp.SetupUri(Settings.Issuer, accountLabel, secret));
        }

        /// <summary>
        /// Turns two-step on when the app's first code is right and returns the backup codes. Only their hashes are kept, so this is
        /// the only time they can be shown. Null when the code is wrong, nothing waits to be confirmed or there were too many tries.
        /// </summary>
        public async Task<IReadOnlyList<string>?> ConfirmSetup(long accountId, string? code, string address)
        {
            var setup = await Db.GetTwoStep(accountId);
            if (setup == null || setup.EnabledAt != null)
                return null;

            if (await Tries.Take(accountId, address, isBackupCode: false) is not { } taken)
                return null;

            if (FindStep(setup, code) is not { } step)
                return null;

            var (codes, hashes) = MakeBackupCodes();
            if (!await Db.EnableTwoStep(accountId, setup.Secret, step, hashes))
                return null;

            await Tries.GiveBack(accountId, address, isBackupCode: false, taken);
            return codes;
        }

        /// <summary>Checks an authenticator or backup code. Every code works once.</summary>
        public async Task<CodeResult> Check(long accountId, string? typed, string address)
        {
            var setup = await Db.GetTwoStep(accountId);
            if (setup?.EnabledAt == null)
                return CodeResult.Wrong;

            var code         = (typed ?? "").Replace(" ", "").Replace("-", "").ToUpperInvariant();
            var isBackupCode = code.Length == BACKUP_CODE_LENGTH;
            if (await Tries.Take(accountId, address, isBackupCode) is not { } taken)
                return CodeResult.TooMany;

            var isRight = isBackupCode
                ? await Db.UseBackupCode(accountId, Crypto.HashBackupCode(code))
                : FindStep(setup, code) is { } step && await Db.UseTwoStepCode(accountId, step);
            if (!isRight)
                return CodeResult.Wrong;

            await Tries.GiveBack(accountId, address, isBackupCode, taken);
            return CodeResult.Ok;
        }

        /// <summary>Replaces the backup codes when the code is right, null otherwise.</summary>
        public async Task<IReadOnlyList<string>?> NewBackupCodes(long accountId, string? code, string address)
        {
            if (await Check(accountId, code, address) != CodeResult.Ok)
                return null;

            var (codes, hashes) = MakeBackupCodes();
            return await Db.ReplaceBackupCodes(accountId, hashes) ? codes : null;
        }

        /// <summary>Turns two-step off and forgets the trusted PCs when the code is right.</summary>
        public async Task<bool> TurnOff(long accountId, string? code, string address)
        {
            if (await Check(accountId, code, address) != CodeResult.Ok)
                return false;

            await Db.RemoveTwoStep(accountId);
            return true;
        }

        private long? FindStep(TwoStepRow setup, string? code)
        {
            // Unreadable when TwoStep:Key was changed, no code is right then
            var secret = Crypto.Decrypt(setup.Secret);
            return secret == null ? null : Totp.Verify(secret, code, DateTimeOffset.UtcNow, setup.LastStep);
        }

        private (IReadOnlyList<string> Codes, IReadOnlyList<byte[]> Hashes) MakeBackupCodes()
        {
            var codes = new HashSet<string>();
            while (codes.Count < BACKUP_CODE_COUNT)
                codes.Add(RandomNumberGenerator.GetString(BACKUP_CODE_CHARS, BACKUP_CODE_LENGTH));

            return (codes.Select(c => $"{c[..5]}-{c[5..]}").ToList(), codes.Select(Crypto.HashBackupCode).ToList());
        }
    }
}
