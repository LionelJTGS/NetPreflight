using System.Text;
using NetPreflight.Core.Models;

namespace NetPreflight.Core;

public static class Report
{
    public static string Format(IEnumerable<CheckResult> results, Overall overall)
    {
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
        sb.AppendLine();

        foreach (var r in results)
        {
            sb.AppendLine($"[{r.Status}] {r.Name}: {r.Summary}");
            if (!string.IsNullOrWhiteSpace(r.Detail))
            {
                foreach (var dl in r.Detail.Split(["\r\n", "\n"], StringSplitOptions.None))
                    sb.AppendLine($"    {dl}");
            }
        }

        return sb.ToString().TrimEnd();
    }
}
