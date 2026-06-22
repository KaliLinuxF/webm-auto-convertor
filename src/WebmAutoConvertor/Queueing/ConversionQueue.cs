using System.Collections.Concurrent;
using System.Threading.Channels;

namespace WebmAutoConvertor.Queueing;

public sealed class ConversionQueue
{
    private readonly Channel<string> _channel;
    private readonly ConcurrentDictionary<string, byte> _pending = new(StringComparer.OrdinalIgnoreCase);

    public ConversionQueue(int capacity)
    {
        _channel = Channel.CreateBounded<string>(new BoundedChannelOptions(Math.Max(1, capacity))
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false,
            SingleWriter = false
        });
    }

    public ChannelReader<string> Reader => _channel.Reader;

    public bool TryEnqueue(string fullPath)
    {
        var key = Normalize(fullPath);
        if (!_pending.TryAdd(key, 0))
            return false;

        if (_channel.Writer.TryWrite(key))
            return true;

        _pending.TryRemove(key, out _);
        return false;
    }

    public void MarkDone(string fullPath) => _pending.TryRemove(Normalize(fullPath), out _);

    public void Complete() => _channel.Writer.TryComplete();

    private static string Normalize(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
