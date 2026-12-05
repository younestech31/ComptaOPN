using System.Collections.ObjectModel;
using NotaryPro.Application.Abstractions;

// Namespace retained for source compatibility with the Windows view and code-behind.
// This assembly references no WPF types. ICommand is part of System.ObjectModel.
namespace NotaryPro.Desktop.ViewModels;

public interface IWorkspaceFileView
{
    object Items { get; }
    void Refresh();
}

public interface IWorkspacePlatform
{
    IWorkspaceFileView CreateFilesView(ObservableCollection<OfficeFileRow> files, Predicate<object> filter);
    bool PrintPromoterPaymentReport(PromoterPaymentReportSnapshot report);
}

public sealed class PortableWorkspacePlatform : IWorkspacePlatform
{
    public IWorkspaceFileView CreateFilesView(ObservableCollection<OfficeFileRow> files, Predicate<object> filter) =>
        new PortableFileView(files, filter);

    public bool PrintPromoterPaymentReport(PromoterPaymentReportSnapshot report) =>
        throw new NotSupportedException(
            "طباعة WPF ليست متاحة في هذا المضيف. لم تُثبت مطابقة طباعة المتصفح بعد؛ لم يُرسل أي تقرير إلى الطابعة.");

    private sealed class PortableFileView(
        ObservableCollection<OfficeFileRow> files,
        Predicate<object> filter) : IWorkspaceFileView
    {
        private readonly ObservableCollection<OfficeFileRow> _visible = [];
        public object Items => _visible;
        public void Refresh()
        {
            _visible.Clear();
            foreach (var file in files.Where(file => filter(file))) _visible.Add(file);
        }
    }
}
