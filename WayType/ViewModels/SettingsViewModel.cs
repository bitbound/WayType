using System.Collections.ObjectModel;
using Avalonia.Threading;
using Microsoft.Extensions.Logging;
using WayType.Libraries.Core.Audio;
using WayType.Libraries.Core.Input;
using WayType.Libraries.Core.Platform;
using WayType.Libraries.Core.Settings;
using WayType.Libraries.Core.Speech;
using WayType.Libraries.Portal;
using WayType.Views;

namespace WayType.ViewModels;

public sealed partial class SettingsViewModel : ViewModelBase<SettingsView>
{
    private readonly ITextInputInjector _injector;
    private readonly IAudioCaptureDeviceEnumerator _devices;
    private readonly ISettingsService _settings;
    private readonly ISpeechToTextClient _speechToText;
    private readonly DesktopEntryInstaller _desktopEntry;
    private readonly IAutostartService _autostart;
    private readonly FileLoggerProvider _fileLogger;
    private readonly LogLevelSwitch _logLevel;

    [ObservableProperty]
    private bool _isPermissionGranted;

    [ObservableProperty]
    private bool _isProbingPermission;

    [ObservableProperty]
    private bool _isRequestingPermission;

    [ObservableProperty]
    private string? _permissionMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HotkeyDisplay))]
    private string _hotkey = AppSettings.DefaultHotkey;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HotkeyDisplay))]
    private bool _isCapturingHotkey;

    [ObservableProperty]
    private string? _hotkeyCaptureMessage;

    [ObservableProperty]
    private string _triggerModeName = "Tap";

    [ObservableProperty]
    private string _themeModeName = "System";

    [ObservableProperty]
    private int _historyItemsToKeep = 50;

    [ObservableProperty]
    private bool _keepRecordings = true;

    [ObservableProperty]
    private int _maximumRecordingSeconds = 120;

    [ObservableProperty]
    private float _silenceRmsThreshold = AppSettings.DefaultSilenceRmsThreshold;

    [ObservableProperty]
    private int _typingDelayMs = AppSettings.DefaultTypingDelayMs;

    [ObservableProperty]
    private bool _checkForUpdates = true;

    [ObservableProperty]
    private bool _startOnLogin;

    [ObservableProperty]
    private bool _debugLogging;

    [ObservableProperty]
    private ObservableCollection<DeviceOption> _deviceOptions = [];

    [ObservableProperty]
    private DeviceOption? _selectedDevice;

    [ObservableProperty]
    private string? _speechEndpoint;

    [ObservableProperty]
    private string? _speechApiKey;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpeechModelWarning))]
    [NotifyPropertyChangedFor(nameof(HasSpeechModelWarning))]
    private string? _speechModelId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpeechModelWarning))]
    [NotifyPropertyChangedFor(nameof(HasSpeechModelWarning))]
    private bool _modelSelectionEnabled = true;

    [ObservableProperty]
    private ObservableCollection<string> _speechModels = [];

    [ObservableProperty]
    private bool _isLoadingSpeechModels;

    [ObservableProperty]
    private string? _speechModelsMessage;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string? _saveMessage;

    [ObservableProperty]
    private string? _saveError;

    [ObservableProperty]
    private string? _shortcutMessage;

    private DispatcherTimer? _saveMessageTimer;

    public SettingsViewModel(
        ISettingsService settings,
        ITextInputInjector injector,
        IAudioCaptureDeviceEnumerator devices,
        ISpeechToTextClient speechToText,
        DesktopEntryInstaller desktopEntry,
        IAutostartService autostart,
        FileLoggerProvider fileLogger,
        LogLevelSwitch logLevel)
    {
        _settings = settings;
        _injector = injector;
        _devices = devices;
        _speechToText = speechToText;
        _desktopEntry = desktopEntry;
        _autostart = autostart;
        _fileLogger = fileLogger;
        _logLevel = logLevel;
    }

    public IReadOnlyList<string> ThemeModes { get; } = ["System", "Light", "Dark"];

    public IReadOnlyList<string> TriggerModes { get; } = ["Tap", "Press"];

    public string HotkeyDisplay => IsCapturingHotkey
        ? "Press the keys you want to use…"
        : Hotkey;

    public string LogFilePath => _fileLogger.LogFilePath;

    public string? SpeechModelWarning =>
        ModelSelectionEnabled && string.IsNullOrWhiteSpace(SpeechModelId)
            ? "Dictation needs a model. Type its id or load the list. If the server only serves one model, untick \"This server lists its models\"."
            : null;

    public bool HasSpeechModelWarning => !string.IsNullOrEmpty(SpeechModelWarning);

    protected override async Task OnInitializeAsync()
    {
        await base.OnInitializeAsync();

        LoadFromSettings();

        _ = ProbePermissionAsync();
        _ = LoadDevicesAsync();
    }

    [RelayCommand]
    private async Task ProbePermissionAsync()
    {
        IsProbingPermission = true;

        try
        {
            IsPermissionGranted = await _injector.ProbeGrantAsync();
            PermissionMessage = IsPermissionGranted
                ? null
                : "Text input permission has not been granted yet. WayType cannot type into other apps until it is.";
        }
        catch (Exception ex)
        {
            IsPermissionGranted = false;
            PermissionMessage = ex.Message;
        }
        finally
        {
            IsProbingPermission = false;
        }
    }

    [RelayCommand]
    private async Task RequestPermissionAsync()
    {
        IsRequestingPermission = true;

        try
        {
            IsPermissionGranted = await _injector.RequestGrantAsync();
            PermissionMessage = IsPermissionGranted ? "Permission granted." : "The permission request was declined.";
        }
        catch (Exception ex)
        {
            IsPermissionGranted = false;
            PermissionMessage = ex.Message;
        }
        finally
        {
            IsRequestingPermission = false;
        }
    }

    [RelayCommand]
    private async Task RevokePermissionAsync()
    {
        await _injector.RevokeGrantAsync();
        IsPermissionGranted = false;
        PermissionMessage = "Stored permission cleared.";
    }

    [RelayCommand]
    private void CreateShortcut()
    {
        ShortcutMessage = _desktopEntry.TryInstall(showInApplicationMenu: true)
            ? "WayType was added to the application menu."
            : "WayType could not create the application shortcut.";
    }

    [RelayCommand]
    private void BeginHotkeyCapture()
    {
        IsCapturingHotkey = true;
        HotkeyCaptureMessage = null;
    }

    [RelayCommand]
    public void CancelHotkeyCapture()
    {
        IsCapturingHotkey = false;
        HotkeyCaptureMessage = null;
    }

    // Called by the view once a key press has been turned into a shortcut string.
    public void CompleteHotkeyCapture(string combo)
    {
        Hotkey = combo;
        IsCapturingHotkey = false;
        HotkeyCaptureMessage = null;
    }

    public void FailHotkeyCapture(string message)
    {
        HotkeyCaptureMessage = message;
    }

    [RelayCommand]
    private async Task LoadDevicesAsync()
    {
        try
        {
            var found = await _devices.GetDevicesAsync();
            var options = found.Select(device => new DeviceOption(device)).ToList();
            var selectedId = _settings.Current.InputDeviceId;

            DeviceOptions = new ObservableCollection<DeviceOption>(options);
            SelectedDevice = options.FirstOrDefault(option => option.Device.Id == selectedId)
                ?? options.FirstOrDefault(option => option.Device.IsDefault)
                ?? options.FirstOrDefault();
        }
        catch (Exception ex)
        {
            PermissionMessage ??= ex.Message;
        }
    }

    [RelayCommand]
    private async Task RefreshSpeechModelsAsync()
    {
        IsLoadingSpeechModels = true;
        SpeechModelsMessage = null;

        try
        {
            var models = await _speechToText.ListModelsAsync(SpeechEndpoint, SpeechApiKey);
            SpeechModels = new ObservableCollection<string>(models.Select(model => model.Id).Order(StringComparer.Ordinal));
            SpeechModelsMessage = $"{SpeechModels.Count} models";
        }
        catch (Exception ex)
        {
            SpeechModelsMessage = ex.Message;
        }
        finally
        {
            IsLoadingSpeechModels = false;
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        SaveError = null;
        SaveMessage = null;

        var settings = _settings.Current;

        settings.Theme = Enum.TryParse<ThemeMode>(ThemeModeName, out var theme) ? theme : ThemeMode.System;
        settings.TriggerMode = Enum.TryParse<ShortcutTriggerMode>(TriggerModeName, out var trigger)
            ? trigger
            : ShortcutTriggerMode.Tap;
        settings.Hotkey = string.IsNullOrWhiteSpace(Hotkey) ? AppSettings.DefaultHotkey : Hotkey.Trim();
        settings.HistoryItemsToKeep = Math.Clamp(HistoryItemsToKeep, 0, 5000);
        settings.KeepRecordings = KeepRecordings;
        settings.MaximumRecordingSeconds = Math.Clamp(MaximumRecordingSeconds, 1, 3600);
        settings.SilenceRmsThreshold = Math.Clamp(SilenceRmsThreshold, 0.0001f, 0.1f);
        settings.TypingDelayMs = Math.Clamp(TypingDelayMs, 1, 100);
        settings.CheckForUpdates = CheckForUpdates;
        settings.StartOnLogin = StartOnLogin;
        settings.DebugLogging = DebugLogging;
        settings.InputDeviceId = SelectedDevice?.Device.Id;
        settings.InputDeviceName = SelectedDevice?.Device.Name;

        settings.SpeechToText.Endpoint = SpeechEndpoint?.Trim();
        settings.SpeechToText.ApiKey = SpeechApiKey?.Trim();
        settings.SpeechToText.ModelId = SpeechModelId?.Trim();
        settings.SpeechToText.ModelSelectionEnabled = ModelSelectionEnabled;

        await _settings.SaveAsync();

        _autostart.SetEnabled(StartOnLogin);
        ApplyLogLevel();

        SaveMessage = "Saved.";
    }

    private void ApplyLogLevel()
    {
        _logLevel.Set(DebugLogging ? LogLevel.Debug : LogLevel.Information);
    }

    /// <summary>
    /// Opens the log file so a report of "it just stopped working" can be checked against what the
    /// app actually did.
    /// </summary>
    [RelayCommand]
    private void OpenLogFile()
    {
        try
        {
            Process.Start(new ProcessStartInfo(_fileLogger.LogFilePath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SaveError = $"Could not open the log file: {ex.Message}";
        }
    }

    // A note that sits there forever cannot show that a later click did anything, so it clears itself.
    partial void OnSaveMessageChanged(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        _saveMessageTimer?.Stop();

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };

        timer.Tick += (_, _) =>
        {
            timer.Stop();
            SaveMessage = null;
        };

        _saveMessageTimer = timer;
        timer.Start();
    }

    private void LoadFromSettings()
    {
        var settings = _settings.Current;

        ThemeModeName = settings.Theme.ToString();
        TriggerModeName = settings.TriggerMode.ToString();
        Hotkey = settings.Hotkey;
        HistoryItemsToKeep = settings.HistoryItemsToKeep;
        KeepRecordings = settings.KeepRecordings;
        MaximumRecordingSeconds = settings.MaximumRecordingSeconds;
        SilenceRmsThreshold = settings.SilenceRmsThreshold;
        TypingDelayMs = settings.TypingDelayMs;
        CheckForUpdates = settings.CheckForUpdates;
        StartOnLogin = settings.StartOnLogin;
        DebugLogging = settings.DebugLogging;

        SpeechEndpoint = settings.SpeechToText.Endpoint;
        SpeechApiKey = settings.SpeechToText.ApiKey;
        SpeechModelId = settings.SpeechToText.ModelId;
        ModelSelectionEnabled = settings.SpeechToText.ModelSelectionEnabled;
    }

    public sealed record DeviceOption(AudioDevice Device)
    {
        public override string ToString()
        {
            return Device.Name;
        }
    }
}
