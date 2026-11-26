using Avalonia.Media.Imaging;

namespace NetPreflight.App.ViewModels;

public sealed class HistoryRowViewModel
{
    public string TimeDisplay { get; init; } = "";
    public string RelativeTime { get; init; } = "";
    public string RangeText { get; init; } = "";
    public int Count { get; init; } = 1;
    public bool IsGrouped => Count > 1;
    public string CountText => $"检测 {Count} 次";
    public string Ip { get; init; } = "";
    public string CountryCode { get; init; } = "";
    public string CountryName { get; init; } = "";
    public string Asn { get; init; } = "";
    public bool IsCountryChange { get; init; }
    public bool ShowLine { get; init; } = true;
    public Bitmap? CountryFlag { get; init; }
    public bool HasFlag => CountryFlag is not null;
}
