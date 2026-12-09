namespace WayType.Libraries.Core.Settings;

public enum ThemeMode
{
    System,
    Light,
    Dark,
}

/// <summary>
/// How the configured shortcut starts a dictation.
/// </summary>
public enum ShortcutTriggerMode
{
    /// <summary>
    /// One activation starts, the next activation stops.
    /// </summary>
    Tap,

    /// <summary>
    /// Recording follows the physical key, which the portal shortcut API cannot report.
    /// </summary>
    Press,
}

public sealed class AppSettings
{
    public const string DefaultHotkey = "Ctrl+Alt+Space";

    public ThemeMode Theme { get; set; } = ThemeMode.System;

    public ShortcutTriggerMode TriggerMode { get; set; } = ShortcutTriggerMode.Tap;

    public string Hotkey { get; set; } = DefaultHotkey;

    public int HistoryItemsToKeep { get; set; } = DefaultHistoryItemsToKeep;

    public const int DefaultHistoryItemsToKeep = 50;

    /// <summary>
    /// Keeps the captured WAV next to each history entry so it can be played back.
    /// </summary>
    public bool KeepRecordings { get; set; } = true;

    public int MaximumRecordingSeconds { get; set; } = DefaultMaximumRecordingSeconds;

    public const int DefaultMaximumRecordingSeconds = 120;

    public float SilenceRmsThreshold { get; set; } = DefaultSilenceRmsThreshold;

    public const float DefaultSilenceRmsThreshold = 0.003f;

    /// <summary>
    /// Pause between injected key events. Higher values type slower but give the target application
    /// more time to keep up.
    /// </summary>
    /// <remarks>
    /// 2 ms is verified working on KWin Wayland via XWayland. If text starts going missing, raise it
    /// from Settings, Dictation, Typing delay.
    /// </remarks>
    public int TypingDelayMs { get; set; } = DefaultTypingDelayMs;

    public const int DefaultTypingDelayMs = 2;

    public string? InputDeviceId { get; set; }

    public string? InputDeviceName { get; set; }

    public bool CheckForUpdates { get; set; } = true;

    /// <summary>
    /// Launches WayType automatically when the user signs in, through an XDG autostart entry.
    /// </summary>
    public bool StartOnLogin { get; set; }

    /// <summary>
    /// Raises the log level to Debug so audio capture and portal activity are recorded.
    /// </summary>
    public bool DebugLogging { get; set; }

    public SpeechToTextSettings SpeechToText { get; set; } = new();

    public PostProcessingSettings PostProcessing { get; set; } = new();

    public CustomDictionarySettings Dictionary { get; set; } = new();

    public SpeechCommandsSettings SpeechCommands { get; set; } = new();
}

/// <summary>
/// Where the spoken commands reach beyond their shipped defaults. The user's own commands live in
/// speech-commands.json rather than in settings.
/// </summary>
public sealed class SpeechCommandsSettings
{
    /// <summary>
    /// The shipped commands the user switched off. Anything absent from the list stays on, so a newly
    /// shipped command arrives switched on.
    /// </summary>
    public List<Guid> DisabledBuiltInIds { get; set; } = [];
}

/// <summary>
/// Where the custom dictionary reaches beyond its always-on deterministic replacement. The entries
/// themselves live in dictionary.json rather than in settings.
/// </summary>
public sealed class CustomDictionarySettings
{
    /// <summary>
    /// Sends the replacement terms to the transcription endpoint as a recognition hint
    /// (initial_prompt). Endpoints that reject the field are retried without it.
    /// </summary>
    public bool HintFirstPassEnabled { get; set; } = true;

    /// <summary>
    /// Adds the entry list to the post-processing prompt so the text model applies it too.
    /// </summary>
    public bool IncludeInPostProcessingEnabled { get; set; } = true;
}
