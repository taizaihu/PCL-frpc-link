using System.IO.Compression;

namespace PCLCS.Minecraft;

/// <summary>Reads only the album metadata from a Java Edition level.dat.</summary>
public sealed class WorldSaveMetadata {
    public string? Name { get; private set; }
    public string? Version { get; private set; }
    public DateTimeOffset? LastPlayed { get; private set; }

    public static WorldSaveMetadata Read(string path) {
        const int maximumBytes = 8 * 1024 * 1024;
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var bytes = new MemoryStream();
        var buffer = new byte[8192];
        int count;
        while ((count = gzip.Read(buffer, 0, buffer.Length)) != 0) {
            if (bytes.Length + count > maximumBytes) throw new InvalidDataException("level.dat is too large");
            bytes.Write(buffer, 0, count);
        }
        bytes.Position = 0;
        using var reader = new BinaryReader(bytes);
        if (reader.ReadByte() != 10) throw new InvalidDataException("Missing NBT root compound");
        ReadText(reader);
        var result = new WorldSaveMetadata();
        ReadCompound(reader, result, 0, "");
        return result;
    }

    private static void ReadCompound(BinaryReader reader, WorldSaveMetadata result, int depth, string context) {
        CheckDepth(depth);
        byte type;
        while ((type = reader.ReadByte()) != 0) {
            var name = ReadText(reader);
            if (depth == 0 && type == 10 && name == "Data") {
                ReadCompound(reader, result, depth + 1, "Data");
            } else if (context == "Data" && type == 10 && name == "Version") {
                ReadCompound(reader, result, depth + 1, "Version");
            } else if (context == "Data" && type == 8 && name == "LevelName") {
                result.Name = ReadText(reader);
            } else if (context == "Version" && type == 8 && name == "Name") {
                result.Version = ReadText(reader);
            } else if (context == "Data" && type == 4 && name == "LastPlayed") {
                long milliseconds = 0;
                for (var i = 0; i < 8; i++) milliseconds = (milliseconds << 8) | reader.ReadByte();
                if (milliseconds > 0 && milliseconds <= 253402300799999L) result.LastPlayed = DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
            } else {
                SkipPayload(reader, type, depth + 1);
            }
        }
    }

    private static void SkipPayload(BinaryReader reader, byte type, int depth) {
        CheckDepth(depth);
        switch (type) {
            case 1: Skip(reader, 1); break;
            case 2: Skip(reader, 2); break;
            case 3: case 5: Skip(reader, 4); break;
            case 4: case 6: Skip(reader, 8); break;
            case 7: Skip(reader, ReadCount(reader)); break;
            case 8: Skip(reader, ReadUnsignedShort(reader)); break;
            case 9:
                var entryType = reader.ReadByte();
                var count = ReadCount(reader);
                if (count > Remaining(reader)) throw new InvalidDataException("Invalid NBT list size");
                for (var i = 0; i < count; i++) SkipPayload(reader, entryType, depth + 1);
                break;
            case 10:
                byte child;
                while ((child = reader.ReadByte()) != 0) {
                    Skip(reader, ReadUnsignedShort(reader));
                    SkipPayload(reader, child, depth + 1);
                }
                break;
            case 11: Skip(reader, (long)ReadCount(reader) * 4); break;
            case 12: Skip(reader, (long)ReadCount(reader) * 8); break;
            default: throw new InvalidDataException("Unsupported NBT tag");
        }
    }

    private static int ReadUnsignedShort(BinaryReader reader) => (reader.ReadByte() << 8) | reader.ReadByte();

    private static int ReadCount(BinaryReader reader) {
        var value = (ReadUnsignedShort(reader) << 16) | ReadUnsignedShort(reader);
        if (value < 0) throw new InvalidDataException("Negative NBT collection size");
        return value;
    }

    private static string ReadText(BinaryReader reader) {
        var length = ReadUnsignedShort(reader);
        if (length > Remaining(reader)) throw new EndOfStreamException();
        // Java writes modified UTF-8. Decode UTF-16 code units directly to preserve surrogate pairs.
        var data = reader.ReadBytes(length);
        var chars = new StringBuilder(length);
        for (var i = 0; i < data.Length; i++) {
            int first = data[i];
            if (first < 0x80) {
                chars.Append((char)first);
            } else if ((first & 0xe0) == 0xc0 && i + 1 < data.Length && (data[i + 1] & 0xc0) == 0x80) {
                chars.Append((char)(((first & 0x1f) << 6) | (data[++i] & 0x3f)));
            } else if ((first & 0xf0) == 0xe0 && i + 2 < data.Length && (data[i + 1] & 0xc0) == 0x80 && (data[i + 2] & 0xc0) == 0x80) {
                chars.Append((char)(((first & 0x0f) << 12) | ((data[++i] & 0x3f) << 6) | (data[++i] & 0x3f)));
            } else {
                return Encoding.UTF8.GetString(data);
            }
        }
        return chars.ToString();
    }

    private static void CheckDepth(int depth) {
        if (depth > 64) throw new InvalidDataException("NBT nesting is too deep");
    }

    private static long Remaining(BinaryReader reader) => reader.BaseStream.Length - reader.BaseStream.Position;

    private static void Skip(BinaryReader reader, long count) {
        if (count > Remaining(reader)) throw new EndOfStreamException();
        reader.BaseStream.Position += count;
    }
}
