using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Serilog;
using Serilog.Events;
using WebmAutoConvertor;
using WebmAutoConvertor.Cleanup;
using WebmAutoConvertor.Conversion;
using WebmAutoConvertor.Options;
using WebmAutoConvertor.Queueing;
using WebmAutoConvertor.Readiness;
using WebmAutoConvertor.State;
using WebmAutoConvertor.Watching;

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    ContentRootPath = AppContext.BaseDirectory,
    Args = args
});

AppPaths.EnsureDataRoot();

var levelText = builder.Configuration["Logging:MinimumLevel"] ?? "Information";
var minimumLevel = Enum.TryParse<LogEventLevel>(levelText, ignoreCase: true, out var parsed)
    ? parsed
    : LogEventLevel.Information;

var loggerConfig = new LoggerConfiguration()
    .MinimumLevel.Is(minimumLevel)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File(
        Path.Combine(AppPaths.LogsDirectory, "webm-convertor-.log"),
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 14,
        fileSizeLimitBytes: 25 * 1024 * 1024,
        rollOnFileSizeLimit: true,
        shared: true);

try
{
    if (OperatingSystem.IsWindows() && EventLog.SourceExists(AppPaths.EventLogSource))
        loggerConfig.WriteTo.EventLog(AppPaths.EventLogSource, manageEventSource: false);
}
catch
{
    // Event Log source not registered or not permitted; file + console logging remain.
}

Log.Logger = loggerConfig.CreateLogger();

try
{
    builder.Services.AddSerilog();

    builder.Services.AddWindowsService(o => o.ServiceName = AppPaths.ServiceName);
    builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(8));

    builder.Services.AddSingleton<IValidateOptions<ConverterOptions>, ConverterOptionsValidator>();
    builder.Services.AddOptions<ConverterOptions>()
        .Bind(builder.Configuration.GetSection(ConverterOptions.SectionName))
        .ValidateOnStart();

    builder.Services.AddSingleton(sp =>
        new ConversionQueue(sp.GetRequiredService<IOptionsMonitor<ConverterOptions>>().CurrentValue.QueueCapacity));
    builder.Services.AddSingleton<FfmpegLocator>();
    builder.Services.AddSingleton<FfmpegConverter>();
    builder.Services.AddSingleton<FileReadinessGate>();
    builder.Services.AddSingleton<ProcessedLedger>();
    builder.Services.AddSingleton<TempFileCleaner>();
    builder.Services.AddSingleton<FileSystemFolderWatcher>();
    builder.Services.AddSingleton<ReconciliationSweep>();
    builder.Services.AddHostedService<Worker>();

    var host = builder.Build();
    host.Run();
    return 0;
}
catch (Exception ex)
{
    Log.Fatal(ex, "WebM Auto-Convertor terminated unexpectedly.");
    return 1;
}
finally
{
    Log.CloseAndFlush();
}
