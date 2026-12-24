namespace DanStore.Core;

/// <summary>A tiny append-only log file (danstore.log), rotated at 1 MB.</summary>
public static class Log
{
    private static readonly object Gate = new();
    private static string? _path;

    public static void Initialize(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length > 1024 * 1024) File.Move(path, path + ".old", overwrite: true);
        }
        catch (IOException) { }
    }

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", ex is null ? message : $"{message}: {ex}");

    /// <summary>
    /// An error and what caused it, on one line: "HttpRequestException
    /// (SecureConnectionError): … ← IOException (0x80131620): …". The outer
    /// words alone ("An error occurred while sending the request") don't say
    /// which part failed: the connection, the TLS handshake or the server.
    /// </summary>
    public static string Causes(Exception ex)
    {
        var parts = new List<string>();
        for (var e = ex; e is not null && parts.Count < 6; e = e.InnerException)
        {
            var detail = e switch
            {
                System.Net.Http.HttpRequestException h => $" ({h.HttpRequestError}{(h.StatusCode is { } status ? $", {(int)status}" : "")})",
                System.Net.Sockets.SocketException s => $" ({s.SocketErrorCode})",
                Store.StoreServiceException { Detail: { } said } => $" ({said})",
                IOException io => $" (0x{io.HResult:X8})",
                _ => "",
            };
            // The shipped app has no system texts, only their names ("TaskCanceledException_ctor_DefaultMessage").
            var message = e is OperationCanceledException ? "it took too long, or was stopped" : e.Message;
            parts.Add($"{e.GetType().Name}{detail}: {message}");
        }
        return string.Join(' ', string.Join(" <- ", parts).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    private static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}{Environment.NewLine}";
        System.Diagnostics.Debug.Write(line);
        if (_path is null) return;
        lock (Gate)
        {
            try { File.AppendAllText(_path, line); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
