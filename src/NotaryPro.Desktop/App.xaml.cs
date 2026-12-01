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
            var files = new InMemoryOfficeFileRepository();
            var movements = new InMemoryCashMovementRepository();
            var parties = new InMemoryOfficePartyRepository();
            var clock = new SystemClock();

            var workspace = new OfficeWorkspaceService(files, movements, clock);
            var partyService = new OfficePartyService(files, parties, clock);
            var viewModel = new MainWindowViewModel(workspace, partyService);

            await viewModel.InitializeAsync();

            var window = new MainWindow { DataContext = viewModel };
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
