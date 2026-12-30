using System.Text.Json;
using RIN.Core.DB;

namespace RIN.WebAPI.Security
{
    /// <summary>
    /// Limits how often codes can be guessed. Kept in the database, so a restart doesn't give fresh tries. A try is counted before
    /// its code is looked at and given back when the code was right, so many at once can't slip past a limit.
    /// </summary>
    public sealed class TwoStepTries
    {
        // Per address, authenticator and backup codes together
        private const int MAX_PER_ADDRESS = 5;

        // Per account from all addresses. Backup codes are far too long to guess, so they have their own high limit and still
        // work for the player while someone else is guessing.
        private const int MAX_BACKUP_CODES = 300;
        private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

        // Wrong authenticator codes an account has in a day. After that it waits between tries, twice as long each time.
        private const int FREE_PER_DAY = 30;
        private static readonly TimeSpan Day         = TimeSpan.FromHours(24);
        private static readonly TimeSpan FirstWait   = TimeSpan.FromMinutes(15);
        private static readonly TimeSpan LongestWait = TimeSpan.FromHours(8);

        private readonly DB            Db;
        private readonly TwoStepCrypto Crypto;

        public TwoStepTries(DB db, TwoStepCrypto crypto)
        {
            Db     = db;
            Crypto = crypto;
        }

        // Saved as JSON
        private sealed class Tries
        {
            public Dictionary<string, List<DateTimeOffset>> ByAddress     { get; set; } = new();
            public List<DateTimeOffset>                     BackupCodes   { get; set; } = new();
            public List<DateTimeOffset>                     Authenticator { get; set; } = new();

            public void DropOld(DateTimeOffset now)
            {
                foreach (var (address, times) in ByAddress.ToList())
                {
                    times.RemoveAll(t => t <= now - Window);
                    if (times.Count == 0)
                        ByAddress.Remove(address);
                }

                BackupCodes.RemoveAll(t => t <= now - Window);
                Authenticator.RemoveAll(t => t <= now - Day);
            }

            public DateTimeOffset? LastsUntil()
                => ByAddress.Values.Append(BackupCodes).SelectMany(t => t).Select(t => t + Window)
                            .Concat(Authenticator.Select(t => t + Day))
                            .Select(t => (DateTimeOffset?)t)
                            .Max();
        }

        /// <summary>Counts a try that is about to be checked and returns its time for <see cref="GiveBack"/>. Null when there were too many and the code must not be looked at.</summary>
        public Task<DateTimeOffset?> Take(long accountId, string address, bool isBackupCode)
        {
            var now = DateTimeOffset.UtcNow;
            var key = Crypto.HashAddress(address);
            return Change<DateTimeOffset?>(accountId, now, tries =>
            {
                if (tries.ByAddress.GetValueOrDefault(key)?.Count >= MAX_PER_ADDRESS)
                    return null;
                if (isBackupCode ? tries.BackupCodes.Count >= MAX_BACKUP_CODES : now < WaitUntil(tries.Authenticator))
                    return null;

                if (!tries.ByAddress.TryGetValue(key, out var fromAddress))
                    tries.ByAddress[key] = fromAddress = new List<DateTimeOffset>();
                fromAddress.Add(now);
                (isBackupCode ? tries.BackupCodes : tries.Authenticator).Add(now);

                return now;
            });
        }

        /// <summary>After a right code: forgets the address's wrong tries. The account keeps those from elsewhere, only this one try is given back.</summary>
        public Task GiveBack(long accountId, string address, bool isBackupCode, DateTimeOffset taken)
        {
            var key = Crypto.HashAddress(address);
            return Change(accountId, DateTimeOffset.UtcNow, tries =>
            {
                tries.ByAddress.Remove(key);
                return (isBackupCode ? tries.BackupCodes : tries.Authenticator).Remove(taken);
            });
        }

        private static DateTimeOffset WaitUntil(List<DateTimeOffset> tries)
        {
            var over = tries.Count - FREE_PER_DAY;
            if (over < 0)
                return DateTimeOffset.MinValue;

            var wait = FirstWait * Math.Pow(2, Math.Min(over, 10));
            return tries.Max() + (wait < LongestWait ? wait : LongestWait);
        }

        private Task<T> Change<T>(long accountId, DateTimeOffset now, Func<Tries, T> change)
            => Db.ChangeTwoStepTries(accountId, now, saved =>
            {
                var tries = JsonSerializer.Deserialize<Tries>(saved) ?? new Tries();
                tries.DropOld(now);

                var result = change(tries);
                var until  = tries.LastsUntil();

                return (result, until == null ? null : JsonSerializer.Serialize(tries), until ?? now);
            });
    }
}
