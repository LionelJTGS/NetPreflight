namespace NetPreflight.Core.Models;

public sealed record CheckResult(
    string Id,
    string Name,
    CheckStatus Status,
    string Summary,
    string Detail,
    string Color,
    string Icon = "●")
{
    public IReadOnlyDictionary<string, string>? Meta { get; init; }

    public static CheckResult Create(string id, string name, CheckStatus status, string summary, string detail = "")
    {
        var color = status switch
        {
            CheckStatus.Pass => "#2E7D32",
            CheckStatus.Warn => "#F9A825",
            CheckStatus.Fail => "#C62828",
            _ => "#9E9E9E"
        };
        return new CheckResult(id, name, status, summary, detail, color);
    }
}
