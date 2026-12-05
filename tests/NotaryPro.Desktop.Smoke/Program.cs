using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NotaryPro.Desktop;
using NotaryPro.Desktop.ViewModels;

namespace NotaryPro.Desktop.Smoke;

// Runs only on a fresh ephemeral Windows CI runner. It drives the actual App startup,
// actual password dialog, SQLCipher initialization, and actual main-window lifecycle.
internal static class Program
{
    [STAThread]
    public static int Main()
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ComptaOPN", "Data");
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true" || Directory.Exists(directory))
        {
            Console.Error.WriteLine("Refusing startup smoke test outside a fresh GitHub Actions runner or over existing data.");
            return 2;
        }

        var app = new App();
        app.InitializeComponent();
        var startedAt = DateTimeOffset.UtcNow;
        var submitted = false;
        var opened = false;
        var error = string.Empty;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        timer.Tick += (_, _) =>
        {
            try
            {
                if (DateTimeOffset.UtcNow - startedAt > TimeSpan.FromSeconds(60))
                    throw new TimeoutException("The real Windows main window did not open within 60 seconds.");

                var windows = app.Windows.Cast<Window>().ToArray();
                if (!submitted && windows.OfType<DatabasePasswordWindow>().FirstOrDefault() is { IsVisible: true } password)
                {
                    ((PasswordBox)password.FindName("PassphraseBox")).Password = "Synthetic-WPF-startup-only-2026";
                    ((PasswordBox)password.FindName("ConfirmPassphraseBox")).Password = "Synthetic-WPF-startup-only-2026";
                    submitted = true;
                    ((Button)password.FindName("ContinueButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Console.WriteLine("Submitted the actual database password window.");
                }
                if (windows.OfType<MainWindow>().FirstOrDefault() is { IsVisible: true, IsLoaded: true } main)
                {
                    if (!submitted || main.DataContext is not MainWindowViewModel
                        || !ReferenceEquals(app.MainWindow, main)
                        || app.ShutdownMode != ShutdownMode.OnMainWindowClose
                        || !File.Exists(Path.Combine(directory, "office.db")))
                        throw new InvalidOperationException("Startup did not establish the expected real workspace.");
                    opened = true;
                    timer.Stop();
                    Console.WriteLine("Real WPF main window opened with the initialized encrypted database; closing normally.");
                    main.Close();
                }
            }
            catch (Exception exception)
            {
                error = exception.ToString();
                timer.Stop();
                app.Shutdown(1);
            }
        };
        timer.Start();
        int result;
        try { result = app.Run(); }
        finally
        {
            timer.Stop();
            // This directory was absent before this CI-only test; never remove existing office data.
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
        if (result != 0 || !submitted || !opened || error.Length > 0)
        {
            Console.Error.WriteLine($"Windows startup smoke FAILED: exit={result}, submitted={submitted}, opened={opened}. {error}");
            return 1;
        }
        Console.WriteLine("Windows startup smoke PASSED: password → encrypted database → main window → normal shutdown.");
        return 0;
    }
}
