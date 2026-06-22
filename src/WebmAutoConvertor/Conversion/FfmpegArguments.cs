using WebmAutoConvertor.Options;

namespace WebmAutoConvertor.Conversion;

public static class FfmpegArguments
{
    public static IReadOnlyList<string> Build(ConverterOptions o, string inputPath, string outputPartPath)
    {
        var container = o.ContainerExtension();
        var videoCodec = string.IsNullOrWhiteSpace(o.VideoCodec) ? "libx264" : o.VideoCodec;
        var audioCodec = string.IsNullOrWhiteSpace(o.AudioCodec) ? "aac" : o.AudioCodec;

        var args = new List<string>
        {
            "-nostdin",
            "-hide_banner",
            "-loglevel", "error",
            "-stats",
            "-y",
            "-i", inputPath,
            "-map", "0",
            "-map_metadata", "0",
            "-c:v", videoCodec,
        };

        if (IsX26x(videoCodec))
        {
            args.Add("-preset");
            args.Add(o.Preset);
            args.Add("-crf");
            args.Add(o.Crf.ToString());
            args.Add("-pix_fmt");
            args.Add("yuv420p");
        }

        if (IsHevc(videoCodec) && container is "mp4" or "mov" or "m4v")
        {
            args.Add("-tag:v");
            args.Add("hvc1");
        }

        if (string.Equals(audioCodec, "copy", StringComparison.OrdinalIgnoreCase))
        {
            args.Add("-c:a");
            args.Add("copy");
        }
        else
        {
            args.Add("-c:a");
            args.Add(audioCodec);
            args.Add("-b:a");
            args.Add($"{o.AudioBitrateKbps}k");
        }

        if (container is "mp4" or "mov" or "m4v")
        {
            args.Add("-movflags");
            args.Add("+faststart");
        }

        if (o.ExtraFfmpegArgs is { Length: > 0 })
            args.AddRange(o.ExtraFfmpegArgs.Where(a => !string.IsNullOrWhiteSpace(a)));

        args.Add("-f");
        args.Add(MuxerFor(container));
        args.Add(outputPartPath);

        return args;
    }

    private static bool IsX26x(string codec) =>
        codec.Equals("libx264", StringComparison.OrdinalIgnoreCase) ||
        codec.Equals("libx265", StringComparison.OrdinalIgnoreCase);

    private static bool IsHevc(string codec) =>
        codec.Equals("libx265", StringComparison.OrdinalIgnoreCase) ||
        codec.Equals("hevc", StringComparison.OrdinalIgnoreCase);

    private static string MuxerFor(string container) => container switch
    {
        "mp4" or "m4v" => "mp4",
        "mov" => "mov",
        "mkv" => "matroska",
        "webm" => "webm",
        "avi" => "avi",
        _ => container
    };
}
