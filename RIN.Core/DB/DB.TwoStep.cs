using System.Runtime.CompilerServices;
using Dapper;
using Npgsql;

namespace RIN.Core.DB
{
    /// <summary>An account's authenticator setup as stored. The secret is encrypted by the caller, the backup codes are hashed.</summary>
    public sealed record TwoStepRow(long AccountId, byte[] Secret, DateTimeOffset? EnabledAt, long LastStep, IReadOnlyList<byte[]> BackupHashes);

    /// <summary>A PC that may log in without a code. The cookie is encrypted by the caller.</summary>
    public sealed record TrustedDeviceRow(long Id, byte[] Cookie, DateTimeOffset CreatedAt, DateTimeOffset LastUsedAt);

    /// <summary>
    /// The database failed on a two-step call. DBCall logs a failure and returns the default, which would read as "two-step is
    /// off" or "done" here, so these calls throw instead and the request is refused.
    /// </summary>
    public sealed class TwoStepUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

    public partial class DB
    {
        // Npgsql returns timestamps as UTC DateTimes
        private sealed class TwoStepDbRow
        {
            public long      account_id    { get; set; }
            public byte[]    secret        { get; set; } = [];
            public DateTime? enabled_at    { get; set; }
            public long      last_step     { get; set; }
            public byte[][]  backup_hashes { get; set; } = [];
        }

        private sealed class TrustedDeviceDbRow
        {
            public long     id           { get; set; }
            public byte[]   cookie       { get; set; } = [];
            public DateTime created_at   { get; set; }
            public DateTime last_used_at { get; set; }
        }

        private async Task<T> TwoStepCall<T>(Func<NpgsqlConnection, Task<T>> call, [CallerMemberName] string name = "")
        {
            Exception? failed = null;
            var result = await DBCall(call, e => failed = e, name);

            return failed == null ? result! : throw new TwoStepUnavailableException($"{name} failed", failed);
        }

        /// <summary>The account's setup, confirmed or not, or null when there is none.</summary>
        public async Task<TwoStepRow?> GetTwoStep(long accountId)
        {
            const string SELECT_SQL = @"SELECT account_id, secret, enabled_at, last_step, backup_hashes
                                        FROM webapi.""TwoStep""
                                        WHERE account_id = @accountId";

            var row = await TwoStepCall(conn => conn.QueryFirstOrDefaultAsync<TwoStepDbRow>(SELECT_SQL, new { accountId }));

            return row == null ? null : new TwoStepRow(row.account_id, row.secret, ToUtc(row.enabled_at), row.last_step, row.backup_hashes);
        }

        /// <summary>Stores the secret of a setup that still has to be confirmed. False when two-step is already on, that setup is left alone.</summary>
        public async Task<bool> SavePendingTwoStep(long accountId, byte[] secret)
        {
            const string UPSERT_SQL = @"INSERT INTO webapi.""TwoStep"" (account_id, secret)
                                        VALUES (@accountId, @secret)
                                        ON CONFLICT (account_id) DO UPDATE
                                            SET secret = EXCLUDED.secret, last_step = 0, backup_hashes = '{}'
                                            WHERE webapi.""TwoStep"".enabled_at IS NULL";

            return await TwoStepCall(conn => conn.ExecuteAsync(UPSERT_SQL, new { accountId, secret })) > 0;
        }

        /// <summary>
        /// Turns two-step on for the setup with this secret and withdraws the login ticket, so a game that got one with the
        /// password alone has to log in again. False when that setup is not there any more or already on.
        /// </summary>
        public async Task<bool> EnableTwoStep(long accountId, byte[] secret, long step, IReadOnlyList<byte[]> backupHashes)
        {
            const string ENABLE_SQL = @"UPDATE webapi.""TwoStep""
                                        SET enabled_at = now(), last_step = @step, backup_hashes = @hashes
                                        WHERE account_id = @accountId AND enabled_at IS NULL AND secret = @secret";
            const string TICKET_SQL = @"UPDATE webapi.""Accounts""
                                        SET login_ticket = NULL, login_ticket_hash = NULL, login_ticket_created_at = NULL
                                        WHERE account_id = @accountId";

            return await TwoStepCall(async conn =>
            {
                await using var tx = await conn.BeginTransactionAsync();
                if (await conn.ExecuteAsync(ENABLE_SQL, new { accountId, secret, step, hashes = backupHashes.ToArray() }, tx) == 0)
                    return false;

                await conn.ExecuteAsync(TICKET_SQL, new { accountId }, tx);
                await tx.CommitAsync();

                return true;
            });
        }

        /// <summary>Uses up a code's 30 second step. A single statement, so two logins can't both get in with the same code.</summary>
        public async Task<bool> UseTwoStepCode(long accountId, long step)
        {
            const string UPDATE_SQL = @"UPDATE webapi.""TwoStep""
                                        SET last_step = @step
                                        WHERE account_id = @accountId AND enabled_at IS NOT NULL AND last_step < @step";

            return await TwoStepCall(conn => conn.ExecuteAsync(UPDATE_SQL, new { accountId, step })) > 0;
        }

        /// <summary>Uses up a backup code. False when the account doesn't have it (any more).</summary>
        public async Task<bool> UseBackupCode(long accountId, byte[] hash)
        {
            const string UPDATE_SQL = @"UPDATE webapi.""TwoStep""
                                        SET backup_hashes = array_remove(backup_hashes, @hash)
                                        WHERE account_id = @accountId AND enabled_at IS NOT NULL AND @hash = ANY(backup_hashes)";

            return await TwoStepCall(conn => conn.ExecuteAsync(UPDATE_SQL, new { accountId, hash })) > 0;
        }

