namespace SerialPortClient;

public interface ISerialFrameParser
{
    bool TryExtractFrame(List<byte> cache, out byte[] frame);
}

public sealed class Aa55FrameParser : ISerialFrameParser
{
    private const byte Header1 = 0xAA;
    private const byte Header2 = 0x55;
    private const byte Tail1 = 0x0D;
    private const byte Tail2 = 0x0A;
    private const int MinimumFrameLength = 5;

    public bool TryExtractFrame(List<byte> cache, out byte[] frame)
    {
        frame = Array.Empty<byte>();

        if (cache.Count < MinimumFrameLength)
        {
            return false;
        }

        int headerIndex = FindHeader(cache);
        if (headerIndex < 0)
        {
            cache.Clear();
            return false;
        }

        if (headerIndex > 0)
        {
            cache.RemoveRange(0, headerIndex);
        }

        if (cache.Count < MinimumFrameLength)
        {
            return false;
        }

        int payloadLength = cache[2];
        int frameLength = 2 + 1 + payloadLength + 2;

        if (cache.Count < frameLength)
        {
            return false;
        }

        bool validTail = cache[frameLength - 2] == Tail1 &&
            cache[frameLength - 1] == Tail2;

        if (!validTail)
        {
            cache.RemoveAt(0);
            return false;
        }

        frame = cache.GetRange(0, frameLength).ToArray();
        cache.RemoveRange(0, frameLength);
        return true;
    }

    private static int FindHeader(List<byte> cache)
    {
        for (int index = 0; index < cache.Count - 1; index++)
        {
            if (cache[index] == Header1 && cache[index + 1] == Header2)
            {
                return index;
            }
        }

        return -1;
    }
}

public sealed class RawBlockFrameParser : ISerialFrameParser
{
    public bool TryExtractFrame(List<byte> cache, out byte[] frame)
    {
        frame = Array.Empty<byte>();

        if (cache.Count == 0)
        {
            return false;
        }

        frame = cache.ToArray();
        cache.Clear();
        return true;
    }
}
