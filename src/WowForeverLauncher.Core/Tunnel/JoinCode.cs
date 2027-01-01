using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using WowForeverLauncher.Core.Settings;

namespace WowForeverLauncher.Core.Tunnel;

/// <summary>
/// The invite code a host hands to friends ("WFB-XXXXX-..."). The binary layout and the Crockford-style base32
/// text are the wire format of the Windows launcher; codes made by either launcher must decode in the other.
/// </summary>
/// <remarks>
/// Layout: version, flags, address block, [LAN ip], 16-byte CA hash, [32-byte public key, region group],
/// name length, name (UTF-8, at most 40 bytes), first 2 bytes of SHA-256 over everything before them.
/// </remarks>
public sealed partial class JoinCode
{
    public const int MaxNameBytes = 40;
    public const string TunnelDomain = TunnelEndpoint.Domain;
    public const string DefaultPublicKey = ServerEntry.DefaultPublicKey;

    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const string Prefix = "WFB";
    private const int CaHashLength = 16;
    private const int PublicKeyLength = 32;
    private const int TokenLength = 10;
    private const int MinDecodedLength = 25;

    private const byte VersionDirect = 1;
    private const byte VersionTunnel = 2;
    private const byte VersionAllWays = 3;

    private const int FlagHostName = 1;
    private const int FlagCustomKey = 2;
    private const int FlagLan = 4;
    private const int FlagTunnel = 8;
    private const int FlagVpn = 16;
    private const int FlagAllWaysTunnel = 32;
    private const int AllWaysFlagMask = FlagHostName | FlagCustomKey | FlagLan | FlagVpn | FlagAllWaysTunnel;

    public string? Address { get; set; }
    public string? Lan { get; set; }
    public string? Vpn { get; set; }
    /// <summary>trycloudflare.com sub-domain label; null when the host offers no tunnel.</summary>
    public string? Tunnel { get; set; }
    /// <summary>20 lowercase hex characters that authorise access through the tunnel.</summary>
    public string? Token { get; set; }
    /// <summary>The host offers every way at once (direct, LAN, VPN, tunnel) and the joiner tries them in turn.</summary>
    public bool AllWays { get; set; }
    public byte[] CaHash { get; set; } = [];
    public string Name { get; set; } = "";
    public string PublicKey { get; set; } = DefaultPublicKey;
    public int RegionGroup { get; set; } = 8;

    [GeneratedRegex("^[A-Za-z0-9]([A-Za-z0-9.-]{0,251}[A-Za-z0-9])?$")]
    private static partial Regex HostNamePattern();

    [GeneratedRegex("^[0-9a-f]{20}$")]
    private static partial Regex TokenPattern();

    [GeneratedRegex(@"[\s\-_.]")]
    private static partial Regex Separators();

    [GeneratedRegex(@"[\x00-\x1f]")]
    private static partial Regex ControlChars();

    [GeneratedRegex("(..)(?!$)")]
    private static partial Regex HexPairs();

    public static bool IsValidToken(string? token) => token != null && TokenPattern().IsMatch(token);

    public string Encode() => AllWays ? EncodeAllWays() : EncodeSingle();

    private string EncodeSingle()
    {
        var tunnel = Tunnel != null;
        IPAddress? address = null;
        var hostName = !tunnel && !TryParseIPv4(Address, out address);
        IPAddress? lan = null;
        var hasLan = !tunnel && TryParseIPv4(Lan, out lan);

        var bytes = new List<byte>
        {
            tunnel ? VersionTunnel : VersionDirect,
            (byte)((hostName ? FlagHostName : 0) | (HasCustomKey ? FlagCustomKey : 0) | (hasLan ? FlagLan : 0) | (tunnel ? FlagTunnel : 0)),
        };
        if (tunnel)
            AddTunnel(bytes);
        else if (hostName)
            AddHostName(bytes);
        else
            bytes.AddRange(address!.GetAddressBytes());
        if (hasLan)
            bytes.AddRange(lan!.GetAddressBytes());
        return Finish(bytes);
    }

