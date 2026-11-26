using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Material.Icons;
using NetPreflight.Core;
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
    private readonly Action<string, bool>? _ignoreToggleCallback;
    private readonly Action<AdviceAction>? _adviceActionCallback;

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

    [ObservableProperty]
    private bool _isIgnored;

    public CheckItemViewModel(
        string id,
        string title,
        MaterialIconKind iconKind,
        Action<string>? copyCallback = null,
        Action<string, bool>? ignoreToggleCallback = null,
        Action<AdviceAction>? adviceActionCallback = null)
    {
        Id = id;
        Title = title;
        IconKind = iconKind;
        _copyCallback = copyCallback;
        _ignoreToggleCallback = ignoreToggleCallback;
        _adviceActionCallback = adviceActionCallback;
    }

    public bool IsPending => State == CheckItemState.Pending;
    public bool IsRunning => State == CheckItemState.Running;
    public bool IsDone => State == CheckItemState.Done;

    public bool IsPass => IsDone && Result?.Status == CheckStatus.Pass;
    public bool IsWarn => IsDone && Result?.Status == CheckStatus.Warn;
    public bool IsUnignoredWarn => IsWarn && !IsIgnored;
    public bool IsEffectiveIgnored => IsWarn && IsIgnored;
    public bool IsFail => IsDone && Result?.Status == CheckStatus.Fail;
    public bool IsSkip => IsDone && (Result is null || Result.Status == CheckStatus.Skip);

    public string StatusText => State switch
    {
        CheckItemState.Pending => "等待中",
        CheckItemState.Running => "检测中",
        _ when IsEffectiveIgnored => "已忽略",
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
        _ when IsEffectiveIgnored => MaterialIconKind.EyeOffOutline,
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

    public CheckAdvice? Advice => IsDone && !IsEffectiveIgnored && Result is not null
        ? Remediation.For(Result)
        : null;

    public bool HasAdvice => Advice is not null;
    public string AdviceText => Advice?.Summary ?? "";
    public bool HasAdviceAction => Advice is { Action: not AdviceAction.None };
    public string AdviceActionText => Advice?.ActionLabel ?? "";

    public bool CanIgnore => IsDone && Result?.Status == CheckStatus.Warn;
    public string IgnoreToggleText => IsIgnored ? "取消忽略（恢复风险提示）" : "忽略此项（视为已知风险）";

    partial void OnStateChanged(CheckItemState value) => NotifyComputed();
    partial void OnResultChanged(CheckResult? value) => NotifyComputed();
    partial void OnIsIgnoredChanged(bool value) => NotifyComputed();

    private void NotifyComputed()
    {
        OnPropertyChanged(nameof(IsPending));
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsDone));
        OnPropertyChanged(nameof(IsPass));
        OnPropertyChanged(nameof(IsWarn));
        OnPropertyChanged(nameof(IsUnignoredWarn));
        OnPropertyChanged(nameof(IsEffectiveIgnored));
        OnPropertyChanged(nameof(IsFail));
        OnPropertyChanged(nameof(IsSkip));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusIconKind));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(HasDetail));
        OnPropertyChanged(nameof(CanExpand));
        OnPropertyChanged(nameof(Advice));
        OnPropertyChanged(nameof(HasAdvice));
        OnPropertyChanged(nameof(AdviceText));
        OnPropertyChanged(nameof(HasAdviceAction));
        OnPropertyChanged(nameof(AdviceActionText));
        OnPropertyChanged(nameof(CanIgnore));
        OnPropertyChanged(nameof(IgnoreToggleText));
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

    [RelayCommand]
    private void ToggleIgnore()
    {
        if (!CanIgnore) return;
        IsIgnored = !IsIgnored;
        _ignoreToggleCallback?.Invoke(Id, IsIgnored);
    }

    [RelayCommand]
    private void ExecuteAdviceAction()
    {
        if (Advice is { Action: not AdviceAction.None } advice)
            _adviceActionCallback?.Invoke(advice.Action);
    }

    public string BuildCopyText()
    {
        var text = $"【{Title}】{StatusText}\r\n{Summary}";
        if (HasAdvice)
            text += $"\r\n建议：{AdviceText}";
        if (!string.IsNullOrWhiteSpace(Detail))
            text += $"\r\n\r\n{Detail}";
        return text;
    }
}
