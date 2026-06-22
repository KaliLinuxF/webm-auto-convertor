using Microsoft.Extensions.Options;

namespace WebmAutoConvertor.Options;

public sealed class ConverterOptionsValidator : IValidateOptions<ConverterOptions>
{
    private static readonly HashSet<string> Presets = new(StringComparer.OrdinalIgnoreCase)
    {
        "ultrafast", "superfast", "veryfast", "faster", "fast",
        "medium", "slow", "slower", "veryslow", "placebo"
    };

    private static readonly HashSet<string> Containers = new(StringComparer.OrdinalIgnoreCase)
    {
        "mp4", "mkv", "mov", "webm", "webp", "m4v", "avi"
    };

    private static readonly HashSet<string> Conflicts = new(StringComparer.OrdinalIgnoreCase)
    {
        "rename", "overwrite", "skip"
    };

    public ValidateOptionsResult Validate(string? name, ConverterOptions o)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(o.WatchFolder))
            errors.Add("WatchFolder must be set.");

        if (o.Crf is < 0 or > 63)
            errors.Add($"Crf must be 0-63 (got {o.Crf}).");

        if (!Presets.Contains(o.Preset))
            errors.Add($"Preset '{o.Preset}' is not a valid ffmpeg preset.");

        if (o.MaxConcurrentConversions < 1)
            errors.Add("MaxConcurrentConversions must be >= 1.");

        if (!Conflicts.Contains(o.OnConflict))
            errors.Add($"OnConflict must be one of: rename, overwrite, skip (got '{o.OnConflict}').");

        var container = o.ContainerExtension();
        if (!Containers.Contains(container))
            errors.Add($"Format '{o.Format}' is not a supported container.");

        if (o.PollIntervalMs < 50)
            errors.Add("PollIntervalMs must be >= 50.");

        if (o.StableChecks < 1)
            errors.Add("StableChecks must be >= 1.");

        if (o.QueueCapacity < 1)
            errors.Add("QueueCapacity must be >= 1.");

        if (!string.IsNullOrWhiteSpace(o.WatchFolder))
        {
            var watch = Path.GetFullPath(o.WatchFolder);
            var output = o.ResolvedOutputFolder();

            if (PathsEqual(watch, output))
                errors.Add("OutputFolder must not be the same as WatchFolder (re-processing loop risk).");
            else if (o.IncludeSubdirectories && IsInside(output, watch))
                errors.Add("With IncludeSubdirectories enabled, OutputFolder must be outside WatchFolder.");

            if ((container == "webm" || container == "webp") && (PathsEqual(watch, output) || IsInside(output, watch)))
                errors.Add("Output container webm/webp is not allowed inside the watched folder (infinite re-processing loop).");
        }

        return errors.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(errors);
    }

    private static bool PathsEqual(string a, string b) =>
        string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    private static bool IsInside(string child, string parent)
    {
        var c = Normalize(child);
        var p = Normalize(parent);
        return c.StartsWith(p + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalize(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