    private string EncodeAllWays()
    {
        var hostName = !TryParseIPv4(Address, out var address);
        var hasLan = TryParseIPv4(Lan, out var lan);
        var hasVpn = TryParseIPv4(Vpn, out var vpn);
        var tunnel = Tunnel != null;

        var bytes = new List<byte>
        {
            VersionAllWays,
            (byte)((hostName ? FlagHostName : 0) | (HasCustomKey ? FlagCustomKey : 0) | (hasLan ? FlagLan : 0) | (hasVpn ? FlagVpn : 0) | (tunnel ? FlagAllWaysTunnel : 0)),
        };
        if (hostName)
            AddHostName(bytes);
        else
            bytes.AddRange(address!.GetAddressBytes());
        if (hasLan)
            bytes.AddRange(lan!.GetAddressBytes());
        if (hasVpn)
            bytes.AddRange(vpn!.GetAddressBytes());
        if (tunnel)
            AddTunnel(bytes);
        return Finish(bytes);
    }

    private bool HasCustomKey => !string.Equals(PublicKey, DefaultPublicKey, StringComparison.OrdinalIgnoreCase) || RegionGroup != 8;

    private static bool TryParseIPv4(string? text, out IPAddress? address) =>
        IPAddress.TryParse(text, out address) && address.AddressFamily == AddressFamily.InterNetwork;

    private void AddHostName(List<byte> bytes)
    {
        var host = Address ?? "";
        if (host.Length is 0 or > 253 || !HostNamePattern().IsMatch(host))
            throw new ArgumentException("bad address");
        var ascii = Encoding.ASCII.GetBytes(host);
        bytes.Add((byte)ascii.Length);
        bytes.AddRange(ascii);
    }

    private void AddTunnel(List<byte> bytes)
    {
        if (!TunnelEndpoint.IsValidLabel(Tunnel) || !IsValidToken(Token))
            throw new ArgumentException("bad tunnel");
        var label = Encoding.ASCII.GetBytes(Tunnel!);
        bytes.Add((byte)label.Length);
        bytes.AddRange(label);
        bytes.AddRange(Convert.FromHexString(Token!));
    }

    private string Finish(List<byte> bytes)
    {
        if (CaHash is not { Length: >= CaHashLength })
            throw new ArgumentException("bad CA hash");
        bytes.AddRange(CaHash.AsSpan(0, CaHashLength));
        if (HasCustomKey)
        {
            if (PublicKey is not { Length: 2 * PublicKeyLength } || !Regex.IsMatch(PublicKey, "^[0-9A-Fa-f]+$"))
                throw new ArgumentException("bad public key");
            if (!IsValidRegionGroup(RegionGroup))
                throw new ArgumentException("bad region group");
            bytes.AddRange(Convert.FromHexString(PublicKey));
            bytes.Add((byte)RegionGroup);
        }

        var name = Encoding.UTF8.GetBytes(Name);
        var length = Math.Min(name.Length, MaxNameBytes);
        while (length > 0 && length < name.Length && (name[length] & 0xC0) == 0x80)
            length--;
        bytes.Add((byte)length);
        bytes.AddRange(name.AsSpan(0, length));

        var checksum = SHA256.HashData(bytes.ToArray());
        bytes.Add(checksum[0]);
        bytes.Add(checksum[1]);

        var text = Base32Encode(bytes.ToArray());
        var code = new StringBuilder(Prefix);
        for (var i = 0; i < text.Length; i += 5)
            code.Append('-').Append(text, i, Math.Min(5, text.Length - i));
        return code.ToString();
    }

