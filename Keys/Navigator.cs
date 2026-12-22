namespace StreamyDeckyDuck.Keys;

/// <summary>Which page is showing, and the pages Back returns to.</summary>
public sealed class Navigator
{
    private readonly Stack<string> history = new();
    private string home = "";

    public string Current { get; private set; } = "";
    public bool CanGoBack => history.Count > 0;

    public void GoTo(string page)
    {
        if (page != Current)
        {
            history.Push(Current);
            Current = page;
        }
    }

    public void Back()
    {
        if (history.TryPop(out var page))
        {
            Current = page;
        }
    }

    public void Home()
    {
        history.Clear();
        Current = home;
    }

    /// <summary>Uses new pages after the settings change. Stays on the same page if it still exists.</summary>
    public void SetPages(IReadOnlyCollection<string> pages, string homePage)
    {
        home = homePage;
        if (!pages.Contains(Current) || history.Any(page => !pages.Contains(page)))
        {
            Home();
        }
    }
}
