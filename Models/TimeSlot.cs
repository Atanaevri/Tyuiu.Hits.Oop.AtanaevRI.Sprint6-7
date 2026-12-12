using System.Text.Json.Serialization;

namespace OnlineSchedule.Models;

/// <summary>Временной слот: интервал [Start, End).</summary>
public class TimeSlot
{
    public DateTime Start { get; set; }
    public DateTime End { get; set; }

    [JsonIgnore]
    public TimeSpan Duration => End - Start;

    [JsonIgnore]
    public bool IsValid => End > Start;

    /// <summary>Пересекаются ли два слота. Слоты «встык» (конец одного = начало другого) не пересекаются.</summary>
    public bool Overlaps(TimeSlot other) => Start < other.End && other.Start < End;

    public bool Contains(DateTime moment) => moment >= Start && moment < End;

    public TimeSlot Clone() => new() { Start = Start, End = End };
}