    /// <summary>Null when the text is not a valid code (bad characters, checksum, layout).</summary>
    public static JoinCode? Decode(string? text)
    {
        var compact = Separators().Replace((text ?? "").ToUpperInvariant(), "");
        if (compact.StartsWith(Prefix, StringComparison.Ordinal))
            compact = compact[Prefix.Length..];
        compact = compact.Replace('O', '0').Replace('I', '1').Replace('L', '1');

        var data = Base32Decode(compact);
        if (data == null || data.Length < MinDecodedLength)
            return null;
        var bodyLength = data.Length - 2;
        var checksum = SHA256.HashData(data.AsSpan(0, bodyLength));
        if (checksum[0] != data[bodyLength] || checksum[1] != data[bodyLength + 1])
            return null;

        try
        {
            return DecodeBody(data, bodyLength);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static JoinCode? DecodeBody(byte[] data, int bodyLength)
    {
        var version = data[0];
        var flags = data[1];
        if (version is not (VersionDirect or VersionTunnel or VersionAllWays))
            return null;

        var reader = new ByteReader(data, 2);
        var code = new JoinCode();
        if (version == VersionAllWays)
        {
            if ((flags & ~AllWaysFlagMask) != 0)
                return null;
            code.AllWays = true;
            if (!ReadAddress(reader, (flags & FlagHostName) != 0, out var address))
                return null;
            code.Address = address;
            if ((flags & FlagLan) != 0)
                code.Lan = reader.ReadIPv4();
            if ((flags & FlagVpn) != 0)
                code.Vpn = reader.ReadIPv4();
            if ((flags & FlagAllWaysTunnel) != 0 && !ReadTunnel(reader, code))
                return null;
        }
        else
        {
            var tunnel = (flags & FlagTunnel) != 0;
            if (tunnel != (version == VersionTunnel) || (tunnel && (flags & (FlagHostName | FlagLan)) != 0))
                return null;
            if (tunnel)
            {
                if (!ReadTunnel(reader, code))
                    return null;
                code.Address = code.Tunnel + "." + TunnelDomain;
            }
            else
            {
                if (!ReadAddress(reader, (flags & FlagHostName) != 0, out var address))
                    return null;
                code.Address = address;
            }
            if ((flags & FlagLan) != 0)
                code.Lan = reader.ReadIPv4();
        }

        code.CaHash = reader.Read(CaHashLength);
        if ((flags & FlagCustomKey) != 0)
        {
            code.PublicKey = Convert.ToHexString(reader.Read(PublicKeyLength));
            code.RegionGroup = reader.ReadByte();
            if (!IsValidRegionGroup(code.RegionGroup))
                return null;
        }

        var nameLength = reader.ReadByte();
        if (reader.Position + nameLength != bodyLength)
            return null;
        code.Name = ControlChars().Replace(Encoding.UTF8.GetString(reader.Read(nameLength)), "").Trim();
        return code;
    }

    private static bool ReadAddress(ByteReader reader, bool hostName, out string address)
    {
        if (!hostName)
        {
            address = reader.ReadIPv4();
            return true;
        }
        address = Encoding.ASCII.GetString(reader.Read(reader.ReadByte()));
        return HostNamePattern().IsMatch(address);
    }

    private static bool ReadTunnel(ByteReader reader, JoinCode code)
    {
        code.Tunnel = Encoding.ASCII.GetString(reader.Read(reader.ReadByte()));
        if (!TunnelEndpoint.IsValidLabel(code.Tunnel))
            return false;
        code.Token = Convert.ToHexString(reader.Read(TokenLength)).ToLowerInvariant();
        return true;
    }

    private static bool IsValidRegionGroup(int group) => group is >= 2 and <= 12 and not 9;

    /// <summary>"AABBCC" to "AA:BB:CC".</summary>
    public static string WithColons(string hex) => HexPairs().Replace(hex, "$1:");

    internal static string Base32Encode(ReadOnlySpan<byte> data)
    {
        var text = new StringBuilder();
        var buffer = 0;
        var bits = 0;
        foreach (var b in data)
        {
            buffer = ((buffer << 8) | b) & 0xFFFF;
            for (bits += 8; bits >= 5; bits -= 5)
                text.Append(Alphabet[(buffer >> (bits - 5)) & 0x1F]);
        }
        if (bits > 0)
            text.Append(Alphabet[(buffer << (5 - bits)) & 0x1F]);
        return text.ToString();
    }

    internal static byte[]? Base32Decode(string text)
    {
        var bytes = new List<byte>();
        var buffer = 0;
        var bits = 0;
        foreach (var c in text)
        {
            var value = Alphabet.IndexOf(c);
            if (value < 0)
                return null;
            buffer = ((buffer << 5) | value) & 0xFFFF;
            bits += 5;
            if (bits >= 8)
            {
                bytes.Add((byte)(buffer >> (bits - 8)));
                bits -= 8;
            }
        }
        return bytes.ToArray();
    }

    private sealed class ByteReader(byte[] data, int position)
    {
        public int Position { get; private set; } = position;

        public byte ReadByte() => Read(1)[0];

        public byte[] Read(int count)
        {
            if (Position + count > data.Length)
                throw new FormatException("join code is truncated");
            var slice = data.AsSpan(Position, count).ToArray();
            Position += count;
            return slice;
        }

        public string ReadIPv4() => new IPAddress(Read(4)).ToString();
    }
}
