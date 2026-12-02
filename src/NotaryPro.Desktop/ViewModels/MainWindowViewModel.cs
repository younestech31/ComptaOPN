using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Input;
using NotaryPro.Application.Workspace;
using NotaryPro.Application.Workspace.Requests;
using NotaryPro.Domain.Files;
using NotaryPro.Domain.Parties;
using NotaryPro.Domain.Treasury;
using NotaryPro.Domain.ValueObjects;

namespace NotaryPro.Desktop.ViewModels;

public sealed class MainWindowViewModel : ObservableObject
{
    private readonly IOfficeWorkspaceService _workspace;
    private readonly IOfficePartyService _partyService;
    private readonly IOpnLedgerService _opnLedger;
    private readonly ISdcLedgerService _sdcLedger;
    private readonly ICollectionView _filesView;
    private string _newFileReference = string.Empty;
    private string _newFileTitle = string.Empty;
    private DateTime? _newFileDate = DateTime.Today;
    private Guid? _selectedMovementFileId;
    private MovementKind _selectedMovementKind = MovementKind.Receipt;
    private PaymentMethod _selectedPaymentMethod = PaymentMethod.Cash;
    private FundPool _selectedFundPool = FundPool.Office;
    private OfficePartyRole _selectedPartyRole = OfficePartyRole.Other;
    private string _movementAmountText = string.Empty;
    private string _movementReference = string.Empty;
    private string _movementNotes = string.Empty;
    private DateTime? _movementDate = DateTime.Today;
    private string _partyFullName = string.Empty;
    private string _fileSearchText = string.Empty;
    private Guid? _selectedMovementId;
    private string _settlementNoteText = string.Empty;
    private string _statusMessage = "جارٍ الاتصال بقاعدة البيانات المحلية...";
    private int _totalFiles;
    private int _openFiles;
    private int _totalMovements;
    private string _opnAmountText = string.Empty;
    private string _opnReference = string.Empty;
    private string _opnNotes = string.Empty;
    private DateTime? _opnDate = DateTime.Today;
    private LedgerDirection _selectedOpnDirection = LedgerDirection.Receipt;
    private Guid? _selectedOpnEntryId;
    private string _opnEvidenceReference = string.Empty;
    private string _opnBalanceText = "0.00";
    private string _sdcAmountText = string.Empty;
    private string _sdcReference = string.Empty;
    private string _sdcNotes = string.Empty;
    private DateTime? _sdcDate = DateTime.Today;
    private LedgerDirection _selectedSdcDirection = LedgerDirection.Receipt;
    private Guid? _selectedSdcEntryId;
    private string _sdcEvidenceReference = string.Empty;
    private string _sdcBalanceText = "0.00";

