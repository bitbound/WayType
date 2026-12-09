namespace WayType.Libraries.Core.Platform;

/// <summary>
/// Keeps the app launching when the user signs in, through an XDG autostart desktop entry.
/// </summary>
public interface IAutostartService
{
    bool IsEnabled();

    void SetEnabled(bool enabled);
}
