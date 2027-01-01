using System.Text;

namespace WowForeverLauncher.Core.Client;

/// <summary>The version of a Windows executable, read from its VS_VERSION_INFO resource by parsing the PE file (no Windows API).</summary>
public sealed record PeVersion(string? FileVersion, string? ProductVersion, Version? FixedFileVersion)
{
    /// <summary>The string a player sees (like <c>FileVersionInfo.FileVersion</c>). Never the fixed binary version: its fields are 16 bits, so a build above 65535 is cut.</summary>
    public string? Display => FileVersion ?? ProductVersion;
}

public static class PeVersionReader
{
    private const uint RtVersion = 16;
    private const uint FixedFileInfoSignature = 0xFEEF04BD;
    private const int MaxResourceBytes = 1 << 20;

    /// <summary>Null when the file is missing, not a PE, or has no version resource.</summary>
    public static PeVersion? Read(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            return Read(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return null;
        }
    }

    private readonly record struct Section(uint VirtualAddress, uint VirtualSize, uint RawSize, uint RawPointer);

    private static PeVersion? Read(FileStream file)
    {
        var dos = ReadAt(file, 0, 64);
        if (dos[0] != 'M' || dos[1] != 'Z')
            return null;
        long pe = BitConverter.ToUInt32(dos, 0x3C);
        var head = ReadAt(file, pe, 24);
        if (head[0] != 'P' || head[1] != 'E' || head[2] != 0 || head[3] != 0)
            return null;
        int sectionCount = BitConverter.ToUInt16(head, 6);
        int optionalSize = BitConverter.ToUInt16(head, 20);
        long optional = pe + 24;
        if (optionalSize < 2)
            return null;
        var optionalHeader = ReadAt(file, optional, optionalSize);
        int magic = BitConverter.ToUInt16(optionalHeader, 0);
        int directories = magic switch { 0x10B => 96, 0x20B => 112, _ => -1 };
        if (directories < 0 || optionalSize < directories + 8 * 3)
            return null;
        uint resourceRva = BitConverter.ToUInt32(optionalHeader, directories + 8 * 2);
        if (resourceRva == 0)
            return null;

        var table = ReadAt(file, optional + optionalSize, sectionCount * 40);
        var sections = new Section[sectionCount];
        for (int i = 0; i < sectionCount; i++)
        {
            int o = i * 40;
            sections[i] = new Section(BitConverter.ToUInt32(table, o + 12), BitConverter.ToUInt32(table, o + 8),
                BitConverter.ToUInt32(table, o + 16), BitConverter.ToUInt32(table, o + 20));
        }

        long ToFileOffset(uint rva)
        {
            foreach (var s in sections)
            {
                if (rva >= s.VirtualAddress && rva < s.VirtualAddress + Math.Max(s.VirtualSize, s.RawSize))
                    return s.RawPointer + (rva - s.VirtualAddress);
            }
            throw new InvalidDataException("RVA outside every section.");
        }

        long resourceBase = ToFileOffset(resourceRva);
        // type -> name -> language: take the version type, then the first entry of each deeper level
        long versionDir = DescendInto(file, resourceBase, resourceBase, RtVersion);
        long nameDir = DescendInto(file, resourceBase, versionDir, null);
        long dataEntry = FirstEntryOffset(file, resourceBase, nameDir, out bool isDirectory);
        if (isDirectory)
            return null;
        var entry = ReadAt(file, dataEntry, 8);
        uint dataRva = BitConverter.ToUInt32(entry, 0), size = BitConverter.ToUInt32(entry, 4);
        if (size is 0 or > MaxResourceBytes)
            return null;
        return ParseVersionInfo(ReadAt(file, ToFileOffset(dataRva), (int)size));
    }

    /// <summary>The directory at <paramref name="directory"/> has an id entry <paramref name="id"/> (or any entry when null) that is a subdirectory: its offset.</summary>
    private static long DescendInto(FileStream file, long resourceBase, long directory, uint? id)
    {
        var header = ReadAt(file, directory, 16);
        int named = BitConverter.ToUInt16(header, 12), ids = BitConverter.ToUInt16(header, 14);
        var entries = ReadAt(file, directory + 16, (named + ids) * 8);
        for (int i = 0; i < named + ids; i++)
        {
            uint nameOrId = BitConverter.ToUInt32(entries, i * 8), offset = BitConverter.ToUInt32(entries, i * 8 + 4);
            bool isId = i >= named;
            if ((id is null || (isId && nameOrId == id)) && (offset & 0x80000000) != 0)
                return resourceBase + (offset & 0x7FFFFFFF);
        }
        throw new InvalidDataException("No such resource.");
    }

