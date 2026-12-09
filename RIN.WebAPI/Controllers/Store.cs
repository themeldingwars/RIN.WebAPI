using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Options;
using RIN.Core.DB;
using RIN.WebAPI.Models;
using RIN.WebAPI.Models.Store;
using RIN.WebAPI.Utils;

namespace RIN.WebAPI.Controllers
{
    // The Red Bean store, the client's store_host. The client shows the page in its own browser and answers the
    // page's questions about the wallet, inventory and unlocks itself, from what the game server sent it. Only the
    // catalog, the account and the purchases come from here.
    [ApiController]
    [Route("store")]
    public class Store : TmwController
    {
        // Every root-relative path the page uses, it was served from the root of store.firefallthegame.com
        private static readonly string[] RootPaths =
        [
            "assets", "products", "categories", "packages", "cafe/", "api/v1/", "vip\"", "vending_tokens\"", "billing/", "product_overview\""
        ];

        private static readonly FileExtensionContentTypeProvider ContentTypes = new();

        private readonly WebApiConfigSettings WebConfig;
        private readonly ILogger<Store>       Logger;
        private readonly DB                   Db;
        private readonly StoreCatalog         Catalog;

        public Store(IOptions<WebApiConfigSettings> webConfig, ILogger<Store> logger, DB db, StoreCatalog catalog)
        {
            WebConfig = webConfig.Value;
            Logger    = logger;
            Db        = db;
            Catalog   = catalog;
        }

        // The client opens the root, product_overview for a product the game links to, and the other three from
        // their own buttons. The page picks the view from the path.
        [HttpGet("")]
        [HttpGet("vip")]
        [HttpGet("vending_tokens")]
        [HttpGet("billing/packages")]
        [HttpGet("product_overview")]
        public IActionResult Page()
        {
            var page = Catalog.PagePath;
            if (page == null || !Catalog.IsAvailable)
            {
                Logger.LogWarning("The Red Bean store was opened, but there's no store in the streaming assets");
                return Content(UnavailablePage, "text/html", Encoding.UTF8);
            }

            return Content(RewritePaths(System.IO.File.ReadAllText(page)), "text/html", Encoding.UTF8);
        }

        [HttpGet("assets/{**path}")]
        public IActionResult Asset(string path) => ServeFile("assets", path);

        [HttpGet("images/{name}")]
        public IActionResult Image(string name) => ServeFile("images", name);

        // products.json is what the dashboard shows as ads, products what the page lists
        [HttpGet("products.json")]
        [HttpGet("products")]
        public async Task<IActionResult> Products()
        {
            if (!Catalog.IsAvailable)
                return Ok(PlaceholderAds());

            var cid      = GetCid();
            var wishlist = cid != 0 ? await Db.GetStoreWishlist(cid) : null;
            return Json(Catalog.Products(WebConfig.BaseURL, wishlist));
        }

        [HttpGet("categories")]
        public IActionResult Categories() => Json(Catalog.Read("categories.json") ?? new JsonArray());

        // Buying red beans with money, there's nothing to sell them for, but the page lists them
        [HttpGet("packages")]
        public IActionResult Packages() => Json(Catalog.Read("packages.json") ?? new JsonArray());

        [HttpGet("cafe/users")]
        [R5SigAuthRequired]
        public async Task<IActionResult> Users()
        {
            var user = await Db.GetStoreUser(GetCid());
            if (user == null)
                return Json(new JsonArray());

            // The page works out the days itself, the text only shows until it does
            return Json(new JsonArray(new JsonObject
            {
                ["environment"]        = "production",
                ["account_id"]         = user.account_id,
                ["vip_time_remaining"] = user.vip_seconds_left,
                ["vip_days_remaining"] = $"{user.vip_seconds_left / 86400} days",
                ["rb_balance"]         = user.rb_balance,
                ["sex"]                = user.gender,
            }));
        }

