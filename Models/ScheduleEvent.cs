using System.ComponentModel.DataAnnotations;

namespace OnlineSchedule.Models;

/// <summary>Событие расписания.</summary>
public class ScheduleEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required(ErrorMessage = "Укажите название события.")]
    [StringLength(100, ErrorMessage = "Название — не более 100 символов.")]
    public string Title { get; set; } = "";

    [StringLength(1000, ErrorMessage = "Описание — не более 1000 символов.")]
    public string? Description { get; set; }

    [StringLength(200, ErrorMessage = "Место — не более 200 символов.")]
    public string? Location { get; set; }

    public EventCategory Category { get; set; } = EventCategory.Other;

    public TimeSlot Slot { get; set; } = new();

    public ScheduleEvent Clone() => new()
    {
        Id = Id,
        Title = Title,
        Description = Description,
        Location = Location,
        Category = Category,
        Slot = Slot.Clone()
    };
}