    public MainWindowViewModel(
        IOfficeWorkspaceService workspace,
        IOfficePartyService partyService,
        IOpnLedgerService opnLedger,
        ISdcLedgerService sdcLedger)
    {
        _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        _partyService = partyService ?? throw new ArgumentNullException(nameof(partyService));
        _opnLedger = opnLedger ?? throw new ArgumentNullException(nameof(opnLedger));
        _sdcLedger = sdcLedger ?? throw new ArgumentNullException(nameof(sdcLedger));

        CreateFileCommand = new AsyncRelayCommand(CreateFileAsync);
        RegisterMovementCommand = new AsyncRelayCommand(RegisterMovementAsync);
        AddPartyCommand = new AsyncRelayCommand(AddPartyAsync);
        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        CloseSelectedFileCommand = new AsyncRelayCommand(CloseSelectedFileAsync, CanCloseSelectedFile);
        ArchiveSelectedFileCommand = new AsyncRelayCommand(ArchiveSelectedFileAsync, CanArchiveSelectedFile);
        ConfirmSettlementCommand = new AsyncRelayCommand(ConfirmSettlementAsync, CanSettleSelectedMovement);
        RejectSettlementCommand = new AsyncRelayCommand(RejectSettlementAsync, CanSettleSelectedMovement);
        RegisterOpnEntryCommand = new AsyncRelayCommand(RegisterOpnEntryAsync);
        PostSelectedOpnEntryCommand = new AsyncRelayCommand(PostSelectedOpnEntryAsync, CanPostSelectedOpnEntry);
        RegisterSdcEntryCommand = new AsyncRelayCommand(RegisterSdcEntryAsync);
        PostSelectedSdcEntryCommand = new AsyncRelayCommand(PostSelectedSdcEntryAsync, CanPostSelectedSdcEntry);
        _filesView = new ListCollectionView(Files);
        _filesView.Filter = FilterFile;

        MovementKindOptions =
        [
            new ChoiceItem<MovementKind>(MovementKind.Receipt, "مقبوض"),
            new ChoiceItem<MovementKind>(MovementKind.Expense, "مصروف")
        ];

        PaymentMethodOptions =
        [
            new ChoiceItem<PaymentMethod>(PaymentMethod.Cash, "نقداً"),
            new ChoiceItem<PaymentMethod>(PaymentMethod.BankTransfer, "تحويل"),
            new ChoiceItem<PaymentMethod>(PaymentMethod.Cheque, "شيك"),
            new ChoiceItem<PaymentMethod>(PaymentMethod.CertifiedCheque, "شيك مصادق عليه"),
            new ChoiceItem<PaymentMethod>(PaymentMethod.Card, "بطاقة"),
            new ChoiceItem<PaymentMethod>(PaymentMethod.Other, "أخرى")
        ];

        FundPoolOptions =
        [
            new ChoiceItem<FundPool>(FundPool.Office, "أموال المكتب"),
            new ChoiceItem<FundPool>(FundPool.ThirdParty, "أموال الغير / الأمانات")
        ];

        PartyRoleOptions =
        [
            new ChoiceItem<OfficePartyRole>(OfficePartyRole.Buyer, "مشتري"),
            new ChoiceItem<OfficePartyRole>(OfficePartyRole.Seller, "بائع"),
            new ChoiceItem<OfficePartyRole>(OfficePartyRole.Applicant, "طالب"),
            new ChoiceItem<OfficePartyRole>(OfficePartyRole.Representative, "ممثل"),
            new ChoiceItem<OfficePartyRole>(OfficePartyRole.Other, "طرف آخر")
        ];

        OpnDirectionOptions =
        [
            new ChoiceItem<LedgerDirection>(LedgerDirection.Receipt, "قبض"),
            new ChoiceItem<LedgerDirection>(LedgerDirection.Disbursement, "دفع")
        ];
    }

    public ObservableCollection<OfficeFileRow> Files { get; } = [];
    public ObservableCollection<MovementRow> Movements { get; } = [];
    public ObservableCollection<PartyRow> Parties { get; } = [];
    public ObservableCollection<OpnLedgerRow> OpnEntries { get; } = [];
    public ObservableCollection<SdcLedgerRow> SdcEntries { get; } = [];
    public ICollectionView FilesView => _filesView;

    public IReadOnlyList<ChoiceItem<MovementKind>> MovementKindOptions { get; }
    public IReadOnlyList<ChoiceItem<PaymentMethod>> PaymentMethodOptions { get; }
    public IReadOnlyList<ChoiceItem<FundPool>> FundPoolOptions { get; }
    public IReadOnlyList<ChoiceItem<OfficePartyRole>> PartyRoleOptions { get; }
    public IReadOnlyList<ChoiceItem<LedgerDirection>> OpnDirectionOptions { get; }

    public ICommand CreateFileCommand { get; }
    public ICommand RegisterMovementCommand { get; }
    public ICommand AddPartyCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand CloseSelectedFileCommand { get; }
    public ICommand ArchiveSelectedFileCommand { get; }
    public ICommand ConfirmSettlementCommand { get; }
    public ICommand RejectSettlementCommand { get; }
    public ICommand RegisterOpnEntryCommand { get; }
    public ICommand PostSelectedOpnEntryCommand { get; }
    public ICommand RegisterSdcEntryCommand { get; }
    public ICommand PostSelectedSdcEntryCommand { get; }

    public string NewFileReference
    {
        get => _newFileReference;
        set => SetProperty(ref _newFileReference, value);
    }

    public string NewFileTitle
    {
        get => _newFileTitle;
        set => SetProperty(ref _newFileTitle, value);
    }

    public DateTime? NewFileDate
    {
        get => _newFileDate;
        set => SetProperty(ref _newFileDate, value);
    }

