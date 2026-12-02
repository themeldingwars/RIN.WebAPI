using RIN.WebAPI.Models.Operator;

namespace RIN.WebAPI.Models.ClientApi
{
    public class OracleTicket
    {
        public string country           { get; set; } = string.Empty;
        public string datacenter        { get; set; } = string.Empty;
        public string hostname          { get; set; } = string.Empty;
        public string matrix_url        { get; set; } = string.Empty;
        public Hosts? operator_override { get; set; }
        public string session_id        { get; set; } = string.Empty;
        public string ticket            { get; set; } = string.Empty;
    }
}