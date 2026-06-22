using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace WebmAutoConvertor.State;

public sealed class ProcessedLedger
{
    private sealed class Entry
    {
        public long Size { get; set; }
        public long LastWriteUtcTicks { get; set; }
        public DateTime ProcessedAtUtc { get; set; }
        public string OutputPath { get; set; } = string.Empty;
    }

    private readonly object _gate = new();
    private readonly ILogger<ProcessedLedger> _logger;
    private readonly string _path;
    private Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

    public ProcessedLedger(ILogger<ProcessedLedger> logger)
    {
        _logger = logger;
        _path = AppPaths.LedgerFile;
        Load();
    }

    public bool IsProcessed(string fullPath, long size, DateTime lastWriteUtc)
    {
        var key = Normalize(fullPath);
        lock (_gate)
        {
            return _entries.TryGetValue(key, out var e)
                   && e.Size == size
                   && e.LastWriteUtcTicks == lastWriteUtc.Ticks;
        }
    }

    public void MarkProcessed(string fullPath, long size, DateTime lastWriteUtc, string outputPath)
    {
        var key = Normalize(fullPath);
        lock (_gate)
        {
            _entries[key] = new Entry
            {
                Size = size,
                LastWriteUtcTicks = lastWriteUtc.Ticks,
                ProcessedAtUtc = DateTime.UtcNow,
                OutputPath = outputPath
            };
            Save();
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path))
                return;

            var json = File.ReadAllText(_path);
            var loaded = JsonSerializer.Deserialize<Dictionary<string, Entry>>(json);
            if (loaded is null)
                return;

            _entries = new Dictionary<string, Entry>(
                loaded.Where(kvp => File.Exists(kvp.Key)),
                StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load ledger from {Path}; starting empty.", _path);
            _entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void Save()
    {
        try
        {
            AppPaths.EnsureDataRoot();
            var tmp = _path + ".tmp";
            var json = JsonSerializer.Serialize(_entries, new JsonSerializerOptions { WriteIndented = false });
            File.WriteAllText(tmp, json);
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to persist ledger to {Path}.", _path);
        }
    }

    private static string Normalize(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
