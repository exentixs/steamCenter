using System.Windows;
using steamCenter.Services;

namespace steamCenter
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            ThemeService.Apply(AppSettingsService.LoadUiSettingsStandalone());
        }

        private void TitleBar_Minimize_Click(object sender, RoutedEventArgs e)
        {
            if (sender is DependencyObject d && Window.GetWindow(d) is Window w)
                w.WindowState = WindowState.Minimized;
        }

        private void TitleBar_Maximize_Click(object sender, RoutedEventArgs e)
        {
            if (sender is DependencyObject d && Window.GetWindow(d) is Window w)
                w.WindowState = w.WindowState == WindowState.Maximized
                    ? WindowState.Normal
                    : WindowState.Maximized;
        }

        private void TitleBar_Close_Click(object sender, RoutedEventArgs e)
        {
            if (sender is DependencyObject d && Window.GetWindow(d) is Window w)
                w.Close();
        }
    }
}