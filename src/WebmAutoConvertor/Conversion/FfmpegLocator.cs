using Microsoft.Extensions.Options;
using WebmAutoConvertor.Options;

namespace WebmAutoConvertor.Conversion;

public sealed class FfmpegLocator
{
    private readonly IOptionsMonitor<ConverterOptions> _options;

    public FfmpegLocator(IOptionsMonitor<ConverterOptions> options) => _options = options;

    public string FfmpegPath => Resolve("ffmpeg.exe", _options.CurrentValue.FfmpegPath);

    public string? FfprobePath
    {
        get
        {
            var path = Resolve("ffprobe.exe", DeriveProbeOverride());
            return File.Exists(path) ? path : null;
        }
    }

    private string DeriveProbeOverride()
    {
        var ffmpegOverride = _options.CurrentValue.FfmpegPath;
        if (string.IsNullOrWhiteSpace(ffmpegOverride))
            return string.Empty;

        var dir = Path.GetDirectoryName(Path.GetFullPath(ffmpegOverride));
        return dir is null ? string.Empty : Path.Combine(dir, "ffprobe.exe");
    }

    private static string Resolve(string exeName, string overridePath)
    {
        if (!string.IsNullOrWhiteSpace(overridePath))
            return Path.GetFullPath(overridePath);

        return Path.Combine(AppContext.BaseDirectory, "ffmpeg", exeName);
    }

    public bool EnsureAvailable(out string error)
    {
        var path = FfmpegPath;
        if (!File.Exists(path))
        {
            error = $"ffmpeg not found at '{path}'. Run scripts\\fetch-ffmpeg.ps1 or set Converter:FfmpegPath.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}
