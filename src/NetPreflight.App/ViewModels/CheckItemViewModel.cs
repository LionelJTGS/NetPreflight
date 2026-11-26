using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Material.Icons;
using NetPreflight.Core.Models;

namespace NetPreflight.App.ViewModels;

public enum CheckItemState
{
    Pending,
    Running,
    Done
}

public partial class CheckItemViewModel : ObservableObject
{
    private readonly Action<string>? _copyCallback;

    public string Id { get; }
    public string Title { get; }
    public MaterialIconKind IconKind { get; }

    [ObservableProperty]
    private CheckItemState _state = CheckItemState.Pending;

    [ObservableProperty]
    private CheckResult? _result;

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _enableAnimations = true;

    public CheckItemViewModel(string id, string title, MaterialIconKind iconKind, Action<string>? copyCallback = null)
    {
        Id = id;
        Title = title;
        IconKind = iconKind;
        _copyCallback = copyCallback;
    }

    public bool IsPending => State == CheckItemState.Pending;
    public bool IsRunning => State == CheckItemState.Running;
    public bool IsDone => State == CheckItemState.Done;

    public bool IsPass => IsDone && Result?.Status == CheckStatus.Pass;
    public bool IsWarn => IsDone && Result?.Status == CheckStatus.Warn;
    public bool IsFail => IsDone && Result?.Status == CheckStatus.Fail;
    public bool IsSkip => IsDone && (Result is null || Result.Status == CheckStatus.Skip);

    public string StatusText => State switch
    {
        CheckItemState.Pending => "等待中",
        CheckItemState.Running => "检测中",
        _ => Result?.Status switch
        {
            CheckStatus.Pass => "通过",
            CheckStatus.Warn => "警告",
            CheckStatus.Fail => "失败",
            _ => "跳过"
        }
    };

    public MaterialIconKind StatusIconKind => State switch
    {
        CheckItemState.Pending => MaterialIconKind.DotsHorizontal,
        CheckItemState.Running => MaterialIconKind.Loading,
        _ => Result?.Status switch
        {
            CheckStatus.Pass => MaterialIconKind.CheckCircle,
            CheckStatus.Warn => MaterialIconKind.AlertCircle,
            CheckStatus.Fail => MaterialIconKind.CloseCircle,
            _ => MaterialIconKind.MinusCircleOutline
        }
    };

    public string Summary => State switch
    {
        CheckItemState.Pending => "",
        CheckItemState.Running => "正在探测此项，请稍候…",
        _ => Result?.Summary ?? ""
    };

    public string Detail => Result?.Detail ?? "";
    public bool HasDetail => IsDone && !string.IsNullOrWhiteSpace(Detail);
    public bool CanExpand => IsDone;

    partial void OnStateChanged(CheckItemState value) => NotifyComputed();
    partial void OnResultChanged(CheckResult? value) => NotifyComputed();

    private void NotifyComputed()
    {
        OnPropertyChanged(nameof(IsPending));
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsDone));
        OnPropertyChanged(nameof(IsPass));
        OnPropertyChanged(nameof(IsWarn));
        OnPropertyChanged(nameof(IsFail));
        OnPropertyChanged(nameof(IsSkip));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusIconKind));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(HasDetail));
        OnPropertyChanged(nameof(CanExpand));
    }

    [RelayCommand]
    private void ToggleExpand()
    {
        if (IsDone)
            IsExpanded = !IsExpanded;
    }

    [RelayCommand]
    private void Copy()
    {
        _copyCallback?.Invoke(BuildCopyText());
    }

    public string BuildCopyText()
    {
        var text = $"【{Title}】{StatusText}\r\n{Summary}";
        if (!string.IsNullOrWhiteSpace(Detail))
            text += $"\r\n\r\n{Detail}";
        return text;
    }
}
