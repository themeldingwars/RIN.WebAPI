namespace RIN.Core.DB
{
    public enum StoreGrantKind
    {
        Item,    // delivered to the character, the game server hosting it creates the item
        Unlock,  // a CharacterUnlocks row with sdb_type as its unlock_type
    }

    // What a purchase hands out. Permanent means it can only be owned once, so buying it again is refused.
    public readonly record struct StoreGrant(StoreGrantKind Kind, string SdbType, int SdbId, int Quantity, bool Permanent);

    public enum StorePurchaseOutcome
    {
        Purchased,
        NotFound,
        NotEnough,
        Owned,
        Error,
    }

    public sealed class StoreUserRow
    {
        public long  account_id          { get; set; }
        public long  rb_balance          { get; set; }
        public short gender              { get; set; }
        public long  vip_seconds_left    { get; set; }
    }

    public sealed class StoreWishlistRow
    {
        public string sdb_type { get; set; } = string.Empty;
        public int    sdb_id   { get; set; }
    }
}
