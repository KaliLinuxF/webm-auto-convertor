using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WebmAutoConvertor.Options;

namespace WebmAutoConvertor.Conversion;

public enum ConversionOutcome
{
    Success,
    Skipped,
    Failed
}

public sealed record ConversionResult(ConversionOutcome Outcome, string? OutputPath, string? Error, string? StdErrTail);

public sealed class FfmpegConverter
{
    private const int StdErrTailLines = 50;

    private readonly IOptionsMonitor<ConverterOptions> _options;
    private readonly FfmpegLocator _locator;
    private readonly ILogger<FfmpegConverter> _logger;

    public FfmpegConverter(IOptionsMonitor<ConverterOptions> options, FfmpegLocator locator, ILogger<FfmpegConverter> logger)
    {
        _options = options;
        _locator = locator;
        _logger = logger;
    }

    public async Task<ConversionResult> ConvertAsync(string sourcePath, CancellationToken ct)
    {
        var o = _options.CurrentValue;
        var outputFolder = o.ResolvedOutputFolder();
        Directory.CreateDirectory(outputFolder);

        var ext = o.ContainerExtension();
        var baseName = Path.GetFileNameWithoutExtension(sourcePath);
        var candidate = Path.Combine(outputFolder, $"{baseName}.{ext}");

        string finalPath;
        var overwrite = false;
        if (File.Exists(candidate))
        {
            switch (o.OnConflict.ToLowerInvariant())
            {
                case "skip":
                    _logger.LogInformation("Output exists, skipping per OnConflict=skip: {Output}", candidate);
                    return new ConversionResult(ConversionOutcome.Skipped, candidate, null, null);
                case "overwrite":
                    finalPath = candidate;
                    overwrite = true;
                    break;
                default:
                    finalPath = ResolveUniqueOutputPath(outputFolder, baseName, ext);
                    break;
            }
        }
        else
        {
            finalPath = candidate;
        }

        var tempPath = Path.Combine(outputFolder, $"~tmp_{Guid.NewGuid():N}.{ext}.part");
        var args = FfmpegArguments.Build(o, sourcePath, tempPath);

        _logger.LogInformation("Converting {Source} -> {Output}", sourcePath, finalPath);
        _logger.LogDebug("ffmpeg {Args}", string.Join(' ', args));

        int exitCode;
        string stderrTail;
        try
        {
            (exitCode, stderrTail) = await RunFfmpegAsync(args, o.ProcessPriority, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            SafeDelete(tempPath);
            throw;
        }

        if (exitCode != 0)
        {
            SafeDelete(tempPath);
            return new ConversionResult(ConversionOutcome.Failed, null,
                $"ffmpeg exited with code {exitCode}.", stderrTail);
        }

        if (!await OutputIsValidAsync(tempPath, ct).ConfigureAwait(false))
        {
            SafeDelete(tempPath);
            return new ConversionResult(ConversionOutcome.Failed, null,
                "Output failed validity probe (no playable duration).", stderrTail);
        }

        try
        {
            File.Move(tempPath, finalPath, overwrite);
        }
        catch (Exception ex)
        {
            SafeDelete(tempPath);
            return new ConversionResult(ConversionOutcome.Failed, null,
                $"Failed to move output into place: {ex.Message}", stderrTail);
        }

        if (o.PreserveTimestamps)
            TryPreserveTimestamps(sourcePath, finalPath);

        if (o.DeleteOriginal)
            TryDeleteOriginal(sourcePath);

        return new ConversionResult(ConversionOutcome.Success, finalPath, null, null);
    }

    private async Task<(int ExitCode, string StdErrTail)> RunFfmpegAsync(
        IReadOnlyList<string> args, string priority, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _locator.FfmpegPath,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var a in args)
            psi.ArgumentList.Add(a);

        using var process = new Process { StartInfo = psi };
        var tail = new Queue<string>(StdErrTailLines);
        var tailLock = new object();

        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null)
                return;
            lock (tailLock)
            {
                if (tail.Count >= StdErrTailLines)
                    tail.Dequeue();
                tail.Enqueue(e.Data);
            }
        };
        process.OutputDataReceived += (_, _) => { };

        process.Start();
        TrySetPriority(process, priority);
        try { process.StandardInput.Close(); } catch { /* ignore */ }
        process.BeginErrorReadLine();
        process.BeginOutputReadLine();

        try
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            KillTree(process);
            throw;
        }

        process.WaitForExit();

        string tailText;
        lock (tailLock)
            tailText = string.Join(Environment.NewLine, tail);

        return (process.ExitCode, tailText);
    }

    private async Task<bool> OutputIsValidAsync(string path, CancellationToken ct)
    {
        var probe = _locator.FfprobePath;
        if (probe is null)
            return new FileInfo(path).Length > 0;

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = probe,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var a in new[]
                     {
                         "-v", "error",
                         "-show_entries", "format=duration",
                         "-of", "default=noprint_wrappers=1:nokey=1",
                         path
                     })
                psi.ArgumentList.Add(a);

            using var p = Process.Start(psi)!;
            var stdout = await p.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
            await p.WaitForExitAsync(ct).ConfigureAwait(false);

            return double.TryParse(stdout.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var dur)
                   && dur > 0;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ffprobe validity check failed; falling back to size check.");
            return new FileInfo(path).Length > 0;
        }
    }

    private void TryPreserveTimestamps(string source, string target)
    {
        try
        {
            var src = new FileInfo(source);
            File.SetLastWriteTimeUtc(target, src.LastWriteTimeUtc);
            File.SetCreationTimeUtc(target, src.CreationTimeUtc);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not preserve timestamps on {Target}.", target);
        }
    }

    private void TryDeleteOriginal(string source)
    {
        try
        {
            File.Delete(source);
            _logger.LogInformation("Deleted original {Source} (DeleteOriginal=true).", source);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to delete original {Source}.", source);
        }
    }

    private void TrySetPriority(Process process, string priority)
    {
        try
        {
            process.PriorityClass = ParsePriority(priority);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not set ffmpeg process priority to {Priority}.", priority);
        }
    }

    private static ProcessPriorityClass ParsePriority(string priority) => priority?.ToLowerInvariant() switch
    {
        "idle" => ProcessPriorityClass.Idle,
        "belownormal" => ProcessPriorityClass.BelowNormal,
        "normal" => ProcessPriorityClass.Normal,
        "abovenormal" => ProcessPriorityClass.AboveNormal,
        "high" => ProcessPriorityClass.High,
        _ => ProcessPriorityClass.BelowNormal
    };

    private static string ResolveUniqueOutputPath(string folder, string baseName, string ext)
    {
        for (var i = 1; ; i++)
        {
            var candidate = Path.Combine(folder, $"{baseName} ({i}).{ext}");
            if (!File.Exists(candidate))
                return candidate;
        }
    }

    private void KillTree(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to kill ffmpeg process tree.");
        }
    }

    private void SafeDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to delete temp file {Path}.", path);
        }
    }
}
