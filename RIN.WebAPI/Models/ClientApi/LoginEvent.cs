namespace RIN.WebAPI.Models.ClientApi
{
    public class LoginEvent
    {
        public long   id          { get; set; }
        public string name        { get; set; } = string.Empty;
        public string description { get; set; } = string.Empty;
        public string color       { get; set; } = string.Empty;
        public bool   is_active   { get; set; }
        public string created_at  { get; set; } = string.Empty;
        public string updated_at  { get; set; } = string.Empty;
    }
}
