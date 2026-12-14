namespace RIN.WebAPI.Models
{
    public class WebApiConfigSettings
    {
        public const string NAME = "WebApiConfig";

        public string BaseURL          { get; set; } = string.Empty;
        public bool   VerifyRed5Sig    { get; set; } = true;
        public TimeSpan Red5SigMaxClockSkew { get; set; } = TimeSpan.FromMinutes(15);

        // Drop folder to stream assets from. Empty disables asset streaming.
        public string StreamingAssetsPath { get; set; } = "StreamingAssets";

        // The client's system\assetdb, the store takes its item icons from it. Empty shows placeholders instead.
        public string AssetDbPath { get; set; } = string.Empty;
    }
}