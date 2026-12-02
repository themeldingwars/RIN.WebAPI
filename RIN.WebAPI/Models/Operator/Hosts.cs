namespace RIN.WebAPI.Models.Operator
{
    public class Hosts
    {
        public string  frontend_host        { get; set; } = string.Empty;
        public string  store_host           { get; set; } = string.Empty;
        public string  chat_server          { get; set; } = string.Empty;
        public string  replay_host          { get; set; } = string.Empty;
        public string  web_host             { get; set; } = string.Empty;
        public string  market_host          { get; set; } = string.Empty;
        public string  ingame_host          { get; set; } = string.Empty;
        public string  clientapi_host       { get; set; } = string.Empty;
        public string  web_asset_host       { get; set; } = string.Empty;
        public string  web_accounts_host    { get; set; } = string.Empty;
        public string  rhsigscan_host       { get; set; } = string.Empty;
        public string? password_change_path { get; set; }
        public string? bug_report_path      { get; set; }
    }
}