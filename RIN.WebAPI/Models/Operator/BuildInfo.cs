namespace RIN.WebAPI.Models.Operator
{
    public class BuildInfo
    {
        public string build       { get; set; } = string.Empty;
        public string environment { get; set; } = string.Empty;
        public string region      { get; set; } = string.Empty;
        public int    patch_level { get; set; }
    }
}