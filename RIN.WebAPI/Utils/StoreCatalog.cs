using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using RIN.Core.DB;
using RIN.WebAPI.Models;

namespace RIN.WebAPI.Utils
{
    // The Red Bean store: our own page and the catalog of December 2014 ship in Store/ next to the binaries. A store/
    // folder in the streaming assets can replace the catalog files and add the original product pictures.
    //
    //   Store\index.html, store.css, store.js   the page
    //   Store\catalog\products.json             the catalog, categories.json next to it
    //   <streaming assets>\store\products.json  replaces the shipped one, read again when the file changes
    //   <streaming assets>\store\images\<name>  product pictures under the file names of Red 5's CDN
    //
    // A product without a picture shows the page's placeholder.
    public sealed class StoreCatalog
    {
        public const string RequestPath = "/store";

        // Only the frames everyone already has are sold as garage_slot_with_item, VIP has no effect in PIN yet
        private static readonly HashSet<string> HiddenSdbTypes = ["garage_slot_with_item"];
        private static readonly HashSet<string> HiddenFamilies = ["vip"];

        // Bought once and then shown as owned, the client keys them like the unlocks it gets from the game server
        private static readonly HashSet<string> UnlockSdbTypes = ["ornaments", "decals", "warpaints", "czi_patterns"];

        private static readonly HashSet<string> PageFiles = ["index.html", "store.css", "store.js"];

        private static readonly string[] ImageFields = ["preview_image", "overview_image", "special_preview_image", "special_overview_image"];

        private readonly string  BuiltIn;
        private readonly string? Override;
        private readonly object  Sync = new();

        private string?    ProductsPath;
        private DateTime   ProductsWrittenAt;
        private JsonArray? CachedProducts;

        public StoreCatalog(IOptions<WebApiConfigSettings> config, IWebHostEnvironment environment)
        {
            BuiltIn = Path.Combine(AppContext.BaseDirectory, "Store");

            var streamingAssets = config.Value.StreamingAssetsPath;
            if (!string.IsNullOrWhiteSpace(streamingAssets))
                Override = Path.Combine(Path.GetFullPath(streamingAssets, environment.ContentRootPath), "store");
        }

        public bool IsAvailable => CatalogPath("products.json") != null && PagePath("index.html") != null;

        public string? PagePath(string name)
        {
            var path = Path.Combine(BuiltIn, name);
            return PageFiles.Contains(name) && File.Exists(path) ? path : null;
        }

        // A picture someone put into the streaming assets, null when the name leaves the folder or doesn't exist
        public string? ImagePath(string name)
        {
            if (Override == null)
                return null;

            var baseDir = Path.GetFullPath(Path.Combine(Override, "images")) + Path.DirectorySeparatorChar;
            var path    = Path.GetFullPath(Path.Combine(baseDir, name));
            return path.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase) && File.Exists(path) ? path : null;
        }

        public JsonNode? Read(string name)
        {
            var path = CatalogPath(name);
            return path != null ? JsonNode.Parse(File.ReadAllText(path)) : null;
        }

        // The products the store sells, with image_url pointing at a picture or nothing, and image_kind telling the
        // page which one it is
        public JsonArray Products(string baseUrl, IReadOnlyCollection<StoreWishlistRow>? wishlist = null)
        {
            var source = LoadProducts();

            var products = new JsonArray();
            foreach (var product in source.OfType<JsonObject>())
            {
                if (IsHidden(product))
                    continue;

                var copy = (JsonObject)product.DeepClone();
                var (url, kind) = Image(baseUrl, copy);
                copy["image_url"]  = url;
                copy["image_kind"] = kind;

                // The in-game dashboard shows these as ads
                foreach (var field in ImageFields)
                    copy[field] = url;

                if (copy["display_items"] is JsonArray items)
                {
                    foreach (var item in items.OfType<JsonObject>())
                        item["icon_url"] = string.Empty;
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

        private (string url, string kind) Image(string baseUrl, JsonObject product)
        {
            foreach (var field in ImageFields)
            {
                var original = (string?)product[field];
                if (string.IsNullOrEmpty(original))
                    continue;

                var name = original[(original.LastIndexOf('/') + 1)..];
                if (ImagePath(name) != null)
                    return ($"{baseUrl}{RequestPath}/images/{Uri.EscapeDataString(name)}", "picture");
            }

            return (string.Empty, "none");
        }

        private string? CatalogPath(string name)
        {
            if (Override != null && File.Exists(Path.Combine(Override, name)))
                return Path.Combine(Override, name);

            var builtIn = Path.Combine(BuiltIn, "catalog", name);
            return File.Exists(builtIn) ? builtIn : null;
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
            var path = CatalogPath("products.json");
            if (path == null)
                return [];

            lock (Sync)
            {
                var writtenAt = File.GetLastWriteTimeUtc(path);
                if (CachedProducts == null || path != ProductsPath || writtenAt != ProductsWrittenAt)
                {
                    CachedProducts    = JsonNode.Parse(File.ReadAllText(path)) as JsonArray ?? [];
                    ProductsPath      = path;
                    ProductsWrittenAt = writtenAt;
                }

                return CachedProducts;
            }
        }
    }
}
