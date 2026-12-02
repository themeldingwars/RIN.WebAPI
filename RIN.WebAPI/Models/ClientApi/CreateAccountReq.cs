using System;

namespace RIN.WebAPI.Models.ClientApi
{
    public class CreateAccountReq
    {
        public string referral_key { get; set; } = string.Empty;
        public string email        { get; set; } = string.Empty;
        public bool   email_optin  { get; set; }
        public string password     { get; set; } = string.Empty;
        public string country      { get; set; } = string.Empty;
        public string birthday     { get; set; } = string.Empty;


        public string? steam_session_ticket { get; set; }
        public string? steam_user_id        { get; set; }
        public string? steam_cdkey          { get; set; }
    }
}