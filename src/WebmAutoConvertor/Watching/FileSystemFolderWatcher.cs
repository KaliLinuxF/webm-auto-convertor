using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WebmAutoConvertor.Options;

namespace WebmAutoConvertor.Watching;

public sealed class FileSystemFolderWatcher : IDisposable
{
    private static readonly TimeSpan HealthInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan UncPollInterval = TimeSpan.FromSeconds(10);

    private readonly IOptionsMonitor<ConverterOptions> _options;
    private readonly ILogger<FileSystemFolderWatcher> _logger;
    private readonly object _gate = new();

    private FileSystemWatcher? _fsw;
    private Timer? _health;
    private Timer? _uncPoll;
    private Action<string>? _enqueue;
    private string _watchFolder = string.Empty;
    private bool _disposed;

    public FileSystemFolderWatcher(IOptionsMonitor<ConverterOptions> options, ILogger<FileSystemFolderWatcher> logger)
    {
        _options = options;
        _logger = logger;
    }

    public void Start(Action<string> enqueue)
    {
        _enqueue = enqueue;
        Build();
        _health = new Timer(_ => HealthCheck(), null, HealthInterval, HealthInterval);
    }

    public void Restart()
    {
        _logger.LogInformation("Rebuilding folder watcher (configuration changed).");
        Build();
    }

    private void Build()
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            var o = _options.CurrentValue;
            _watchFolder = Path.GetFullPath(o.WatchFolder);
            DisposeFsw();
            DisposeUncPoll();

            if (!Directory.Exists(_watchFolder))
            {
                _logger.LogWarning("Watch folder {Folder} does not exist yet; will retry.", _watchFolder);
                return;
            }

            if (IsUnc(_watchFolder))
            {
                _logger.LogWarning(
                    "Watch folder {Folder} is a network path; FileSystemWatcher is unreliable over SMB, falling back to polling every {Seconds}s.",
                    _watchFolder, UncPollInterval.TotalSeconds);
                Rescan();
                _uncPoll = new Timer(_ => Rescan(), null, UncPollInterval, UncPollInterval);
                return;
            }

            _fsw = new FileSystemWatcher(_watchFolder, "*.webm")
            {
                IncludeSubdirectories = o.IncludeSubdirectories,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                InternalBufferSize = 64 * 1024
            };
            _fsw.Created += OnEvent;
            _fsw.Renamed += OnRenamed;
            _fsw.Error += OnError;
            _fsw.EnableRaisingEvents = true;

            _logger.LogInformation("Watching {Folder} (subdirectories: {Sub}).", _watchFolder, o.IncludeSubdirectories);
        }
    }

    private void OnEvent(object sender, FileSystemEventArgs e) => _enqueue?.Invoke(e.FullPath);

    private void OnRenamed(object sender, RenamedEventArgs e) => _enqueue?.Invoke(e.FullPath);

    private void OnError(object sender, ErrorEventArgs e)
    {
        _logger.LogWarning(e.GetException(), "FileSystemWatcher error; rescanning and rebuilding.");
        Rescan();
        Build();
    }

    private void HealthCheck()
    {
        try
        {
            lock (_gate)
            {
                if (_disposed)
                    return;

                var current = Path.GetFullPath(_options.CurrentValue.WatchFolder);
                var healthy = _fsw is { EnableRaisingEvents: true }
                              && Directory.Exists(_watchFolder)
                              && string.Equals(current, _watchFolder, StringComparison.OrdinalIgnoreCase);

                var uncHealthy = _uncPoll is not null && Directory.Exists(_watchFolder)
                                 && string.Equals(current, _watchFolder, StringComparison.OrdinalIgnoreCase);

                if (!healthy && !uncHealthy)
                    Build();
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Watcher health check failed.");
        }
    }

    private void Rescan()
    {
        try
        {
            if (!Directory.Exists(_watchFolder))
                return;

            var option = _options.CurrentValue.IncludeSubdirectories
                ? SearchOption.AllDirectories
                : SearchOption.TopDirectoryOnly;

            foreach (var file in Directory.EnumerateFiles(_watchFolder, "*.webm", option))
                _enqueue?.Invoke(file);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Rescan of {Folder} failed.", _watchFolder);
        }
    }

    private static bool IsUnc(string path) => path.StartsWith(@"\\", StringComparison.Ordinal);

    private void DisposeFsw()
    {
        if (_fsw is null)
            return;
        try
        {
            _fsw.EnableRaisingEvents = false;
            _fsw.Created -= OnEvent;
            _fsw.Renamed -= OnRenamed;
            _fsw.Error -= OnError;
            _fsw.Dispose();
        }
        catch { /* ignore */ }
        _fsw = null;
    }

    private void DisposeUncPoll()
    {
        _uncPoll?.Dispose();
        _uncPoll = null;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _health?.Dispose();
            DisposeUncPoll();
            DisposeFsw();
        }
    }
}
