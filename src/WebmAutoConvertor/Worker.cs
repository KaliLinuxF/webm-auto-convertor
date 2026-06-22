using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WebmAutoConvertor.Cleanup;
using WebmAutoConvertor.Conversion;
using WebmAutoConvertor.Options;
using WebmAutoConvertor.Queueing;
using WebmAutoConvertor.Readiness;
using WebmAutoConvertor.State;
using WebmAutoConvertor.Watching;

namespace WebmAutoConvertor;

public sealed class Worker : BackgroundService
{
    private readonly IOptionsMonitor<ConverterOptions> _options;
    private readonly ConversionQueue _queue;
    private readonly FileSystemFolderWatcher _watcher;
    private readonly ReconciliationSweep _sweep;
    private readonly FileReadinessGate _gate;
    private readonly FfmpegConverter _converter;
    private readonly FfmpegLocator _locator;
    private readonly ProcessedLedger _ledger;
    private readonly TempFileCleaner _cleaner;
    private readonly ILogger<Worker> _logger;

    private string _currentWatchFolder = string.Empty;
    private IDisposable? _optionsChange;

    public Worker(
        IOptionsMonitor<ConverterOptions> options,
        ConversionQueue queue,
        FileSystemFolderWatcher watcher,
        ReconciliationSweep sweep,
        FileReadinessGate gate,
        FfmpegConverter converter,
        FfmpegLocator locator,
        ProcessedLedger ledger,
        TempFileCleaner cleaner,
        ILogger<Worker> logger)
    {
        _options = options;
        _queue = queue;
        _watcher = watcher;
        _sweep = sweep;
        _gate = gate;
        _converter = converter;
        _locator = locator;
        _ledger = ledger;
        _cleaner = cleaner;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = _options.CurrentValue;
        _currentWatchFolder = Path.GetFullPath(o.WatchFolder);
        var concurrency = Math.Min(Math.Max(1, o.MaxConcurrentConversions), Environment.ProcessorCount);

        AppPaths.EnsureDataRoot();
        Directory.CreateDirectory(o.ResolvedOutputFolder());

        _logger.LogInformation(
            "WebM Auto-Convertor starting. Watch={Watch} Output={Output} Format={Format} Codec={Codec} CRF={Crf} Preset={Preset} DeleteOriginal={Delete} Concurrency={Concurrency}",
            _currentWatchFolder, o.ResolvedOutputFolder(), o.Format, o.VideoCodec, o.Crf, o.Preset, o.DeleteOriginal, concurrency);

        if (!_locator.EnsureAvailable(out var ffError))
            _logger.LogError("{Error} Conversions will be deferred until ffmpeg is available.", ffError);

        _cleaner.CleanOrphans();

        _watcher.Start(Enqueue);
        _optionsChange = _options.OnChange(OnOptionsChanged);

        if (o.ProcessExistingOnStartup)
        {
            var existing = _sweep.Sweep(Enqueue);
            if (existing > 0)
                _logger.LogInformation("Queued {Count} pre-existing file(s) on startup.", existing);
        }

        var sweepTask = _sweep.RunAsync(Enqueue, stoppingToken);
        var consumers = Enumerable.Range(0, concurrency)
            .Select(_ => Task.Run(() => ConsumeAsync(stoppingToken), stoppingToken))
            .ToArray();

        try
        {
            await Task.WhenAll(consumers).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // expected on shutdown
        }
        finally
        {
            _queue.Complete();
            try { await sweepTask.ConfigureAwait(false); }
            catch (OperationCanceledException) { /* expected */ }
        }

        _logger.LogInformation("WebM Auto-Convertor stopped.");
    }

    private void Enqueue(string path)
    {
        if (!path.EndsWith(".webm", StringComparison.OrdinalIgnoreCase))
            return;

        string full;
        try { full = Path.GetFullPath(path); }
        catch { return; }

        if (IsUnderOutput(full))
            return;

        _queue.TryEnqueue(full);
    }

