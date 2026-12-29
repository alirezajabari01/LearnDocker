using System.ComponentModel.DataAnnotations;

namespace NotificationService;

public enum NotificationType { NewMission = 1, MissionChanged = 2 }

public class NotificationInput
{
    [Required, MaxLength(200)] public string Title { get; set; } = "";
    [Required, MaxLength(2000)] public string Text { get; set; } = "";
    [EnumDataType(typeof(NotificationType))] public NotificationType Type { get; set; }
}

public class Notification : NotificationInput
{
    public int Id { get; set; }
    public int? SourceMissionId { get; set; }
    [MaxLength(100)] public string? SourceEventId { get; set; }
}

