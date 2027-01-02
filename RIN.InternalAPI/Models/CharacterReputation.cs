using ProtoBuf;

namespace RIN.InternalAPI.Models
{
    [ProtoContract]
    public class CharacterReputationResponse
    {
        [ProtoMember(1)] public List<FactionStanding> Standings { get; set; } = new();
    }

    [ProtoContract]
    public class FactionStanding
    {
        [ProtoMember(1)] public uint FactionId { get; set; }
        [ProtoMember(2)] public int Points { get; set; }
    }

    [ProtoContract]
    public class SaveCharacterReputationReq
    {
        [ProtoMember(1)] public ulong CharacterGuid { get; set; }
        [ProtoMember(2)] public List<FactionStanding> Standings { get; set; } = new();
    }

    [ProtoContract]
    public class SaveCharacterReputationResp
    {
        [ProtoMember(1)] public bool Success { get; set; }
    }
}
