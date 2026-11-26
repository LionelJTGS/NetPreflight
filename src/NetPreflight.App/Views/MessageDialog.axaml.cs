using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Material.Icons;

namespace NetPreflight.App.Views;

public enum DialogChoice
{
    Primary,
    Secondary,
    Cancel
}

public enum DialogKind
{
    Info,
    Warning,
    Danger,
    Question
}

public partial class MessageDialog : Window
{
    public MessageDialog()
    {
        InitializeComponent();
        PrimaryButton.Click += (_, _) => Close(DialogChoice.Primary);
        SecondaryButton.Click += (_, _) => Close(DialogChoice.Secondary);
        CancelButton.Click += (_, _) => Close(DialogChoice.Cancel);
    }

    private void ApplyKind(DialogKind kind)
    {
        var (iconKind, fgKey, bgKey, isDanger) = kind switch
        {
            DialogKind.Warning => (MaterialIconKind.AlertCircle, "WarnBrush", "WarnSoft", false),
            DialogKind.Danger => (MaterialIconKind.CloseCircle, "FailBrush", "FailSoft", true),
            DialogKind.Question => (MaterialIconKind.HelpCircle, "Accent", "AccentSoft", false),
            _ => (MaterialIconKind.InformationOutline, "Accent", "AccentSoft", false)
        };

        DialogIcon.Kind = iconKind;

        if (Application.Current is not null)
        {
            var theme = ActualThemeVariant;
            if (Application.Current.TryFindResource(fgKey, theme, out var fgObj) && fgObj is IBrush fgBrush)
                DialogIcon.Foreground = fgBrush;
            if (Application.Current.TryFindResource(bgKey, theme, out var bgObj) && bgObj is IBrush bgBrush)
                IconCircle.Background = bgBrush;
        }

        if (isDanger)
            PrimaryButton.Classes.Add("danger");
    }

    public static async Task<DialogChoice> ShowAsync(
        Window owner,
        string title,
        string message,
        string primaryText = "确定",
        string? secondaryText = null,
        string? cancelText = null,
        bool defaultCancel = false,
        DialogKind kind = DialogKind.Info)
    {
        var dlg = new MessageDialog
        {
            Title = title
        };
        dlg.TitleText.Text = title;
        dlg.MessageText.Text = message;
        dlg.PrimaryButton.Content = primaryText;
        dlg.ApplyKind(kind);

        if (!string.IsNullOrEmpty(secondaryText))
        {
            dlg.SecondaryButton.Content = secondaryText;
            dlg.SecondaryButton.IsVisible = true;
        }

        if (!string.IsNullOrEmpty(cancelText))
        {
            dlg.CancelButton.Content = cancelText;
            dlg.CancelButton.IsVisible = true;
            dlg.CancelButton.IsCancel = true;
        }

        if (defaultCancel && !string.IsNullOrEmpty(cancelText))
            dlg.CancelButton.IsDefault = true;
        else
            dlg.PrimaryButton.IsDefault = true;

        var res = await dlg.ShowDialog<DialogChoice?>(owner);
        return res ?? DialogChoice.Cancel;
    }
}
