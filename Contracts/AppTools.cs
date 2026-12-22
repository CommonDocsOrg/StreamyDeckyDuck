namespace StreamyDeckyDuck.Plugins;

/// <summary>What a page puts in the place of the user's own bars, if its plugin.json declares it and the user allows it.</summary>
/// <param name="BottomRow">Up to 5 tiles, from the left. The first is where the clock normally is. The user's keys stay in places without one.</param>
/// <param name="Back">Shown and pressed instead of the Back key.</param>
/// <param name="Home">
/// Only a picture, for while the Home key is hidden. Its Press is never called: the Home key always belongs to the app.
/// </param>
public sealed record Bars(IReadOnlyList<Tile>? BottomRow = null, Tile? Back = null, Tile? Home = null);

/// <summary>What became of a keyboard shortcut.</summary>
public enum SendKeysResult
{
    Sent,

    /// <summary>None of the plugin's apps is in front, so nothing was sent.</summary>
    AppNotInFront,

    /// <summary>The app runs as administrator. Windows does not let other programs type into it.</summary>
    AppIsAdministrator,

    /// <summary>The user is holding Ctrl, Shift, Alt or the Windows key, which would change the shortcut.</summary>
    KeysHeld,

    /// <summary>Another program on this PC has taken the shortcut for itself, and would react instead of the app.</summary>
    Taken,

    /// <summary>Windows did not accept it, for example because the PC is locked.</summary>
    Refused,
}
