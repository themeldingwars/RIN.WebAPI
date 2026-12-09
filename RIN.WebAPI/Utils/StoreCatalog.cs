using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using RIN.Core.DB;
using RIN.WebAPI.Models;

namespace RIN.WebAPI.Utils
{
    // The Red Bean store as a 1962 client cached it: the page, its assets and its catalog, products.json,
    // categories.json and packages.json, all under store/ in the streaming assets. images/ holds the product images
    // that were on Red 5's CDN, by file name.
    //
    //   store\_index.html (or index.html)   the page, every path in it is rewritten to /store
    //   store\assets\...                    scripts, styles and the page's own images
    //   store\images\<name>                 product images, a missing one shows the page's "no image" picture
    //   store\products.json                 the catalog, read again when the file changes
    public sealed class StoreCatalog
    {
        public const string RequestPath = "/store";

        // Only the frames everyone already has are sold as garage_slot_with_item, VIP has no effect in PIN yet
        private static readonly HashSet<string> HiddenSdbTypes = ["garage_slot_with_item"];
        private static readonly HashSet<string> HiddenFamilies = ["vip"];

        // Bought once and then shown as owned, the client keys them like the unlocks it gets from the game server
        private static readonly HashSet<string> UnlockSdbTypes = ["ornaments", "decals", "warpaints", "czi_patterns"];

        private static readonly string[] ImageFields = ["preview_image", "overview_image", "special_preview_image", "special_overview_image"];

        private readonly string? Root;
        private readonly object  Sync = new();

        private DateTime   ProductsWrittenAt;
        private JsonArray? CachedProducts;

        public StoreCatalog(IOptions<WebApiConfigSettings> config, IWebHostEnvironment environment)
        {
            var streamingAssets = config.Value.StreamingAssetsPath;
            if (!string.IsNullOrWhiteSpace(streamingAssets))
                Root = Path.Combine(Path.GetFullPath(streamingAssets, environment.ContentRootPath), "store");
        }

        public bool IsAvailable => Root != null && File.Exists(Path.Combine(Root, "products.json"));

        public string? PagePath => Root == null
            ? null
            : new[] { "index.html", "_index.html" }.Select(name => Path.Combine(Root, name)).FirstOrDefault(File.Exists);

        // Null when the path leaves the store folder or the file doesn't exist
        public string? FilePath(string folder, string relative)
        {
            if (Root == null)
                return null;

            var baseDir = Path.GetFullPath(Path.Combine(Root, folder)) + Path.DirectorySeparatorChar;
            var path    = Path.GetFullPath(Path.Combine(baseDir, relative));
            return path.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase) && File.Exists(path) ? path : null;
        }

        public JsonNode? Read(string name)
        {
            var path = Root == null ? null : Path.Combine(Root, name);
            return path != null && File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) : null;
        }

        // The products the store sells, as the page expects them, with the images pointing at baseUrl
        public JsonArray Products(string baseUrl, IReadOnlyCollection<StoreWishlistRow>? wishlist = null)
        {
            var products = new JsonArray();
            var noImage  = NoImageUrls(baseUrl);
            foreach (var source in LoadProducts())
            {
                if (source is not JsonObject product || IsHidden(product))
                    continue;

                var copy = (JsonObject)product.DeepClone();
                foreach (var field in ImageFields)
                    copy[field] = ImageUrl(baseUrl, (string?)copy[field], field.Contains("overview") ? noImage.overview : noImage.preview);

                if (copy["display_items"] is JsonArray items)
                {
                    foreach (var item in items.OfType<JsonObject>())
                        item["icon_url"] = ImageUrl(baseUrl, (string?)item["icon_url"], "");
                }

                var sdbType = (string?)copy["sdb_type"];
                var sdbId   = (int?)copy["sdb_id"];
                copy["on_wishlist"] = wishlist?.Any(w => w.sdb_type == sdbType && w.sdb_id == sdbId) == true;
                products.Add(copy);
            }

            return products;
        }

        // The bundle and price a purchase names. A bundle is its product's own or, for bundles of other products,
        // carries their product_id, and the price has to be on sale now.
        public bool TryFindPrice(int productId, int priceId, out StoreGrant grant, out int amount)
        {
            grant  = default;
            amount = 0;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var product in LoadProducts().OfType<JsonObject>())
            {
                if (IsHidden(product) || product["bundles"] is not JsonArray bundles)
                    continue;

                foreach (var bundle in bundles.OfType<JsonObject>())
                {
                    var bundleProductId = (int?)bundle["product_id"] ?? (int?)product["id"];
                    if (bundleProductId != productId || bundle["prices"] is not JsonArray prices)
                        continue;

                    var price = prices.OfType<JsonObject>().FirstOrDefault(p => (int?)p["id"] == priceId);
                    if (price == null || !OnSale(price, now))
                        continue;

                    var sdbType = (string?)product["sdb_type"] ?? string.Empty;
                    var kind    = UnlockSdbTypes.Contains(sdbType) ? StoreGrantKind.Unlock : StoreGrantKind.Item;
                    if (kind == StoreGrantKind.Item && sdbType != "item")
                        return false;

                    amount = (int?)price["amount"] ?? -1;
                    grant  = new StoreGrant(kind, sdbType, (int?)product["sdb_id"] ?? 0, Math.Max(1, (int?)bundle["quantity"] ?? 1),
                                            (bool?)product["permanent"] == true);
                    return amount >= 0 && grant.SdbId != 0;
                }
            }

            return false;
        }

        private static bool IsHidden(JsonObject product)
            => (bool?)product["active"] != true
            || (bool?)product["approved"] != true
            || HiddenSdbTypes.Contains((string?)product["sdb_type"] ?? string.Empty)
            || HiddenFamilies.Contains((string?)product["family"] ?? string.Empty);

        // 0 means open-ended on either side
        private static bool OnSale(JsonObject price, long now)
        {
            var startsAt  = (long?)price["starts_at"] ?? 0;
            var expiresAt = (long?)price["expires_at"] ?? 0;
            return (startsAt == 0 || startsAt <= now) && (expiresAt == 0 || expiresAt > now);
        }

        private JsonArray LoadProducts()
        {
            var path = Root == null ? null : Path.Combine(Root, "products.json");
            if (path == null || !File.Exists(path))
                return [];

            lock (Sync)
            {
                var writtenAt = File.GetLastWriteTimeUtc(path);
                if (CachedProducts == null || writtenAt != ProductsWrittenAt)
                {
                    CachedProducts    = JsonNode.Parse(File.ReadAllText(path)) as JsonArray ?? [];
                    ProductsWrittenAt = writtenAt;
                }

                return CachedProducts;
            }
        }

        private string ImageUrl(string baseUrl, string? url, string fallback)
        {
            if (string.IsNullOrEmpty(url))
                return url ?? string.Empty;

            var name = url[(url.LastIndexOf('/') + 1)..];
            return FilePath("images", name) != null ? $"{baseUrl}{RequestPath}/images/{Uri.EscapeDataString(name)}" : fallback;
        }

        // The page ships pictures for products without one, under hashed names
        private (string preview, string overview) NoImageUrls(string baseUrl)
        {
            var assets = Root == null ? null : Path.Combine(Root, "assets");
            string Find(string prefix)
            {
                var file = assets != null && Directory.Exists(assets) ? Directory.EnumerateFiles(assets, prefix + "*").FirstOrDefault() : null;
                return file == null ? string.Empty : $"{baseUrl}{RequestPath}/assets/{Path.GetFileName(file)}";
            }

            return (Find("no_image_preview_en"), Find("no_image_overview_en"));
        }
    }
}
