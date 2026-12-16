using System.Buffers.Binary;
using System.Text;

namespace ArpShaper;

/// <summary>
/// Minimal, bounds-checked reader for the server name inside a TLS ClientHello.
/// Only the SNI extension is inspected; nothing is decrypted or stored.
/// </summary>
internal static class TlsClientHello
{
    public static string? TryReadSni(ReadOnlySpan<byte> payload)
    {
        // TLS record: content type (1), version (2), length (2).
        if (payload.Length < 5 + 4 + 2 + 32 + 1) return null;
        if (payload[0] != 0x16) return null;
        if (payload[1] != 0x03) return null;

        int recordLength = BinaryPrimitives.ReadUInt16BigEndian(payload.Slice(3, 2));
        if (recordLength <= 4) return null;
        int recordAvailable = Math.Min(recordLength, payload.Length - 5);
        if (recordAvailable < 4) return null;

        ReadOnlySpan<byte> record = payload.Slice(5, recordAvailable);
        if (record[0] != 0x01) return null; // ClientHello

        int handshakeLength = (record[1] << 16) | (record[2] << 8) | record[3];
        if (handshakeLength <= 0) return null;
        int handshakeAvailable = Math.Min(handshakeLength, record.Length - 4);
        if (handshakeAvailable < 2 + 32 + 1) return null;

        ReadOnlySpan<byte> hello = record.Slice(4, handshakeAvailable);
        int offset = 0;

        offset += 2;  // client_version
        offset += 32; // random

        int sessionLength = hello[offset++];
        if (offset + sessionLength + 2 > hello.Length) return null;
        offset += sessionLength;

        int cipherLength = BinaryPrimitives.ReadUInt16BigEndian(hello.Slice(offset, 2));
        offset += 2;
        if (cipherLength == 0 || (cipherLength & 1) != 0) return null;
        if (offset + cipherLength + 1 > hello.Length) return null;
        offset += cipherLength;

        int compressionLength = hello[offset++];
        if (offset + compressionLength + 2 > hello.Length) return null;
        offset += compressionLength;

        int extensionsLength = BinaryPrimitives.ReadUInt16BigEndian(hello.Slice(offset, 2));
        offset += 2;
        if (extensionsLength <= 0 || offset + extensionsLength > hello.Length) return null;

        int end = offset + extensionsLength;
        while (offset + 4 <= end)
        {
            ushort type = BinaryPrimitives.ReadUInt16BigEndian(hello.Slice(offset, 2));
            offset += 2;

            int length = BinaryPrimitives.ReadUInt16BigEndian(hello.Slice(offset, 2));
            offset += 2;
            if (length < 0 || offset + length > end) return null;

            if (type == 0) // server_name
                return ReadServerName(hello.Slice(offset, length));

            offset += length;
        }

        return null;
    }

    private static string? ReadServerName(ReadOnlySpan<byte> extension)
    {
        if (extension.Length < 2) return null;

        int listLength = BinaryPrimitives.ReadUInt16BigEndian(extension.Slice(0, 2));
        if (listLength <= 0 || 2 + listLength > extension.Length) return null;

        int offset = 2;
        int end = 2 + listLength;

        while (offset + 3 <= end)
        {
            byte nameType = extension[offset++];
            int nameLength = BinaryPrimitives.ReadUInt16BigEndian(extension.Slice(offset, 2));
            offset += 2;

            if (nameLength <= 0 || offset + nameLength > end) return null;

            if (nameType == 0)
            {
                string host = Encoding.ASCII
                    .GetString(extension.Slice(offset, nameLength))
                    .Trim()
                    .TrimEnd('.');
                return host.Length is > 0 and <= 255 ? host : null;
            }

            offset += nameLength;
        }

        return null;
    }
}
