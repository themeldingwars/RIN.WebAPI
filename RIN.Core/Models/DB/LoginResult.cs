namespace RIN.Core.DB
{
    public class LoginResult
    {
        public bool     can_login       { get; set; }
        public long     account_id      { get; set; }
        public bool     is_dev          { get; set; }
        public DateTime created_at      { get; set; }
        public short    character_limit { get; set; }
        public bool     is_vip          { get; set; }
        public long     vip_expiration  { get; set; }
        public bool     two_step_on     { get; set; }
        public string   secret          { get; set; } = string.Empty;
        public string   error           { get; set; } = string.Empty;
        public string   error_msg       { get; set; } = string.Empty;
    }
}