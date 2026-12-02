using RIN.Core.Models.ClientApi;

namespace RIN.Core.ClientApi
{
    public class Army
    {
        public long              army_guid      { get; set; }
        public long              established_at { get; set; }
        public bool              is_recruiting  { get; set; }
        public string            motd           { get; set; } = string.Empty;
        public string            name           { get; set; } = string.Empty;
        public string?           tag            { get; set; }
        public string            playstyle      { get; set; } = string.Empty;
        public string            description    { get; set; } = string.Empty;
        public string            personality    { get; set; } = string.Empty;
        public string?           website        { get; set; }
        public string            login_message  { get; set; } = string.Empty;
        public string            region         { get; set; } = string.Empty;
        public List<ArmyOfficer> officers       { get; set; } = new();
        public uint              member_count   { get; set; }
    }
}
