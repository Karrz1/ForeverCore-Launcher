using System.Buffers.Binary;

namespace WowForeverLauncher.Trust.WinePrefix;

/// <summary>
/// The value Windows and Wine keep under HKLM\Software\Microsoft\SystemCertificates\ROOT\Certificates\&lt;SHA-1 thumbprint&gt;\Blob: a
/// list of properties, each { id: u32, 1: u32, length: u32, data }, little endian. Property 3 is the SHA-1 hash, property 0x20 the
/// DER certificate.
/// </summary>
public static class WineCertificateBlob
{
    private const uint HashProperty = 3;
    private const uint CertificateProperty = 0x20;
    private const uint Version = 1;

    public static byte[] Build(byte[] der)
    {
        var hash = System.Security.Cryptography.SHA1.HashData(der);
        var blob = new byte[12 + hash.Length + 12 + der.Length];
        var at = Write(blob, 0, HashProperty, hash);
        Write(blob, at, CertificateProperty, der);
        return blob;
    }

    /// <summary>The DER certificate of a blob, or null when the blob is malformed or has none.</summary>
    public static byte[]? ReadCertificate(ReadOnlySpan<byte> blob)
    {
        var at = 0;
        while (at + 12 <= blob.Length)
        {
            var id = BinaryPrimitives.ReadUInt32LittleEndian(blob[at..]);
            var length = BinaryPrimitives.ReadUInt32LittleEndian(blob[(at + 8)..]);
            at += 12;
            if (length > blob.Length - at)
                return null;
            if (id == CertificateProperty)
                return blob.Slice(at, (int)length).ToArray();
            at += (int)length;
        }
        return null;
    }

    private static int Write(byte[] to, int at, uint id, byte[] data)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(to.AsSpan(at), id);
        BinaryPrimitives.WriteUInt32LittleEndian(to.AsSpan(at + 4), Version);
        BinaryPrimitives.WriteUInt32LittleEndian(to.AsSpan(at + 8), (uint)data.Length);
        data.CopyTo(to, at + 12);
        return at + 12 + data.Length;
    }
}
