namespace Hamricks5250.Core.Remote;

/// <summary>
/// A plain-text record of what Claude read, typed and pressed: %LocalAppData%\Hamricks5250\claude-connector.log.
/// Screen contents are never written here, only the action and whether it was done, denied or refused.
/// </summary>
public sealed class ClaudeAuditLog
{
    private readonly string _path;
    private readonly object _lock = new();

    public string Path => _path;

    public ClaudeAuditLog(string? path = null)
    {
        _path = path ?? System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hamricks5250", "claude-connector.log");
    }

    public void Write(string line)
    {
        try
        {
            lock (_lock)
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_path)!);
                var fi = new FileInfo(_path);
                if (fi.Exists && fi.Length > 1_000_000)
                {
                    var old = _path + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(_path, old);
                }
                File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} | {line.Replace('\r', ' ').Replace('\n', ' ')}{Environment.NewLine}");
            }
        }
        catch { /* the log must never break a session */ }
    }
}
