namespace StreamyDeckyDuck.Keys;

/// <summary>Which page is showing, and the pages Back returns to.</summary>
public sealed class Navigator
{
    private readonly Stack<string> history = new();
    private string home = "";
    private IReadOnlyCollection<string> pages = [];

    /// <summary>A page and the way Back from it.</summary>
    public sealed record Place(string Page, IReadOnlyList<string> History);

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

    public Place Here => new(Current, [.. history]);

    /// <summary>Goes back to an earlier place, or Home if one of its pages is gone.</summary>
    public void Return(Place place)
    {
        history.Clear();
        if (!pages.Contains(place.Page) || place.History.Any(page => !pages.Contains(page)))
        {
            Current = home;
            return;
        }

        foreach (var page in place.History.Reverse())
        {
            history.Push(page);
        }

        Current = place.Page;
    }

    /// <summary>Uses new pages after the settings change. Stays on the same page if it still exists.</summary>
    public void SetPages(IReadOnlyCollection<string> newPages, string homePage)
    {
        pages = newPages;
        home = homePage;
        if (!pages.Contains(Current) || history.Any(page => !pages.Contains(page)))
        {
            Home();
        }
    }
}
