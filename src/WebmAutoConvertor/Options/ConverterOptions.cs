namespace WebmAutoConvertor.Options;

public sealed class ConverterOptions
{
    public const string SectionName = "Converter";

    public string WatchFolder { get; set; } = string.Empty;

    public string OutputFolder { get; set; } = string.Empty;

    public string Format { get; set; } = "mp4";

    public string VideoCodec { get; set; } = "libx264";

    public string AudioCodec { get; set; } = "aac";

    public int Crf { get; set; } = 18;

    public string Preset { get; set; } = "slow";

    public int AudioBitrateKbps { get; set; } = 192;

    public bool DeleteOriginal { get; set; }

    public string OnConflict { get; set; } = "rename";

    public int MaxConcurrentConversions { get; set; } = 1;

    public bool ProcessExistingOnStartup { get; set; } = true;

    public bool IncludeSubdirectories { get; set; }

    public int PollIntervalMs { get; set; } = 500;

    public int StableChecks { get; set; } = 2;

    public int ReadinessTimeoutSec { get; set; } = 1800;

    public int MaxRetries { get; set; } = 3;

    public int RetryBackoffSec { get; set; } = 10;

    public int ReconciliationIntervalSec { get; set; } = 300;

    public int QueueCapacity { get; set; } = 1000;

    public string ProcessPriority { get; set; } = "BelowNormal";

    public bool PreserveTimestamps { get; set; } = true;

    public string FfmpegPath { get; set; } = string.Empty;

    public string[] ExtraFfmpegArgs { get; set; } = Array.Empty<string>();

    public string ResolvedOutputFolder()
    {
        if (!string.IsNullOrWhiteSpace(OutputFolder))
            return Path.GetFullPath(OutputFolder);
        return Path.GetFullPath(Path.Combine(WatchFolder, "converted"));
    }

    public string ContainerExtension() => Format.Trim().TrimStart('.').ToLowerInvariant();
}
