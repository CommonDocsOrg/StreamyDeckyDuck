using StreamyDeckyDuck.Devices;

namespace StreamyDeckyDuck.Tray;

/// <summary>
/// Keeps the controller connected to a deck: waits while Elgato's app is running or there is no deck, and
/// gives the deck up when Elgato's app starts, because both would draw on it.
/// </summary>
public sealed class DeckRunner(
    DeckController controller, Func<IDeck?> openDeck, Func<bool> isElgatoAppRunning, TimeProvider time, Action<string> log)
{
    public static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ShowDuckFor = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan BetweenTicks = TimeSpan.FromMilliseconds(25); // short, so that a hold is noticed on time

    private IDeck? deck;
    private long? lastCheck;
    private volatile bool unplugged;
    private volatile string status = "Starting";

    /// <summary>For the tray icon. Can be read from any thread.</summary>
    public string Status => status;

    /// <summary>Does what is due and returns how long to wait before calling again.</summary>
    public TimeSpan Step()
    {
        if (lastCheck is not { } last || time.GetElapsedTime(last) >= CheckEvery)
        {
            lastCheck = time.GetTimestamp();
            if (CheckConnection())
            {
                return ShowDuckFor;
            }
        }

        controller.Tick();
        return BetweenTicks;
    }

    public void Close()
    {
        controller.Detach();
        try
        {
            deck?.Dispose();
        }
        catch (Exception ex)
        {
            log($"The deck did not close properly: {ex.Message}");
        }

        deck = null;
        unplugged = false;
    }

    /// <summary>True if a deck was just connected.</summary>
    private bool CheckConnection()
    {
        bool elgato;
        try
        {
            elgato = isElgatoAppRunning();
        }
        catch (OutOfMemoryException)
        {
            return false; // the PC is short of memory: keep the deck going, and look again soon
        }

        if (deck is not null && (elgato || unplugged))
        {
            Close();
        }

        if (elgato)
        {
            SetStatus("Waiting: Elgato's Stream Deck app is running");
            return false;
        }

        if (deck is not null)
        {
            return false;
        }

        try
        {
            deck = openDeck();
        }
        catch (Exception ex)
        {
            SetStatus($"Waiting: {ex.Message}");
            return false;
        }

        if (deck is null)
        {
            SetStatus("Waiting: no 15-key Stream Deck found");
            return false;
        }

        deck.ConnectionChanged += connected => unplugged = !connected;
        controller.Attach(deck);
        SetStatus($"Connected to {deck.Name}");
        return true;
    }

    private void SetStatus(string text)
    {
        if (status != text)
        {
            status = text;
            log(text);
        }
    }
}
