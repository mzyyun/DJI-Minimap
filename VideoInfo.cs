using System.Buffers.Binary;
using System.Text;

namespace DjiMinimap;

internal record VideoInfo(double Duration, double? Fps, bool VariableRate)
{
    private record Box(string Name, long Start, long End);

    public static VideoInfo Read(string path)
    {
        using var stream = File.OpenRead(path);
        var root = new Box("", 0, stream.Length);
        var moov = Children(stream, root).FirstOrDefault(x => x.Name == "moov")
            ?? throw new InvalidDataException("找不到 MP4 的 moov 数据。");
        var header = Find(stream, moov, "mvhd") ?? throw new InvalidDataException("缺少 MP4 时长。");
        double duration = Clock(stream, header).Seconds;
        foreach (var track in Children(stream, moov).Where(x => x.Name == "trak"))
        {
            var media = Find(stream, track, "mdia");
            if (media is null) continue;
            var handler = Find(stream, media, "hdlr");
            if (handler is null || handler.End - handler.Start < 12) continue;
            stream.Position = handler.Start + 8;
            var tag = new byte[4];
            stream.ReadExactly(tag);
            if (Encoding.ASCII.GetString(tag) != "vide") continue;

            var timeHeader = Find(stream, media, "mdhd");
            var info = Find(stream, media, "minf");
            var table = info is null ? null : Find(stream, info, "stbl");
            var timing = table is null ? null : Find(stream, table, "stts");
            if (timeHeader is null || timing is null || timing.End - timing.Start < 8) break;
            uint scale = Clock(stream, timeHeader).Scale;
            stream.Position = timing.Start + 4;
            uint entries = Read32(stream);
            if (entries > (timing.End - stream.Position) / 8 || entries > 1_000_000) break;
            double samples = 0, ticks = 0;
            uint firstDelta = 0;
            bool variable = false;
            for (int i = 0; i < entries; i++)
            {
                uint count = Read32(stream), delta = Read32(stream);
                if (i == 0) firstDelta = delta;
                else if (delta != firstDelta && !(i + 1 == entries && count == 1)) variable = true;
                samples += count;
                ticks += (double)count * delta;
            }
            double fps = !variable && firstDelta > 0 ? (double)scale / firstDelta :
                ticks > 0 ? samples * scale / ticks : 0;
            return new(duration, fps is >= 1 and <= 240 ? fps : null, variable);
        }
        return new(duration, null, false);
    }

    private static (uint Scale, double Seconds) Clock(Stream stream, Box box)
    {
        stream.Position = box.Start;
        int version = stream.ReadByte();
        if (version is not (0 or 1) || box.End - box.Start < (version == 1 ? 32 : 20))
            throw new InvalidDataException("MP4 时间字段无效。");
        stream.Position = box.Start + (version == 1 ? 20 : 12);
        uint scale = Read32(stream);
        ulong ticks = version == 1 ? Read64(stream) : Read32(stream);
        if (scale == 0) throw new InvalidDataException("MP4 时间单位无效。");
        return (scale, (double)ticks / scale);
    }

    private static Box? Find(Stream stream, Box parent, string name) =>
        Children(stream, parent).FirstOrDefault(x => x.Name == name);

    private static IEnumerable<Box> Children(Stream stream, Box parent)
    {
        long position = parent.Start;
        byte[] name = new byte[4];
        while (parent.End - position >= 8)
        {
            stream.Position = position;
            ulong size = Read32(stream);
            stream.ReadExactly(name);
            if (size == 1) size = Read64(stream);
            if (size == 0) size = (ulong)(parent.End - position);
            if (size > (ulong)(parent.End - position) || size < (ulong)(stream.Position - position))
                throw new InvalidDataException("MP4 区块大小无效。");
            long end = position + (long)size;
            yield return new(Encoding.ASCII.GetString(name), stream.Position, end);
            position = end;
        }
    }

    private static uint Read32(Stream stream)
    {
        Span<byte> buffer = stackalloc byte[4];
        stream.ReadExactly(buffer);
        return BinaryPrimitives.ReadUInt32BigEndian(buffer);
    }

    private static ulong Read64(Stream stream)
    {
        Span<byte> buffer = stackalloc byte[8];
        stream.ReadExactly(buffer);
        return BinaryPrimitives.ReadUInt64BigEndian(buffer);
    }
}