        [HttpPost("products/purchase")]
        [R5SigAuthRequired]
        public async Task<IActionResult> Purchase([FromBody] StorePurchaseReq req)
        {
            var characterGuid = GetCid();
            if (characterGuid == 0)
                return PurchaseResult(false, "Your character couldn't be found.");

            if (!Catalog.TryFindPrice(req.product_id, req.price_id, out var grant, out var amount))
                return PurchaseResult(false, "This product isn't for sale.");

            var outcome = await Db.PurchaseStoreProduct(characterGuid, req.product_id, req.price_id, amount, grant);
            Logger.LogInformation("Store purchase of {CharacterGuid}: product {ProductId} price {PriceId}, {Quantity}x {SdbType} {SdbId} for {Amount} red beans, {Outcome}",
                characterGuid, req.product_id, req.price_id, grant.Quantity, grant.SdbType, grant.SdbId, amount, outcome);

            return outcome switch
            {
                StorePurchaseOutcome.Purchased => PurchaseResult(true),
                StorePurchaseOutcome.NotEnough => PurchaseResult(false, "You don't have enough Red Beans."),
                StorePurchaseOutcome.Owned     => PurchaseResult(false, "You already own this."),
                StorePurchaseOutcome.NotFound  => PurchaseResult(false, "Your character couldn't be found."),
                _                              => PurchaseResult(false, "The store is unavailable, nothing was charged."),
            };
        }

        [HttpPost("products/add_to_wishlist")]
        [R5SigAuthRequired]
        public Task<IActionResult> AddToWishlist([FromBody] StoreWishlistReq req) => SetWishlist(req, true);

        [HttpPost("products/remove_from_wishlist")]
        [R5SigAuthRequired]
        public Task<IActionResult> RemoveFromWishlist([FromBody] StoreWishlistReq req) => SetWishlist(req, false);

        // Flash sales with a limited quantity, none of them run here
        [HttpGet("products/total_purchased")]
        public IActionResult TotalPurchased() => Json(new JsonObject { ["success"] = true, ["total_purchased"] = 0 });

        // The page saves its own settings on the character, it works without them
        [HttpPost("api/v1/characters/set_character_data")]
        public IActionResult SetCharacterData() => Json(new JsonObject());

        private async Task<IActionResult> SetWishlist(StoreWishlistReq req, bool wished)
        {
            var characterGuid = GetCid();
            var saved = characterGuid != 0 && !string.IsNullOrEmpty(req.sdb_type) && await Db.SetStoreWishlist(characterGuid, req.sdb_type, req.sdb_id, wished);
            return Json(new JsonObject { ["success"] = saved });
        }

        private IActionResult ServeFile(string folder, string relative)
        {
            var path = Catalog.FilePath(folder, relative);
            if (path == null)
                return NotFound();

            var contentType = ContentTypes.TryGetContentType(path, out var type) ? type : "application/octet-stream";
            var extension   = Path.GetExtension(path);
            if (extension is ".js" or ".css" or ".html")
                return Content(RewritePaths(System.IO.File.ReadAllText(path)), contentType, Encoding.UTF8);

            return PhysicalFile(path, contentType);
        }

        private static string RewritePaths(string text)
        {
            var sb = new StringBuilder(text);
            foreach (var path in RootPaths)
            {
                foreach (var prefix in new[] { "\"", "'", "(" })
                    sb.Replace(prefix + "/" + path, prefix + StoreCatalog.RequestPath + "/" + path);
            }

            return sb.ToString();
        }

        private IActionResult Json(JsonNode node) => Content(node.ToJsonString(), "application/json", Encoding.UTF8);

        private IActionResult PurchaseResult(bool success, string? msg = null)
            => Json(new JsonObject { ["success"] = success, ["msg"] = msg });

        // The dashboard needs five products to show, without a store these stand in
        private static List<Product> PlaceholderAds()
            => Enumerable.Range(1, 5)
                         .Select(i => new Product { active = true, approved = true, featured = true, name = $"Ad {i}", lowest_price = 1, overview_image = "" })
                         .ToList();

        private const string UnavailablePage = """
            <!DOCTYPE html>
            <html><body style="background:#111;color:#ddd;font-family:sans-serif;text-align:center;padding-top:20%">
            <h2>The Red Bean store isn't set up on this server.</h2>
            <p>Press Escape to close it.</p>
            </body></html>
            """;
    }
}
