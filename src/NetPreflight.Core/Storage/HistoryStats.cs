namespace NetPreflight.Core.Storage;

public sealed record HistoryStats(
    int CountriesIn7d,
    int IpChangesIn7d,
    DateTimeOffset? LastChangeAt,
    int Total)
{
    public static HistoryStats Compute(IReadOnlyList<HistoryEntry> entries, DateTimeOffset now)
    {
        var valid = entries
            .Where(e => !string.IsNullOrWhiteSpace(e.Ip))
            .Select(e =>
            {
                _ = DateTimeOffset.TryParse(e.Time, out var dt);
                return (
                    Time: dt,
                    Ip: e.Ip.Trim(),
                    Country: (e.Country ?? "").Trim().ToUpperInvariant()
                );
            })
            .OrderBy(x => x.Time)
            .ToList();

        if (valid.Count == 0)
            return new HistoryStats(0, 0, null, 0);

        var countries7d = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in valid)
        {
            if ((now - item.Time).TotalDays <= 7 && !string.IsNullOrEmpty(item.Country))
                countries7d.Add(item.Country);
        }

        var ipChanges7d = 0;
        DateTimeOffset? lastChangeAt = null;
        for (var i = 1; i < valid.Count; i++)
        {
            if (!string.Equals(valid[i].Ip, valid[i - 1].Ip, StringComparison.OrdinalIgnoreCase))
            {
                lastChangeAt = valid[i].Time;
                if ((now - valid[i].Time).TotalDays <= 7)
                    ipChanges7d++;
            }
        }

        return new HistoryStats(countries7d.Count, ipChanges7d, lastChangeAt, valid.Count);
    }
}
