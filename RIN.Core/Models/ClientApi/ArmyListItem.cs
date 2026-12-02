namespace RIN.Core.ClientApi
{
    public class ArmyListItem
    {
        public long   army_guid     { get; set; }
        public string name          { get; set; } = string.Empty;
        public string personality   { get; set; } = string.Empty;
        public bool   is_recruiting { get; set; }
        public string region        { get; set; } = string.Empty;
        public uint   member_count  { get; set; }
    }
}
