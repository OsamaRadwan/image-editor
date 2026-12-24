using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace Editor.Desktop;

public sealed partial class App : Application
{
    internal static Func<string[],MainWindow>? WindowFactory {get;set;}
    public override void Initialize(){Name="Image Editor";AvaloniaXamlLoader.Load(this);}
    public override void OnFrameworkInitializationCompleted()
    {
        if(ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args=desktop.Args??[];
            bool check=args.FirstOrDefault()=="--smoke-test";
            desktop.MainWindow=WindowFactory?.Invoke(args)??(check?MainWindow.CreateProbe(args):new MainWindow(args));
        }
        base.OnFrameworkInitializationCompleted();
    }
}
