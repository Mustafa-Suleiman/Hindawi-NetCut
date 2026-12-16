using System.Text;

namespace ArpShaper;

/// <summary>Extracts the User-Agent and Host from a plaintext HTTP request header.</summary>
internal static class HttpRequestSniffer
{
    private static readonly string[] Methods =
    {
        "GET ", "POST ", "HEAD ", "PUT ", "DELETE ", "OPTIONS ", "PATCH ",
        "CONNECT ", "TRACE ",
    };

    public static bool TryParse(
        ReadOnlySpan<byte> headerBlock,
        out string? userAgent,
        out string? host)
    {
        userAgent = null;
        host = null;

        if (headerBlock.Length < 8) return false;

        int end = headerBlock.IndexOf("\r\n\r\n"u8);
        if (end >= 0) headerBlock = headerBlock[..end];
        else if (headerBlock.Length > 8192) headerBlock = headerBlock[..8192];

        string text = Encoding.Latin1.GetString(headerBlock);
        string[] lines = text.Split("\r\n", StringSplitOptions.None);
        if (lines.Length == 0 || !LooksLikeRequestLine(lines[0])) return false;

        foreach (string line in lines.Skip(1))
        {
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;

            string name = line[..colon].Trim();
            string value = line[(colon + 1)..].Trim();
            if (value.Length == 0) continue;

            if (name.Equals("User-Agent", StringComparison.OrdinalIgnoreCase))
                userAgent = Clean(value, 512);
            else if (name.Equals("Host", StringComparison.OrdinalIgnoreCase))
                host = Clean(value, 255);
        }

        return userAgent is not null || host is not null;
    }

    private static bool LooksLikeRequestLine(string line)
    {
        if (line.Length < 12) return false;
        if (!line.Contains(" HTTP/1.", StringComparison.Ordinal) &&
            !line.Contains(" HTTP/2", StringComparison.Ordinal))
            return false;

        return Methods.Any(method => line.StartsWith(method, StringComparison.Ordinal));
    }

    private static string? Clean(string value, int maxLength)
    {
        string cleaned = string.Join(
            " ",
            value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        cleaned = new string(cleaned.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (cleaned.Length == 0) return null;
        if (cleaned.Length > maxLength) cleaned = cleaned[..maxLength].TrimEnd();
        return cleaned.Length == 0 ? null : cleaned;
    }
}
