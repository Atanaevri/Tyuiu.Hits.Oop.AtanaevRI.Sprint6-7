namespace OnlineSchedule.Models;

public enum EventCategory
{
    Lesson,
    Meeting,
    Task,
    Other
}

public static class EventCategoryExtensions
{
    public static string ToDisplay(this EventCategory category) => category switch
    {
        EventCategory.Lesson => "Занятие",
        EventCategory.Meeting => "Встреча",
        EventCategory.Task => "Задача",
        _ => "Другое"
    };
}
