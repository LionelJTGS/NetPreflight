using System.Text;
using NetPreflight.Core.Models;

namespace NetPreflight.Core;

public static class Report
{
    public static string Format(
        IEnumerable<CheckResult> results,
        Overall overall,
        IReadOnlyCollection<string>? ignoredIds = null)
    {
        var list = results as IReadOnlyCollection<CheckResult> ?? results.ToList();
        var ignored = ignoredIds is { Count: > 0 }
            ? new HashSet<string>(ignoredIds, StringComparer.OrdinalIgnoreCase)
            : null;
        var score = Verdicts.ComputeScore(list, ignored);

        var overallLabel = overall switch
        {
            Overall.Green => "环境良好 (Green)",
            Overall.Yellow => "存在风险 (Yellow)",
            Overall.Red => "高风险 (Red)",
            _ => overall.ToString()
        };

        var sb = new StringBuilder();
        sb.AppendLine("==== AI 网络环境自检报告 ====");
        sb.AppendLine($"检测时间: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"综合结论: {overallLabel}");
        sb.AppendLine($"健康分: {score}/100");
        sb.AppendLine();

        foreach (var r in list)
        {
            var isIgnored = r.Status == CheckStatus.Warn && ignored is not null && ignored.Contains(r.Id);
            var tag = isIgnored ? $"{r.Status}·已忽略" : r.Status.ToString();
            sb.AppendLine($"[{tag}] {r.Name}: {r.Summary}");
            if (!isIgnored)
            {
                var advice = Remediation.For(r);
                if (advice is not null)
                    sb.AppendLine($"    建议: {advice.Summary}");
            }
            if (!string.IsNullOrWhiteSpace(r.Detail))
            {
                foreach (var dl in r.Detail.Split(["\r\n", "\n"], StringSplitOptions.None))
                    sb.AppendLine($"    {dl}");
            }
        }

        return sb.ToString().TrimEnd();
    }
}
