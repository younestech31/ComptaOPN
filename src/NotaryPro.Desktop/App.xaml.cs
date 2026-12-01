using System.Windows;
using NotaryPro.Application.Workspace;
using NotaryPro.Desktop.ViewModels;
using NotaryPro.Infrastructure.Clock;
using NotaryPro.Infrastructure.InMemory;

namespace NotaryPro.Desktop;

public partial class App : System.Windows.Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            // The first UI milestone intentionally uses volatile repositories only.
            // Real office data must not be entered until encryption is wired and tested.
            var files = new InMemoryOfficeFileRepository();
            var movements = new InMemoryCashMovementRepository();
            var parties = new InMemoryOfficePartyRepository();
            var clock = new SystemClock();
            var service = new OfficeWorkspaceService(files, movements, clock);
            var partyService = new OfficePartyService(files, parties, clock);
            var viewModel = new MainWindowViewModel(service, partyService);

            await viewModel.InitializeAsync();

            var window = new MainWindow
            {
                DataContext = viewModel
            };

            MainWindow = window;
            window.Show();
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                $"تعذر تشغيل النسخة التجريبية.\n{exception.Message}",
                "ComptaOPN",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            Shutdown(-1);
        }
    }
}
