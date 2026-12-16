using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace ArpShaper;

/// <summary>A User-Agent, Host or TLS SNI name observed in a target's traffic.</summary>
internal sealed record PassiveObservation(string? UserAgent, string? Domain, string? Sni);

/// <summary>
/// Looks inside forwarded TCP packets for the two fingerprints a LAN device can
/// reveal without any probing: an HTTP request's User-Agent/Host and a TLS
/// ClientHello's SNI. Parsing is bounded and never throws on malformed packets.
/// </summary>
internal static class PassiveSniffer
{
    public static bool TryObserve(ReadOnlySpan<byte> packet, out PassiveObservation observation)
    {
        observation = new PassiveObservation(null, null, null);

        if (packet.Length < 20) return false;
        if ((packet[0] >> 4) != 4) return false;

        int ihl = (packet[0] & 0x0F) * 4;
        if (ihl < 20 || packet.Length < ihl) return false;

        int totalLength = BinaryPrimitives.ReadUInt16BigEndian(packet.Slice(2, 2));
        if (totalLength >= ihl && totalLength <= packet.Length)
            packet = packet[..totalLength];

        if (packet[9] != 6) return false; // TCP only

        if (packet.Length < ihl + 20) return false;
        int tcpOffset = ihl;
        int dataOffset = (packet[tcpOffset + 12] >> 4) * 4;
        if (dataOffset < 20 || packet.Length <= tcpOffset + dataOffset) return false;

        ReadOnlySpan<byte> payload = packet[(tcpOffset + dataOffset)..];
        if (payload.Length == 0) return false;

        // TLS handshake record.
        if (payload[0] == 0x16 && payload.Length >= 6 && payload[1] == 0x03)
        {
            string? sni = TlsClientHello.TryReadSni(payload);
            if (string.IsNullOrWhiteSpace(sni)) return false;
            observation = new PassiveObservation(null, null, sni);
            return true;
        }

        // Plain HTTP request. Only inspect payloads that look like a method.
        if (!LooksLikeHttpMethod(payload[0])) return false;
        if (!HttpRequestSniffer.TryParse(payload, out string? userAgent, out string? host))
            return false;

        observation = new PassiveObservation(userAgent, host, null);
        return true;
    }

    private static bool LooksLikeHttpMethod(byte value) =>
        value is (byte)'G' or (byte)'P' or (byte)'H' or (byte)'D' or (byte)'O' or
                 (byte)'C' or (byte)'T';
}

/// <summary>Thread-safe per-device store of passive traffic fingerprints.</summary>
internal sealed class PassiveFingerprintTracker
{
    private readonly ConcurrentDictionary<uint, Entry> _entries = new();

    public void Observe(uint ip, PassiveObservation observation)
    {
        if (ip == 0) return;
        if (observation.UserAgent is null &&
            observation.Domain is null &&
            observation.Sni is null)
            return;

        Entry entry = _entries.GetOrAdd(ip, _ => new Entry());
        lock (entry.Gate)
        {
            if (!string.IsNullOrWhiteSpace(observation.UserAgent))
                entry.UserAgent ??= observation.UserAgent;

            if (!string.IsNullOrWhiteSpace(observation.Sni))
                entry.Sni ??= observation.Sni;

            if (!string.IsNullOrWhiteSpace(observation.Domain))
                entry.Domain ??= observation.Domain;

            entry.Observations++;
        }
    }

    public IReadOnlyDictionary<uint, PassiveFingerprint> Snapshot()
    {
        var result = new Dictionary<uint, PassiveFingerprint>(_entries.Count);
        foreach (var pair in _entries)
        {
            lock (pair.Value.Gate)
            {
                result[pair.Key] = new PassiveFingerprint(
                    pair.Value.UserAgent,
                    pair.Value.Domain,
                    pair.Value.Sni,
                    pair.Value.Observations);
            }
        }

        return result;
    }

    private sealed class Entry
    {
        public readonly object Gate = new();
        public string? UserAgent;
        public string? Domain;
        public string? Sni;
        public int Observations;
    }
}

internal sealed record PassiveFingerprint(
    string? UserAgent,
    string? Domain,
    string? Sni,
    int Observations)
{
    public bool IsEmpty =>
        string.IsNullOrWhiteSpace(UserAgent) &&
        string.IsNullOrWhiteSpace(Domain) &&
        string.IsNullOrWhiteSpace(Sni);
}
