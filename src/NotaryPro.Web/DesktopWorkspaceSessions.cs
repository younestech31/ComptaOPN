using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using NotaryPro.Desktop.ViewModels;

namespace NotaryPro.Web;

// Bounded, per-browser presentation state. Financial records remain in the shared encrypted database.
public sealed class DesktopWorkspaceSessions(WebDatabaseSession database)
{
    private readonly object _sync = new();
    private readonly Dictionary<string, Workspace> _workspaces = [];
    private static readonly JsonSerializerOptions InputJson = new()
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };
    private static readonly PropertyInfo[] Properties = typeof(MainWindowViewModel).GetProperties();
    private static readonly Dictionary<string, PropertyInfo> Inputs = ReadContractNames("editableProperties")
        .ToDictionary(name => name, name => Properties.Single(property => property.Name == name
            && property.SetMethod?.IsPublic == true));
    private static readonly HashSet<string> Commands = ReadContractNames("commands").ToHashSet(StringComparer.Ordinal);

    // Never mark these as implemented merely because a button was rendered.
    public static readonly string[] UnverifiedPlatformActions =
        ["CreateBackup_Click", "RestoreBackup_Click", "PrintPromoterPaymentReportCommand"];

    public async Task<object> DispatchAsync(string browserId, DesktopAction? action, CancellationToken token)
    {
        Workspace workspace;
        lock (_sync)
        {
            foreach (var key in _workspaces.Where(pair => pair.Value.ExpiresAt <= DateTimeOffset.UtcNow)
                .Select(pair => pair.Key).ToArray()) _workspaces.Remove(key);
            if (!_workspaces.TryGetValue(browserId, out workspace!))
            {
                if (_workspaces.Count >= 8)
                    throw new InvalidOperationException("Too many open browser workspaces. Sign out of an old session first.");
                workspace = new Workspace(DesktopWorkspaceFactory.Create(database.Database));
                _workspaces.Add(browserId, workspace);
            }
        }
        await workspace.Gate.WaitAsync(token);
        try
        {
            if (!workspace.Initialized)
            {
                await workspace.ViewModel.InitializeAsync();
                workspace.Initialized = true;
            }
            else if (action is null)
            {
                // Reconciliation after a network failure must read the real database, not return a stale VM cache.
                workspace.Revision++;
                await ((AsyncRelayCommand)workspace.ViewModel.RefreshCommand).ExecuteAsync();
            }
            if (action is not null)
            {
                if (action.Revision != workspace.Revision)
                    throw new InvalidOperationException("Stale desktop state. Refresh before retrying; no command was executed.");
                if (action.Command is not null && (!Commands.Contains(action.Command)
                    || UnverifiedPlatformActions.Contains(action.Command)))
                    throw new ArgumentException("Unknown or unsupported desktop command.");

                // Convert/validate the entire patch BEFORE touching the ViewModel. No arbitrary reflection access.
                var patch = new List<(PropertyInfo Property, object? Value)>();
                foreach (var (name, value) in action.Inputs ?? [])
                {
                    if (!Inputs.TryGetValue(name, out var property))
                        throw new ArgumentException("This property is not an editable XAML binding.");
                    try
                    {
                        patch.Add((property, property.PropertyType == typeof(string) && value.ValueKind == JsonValueKind.Null
                            ? string.Empty : JsonSerializer.Deserialize(value.GetRawText(), property.PropertyType, InputJson)));
                    }
                    catch (JsonException) { throw new ArgumentException("Invalid binding value."); }
                }
                // Consume the revision before executing: an uncertain response must not allow replaying a write.
                workspace.Revision++;
                foreach (var (property, value) in patch) property.SetValue(workspace.ViewModel, value);
                if (action.Command is not null)
                {
                    var command = (AsyncRelayCommand)Properties.Single(property => property.Name == action.Command)
                        .GetValue(workspace.ViewModel)!;
                    if (!command.CanExecute(null))
                        throw new InvalidOperationException("The desktop command is disabled in this state.");
                    // Await the SAME command body that ICommand executes in WPF. No web rewrite of workflow rules.
                    await command.ExecuteAsync();
                }
            }
            return new
            {
                revision = workspace.Revision,
                values = Properties.Where(property => !typeof(System.Windows.Input.ICommand).IsAssignableFrom(property.PropertyType))
                    .ToDictionary(property => property.Name, property => property.GetValue(workspace.ViewModel)),
                commands = Commands.ToDictionary(name => name, name => !UnverifiedPlatformActions.Contains(name)
                    && ((AsyncRelayCommand)Properties.Single(property => property.Name == name).GetValue(workspace.ViewModel)!).CanExecute(null)),
                nullableInputs = Inputs.Values.Where(property => Nullable.GetUnderlyingType(property.PropertyType) is not null)
                    .Select(property => property.Name).ToArray(),
                unverifiedPlatformActions = UnverifiedPlatformActions,
                parityVerified = false
            };
        }
        finally { workspace.Gate.Release(); }
    }

    public void Remove(string browserId)
    {
        lock (_sync) _workspaces.Remove(browserId);
    }

    private static string[] ReadContractNames(string key)
    {
        using var stream = typeof(DesktopWorkspaceSessions).Assembly.GetManifestResourceStream("DesktopContract.json")
            ?? throw new InvalidOperationException("The embedded WPF contract is missing.");
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.GetProperty("inventory").GetProperty(key).EnumerateArray()
            .Select(value => value.GetString()!).ToArray();
    }

    private sealed class Workspace(MainWindowViewModel viewModel)
    {
        public MainWindowViewModel ViewModel { get; } = viewModel;
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public DateTimeOffset ExpiresAt { get; } = DateTimeOffset.UtcNow.AddMinutes(30);
        public bool Initialized { get; set; }
        public long Revision { get; set; }
    }
}

public sealed record DesktopAction(long Revision, Dictionary<string, JsonElement>? Inputs, string? Command);
