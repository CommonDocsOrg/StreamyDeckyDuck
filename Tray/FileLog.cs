namespace StreamyDeckyDuck.Tray;

/// <summary>Writes the log to a file. Starts a new one when it is full, and keeps the one before.</summary>
public sealed class FileLog(string path, TimeProvider time, long maxLength = 1_000_000)
{
    private readonly Lock gate = new();

    public string Path => path;

    public void Write(string message)
    {
        lock (gate)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
                if (new FileInfo(path) is { Exists: true } file && file.Length > maxLength)
                {
                    File.Move(path, System.IO.Path.ChangeExtension(path, ".old.log"), overwrite: true);
                }

                File.AppendAllText(path, $"{time.GetLocalNow():yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The deck matters more than its log.
            }
        }
    }
}