        public async Task<bool> ReplaceBackupCodes(long accountId, IReadOnlyList<byte[]> hashes)
        {
            const string UPDATE_SQL = @"UPDATE webapi.""TwoStep""
                                        SET backup_hashes = @hashes
                                        WHERE account_id = @accountId AND enabled_at IS NOT NULL";

            return await TwoStepCall(conn => conn.ExecuteAsync(UPDATE_SQL, new { accountId, hashes = hashes.ToArray() })) > 0;
        }

        /// <summary>Turns two-step off and forgets the account's trusted PCs.</summary>
        public async Task RemoveTwoStep(long accountId)
        {
            await TwoStepCall(async conn =>
            {
                await using var tx = await conn.BeginTransactionAsync();
                await conn.ExecuteAsync(@"DELETE FROM webapi.""TrustedDevices"" WHERE account_id = @accountId", new { accountId }, tx);
                await conn.ExecuteAsync(@"DELETE FROM webapi.""TwoStep"" WHERE account_id = @accountId", new { accountId }, tx);
                await tx.CommitAsync();

                return true;
            });
        }

        public async Task<long> AddTrustedDevice(long accountId, byte[] cookie)
        {
            const string INSERT_SQL = @"INSERT INTO webapi.""TrustedDevices"" (account_id, cookie)
                                        VALUES (@accountId, @cookie)
                                        RETURNING id";

            return await TwoStepCall(conn => conn.QueryFirstAsync<long>(INSERT_SQL, new { accountId, cookie }));
        }

        /// <summary>The PCs of the account that still count as trusted, the last used first.</summary>
        public async Task<IReadOnlyList<TrustedDeviceRow>> GetTrustedDevices(long accountId, DateTimeOffset usedSince, DateTimeOffset createdSince)
        {
            const string SELECT_SQL = @"SELECT id, cookie, created_at, last_used_at
                                        FROM webapi.""TrustedDevices""
                                        WHERE account_id = @accountId AND last_used_at >= @usedSince AND created_at >= @createdSince
                                        ORDER BY last_used_at DESC, id DESC";

            var rows = await TwoStepCall(conn => conn.QueryAsync<TrustedDeviceDbRow>(SELECT_SQL,
                new { accountId, usedSince = usedSince.UtcDateTime, createdSince = createdSince.UtcDateTime }));

            return rows.Select(r => new TrustedDeviceRow(r.id, r.cookie, ToUtc(r.created_at)!.Value, ToUtc(r.last_used_at)!.Value)).ToList();
        }

        public async Task TouchTrustedDevice(long id)
        {
            const string UPDATE_SQL = @"UPDATE webapi.""TrustedDevices"" SET last_used_at = now() WHERE id = @id";

            await TwoStepCall(conn => conn.ExecuteAsync(UPDATE_SQL, new { id }));
        }

        /// <summary>Forgets one PC of the account, it has to give a code again.</summary>
        public async Task<bool> RemoveTrustedDevice(long accountId, long id)
        {
            const string DELETE_SQL = @"DELETE FROM webapi.""TrustedDevices"" WHERE id = @id AND account_id = @accountId";

            return await TwoStepCall(conn => conn.ExecuteAsync(DELETE_SQL, new { accountId, id })) > 0;
        }

        /// <summary>
        /// Lets <paramref name="change"/> read and rewrite the account's count of wrong codes while its row is locked, so codes
        /// sent at the same moment are counted one after the other. No text back removes the row.
        /// </summary>
        public async Task<T> ChangeTwoStepTries<T>(long accountId, DateTimeOffset now, Func<string, (T Result, string? Tries, DateTimeOffset ExpiresAt)> change)
        {
            // Setting a column to itself locks a row that already exists and returns it like a new one
            const string LOCK_SQL = @"INSERT INTO webapi.""TwoStepTries"" AS t (account_id, tries, expires_at)
                                      VALUES (@accountId, '{}', @at)
                                      ON CONFLICT (account_id) DO UPDATE SET account_id = t.account_id
                                      RETURNING tries::text";
            const string SAVE_SQL = @"UPDATE webapi.""TwoStepTries""
                                      SET tries = @tries::jsonb, expires_at = @expiresAt
                                      WHERE account_id = @accountId";

            return await TwoStepCall(async conn =>
            {
                T result;
                await using (var tx = await conn.BeginTransactionAsync())
                {
                    var saved = await conn.QueryFirstAsync<string>(LOCK_SQL, new { accountId, at = now.UtcDateTime }, tx);
                    (result, var tries, var expiresAt) = change(saved);

                    if (tries == null)
                        await conn.ExecuteAsync(@"DELETE FROM webapi.""TwoStepTries"" WHERE account_id = @accountId", new { accountId }, tx);
                    else
                        await conn.ExecuteAsync(SAVE_SQL, new { accountId, tries, expiresAt = expiresAt.UtcDateTime }, tx);

                    await tx.CommitAsync();
                }

                // Outside of the transaction, so two accounts never wait on each other's rows
                await conn.ExecuteAsync(@"DELETE FROM webapi.""TwoStepTries"" WHERE expires_at <= @at", new { at = now.UtcDateTime });

                return result;
            });
        }

        private static DateTimeOffset? ToUtc(DateTime? time)
            => time == null ? null : new DateTimeOffset(DateTime.SpecifyKind(time.Value, DateTimeKind.Utc));
    }
}
