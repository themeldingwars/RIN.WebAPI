using ProtoBuf;

namespace RIN.InternalAPI.Models
{
    [ProtoContract]
    public class CharacterAchievementsResponse
    {
        [ProtoMember(1)] public List<CharacterAchievement> Completed { get; set; } = new();
        [ProtoMember(2)] public List<CharacterAchievementCounter> Counters { get; set; } = new();
    }

    [ProtoContract]
    public class CharacterAchievement
    {
        [ProtoMember(1)] public uint AchievementId { get; set; }
        [ProtoMember(2)] public uint CompletedAt { get; set; }
    }

    [ProtoContract]
    public class CharacterAchievementCounter
    {
        [ProtoMember(1)] public string Name { get; set; } = string.Empty;
        [ProtoMember(2)] public uint Value { get; set; }
    }

    [ProtoContract]
    public class SaveCharacterAchievementsReq
    {
        [ProtoMember(1)] public ulong CharacterGuid { get; set; }
        [ProtoMember(2)] public List<CharacterAchievement> Completed { get; set; } = new();
        [ProtoMember(3)] public List<CharacterAchievementCounter> Counters { get; set; } = new();
    }

    [ProtoContract]
    public class SaveCharacterAchievementsResp
    {
        [ProtoMember(1)] public bool Success { get; set; }
    }
}
