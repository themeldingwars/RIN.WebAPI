namespace RIN.WebAPI.Models.Operator
{
    public class CheckReq
    {
        public string environment { get; set; } = string.Empty;
        public int    build       { get; set; }
    }
}