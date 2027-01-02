using Dapper;

namespace RIN.Core.DB
{
    public partial class DB
    {
        // Both reads throw when they fail, an empty answer would say nothing was done yet
        public async Task<IEnumerable<(int achievementId, long completedAt)>> GetCharacterAchievements(long characterGuid)
        {
            const string SELECT_SQL = @"SELECT achievement_id, EXTRACT(EPOCH FROM completed_at)::bigint
                                        FROM webapi.""CharacterAchievements""
                                        WHERE character_guid = @characterGuid";

            var achievements = await DBCall(async conn => await conn.QueryAsync<(int achievementId, long completedAt)>(SELECT_SQL, new { characterGuid }));

            return achievements ?? throw new InvalidOperationException("Couldn't read the character's achievements");
        }

        public async Task<IEnumerable<(string counter, long value)>> GetCharacterAchievementCounters(long characterGuid)
        {
            const string SELECT_SQL = @"SELECT counter, value
                                        FROM webapi.""CharacterAchievementCounters""
                                        WHERE character_guid = @characterGuid";

            var counters = await DBCall(async conn => await conn.QueryAsync<(string counter, long value)>(SELECT_SQL, new { characterGuid }));

            return counters ?? throw new InvalidOperationException("Couldn't read the character's achievement counters");
        }

        public async Task<bool> SaveCharacterAchievements(long characterGuid, int[] achievementIds, long[] completedAt, string[] counters, long[] values)
        {
            // The first time an achievement was completed stays, and a counter only goes up
            const string ACHIEVEMENTS_SQL = @"INSERT INTO webapi.""CharacterAchievements"" (character_guid, achievement_id, completed_at)
                                              SELECT @characterGuid, achievement_id, to_timestamp(completed_at)
                                              FROM unnest(@achievementIds, @completedAt) AS done(achievement_id, completed_at)
                                              ON CONFLICT (character_guid, achievement_id) DO NOTHING";

            const string COUNTERS_SQL = @"INSERT INTO webapi.""CharacterAchievementCounters"" (character_guid, counter, value)
                                          SELECT @characterGuid, counter, value
                                          FROM unnest(@counters, @values) AS changed(counter, value)
                                          ON CONFLICT (character_guid, counter)
                                          DO UPDATE SET value = GREATEST(""CharacterAchievementCounters"".value, excluded.value)";

            return await DBCall(async conn =>
            {
                await using var transaction = await conn.BeginTransactionAsync();
                await conn.ExecuteAsync(ACHIEVEMENTS_SQL, new { characterGuid, achievementIds, completedAt }, transaction);
                await conn.ExecuteAsync(COUNTERS_SQL, new { characterGuid, counters, values }, transaction);
                await transaction.CommitAsync();
                return true;
            });
        }
    }
}
