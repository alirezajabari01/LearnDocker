using System.ComponentModel.DataAnnotations;

namespace PersonnelService;

public enum PersonnelRole { Manager = 1, Employee = 2 }

public class PersonnelInput
{
    [Required, MaxLength(100)] public string FirstName { get; set; } = "";
    [Required, MaxLength(100)] public string LastName { get; set; } = "";
    [Required, MaxLength(50)] public string PersonnelNumber { get; set; } = "";
    [EnumDataType(typeof(PersonnelRole))] public PersonnelRole Role { get; set; }
}

public class Personnel : PersonnelInput
{
    public int Id { get; set; }
}

