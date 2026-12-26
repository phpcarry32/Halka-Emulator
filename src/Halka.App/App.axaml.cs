using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Halka.Core;

namespace Halka.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var vm = new MainViewModel(new HalkaPaths());
            desktop.MainWindow = new MainWindow { DataContext = vm };
            _ = vm.InitAsync();
            _ = AppUpdater.RunAsync();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
