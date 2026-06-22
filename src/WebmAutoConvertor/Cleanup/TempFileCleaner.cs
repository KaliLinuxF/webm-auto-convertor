using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WebmAutoConvertor.Options;

namespace WebmAutoConvertor.Cleanup;

public sealed class TempFileCleaner
{
    private readonly IOptionsMonitor<ConverterOptions> _options;
    private readonly ILogger<TempFileCleaner> _logger;

    public TempFileCleaner(IOptionsMonitor<ConverterOptions> options, ILogger<TempFileCleaner> logger)
    {
        _options = options;
        _logger = logger;
    }

    public void CleanOrphans()
    {
        var outputFolder = _options.CurrentValue.ResolvedOutputFolder();
        if (!Directory.Exists(outputFolder))
            return;

        foreach (var file in Directory.EnumerateFiles(outputFolder, "~tmp_*.part", SearchOption.TopDirectoryOnly))
        {
            try
            {
                File.Delete(file);
                _logger.LogInformation("Removed orphan temp file {File}.", file);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not remove orphan temp file {File}.", file);
            }
        }
    }

    public void MoveToFailed(string sourcePath, string? errorDetail)
    {
        try
        {
            var outputFolder = _options.CurrentValue.ResolvedOutputFolder();
            var failedDir = Path.Combine(outputFolder, "failed");
            Directory.CreateDirectory(failedDir);

            var name = Path.GetFileName(sourcePath);
            var target = Path.Combine(failedDir, name);
            target = MakeUnique(target);

            File.Move(sourcePath, target);
            _logger.LogWarning("Moved failed source to {Target}.", target);

            if (!string.IsNullOrWhiteSpace(errorDetail))
                File.WriteAllText(target + ".log", errorDetail);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to move {Source} into the failed folder.", sourcePath);
        }
    }

    private static string MakeUnique(string path)
    {
        if (!File.Exists(path))
            return path;

        var dir = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var i = 1; ; i++)
        {
            var candidate = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!File.Exists(candidate))
                return candidate;
        }
    }
}