    public Guid? SelectedMovementFileId
    {
        get => _selectedMovementFileId;
        set
        {
            if (SetProperty(ref _selectedMovementFileId, value))
            {
                (CloseSelectedFileCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
                (ArchiveSelectedFileCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
            }
        }
    }

    public string FileSearchText
    {
        get => _fileSearchText;
        set
        {
            if (SetProperty(ref _fileSearchText, value))
            {
                _filesView.Refresh();
            }
        }
    }

    public Guid? SelectedMovementId
    {
        get => _selectedMovementId;
        set
        {
            if (SetProperty(ref _selectedMovementId, value))
            {
                (ConfirmSettlementCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
                (RejectSettlementCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
            }
        }
    }

    public string SettlementNoteText
    {
        get => _settlementNoteText;
        set => SetProperty(ref _settlementNoteText, value);
    }

    public string OpnAmountText
    {
        get => _opnAmountText;
        set => SetProperty(ref _opnAmountText, value);
    }

    public string OpnReference
    {
        get => _opnReference;
        set => SetProperty(ref _opnReference, value);
    }

    public string OpnNotes
    {
        get => _opnNotes;
        set => SetProperty(ref _opnNotes, value);
    }

    public DateTime? OpnDate
    {
        get => _opnDate;
        set => SetProperty(ref _opnDate, value);
    }

    public LedgerDirection SelectedOpnDirection
    {
        get => _selectedOpnDirection;
        set => SetProperty(ref _selectedOpnDirection, value);
    }

    public Guid? SelectedOpnEntryId
    {
        get => _selectedOpnEntryId;
        set
        {
            if (SetProperty(ref _selectedOpnEntryId, value))
                (PostSelectedOpnEntryCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
        }
    }

    public string OpnEvidenceReference
    {
        get => _opnEvidenceReference;
        set => SetProperty(ref _opnEvidenceReference, value);
    }

    public string OpnBalanceText
    {
        get => _opnBalanceText;
        private set => SetProperty(ref _opnBalanceText, value);
    }

    public string SdcAmountText
    {
        get => _sdcAmountText;
        set => SetProperty(ref _sdcAmountText, value);
    }

    public string SdcReference
    {
        get => _sdcReference;
        set => SetProperty(ref _sdcReference, value);
    }

    public string SdcNotes
    {
        get => _sdcNotes;
        set => SetProperty(ref _sdcNotes, value);
    }

    public DateTime? SdcDate
    {
        get => _sdcDate;
        set => SetProperty(ref _sdcDate, value);
    }

    public LedgerDirection SelectedSdcDirection
    {
        get => _selectedSdcDirection;
        set => SetProperty(ref _selectedSdcDirection, value);
    }

    public Guid? SelectedSdcEntryId
    {
        get => _selectedSdcEntryId;
        set
        {
            if (SetProperty(ref _selectedSdcEntryId, value))
                (PostSelectedSdcEntryCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
        }
    }

    public string SdcEvidenceReference
    {
        get => _sdcEvidenceReference;
        set => SetProperty(ref _sdcEvidenceReference, value);
    }

    public string SdcBalanceText
    {
        get => _sdcBalanceText;
        private set => SetProperty(ref _sdcBalanceText, value);
    }

    public MovementKind SelectedMovementKind
    {
        get => _selectedMovementKind;
        set => SetProperty(ref _selectedMovementKind, value);
    }

    public PaymentMethod SelectedPaymentMethod
    {
        get => _selectedPaymentMethod;
        set => SetProperty(ref _selectedPaymentMethod, value);
    }

    public FundPool SelectedFundPool
    {
        get => _selectedFundPool;
        set => SetProperty(ref _selectedFundPool, value);
    }

    public OfficePartyRole SelectedPartyRole
    {
        get => _selectedPartyRole;
        set => SetProperty(ref _selectedPartyRole, value);
    }

    public string MovementAmountText
    {
        get => _movementAmountText;
        set => SetProperty(ref _movementAmountText, value);
    }

    public string MovementReference
    {
        get => _movementReference;
        set => SetProperty(ref _movementReference, value);
    }

    public string MovementNotes
    {
        get => _movementNotes;
        set => SetProperty(ref _movementNotes, value);
    }

    public DateTime? MovementDate
    {
        get => _movementDate;
        set => SetProperty(ref _movementDate, value);
    }

    public string PartyFullName
    {
        get => _partyFullName;
        set => SetProperty(ref _partyFullName, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public int TotalFiles
    {
        get => _totalFiles;
        private set => SetProperty(ref _totalFiles, value);
    }

    public int OpenFiles
    {
        get => _openFiles;
        private set => SetProperty(ref _openFiles, value);
    }

    public void ReportBackupStatus(string message)
    {
        StatusMessage = message;
    }

    public int TotalMovements
    {
        get => _totalMovements;
        private set => SetProperty(ref _totalMovements, value);
    }

    public async Task InitializeAsync()
    {
        await RefreshAsync();
        StatusMessage = "تم فتح قاعدة البيانات المحلية المشفّرة. تُحفظ التغييرات على هذا الجهاز.";
    }

    private async Task RegisterOpnEntryAsync()
    {
        try
        {
            if (OpnDate is null)
            {
                StatusMessage = "حدد تاريخ حركة حساب OPN.";
                return;
            }

            if (!MoneyInputParser.TryParsePositiveDinars(OpnAmountText, out var amount))
            {
                StatusMessage = "أدخل مبلغاً موجباً صحيحاً بمنزلتين عشريتين كحد أقصى.";
                return;
            }

            var entry = await _opnLedger.RegisterPendingAsync(
                SelectedOpnDirection,
                Money.FromDinars(amount),
                DateOnly.FromDateTime(OpnDate.Value),
                OpnReference,
                OpnNotes);

            OpnAmountText = string.Empty;
            OpnReference = string.Empty;
            OpnNotes = string.Empty;
            await RefreshAsync();
            SelectedOpnEntryId = entry.Id;
            StatusMessage = "سُجلت حركة OPN بانتظار مرجع الإثبات؛ لم تدخل في الرصيد بعد.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تسجيل حركة OPN: {exception.Message}";
        }
    }

    private bool CanPostSelectedOpnEntry() =>
        SelectedOpnEntryId is Guid id
        && OpnEntries.Any(entry => entry.Id == id && entry.StatusLabel == "قيد الإثبات");

    private async Task PostSelectedOpnEntryAsync()
    {
        if (SelectedOpnEntryId is not Guid id)
        {
            StatusMessage = "اختر حركة OPN من الجدول أولاً.";
            return;
        }

        try
        {
            await _opnLedger.PostAsync(id, OpnEvidenceReference);
            OpnEvidenceReference = string.Empty;
            await RefreshAsync();
            StatusMessage = "تم ترحيل حركة OPN بعد تسجيل مرجع الإثبات وإعادة احتساب الرصيد.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر ترحيل حركة OPN: {exception.Message}";
        }
    }

    private async Task RegisterSdcEntryAsync()
    {
        try
        {
            if (SdcDate is null)
            {
                StatusMessage = "حدد تاريخ حركة حساب SDC.";
                return;
            }

            if (!MoneyInputParser.TryParsePositiveDinars(SdcAmountText, out var amount))
            {
                StatusMessage = "أدخل مبلغاً موجباً صحيحاً بمنزلتين عشريتين كحد أقصى.";
                return;
            }

            var entry = await _sdcLedger.RegisterPendingAsync(
                SelectedSdcDirection,
                Money.FromDinars(amount),
                DateOnly.FromDateTime(SdcDate.Value),
                SdcReference,
                SdcNotes);

            SdcAmountText = string.Empty;
            SdcReference = string.Empty;
            SdcNotes = string.Empty;
            await RefreshAsync();
            SelectedSdcEntryId = entry.Id;
            StatusMessage = "سُجلت حركة SDC قيد الإثبات؛ لا تدخل في الرصيد حتى يثبت القيد الفعلي في كشف الحساب.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تسجيل حركة SDC: {exception.Message}";
        }
    }

    private bool CanPostSelectedSdcEntry() =>
        SelectedSdcEntryId is Guid id
        && SdcEntries.Any(entry => entry.Id == id && entry.StatusLabel == "قيد الإثبات");

    private async Task PostSelectedSdcEntryAsync()
    {
        if (SelectedSdcEntryId is not Guid id)
        {
            StatusMessage = "اختر حركة SDC من الجدول أولاً.";
            return;
        }

        try
        {
            await _sdcLedger.PostAsync(id, SdcEvidenceReference);
            SdcEvidenceReference = string.Empty;
            await RefreshAsync();
            StatusMessage = "تم ترحيل حركة SDC بعد إدخال مرجع إثبات القيد الفعلي في كشف الحساب.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر ترحيل حركة SDC: {exception.Message}";
        }
    }

    private async Task CreateFileAsync()
    {
        try
        {
            if (NewFileDate is null)
            {
                StatusMessage = "يرجى تحديد تاريخ فتح الملف.";
                return;
            }

            var file = await _workspace.CreateFileAsync(
                new CreateOfficeFileRequest(
                    NewFileReference,
                    NewFileTitle,
                    DateOnly.FromDateTime(NewFileDate.Value)));

            NewFileReference = string.Empty;
            NewFileTitle = string.Empty;
            await RefreshAsync();
            SelectedMovementFileId = file.Id;
            StatusMessage = $"تمت إضافة الملف {file.Reference} وحفظه محلياً.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر إضافة الملف: {exception.Message}";
        }
    }

    private bool FilterFile(object item)
    {
        if (item is not OfficeFileRow file)
            return false;

        var query = FileSearchText.Trim();
        if (query.Length == 0)
            return true;

        return file.Reference.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || file.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase);
    }

    private bool CanCloseSelectedFile() =>
        SelectedMovementFileId is Guid id
        && Files.Any(file => file.Id == id && file.StatusLabel == "مفتوح");

    private bool CanArchiveSelectedFile() =>
        SelectedMovementFileId is Guid id
        && Files.Any(file => file.Id == id && file.StatusLabel == "مغلق");

    private async Task CloseSelectedFileAsync()
    {
        if (SelectedMovementFileId is not Guid id)
        {
            StatusMessage = "اختر ملفاً أولاً.";
            return;
        }

        try
        {
            var file = await _workspace.CloseFileAsync(id);
            await RefreshAsync();
            StatusMessage = $"تم غلق الملف {file.Reference}.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر غلق الملف: {exception.Message}";
        }
    }

    private async Task ArchiveSelectedFileAsync()
    {
        if (SelectedMovementFileId is not Guid id)
        {
            StatusMessage = "اختر ملفاً أولاً.";
            return;
        }

        try
        {
            var file = await _workspace.ArchiveFileAsync(id);
            await RefreshAsync();
            StatusMessage = $"تمت أرشفة الملف {file.Reference}.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذرت أرشفة الملف: {exception.Message}";
        }
    }

    private async Task RegisterMovementAsync()
    {
        try
        {
            if (SelectedMovementFileId is null)
            {
                StatusMessage = "اختر الملف المرتبط بالحركة.";
                return;
            }

            if (MovementDate is null)
            {
                StatusMessage = "حدد تاريخ الحركة.";
                return;
            }

            if (!MoneyInputParser.TryParsePositiveDinars(MovementAmountText, out var amount))
            {
                StatusMessage = "أدخل مبلغاً موجباً بمنزلتين عشريتين كحد أقصى، دون فواصل آلاف. مثال: 1250,50 أو 1250.50.";
                return;
            }

            var movement = await _workspace.RegisterMovementAsync(
                new RegisterCashMovementRequest(
                    SelectedMovementFileId.Value,
                    SelectedMovementKind,
                    SelectedPaymentMethod,
                    SelectedFundPool,
                    amount,
                    DateOnly.FromDateTime(MovementDate.Value),
                    MovementReference,
                    MovementNotes));

            MovementAmountText = string.Empty;
            MovementReference = string.Empty;
            MovementNotes = string.Empty;
            await RefreshAsync();
            StatusMessage = $"تم تسجيل الحركة {movement.Id.ToString("N")[..8]} كإدخال غير مؤكد.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تسجيل الحركة: {exception.Message}";
        }
    }

    private bool CanSettleSelectedMovement() =>
        SelectedMovementId is Guid id
        && Movements.Any(movement => movement.Id == id && movement.SettlementStatusLabel == "مسجل وغير مؤكد");

    private async Task ConfirmSettlementAsync()
    {
        if (SelectedMovementId is not Guid id)
        {
            StatusMessage = "اختر حركة من الجدول أولاً.";
            return;
        }

        try
        {
            var movement = await _workspace.ConfirmSettlementAsync(id, SettlementNoteText);
            SettlementNoteText = string.Empty;
            await RefreshAsync();
            StatusMessage = $"تم تأكيد الحركة يدوياً. مرجع الإثبات: {movement.SettlementNote}";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر تأكيد الحركة: {exception.Message}";
        }
    }

    private async Task RejectSettlementAsync()
    {
        if (SelectedMovementId is not Guid id)
        {
            StatusMessage = "اختر حركة من الجدول أولاً.";
            return;
        }

        try
        {
            var movement = await _workspace.RejectSettlementAsync(id, SettlementNoteText);
            SettlementNoteText = string.Empty;
            await RefreshAsync();
            StatusMessage = $"تم رفض تسوية الحركة. السبب: {movement.SettlementNote}";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر رفض التسوية: {exception.Message}";
        }
    }

    private async Task AddPartyAsync()
    {
        try
        {
            if (SelectedMovementFileId is null)
            {
                StatusMessage = "اختر الملف الذي تريد ربط الطرف به.";
                return;
            }

            var party = await _partyService.AddPartyAsync(
                new AddOfficePartyRequest(
                    SelectedMovementFileId.Value,
                    PartyFullName,
                    SelectedPartyRole));

            PartyFullName = string.Empty;
            await RefreshAsync();
            StatusMessage = $"تمت إضافة الطرف {party.FullName} إلى الملف {party.OfficeFileReference}.";
        }
        catch (Exception exception)
        {
            StatusMessage = $"تعذر إضافة الطرف: {exception.Message}";
        }
    }

    private async Task RefreshAsync()
    {
        var files = await _workspace.GetFilesAsync();
        var movements = await _workspace.GetRecentMovementsAsync(30);
        var parties = await _partyService.GetPartiesAsync();
        var dashboard = await _workspace.GetDashboardAsync();
        var opnEntries = await _opnLedger.ListRecentAsync(30);
        var opnBalance = await _opnLedger.GetPostedBalanceAsync();
        var sdcEntries = await _sdcLedger.ListRecentAsync(30);
        var sdcBalance = await _sdcLedger.GetPostedBalanceAsync();

        Files.Clear();
        foreach (var file in files)
        {
            Files.Add(new OfficeFileRow(
                file.Id,
                file.Reference,
                file.Title,
                file.OpenedOn.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                file.Status switch
                {
                    OfficeFileStatus.Open => "مفتوح",
                    OfficeFileStatus.Closed => "مغلق",
                    OfficeFileStatus.Archived => "مؤرشف",
                    _ => "غير معروف"
                }));
        }

        Movements.Clear();
        foreach (var movement in movements)
        {
            Movements.Add(new MovementRow(
                movement.Id,
                movement.OccurredOn.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                movement.OfficeFileReference,
                movement.Kind == MovementKind.Receipt ? "مقبوض" : "مصروف",
                GetPaymentMethodLabel(movement.PaymentMethod),
                GetFundPoolLabel(movement.FundPool),
                movement.Amount.ToDinars().ToString("N2", CultureInfo.GetCultureInfo("fr-FR")),
                movement.Reference ?? "—",
                movement.Notes ?? "—",
                GetSettlementStatusLabel(movement.SettlementStatus),
                movement.SettlementNote ?? "—"));
        }

        if (SelectedMovementId is null || Movements.All(movement => movement.Id != SelectedMovementId))
        {
            SelectedMovementId = Movements.FirstOrDefault()?.Id;
        }
        (ConfirmSettlementCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
        (RejectSettlementCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();

        OpnEntries.Clear();
        foreach (var entry in opnEntries)
        {
            OpnEntries.Add(new OpnLedgerRow(
                entry.Id,
                entry.OccurredOn.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                entry.Direction == LedgerDirection.Receipt ? "قبض" : "دفع",
                entry.Amount.ToDinars().ToString("N2", CultureInfo.GetCultureInfo("fr-FR")),
                entry.Reference ?? "—",
                entry.EvidenceReference ?? "—",
                entry.Status == LedgerEntryStatus.Posted ? "مرحّل" : "قيد الإثبات"));
        }

        if (SelectedOpnEntryId is null || OpnEntries.All(entry => entry.Id != SelectedOpnEntryId))
            SelectedOpnEntryId = OpnEntries.FirstOrDefault()?.Id;
        OpnBalanceText = opnBalance.ToDinars().ToString("N2", CultureInfo.GetCultureInfo("fr-FR"));
        (PostSelectedOpnEntryCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();

        SdcEntries.Clear();
        foreach (var entry in sdcEntries)
        {
            SdcEntries.Add(new SdcLedgerRow(
                entry.Id,
                entry.OccurredOn.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                entry.Direction == LedgerDirection.Receipt ? "قبض" : "دفع",
                entry.Amount.ToDinars().ToString("N2", CultureInfo.GetCultureInfo("fr-FR")),
                entry.Reference ?? "—",
                entry.EvidenceReference ?? "—",
                entry.Status == LedgerEntryStatus.Posted ? "مرحّل" : "قيد الإثبات"));
        }

        if (SelectedSdcEntryId is null || SdcEntries.All(entry => entry.Id != SelectedSdcEntryId))
            SelectedSdcEntryId = SdcEntries.FirstOrDefault()?.Id;
        SdcBalanceText = sdcBalance.ToDinars().ToString("N2", CultureInfo.GetCultureInfo("fr-FR"));
        (PostSelectedSdcEntryCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();

        Parties.Clear();
        foreach (var party in parties)
        {
            Parties.Add(new PartyRow(
                party.OfficeFileReference,
                party.FullName,
                GetPartyRoleLabel(party.Role)));
        }

        TotalFiles = dashboard.TotalFiles;
        OpenFiles = dashboard.OpenFiles;
        TotalMovements = dashboard.TotalMovements;

        if (SelectedMovementFileId is null || Files.All(file => file.Id != SelectedMovementFileId))
        {
            SelectedMovementFileId = Files.FirstOrDefault()?.Id;
        }

        (CloseSelectedFileCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
        (ArchiveSelectedFileCommand as AsyncRelayCommand)?.NotifyCanExecuteChanged();
        _filesView.Refresh();
    }

    private static string GetSettlementStatusLabel(MovementSettlementStatus status) =>
        status switch
        {
            MovementSettlementStatus.Pending => "مسجل وغير مؤكد",
            MovementSettlementStatus.Confirmed => "مؤكد يدوياً",
            MovementSettlementStatus.Rejected => "مرفوض",
            _ => "غير معروف"
        };

    private static string GetFundPoolLabel(FundPool fundPool) =>
        fundPool switch
        {
            FundPool.Office => "أموال المكتب",
            FundPool.ThirdParty => "أموال الغير",
            _ => "غير محدد"
        };

    private static string GetPartyRoleLabel(OfficePartyRole role) =>
        role switch
        {
            OfficePartyRole.Buyer => "مشتري",
            OfficePartyRole.Seller => "بائع",
            OfficePartyRole.Applicant => "طالب",
            OfficePartyRole.Representative => "ممثل",
            OfficePartyRole.Other => "طرف آخر",
            _ => "غير محدد"
        };

    private static string GetPaymentMethodLabel(PaymentMethod paymentMethod) =>
        paymentMethod switch
        {
            PaymentMethod.Cash => "نقداً",
            PaymentMethod.BankTransfer => "تحويل",
            PaymentMethod.Cheque => "شيك",
            PaymentMethod.CertifiedCheque => "شيك مصادق عليه",
            PaymentMethod.Card => "بطاقة",
            PaymentMethod.Other => "أخرى",
            _ => "غير محدد"
        };
}

public sealed record ChoiceItem<T>(T Value, string Label);
public sealed record OfficeFileRow(Guid Id, string Reference, string Title, string OpenedOnText, string StatusLabel);
public sealed record MovementRow(Guid Id, string OccurredOnText, string OfficeFileReference, string KindLabel, string PaymentMethodLabel, string FundPoolLabel, string AmountText, string DocumentReference, string Notes, string SettlementStatusLabel, string SettlementNote);
public sealed record PartyRow(string OfficeFileReference, string FullName, string RoleLabel);
public sealed record OpnLedgerRow(Guid Id, string OccurredOnText, string DirectionLabel, string AmountText, string Reference, string EvidenceReference, string StatusLabel);
public sealed record SdcLedgerRow(Guid Id, string OccurredOnText, string DirectionLabel, string AmountText, string Reference, string EvidenceReference, string StatusLabel);
