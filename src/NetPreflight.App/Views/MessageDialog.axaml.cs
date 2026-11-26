using Avalonia.Controls;
using Avalonia.Interactivity;

namespace NetPreflight.App.Views;

public enum DialogChoice
{
    Primary,
    Secondary,
    Cancel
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

    public static async Task<DialogChoice> ShowAsync(
        Window owner,
        string title,
        string message,
        string primaryText = "确定",
        string? secondaryText = null,
        string? cancelText = null,
        bool defaultCancel = false)
    {
        var dlg = new MessageDialog
        {
            Title = title
        };
        dlg.MessageText.Text = message;
        dlg.PrimaryButton.Content = primaryText;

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
