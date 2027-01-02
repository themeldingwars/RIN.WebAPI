using Dapper;

namespace RIN.Core.DB
{
    public partial class DB
    {
        // Throws on a failed read, an empty answer would say nothing was earned yet and get written over what is saved
        public async Task<IEnumerable<(int factionId, int points)>> GetCharacterReputation(long characterGuid)
        {
            const string SELECT_SQL = @"SELECT faction_id, points
                                        FROM webapi.""CharacterReputation""
                                        WHERE character_guid = @characterGuid";

            var standings = await DBCall(async conn => await conn.QueryAsync<(int factionId, int points)>(SELECT_SQL, new { characterGuid }));

            return standings ?? throw new InvalidOperationException("Couldn't read the character's reputation");
        }

        public async Task<bool> SaveCharacterReputation(long characterGuid, int[] factionIds, int[] points)
        {
            const string UPSERT_SQL = @"INSERT INTO webapi.""CharacterReputation"" (character_guid, faction_id, points)
                                        SELECT @characterGuid, faction_id, points
                                        FROM unnest(@factionIds, @points) AS standing(faction_id, points)
                                        ON CONFLICT (character_guid, faction_id)
                                        DO UPDATE SET points = excluded.points";

            var affected = await DBCall(conn => conn.ExecuteAsync(UPSERT_SQL, new { characterGuid, factionIds, points }));
            return affected > 0;
        }
    }
}
