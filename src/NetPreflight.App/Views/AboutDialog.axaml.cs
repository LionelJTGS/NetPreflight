using System.Reflection;
using Avalonia.Controls;
using NetPreflight.Core.Platform;

namespace NetPreflight.App.Views;

public partial class AboutDialog : Window
{
    public AboutDialog()
    {
        InitializeComponent();
        var ver = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.1.0";
        VersionText.Text = $"版本：{ver} · 跨平台 .NET 10 + Avalonia";
        CloseBtn.Click += (_, _) => Close();
    }

    public AboutDialog(IPlatform platform) : this()
    {
        OpenPrivacyBtn.Click += (_, _) => OpenDoc(platform, "PRIVACY.md");
        OpenReadmeBtn.Click += (_, _) => OpenDoc(platform, "README.md");
    }

    private async void OpenDoc(IPlatform platform, string fileName)
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, fileName),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", fileName)),
            Path.Combine(Environment.CurrentDirectory, fileName)
        };
        var found = candidates.FirstOrDefault(File.Exists);
        if (found is not null)
        {
            platform.OpenFile(found);
            return;
        }

        await MessageDialog.ShowAsync(this, "文件提示",
            $"当前安装包目录未附带 {fileName}，请在项目仓库根目录查看该文档。",
            "确定", kind: DialogKind.Info);
    }
}
