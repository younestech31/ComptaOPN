using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using NotaryPro.Application.Abstractions;
using NotaryPro.Desktop.ViewModels;

namespace NotaryPro.Desktop;

// Preserve the original Windows ListCollectionView and native print dialog.
public sealed class WpfWorkspacePlatform : IWorkspacePlatform
{
    public IWorkspaceFileView CreateFilesView(ObservableCollection<OfficeFileRow> files, Predicate<object> filter) =>
        new WpfFileView(files, filter);

    public bool PrintPromoterPaymentReport(PromoterPaymentReportSnapshot report) =>
        PromoterPaymentReportPrinter.Print(report);

    private sealed class WpfFileView : IWorkspaceFileView
    {
        private readonly ICollectionView _view;
        public WpfFileView(ObservableCollection<OfficeFileRow> files, Predicate<object> filter) =>
            _view = new ListCollectionView(files) { Filter = filter };
        public object Items => _view;
        public void Refresh() => _view.Refresh();
    }
}
