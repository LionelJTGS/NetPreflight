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

    public static IReadOnlyList<HistoryGroup> GroupConsecutive(IReadOnlyList<HistoryEntry> entries)
    {
        var groups = new List<HistoryGroup>();
        if (entries.Count == 0)
            return groups;

        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Ip))
                continue;

            var ip = entry.Ip.Trim();
            var country = (entry.Country ?? "").Trim().ToUpperInvariant();
            var asn = entry.Asn?.Trim() ?? "";
            var hasDt = DateTimeOffset.TryParse(entry.Time, out var dt);
            var rawTime = entry.Time?.Trim() ?? "";

            if (groups.Count > 0)
            {
                var last = groups[^1];
                if (string.Equals(last.Ip, ip, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(last.Country, country, StringComparison.OrdinalIgnoreCase))
                {
                    var firstDt = last.FirstTime;
                    var lastDt = last.LastTime;
                    var firstRaw = last.FirstTimeText;
                    var lastRaw = last.LastTimeText;
                    if (hasDt)
                    {
                        if (firstDt == default || dt < firstDt)
                        {
                            firstDt = dt;
                            firstRaw = rawTime;
                        }
                        if (lastDt == default || dt > lastDt)
                        {
                            lastDt = dt;
                            lastRaw = rawTime;
                        }
                    }

                    groups[^1] = last with
                    {
                        Asn = string.IsNullOrEmpty(last.Asn) ? asn : last.Asn,
                        Count = last.Count + 1,
                        FirstTime = firstDt,
                        LastTime = lastDt,
                        FirstTimeText = firstRaw,
                        LastTimeText = lastRaw
                    };
                    continue;
                }
            }

            groups.Add(new HistoryGroup(
                Ip: ip,
                Country: country,
                Asn: asn,
                Count: 1,
                FirstTime: hasDt ? dt : default,
                LastTime: hasDt ? dt : default,
                FirstTimeText: rawTime,
                LastTimeText: rawTime));
        }

        return groups;
    }
}

public sealed record HistoryGroup(
    string Ip,
    string Country,
    string Asn,
    int Count,
    DateTimeOffset FirstTime,
    DateTimeOffset LastTime,
    string FirstTimeText,
    string LastTimeText);
