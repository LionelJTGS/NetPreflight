namespace NetPreflight.Core.Storage;

public sealed record PassportStamp(
    string Country,
    DateTimeOffset FirstSeen,
    DateTimeOffset LastSeen,
    int Visits);

public static class PassportStats
{
    public static IReadOnlyList<PassportStamp> Compute(IReadOnlyList<HistoryEntry> entries)
    {
        var ordered = entries
            .Where(e => !string.IsNullOrWhiteSpace(e.Country))
            .Select(e =>
            {
                _ = DateTimeOffset.TryParse(e.Time, out var dt);
                return (Country: e.Country!.Trim().ToUpperInvariant(), Time: dt);
            })
            .OrderBy(x => x.Time)
            .ToList();

        if (ordered.Count == 0)
            return [];

        var map = new Dictionary<string, (DateTimeOffset First, DateTimeOffset Last, int Visits)>(StringComparer.OrdinalIgnoreCase);
        string? prevCountry = null;

        foreach (var item in ordered)
        {
            var isNewEntry = !string.Equals(prevCountry, item.Country, StringComparison.OrdinalIgnoreCase);
            prevCountry = item.Country;

            if (map.TryGetValue(item.Country, out var acc))
            {
                map[item.Country] = (
                    item.Time < acc.First ? item.Time : acc.First,
                    item.Time > acc.Last ? item.Time : acc.Last,
                    acc.Visits + (isNewEntry ? 1 : 0));
            }
            else
            {
                map[item.Country] = (item.Time, item.Time, 1);
            }
        }

        return map
            .Select(kvp => new PassportStamp(kvp.Key, kvp.Value.First, kvp.Value.Last, kvp.Value.Visits))
            .OrderBy(s => s.FirstSeen)
            .ToList();
    }
}
