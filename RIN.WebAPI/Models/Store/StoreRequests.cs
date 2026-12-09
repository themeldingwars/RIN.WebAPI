namespace RIN.WebAPI.Models.Store
{
    public class StorePurchaseReq
    {
        public string? product_family { get; set; }
        public int     product_id     { get; set; }
        public int     price_id       { get; set; }
    }

    public class StoreWishlistReq
    {
        public string? sdb_type { get; set; }
        public int     sdb_id   { get; set; }
    }
}
