using System.Net.NetworkInformation;
using System.Text.Json;

namespace ArpShaper;

/// <summary>
/// User-assigned device names, remembered by MAC address. The file lives under
/// %LOCALAPPDATA%\ArpShaper so an app update does not lose the names.
/// </summary>
internal sealed class DeviceNameStore
{
    private const int MaxNameLength = 64;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    private readonly string _path;
    private readonly Dictionary<string, string> _names;

    public DeviceNameStore(string? path = null)
    {
        _path = path ?? DefaultPath;
        _names = Load(_path);
    }

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ArpShaper",
        "device-names.json");

    public int Count => _names.Count;

    public string? Get(PhysicalAddress mac)
    {
        return _names.TryGetValue(Key(mac), out string? name) ? name : null;
    }

    public bool Set(PhysicalAddress mac, string? name)
    {
        string key = Key(mac);
        string? cleaned = Clean(name);

        if (cleaned is null)
            return Remove(mac);

        if (_names.TryGetValue(key, out string? existing) &&
            existing.Equals(cleaned, StringComparison.Ordinal))
            return false;

        _names[key] = cleaned;
        Save();
        return true;
    }

    public bool Remove(PhysicalAddress mac)
    {
        if (!_names.Remove(Key(mac))) return false;
        Save();
        return true;
    }

    internal static string Key(PhysicalAddress mac) =>
        string.Join(":", mac.GetAddressBytes().Select(b => b.ToString("X2")));

    internal static string NormalizeKey(string key)
    {
        string hex = new(key.Where(Uri.IsHexDigit).ToArray());
        if (hex.Length != 12) return key.Trim().ToUpperInvariant();

        return string.Join(
            ":",
            Enumerable.Range(0, 6).Select(i =>
                hex.Substring(i * 2, 2).ToUpperInvariant()));
    }

    internal static string? Clean(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;

        string cleaned = string.Join(
            " ",
            name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        cleaned = new string(cleaned.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (cleaned.Length == 0) return null;
        if (cleaned.Length > MaxNameLength) cleaned = cleaned[..MaxNameLength].TrimEnd();
        return cleaned.Length == 0 ? null : cleaned;
    }

    private static Dictionary<string, string> Load(string path)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            if (!File.Exists(path)) return names;

            string json = File.ReadAllText(path);
            var stored = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            if (stored is null) return names;

            foreach (var pair in stored)
            {
                string? name = Clean(pair.Value);
                if (name is not null)
                    names[NormalizeKey(pair.Key)] = name;
            }
        }
        catch
        {
            // A missing or broken file must never stop the app.
        }

        return names;
    }

    private void Save()
    {
        try
        {
            string? directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            string temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_names, JsonOptions));
            File.Move(temp, _path, overwrite: true);
        }
        catch
        {
            // Names are a convenience; keep running if the file cannot be saved.
        }
    }
}
