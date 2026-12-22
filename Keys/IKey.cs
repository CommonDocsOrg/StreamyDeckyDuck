using StreamyDeckyDuck.Devices;

namespace StreamyDeckyDuck.Keys;

/// <summary>What one key shows and does.</summary>
public interface IKey
{
    /// <summary>Short name for the log.</summary>
    string Name { get; }

    /// <summary>What the image depends on. The key is redrawn only when this changes.</summary>
    string Content { get; }

    KeyImage Draw(int size);

    void Press();

    /// <summary>Called when the key is let go.</summary>
    void Release()
    {
    }

    /// <summary>Called many times a second while the key is down, to notice a hold.</summary>
    void WhileDown()
    {
    }
}
