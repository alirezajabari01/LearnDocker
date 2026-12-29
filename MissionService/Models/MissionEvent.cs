using System.ComponentModel.DataAnnotations;

namespace MissionService;

public enum MissionEventType { NewMission = 1, MissionChanged = 2 }

// An immutable snapshot of each change, saved in the same transaction as the mission.
public class MissionEvent
{
    [MaxLength(100)] public string Id { get; set; } = Guid.NewGuid().ToString();
    public int MissionId { get; set; }
    public Mission Mission { get; set; } = null!;
    [MaxLength(200)] public string Title { get; set; } = "";
    [MaxLength(2000)] public string Description { get; set; } = "";
    public MissionEventType Type { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public bool Published { get; set; }
}
