namespace OnlineSchedule.Services;

public record OperationResult(bool Ok, string? Error = null)
{
    public static OperationResult Success() => new(true);
    public static OperationResult Fail(string error) => new(false, error);
}

public class ImportResult
{
    public int Added { get; set; }
    public int Skipped { get; set; }
    public string? Error { get; set; }
    public List<string> Messages { get; } = new();

    public static ImportResult Fail(string error) => new() { Error = error };
}
