using Dapper;

namespace RIN.Core.DB;

/// <summary>
/// The Red Bean store takes red beans out of the account's rb_balance, whose trigger tells the game servers the new
/// balance. Items go out as deliveries the game server hosting the character claims, unlocks are written straight
/// into CharacterUnlocks, whose trigger tells the game server to read them again.
/// </summary>
public partial class DB
{
    public async Task<StoreUserRow?> GetStoreUser(long characterGuid)
    {
        const string SELECT_SQL = @"
                SELECT a.account_id, a.rb_balance, c.gender,
                       COALESCE(GREATEST(EXTRACT(EPOCH FROM (vip.expiration_date - now())), 0), 0)::bigint AS vip_seconds_left
                FROM webapi.""Characters"" c
                INNER JOIN webapi.""Accounts"" a ON a.account_id = c.account_id
                LEFT JOIN webapi.""VipData"" vip ON vip.account_id = a.account_id
                WHERE c.character_guid = @characterGuid";

        return await DBCall(conn => conn.QueryFirstOrDefaultAsync<StoreUserRow>(SELECT_SQL, new { characterGuid }));
    }

    public async Task<StorePurchaseOutcome> PurchaseStoreProduct(long characterGuid, int productId, int priceId, int amount, StoreGrant grant)
    {
        // Locks the account, so two purchases at once can't both pass the ownership check
        const string ACCOUNT_SQL = @"
                SELECT a.account_id
                FROM webapi.""Characters"" c
                INNER JOIN webapi.""Accounts"" a ON a.account_id = c.account_id
                WHERE c.character_guid = @characterGuid
                AND c.deleted_at IS NULL
                FOR UPDATE OF a";

        const string OWNS_UNLOCK_SQL = @"
                SELECT EXISTS (
                    SELECT 1 FROM webapi.""CharacterUnlocks""
                    WHERE character_guid = @characterGuid AND unlock_type = @sdbType AND unlock_id = @sdbId)";

        // A delivery not claimed yet is owned as well
        const string OWNS_ITEM_SQL = @"
                SELECT EXISTS (
                    SELECT 1 FROM webapi.""CharacterItems""
                    WHERE character_guid = @characterGuid AND sdb_id = @sdbId)
                OR EXISTS (
                    SELECT 1 FROM webapi.""CharacterCurrencyDeliveries""
                    WHERE character_guid = @characterGuid AND sdb_id = @sdbId AND claimed_at IS NULL)";

        const string CHARGE_SQL = @"
                UPDATE webapi.""Accounts""
                SET rb_balance = rb_balance - @amount
                WHERE account_id = @accountId
                AND rb_balance >= @amount
                RETURNING account_id";

        const string INSERT_PURCHASE_SQL = @"
                INSERT INTO webapi.""StorePurchases"" (account_id, character_guid, product_id, price_id, sdb_type, sdb_id, quantity, amount)
                VALUES (@accountId, @characterGuid, @productId, @priceId, @sdbType, @sdbId, @quantity, @amount)
                RETURNING id";

        const string UNLOCK_SQL = @"
                INSERT INTO webapi.""CharacterUnlocks"" (character_guid, unlock_type, unlock_id, frame_id)
                VALUES (@characterGuid, @sdbType, @sdbId, 0)
                ON CONFLICT (character_guid, unlock_type, unlock_id, frame_id) DO NOTHING";

        if (amount < 0 || grant.Quantity <= 0)
            return StorePurchaseOutcome.Error;

        var failed = false;
        var result = await DBCall(async conn =>
        {
            await using var tx = await conn.BeginTransactionAsync();

            var accountId = await conn.QueryFirstOrDefaultAsync<long?>(ACCOUNT_SQL, new { characterGuid }, tx);
            if (accountId == null)
                return StorePurchaseOutcome.NotFound;

            var keys = new { characterGuid, sdbType = grant.SdbType, sdbId = grant.SdbId };
            var owned = grant.Kind == StoreGrantKind.Unlock
                ? await conn.QueryFirstAsync<bool>(OWNS_UNLOCK_SQL, keys, tx)
                : grant.Permanent && await conn.QueryFirstAsync<bool>(OWNS_ITEM_SQL, keys, tx);
            if (owned)
                return StorePurchaseOutcome.Owned;

            if (await conn.QueryFirstOrDefaultAsync<long?>(CHARGE_SQL, new { accountId, amount = (long)amount }, tx) == null)
                return StorePurchaseOutcome.NotEnough;

            var purchaseId = await conn.QueryFirstAsync<long>(INSERT_PURCHASE_SQL, new
            {
                accountId, characterGuid, productId, priceId, sdbType = grant.SdbType, sdbId = grant.SdbId, quantity = grant.Quantity, amount
            }, tx);

            var changes = new WalletChanges();
            if (grant.Kind == StoreGrantKind.Unlock)
                await conn.ExecuteAsync(UNLOCK_SQL, keys, tx);
            else
                await changes.Deliver(conn, tx, characterGuid, grant.SdbId, grant.Quantity, $"store purchase {purchaseId}");

            await changes.Notify(conn, tx);
            await tx.CommitAsync();
            return StorePurchaseOutcome.Purchased;
        }, _ => failed = true);

        return failed ? StorePurchaseOutcome.Error : result;
    }

    public async Task<List<StoreWishlistRow>?> GetStoreWishlist(long characterGuid)
    {
        const string SELECT_SQL = @"
                SELECT sdb_type, sdb_id
                FROM webapi.""StoreWishlist""
                WHERE character_guid = @characterGuid";

        var failed = false;
        var rows = await DBCall(async conn => (await conn.QueryAsync<StoreWishlistRow>(SELECT_SQL, new { characterGuid })).ToList(),
            _ => failed = true);

        return failed ? null : rows;
    }

    public async Task<bool> SetStoreWishlist(long characterGuid, string sdbType, int sdbId, bool wished)
    {
        const string ADD_SQL = @"
                INSERT INTO webapi.""StoreWishlist"" (character_guid, sdb_type, sdb_id)
                VALUES (@characterGuid, @sdbType, @sdbId)
                ON CONFLICT (character_guid, sdb_type, sdb_id) DO NOTHING";

        const string REMOVE_SQL = @"
                DELETE FROM webapi.""StoreWishlist""
                WHERE character_guid = @characterGuid AND sdb_type = @sdbType AND sdb_id = @sdbId";

        var failed = false;
        await DBCall(conn => conn.ExecuteAsync(wished ? ADD_SQL : REMOVE_SQL, new { characterGuid, sdbType, sdbId }), _ => failed = true);
        return !failed;
    }
}
