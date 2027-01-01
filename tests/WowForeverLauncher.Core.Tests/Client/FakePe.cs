using System.Text;

namespace WowForeverLauncher.Core.Tests.Client;

/// <summary>Builds a tiny but valid PE file (one .rsrc section) whose only resources are a decoy icon directory and a VS_VERSION_INFO.</summary>
internal static class FakePe
{
    public static byte[] Build(string? fileVersion, string? productVersion = null, Version? fixedVersion = null, bool pe32Plus = true)
    {
        var blob = VersionBlob(fileVersion, productVersion, fixedVersion);
        const int rawPointer = 0x200, virtualAddress = 0x1000;
        // resource section layout: root dir (2 entries) | icon dir (empty) | version name dir | version lang dir | data entry | blob
        const int rootDir = 0, iconDir = 16 + 16, nameDir = iconDir + 16, langDir = nameDir + 24, dataEntry = langDir + 24, blobAt = dataEntry + 16;
        var rsrc = new byte[blobAt + blob.Length];
        void U16(int at, int v) => BitConverter.GetBytes((ushort)v).CopyTo(rsrc, at);
        void U32(int at, uint v) => BitConverter.GetBytes(v).CopyTo(rsrc, at);
        U16(rootDir + 14, 2);
        U32(rootDir + 16, 3); U32(rootDir + 20, 0x80000000 | iconDir);          // RT_ICON, decoy
        U32(rootDir + 24, 16); U32(rootDir + 28, 0x80000000 | nameDir);         // RT_VERSION
        U16(nameDir + 14, 1); U32(nameDir + 16, 1); U32(nameDir + 20, 0x80000000 | langDir);
        U16(langDir + 14, 1); U32(langDir + 16, 0x409); U32(langDir + 20, dataEntry);
        U32(dataEntry, virtualAddress + blobAt); U32(dataEntry + 4, (uint)blob.Length);
        blob.CopyTo(rsrc, blobAt);

        int optionalSize = pe32Plus ? 240 : 224;
        var file = new byte[rawPointer + rsrc.Length];
        file[0] = (byte)'M'; file[1] = (byte)'Z';
        BitConverter.GetBytes(0x40).CopyTo(file, 0x3C);
        Encoding.ASCII.GetBytes("PE").CopyTo(file, 0x40);
        BitConverter.GetBytes((ushort)(pe32Plus ? 0x8664 : 0x14C)).CopyTo(file, 0x44);
        BitConverter.GetBytes((ushort)1).CopyTo(file, 0x46);
        BitConverter.GetBytes((ushort)optionalSize).CopyTo(file, 0x54);
        int optional = 0x58;
        BitConverter.GetBytes((ushort)(pe32Plus ? 0x20B : 0x10B)).CopyTo(file, optional);
        int directories = optional + (pe32Plus ? 112 : 96);
        BitConverter.GetBytes((uint)virtualAddress).CopyTo(file, directories + 8 * 2);
        BitConverter.GetBytes((uint)rsrc.Length).CopyTo(file, directories + 8 * 2 + 4);
        int section = optional + optionalSize;
        Encoding.ASCII.GetBytes(".rsrc").CopyTo(file, section);
        BitConverter.GetBytes((uint)rsrc.Length).CopyTo(file, section + 8);
        BitConverter.GetBytes((uint)virtualAddress).CopyTo(file, section + 12);
        BitConverter.GetBytes((uint)rsrc.Length).CopyTo(file, section + 16);
        BitConverter.GetBytes((uint)rawPointer).CopyTo(file, section + 20);
        rsrc.CopyTo(file, rawPointer);
        return file;
    }

    public static void Write(string path, string? fileVersion, string? productVersion = null, Version? fixedVersion = null, bool pe32Plus = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Build(fileVersion, productVersion, fixedVersion, pe32Plus));
    }

    private static byte[] VersionBlob(string? fileVersion, string? productVersion, Version? fixedVersion)
    {
        var strings = new List<byte[]>();
        if (fileVersion is not null)
            strings.Add(Node("FileVersion", Text(fileVersion), 1, valueChars: fileVersion.Length + 1));
        if (productVersion is not null)
            strings.Add(Node("ProductVersion", Text(productVersion), 1, valueChars: productVersion.Length + 1));
        var table = Node("040904B0", [], 1, 0, strings);
        var info = Node("StringFileInfo", [], 1, 0, [table]);
        var children = new List<byte[]> { info };
        byte[] fixedInfo = [];
        if (fixedVersion is not null)
        {
            fixedInfo = new byte[52];
            BitConverter.GetBytes(0xFEEF04BDu).CopyTo(fixedInfo, 0);
            BitConverter.GetBytes((uint)((fixedVersion.Major << 16) | fixedVersion.Minor)).CopyTo(fixedInfo, 8);
            BitConverter.GetBytes((uint)((fixedVersion.Build << 16) | fixedVersion.Revision)).CopyTo(fixedInfo, 12);
        }
        return Node("VS_VERSION_INFO", fixedInfo, 0, fixedInfo.Length, children);
    }

    private static byte[] Text(string s) => Encoding.Unicode.GetBytes(s + "\0");

    /// <summary>length, valueLength, type, key, pad, value, pad, children (each child padded to 4).</summary>
    private static byte[] Node(string key, byte[] value, int type, int valueChars, List<byte[]>? children = null)
    {
        var bytes = new List<byte> { 0, 0 };
        bytes.AddRange(BitConverter.GetBytes((ushort)valueChars));
        bytes.AddRange(BitConverter.GetBytes((ushort)type));
        bytes.AddRange(Encoding.Unicode.GetBytes(key + "\0"));
        Pad(bytes);
        bytes.AddRange(value);
        Pad(bytes);
        foreach (var child in children ?? [])
        {
            bytes.AddRange(child);
            Pad(bytes);
        }
        var result = bytes.ToArray();
        BitConverter.GetBytes((ushort)result.Length).CopyTo(result, 0);
        return result;
    }

    private static void Pad(List<byte> bytes)
    {
        while (bytes.Count % 4 != 0)
            bytes.Add(0);
    }
}