    private static long FirstEntryOffset(FileStream file, long resourceBase, long directory, out bool isDirectory)
    {
        var header = ReadAt(file, directory, 16);
        if (BitConverter.ToUInt16(header, 12) + BitConverter.ToUInt16(header, 14) == 0)
            throw new InvalidDataException("Empty resource directory.");
        uint offset = BitConverter.ToUInt32(ReadAt(file, directory + 16 + 4, 4), 0);
        isDirectory = (offset & 0x80000000) != 0;
        return resourceBase + (offset & 0x7FFFFFFF);
    }

    private static byte[] ReadAt(FileStream file, long offset, int count)
    {
        if (offset < 0 || count < 0 || offset + count > file.Length)
            throw new InvalidDataException("Read outside the file.");
        var buffer = new byte[count];
        file.Seek(offset, SeekOrigin.Begin);
        file.ReadExactly(buffer);
        return buffer;
    }

    private readonly record struct Node(int Length, int ValueLength, int Type, string Key, int ValueStart, int ChildrenStart, int End);

    /// <summary>One VS_VERSIONINFO-style node: length, value length, type, UTF-16 key, value, then child nodes, each part DWORD-aligned.</summary>
    private static Node? ReadNode(byte[] blob, int pos, int limit)
    {
        if (pos + 6 > limit)
            return null;
        int length = BitConverter.ToUInt16(blob, pos);
        int valueLength = BitConverter.ToUInt16(blob, pos + 2);
        int type = BitConverter.ToUInt16(blob, pos + 4);
        int end = Math.Min(pos + length, limit);
        if (length < 6)
            return null;
        int keyStart = pos + 6, keyEnd = keyStart;
        while (keyEnd + 1 < end && (blob[keyEnd] | blob[keyEnd + 1]) != 0)
            keyEnd += 2;
        string key = Encoding.Unicode.GetString(blob, keyStart, keyEnd - keyStart);
        int valueStart = Align4(keyEnd + 2);
        int valueBytes = type == 1 ? valueLength * 2 : valueLength;
        int childrenStart = Align4(valueStart + valueBytes);
        return new Node(length, valueLength, type, key, valueStart, childrenStart, end);
    }

    private static int Align4(int n) => (n + 3) & ~3;

    private static IEnumerable<Node> Children(byte[] blob, Node parent)
    {
        int pos = parent.ChildrenStart;
        while (ReadNode(blob, pos, parent.End) is { } child)
        {
            yield return child;
            pos = Align4(pos + child.Length);
        }
    }

    private static PeVersion? ParseVersionInfo(byte[] blob)
    {
        if (ReadNode(blob, 0, blob.Length) is not { Key: "VS_VERSION_INFO" } root)
            return null;
        Version? fixedVersion = null;
        if (root.ValueLength >= 20 && root.ValueStart + 20 <= blob.Length && BitConverter.ToUInt32(blob, root.ValueStart) == FixedFileInfoSignature)
        {
            uint ms = BitConverter.ToUInt32(blob, root.ValueStart + 8), ls = BitConverter.ToUInt32(blob, root.ValueStart + 12);
            fixedVersion = new Version((int)(ms >> 16), (int)(ms & 0xFFFF), (int)(ls >> 16), (int)(ls & 0xFFFF));
        }

        string? fileVersion = null, productVersion = null;
        foreach (var info in Children(blob, root))
        {
            if (info.Key != "StringFileInfo")
                continue;
            foreach (var table in Children(blob, info))
            {
                foreach (var item in Children(blob, table))
                {
                    if (item.Type != 1)
                        continue;
                    var text = Encoding.Unicode.GetString(blob, item.ValueStart, Math.Max(0, Math.Min(item.ValueLength * 2, item.End - item.ValueStart))).TrimEnd('\0');
                    if (item.Key == "FileVersion")
                        fileVersion ??= text;
                    else if (item.Key == "ProductVersion")
                        productVersion ??= text;
                }
            }
        }
        return fileVersion is null && productVersion is null && fixedVersion is null ? null : new PeVersion(fileVersion, productVersion, fixedVersion);
    }
}
