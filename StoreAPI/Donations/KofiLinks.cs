using System.Text.RegularExpressions;

namespace StoreAPI.Donations;

/// <summary>
/// Builds the public Ko-fi URLs the frontend renders. The username comes
/// from an environment variable, so it is validated strictly before it is
/// ever interpolated into a URL.
/// </summary>
public static partial class KofiLinks
{
    public const string ButtonImageUrl = "https://storage.ko-fi.com/cdn/kofi2.png?v=3";

    /// <summary>
    /// Accepts "username", "@username" or a full "https://ko-fi.com/username"
    /// link and returns the bare username, or null when it is not a valid
    /// Ko-fi handle.
    /// </summary>
    public static string? NormalizeUsername(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var value = raw.Trim();

        if (Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && (uri.Host.Equals("ko-fi.com", StringComparison.OrdinalIgnoreCase)
                || uri.Host.EndsWith(".ko-fi.com", StringComparison.OrdinalIgnoreCase)))
        {
            value = uri.AbsolutePath.Trim('/');
            var slash = value.IndexOf('/');
            if (slash >= 0) value = value[..slash];
        }

        value = value.TrimStart('@').Trim('/');
        return UsernameRegex().IsMatch(value) ? value : null;
    }

    public static string ProfileUrl(string username) => $"https://ko-fi.com/{username}";

    /// <summary>Ko-fi's official embeddable payment panel (iframe).</summary>
    public static string EmbedUrl(string username) =>
        $"https://ko-fi.com/{username}/?hidefeed=true&widget=true&embed=true&preview=true";

    [GeneratedRegex("^[A-Za-z0-9_.-]{1,64}$")]
    private static partial Regex UsernameRegex();
}
