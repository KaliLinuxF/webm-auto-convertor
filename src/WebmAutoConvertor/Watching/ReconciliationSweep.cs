using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WebmAutoConvertor.Options;

namespace WebmAutoConvertor.Watching;

public sealed class ReconciliationSweep
{
    private readonly IOptionsMonitor<ConverterOptions> _options;
    private readonly ILogger<ReconciliationSweep> _logger;

    public ReconciliationSweep(IOptionsMonitor<ConverterOptions> options, ILogger<ReconciliationSweep> logger)
    {
        _options = options;
        _logger = logger;
    }

    public async Task RunAsync(Action<string> enqueue, CancellationToken ct)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(30, _options.CurrentValue.ReconciliationIntervalSec));
        using var timer = new PeriodicTimer(interval);

        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
        {
            try
            {
                Sweep(enqueue);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Reconciliation sweep failed.");
            }
        }
    }

    public int Sweep(Action<string> enqueue)
    {
        var o = _options.CurrentValue;
        var folder = Path.GetFullPath(o.WatchFolder);
        if (!Directory.Exists(folder))
            return 0;

        var option = o.IncludeSubdirectories ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        var count = 0;
        foreach (var file in Directory.EnumerateFiles(folder, "*.webm", option))
        {
            enqueue(file);
            count++;
        }

        if (count > 0)
            _logger.LogDebug("Reconciliation enqueued {Count} candidate file(s).", count);

        return count;
    }
}
