using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace NetPreflight.App.ViewModels;

public sealed class PassportStampViewModel
{
    public string CountryCode { get; init; } = "";
    public string CountryName { get; init; } = "";
    public Bitmap? Flag { get; init; }
    public bool HasFlag => Flag is not null;
    public string FirstSeenText { get; init; } = "";
    public string LastSeenText { get; init; } = "";
    public string VisitsText { get; init; } = "";
    public bool IsRestricted { get; init; }
    public ITransform StampTransform { get; init; } = new RotateTransform(0);
    public string StampLabel => IsRestricted ? "受限地区" : "已入境";
}
