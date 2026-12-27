using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Xceed.Wpf.Toolkit;

namespace Assets_Editor;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : System.Windows.Application {
    public App() { }

    private void CloseWindow(object sender, RoutedEventArgs e) =>
        SystemCommands.CloseWindow(Window.GetWindow((Button)sender));

    private void MinimizeWindow(object sender, RoutedEventArgs e) =>
        SystemCommands.MinimizeWindow(Window.GetWindow((Button)sender));

    private void ToggleMaximize(object sender, RoutedEventArgs e)
    {
        var window = Window.GetWindow((Button)sender);
        if (window.WindowState == System.Windows.WindowState.Maximized)
            SystemCommands.RestoreWindow(window);
        else
            SystemCommands.MaximizeWindow(window);
    }

    // Xceed supplies local button styles with fixed gray backgrounds and black arrows.
    private void Spinner_Loaded(object sender, RoutedEventArgs e)
    {
        var spinner = (ButtonSpinner)sender;
        foreach (var name in new[] { "PART_IncreaseButton", "PART_DecreaseButton" })
            if (spinner.Template?.FindName(name, spinner) is RepeatButton button)
                button.Template = (ControlTemplate)Resources["EditorSpinButton"];
    }

    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        if (CliExportCommand.IsCli(e.Args))
        {
            ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown;
            var synchronizationContext = System.Threading.SynchronizationContext.Current;
            try
            {
                System.Threading.SynchronizationContext.SetSynchronizationContext(null);
                var exitCode = CliExportCommand.RunAsync(e.Args).GetAwaiter().GetResult();
                Shutdown(exitCode);
            }
            finally
            {
                System.Threading.SynchronizationContext.SetSynchronizationContext(synchronizationContext);
            }

            return;
        }

        // Keep icons and action text legible on dark surfaces without changing filled buttons.
        foreach (var key in new[] { "MaterialDesignFlatButton", "MaterialDesignIconButton", "MaterialDesignOutlinedButton" })
        {
            var style = new Style(typeof(Button), (Style)Resources[key]);
            style.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("EditorAccent")));
            if (key == "MaterialDesignOutlinedButton")
                style.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("EditorAccent")));
            Resources[key] = style;
        }

        base.OnStartup(e);
        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        mainWindow.Show();
    }
}