    private bool IsUnderOutput(string fullPath)
    {
        try
        {
            var output = Path.TrimEndingDirectorySeparator(_options.CurrentValue.ResolvedOutputFolder());
            var normalized = Path.TrimEndingDirectorySeparator(fullPath);
            return normalized.StartsWith(output + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private async Task ConsumeAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var path in _queue.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    await ProcessOneAsync(path, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Unexpected error processing {Path}.", path);
                }
                finally
                {
                    _queue.MarkDone(path);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // shutdown
        }
    }

    private async Task ProcessOneAsync(string path, CancellationToken ct)
    {
        if (!File.Exists(path))
            return;

        if (!_locator.EnsureAvailable(out var ffError))
        {
            _logger.LogWarning("{Error} Leaving {Path} queued for a later sweep.", ffError, path);
            return;
        }

        if (TryGetStat(path, out var preLength, out var preWrite)
            && _ledger.IsProcessed(path, preLength, preWrite))
        {
            return;
        }

        var readiness = await _gate.WaitUntilReadyAsync(path, ct).ConfigureAwait(false);
        if (readiness == ReadinessResult.Gone)
            return;

        if (readiness == ReadinessResult.TimedOut)
        {
            _cleaner.MoveToFailed(path, "File never became readable (readiness timeout).");
            return;
        }

        FileInfo info;
        try
        {
            info = new FileInfo(path);
            info.Refresh();
            if (!info.Exists)
                return;
        }
        catch
        {
            return;
        }

        if (_ledger.IsProcessed(path, info.Length, info.LastWriteTimeUtc))
        {
            _logger.LogDebug("Already processed, skipping {Path}.", path);
            return;
        }

        var o = _options.CurrentValue;
        var maxAttempts = Math.Max(1, o.MaxRetries);

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            var result = await _converter.ConvertAsync(path, ct).ConfigureAwait(false);

            switch (result.Outcome)
            {
                case ConversionOutcome.Success:
                    _ledger.MarkProcessed(path, info.Length, info.LastWriteTimeUtc, result.OutputPath ?? string.Empty);
                    _logger.LogInformation("Converted {Path} -> {Output}.", path, result.OutputPath);
                    return;

                case ConversionOutcome.Skipped:
                    _ledger.MarkProcessed(path, info.Length, info.LastWriteTimeUtc, result.OutputPath ?? string.Empty);
                    return;

                case ConversionOutcome.Failed:
                    _logger.LogWarning("Conversion attempt {Attempt}/{Max} failed for {Path}: {Error}",
                        attempt, maxAttempts, path, result.Error);

                    if (attempt < maxAttempts)
                    {
                        var backoff = TimeSpan.FromSeconds(Math.Max(1, o.RetryBackoffSec) * attempt);
                        await Task.Delay(backoff, ct).ConfigureAwait(false);
                    }
                    else
                    {
                        var detail = $"{result.Error}{Environment.NewLine}{Environment.NewLine}{result.StdErrTail}";
                        _cleaner.MoveToFailed(path, detail);
                    }
                    break;
            }
        }
    }

    private static bool TryGetStat(string path, out long length, out DateTime lastWriteUtc)
    {
        try
        {
            var info = new FileInfo(path);
            info.Refresh();
            if (info.Exists)
            {
                length = info.Length;
                lastWriteUtc = info.LastWriteTimeUtc;
                return true;
            }
        }
        catch
        {
            // ignore
        }

        length = 0;
        lastWriteUtc = default;
        return false;
    }

    private void OnOptionsChanged(ConverterOptions updated)
    {
        try
        {
            var newWatch = Path.GetFullPath(updated.WatchFolder);
            if (!string.Equals(newWatch, _currentWatchFolder, StringComparison.OrdinalIgnoreCase))
            {
                _currentWatchFolder = newWatch;
                Directory.CreateDirectory(updated.ResolvedOutputFolder());
                _watcher.Restart();
                _logger.LogInformation("Watch folder changed to {Folder}.", newWatch);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Ignoring invalid configuration change; keeping previous settings.");
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Stop requested; cancelling in-flight conversions.");
        _optionsChange?.Dispose();
        _watcher.Dispose();
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }
}
