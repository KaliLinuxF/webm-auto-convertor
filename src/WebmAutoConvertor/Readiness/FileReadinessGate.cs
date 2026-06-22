using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WebmAutoConvertor.Options;

namespace WebmAutoConvertor.Readiness;

public enum ReadinessResult
{
    Ready,
    Gone,
    TimedOut
}

public sealed class FileReadinessGate
{
    private readonly IOptionsMonitor<ConverterOptions> _options;
    private readonly ILogger<FileReadinessGate> _logger;

    public FileReadinessGate(IOptionsMonitor<ConverterOptions> options, ILogger<FileReadinessGate> logger)
    {
        _options = options;
        _logger = logger;
    }

    public async Task<ReadinessResult> WaitUntilReadyAsync(string path, CancellationToken ct)
    {
        var o = _options.CurrentValue;
        var pollMs = Math.Max(50, o.PollIntervalMs);
        var requiredStable = Math.Max(1, o.StableChecks);
        var deadline = DateTime.UtcNow.AddSeconds(Math.Max(1, o.ReadinessTimeoutSec));

        long lastSize = -1;
        long lastWriteTicks = -1;
        int stable = 0;

        while (!ct.IsCancellationRequested)
        {
            if (DateTime.UtcNow > deadline)
            {
                _logger.LogWarning("Readiness timed out for {Path}.", path);
                return ReadinessResult.TimedOut;
            }

            FileInfo info;
            try
            {
                info = new FileInfo(path);
                info.Refresh();
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Stat failed for {Path}; retrying.", path);
                await Task.Delay(pollMs, ct).ConfigureAwait(false);
                continue;
            }

            if (!info.Exists)
                return ReadinessResult.Gone;

            if ((info.Attributes & (FileAttributes.Offline | FileAttributes.ReparsePoint)) != 0)
            {
                _logger.LogDebug("Skipping cloud/offline placeholder {Path} (attrs {Attrs}).", path, info.Attributes);
                await Task.Delay(pollMs, ct).ConfigureAwait(false);
                continue;
            }

            var size = info.Length;
            var writeTicks = info.LastWriteTimeUtc.Ticks;

            if (size <= 0)
            {
                stable = 0;
                lastSize = size;
                lastWriteTicks = writeTicks;
                await Task.Delay(pollMs, ct).ConfigureAwait(false);
                continue;
            }

            var metadataStable = size == lastSize && writeTicks == lastWriteTicks;
            lastSize = size;
            lastWriteTicks = writeTicks;

            if (!metadataStable)
            {
                stable = 0;
                await Task.Delay(pollMs, ct).ConfigureAwait(false);
                continue;
            }

            if (!TryExclusiveOpen(path))
            {
                stable = 0;
                await Task.Delay(pollMs, ct).ConfigureAwait(false);
                continue;
            }

            if (++stable >= requiredStable)
                return ReadinessResult.Ready;

            await Task.Delay(pollMs, ct).ConfigureAwait(false);
        }

        ct.ThrowIfCancellationRequested();
        return ReadinessResult.TimedOut;
    }

    private static bool TryExclusiveOpen(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
