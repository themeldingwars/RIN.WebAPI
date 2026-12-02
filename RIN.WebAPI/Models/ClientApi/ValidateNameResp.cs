using System.Collections.Generic;

namespace RIN.WebAPI.Models.ClientApi
{
    public class ValidateNameResp
    {
        public string       code    { get; set; } = string.Empty;
        public string?      message { get; set; }
        public string       name    { get; set; } = string.Empty;
        public List<string> reason  { get; set; } = new();
        public bool         valid   { get; set; }
    }
}