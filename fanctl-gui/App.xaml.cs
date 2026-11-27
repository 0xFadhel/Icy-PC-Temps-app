namespace FanCtl.Gui;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        // Never let an unexpected error kill the widget silently.
        DispatcherUnhandledException += (_, ex) =>
        {
            System.Windows.MessageBox.Show(ex.Exception.Message, "fanctl widget");
            ex.Handled = true;
        };
        base.OnStartup(e);
    }
}
