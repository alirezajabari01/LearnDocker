using System.ComponentModel.DataAnnotations;

namespace MissionService;

public enum MissionType { Administrative = 1, Operational = 2, Support = 3 }

public class MissionInput
{
    [Required, MaxLength(200)] public string Title { get; set; } = "";
    [Required, MaxLength(2000)] public string Description { get; set; } = "";
    [Range(1, int.MaxValue)] public int PersonnelId { get; set; }
    [EnumDataType(typeof(MissionType))] public MissionType Type { get; set; }
}

public class Mission : MissionInput
{
    public int Id { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool NotificationPublished { get; set; }
}

