namespace WayType.Libraries.Core.Platform;

public interface IPlatformPaths
{
    string ConfigDirectory { get; }

    string DataDirectory { get; }

    string SettingsFilePath { get; }

    string PromptsFilePath { get; }

    string DictionaryFilePath { get; }

    string SpeechCommandsFilePath { get; }

    string HistoryFilePath { get; }

    string AudioDirectory { get; }

    string RemoteDesktopRestoreTokenPath { get; }

    string HotkeyRestoreTokenPath { get; }

    string SingleInstanceLockPath { get; }

    string UpdateStagingDirectory { get; }

    void EnsureDirectories();
}
