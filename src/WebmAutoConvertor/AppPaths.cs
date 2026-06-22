namespace WebmAutoConvertor;

public static class AppPaths
{
    public const string ServiceName = "WebmAutoConvertor";
    public const string EventLogSource = "WebmAutoConvertor";

    public static string DataRoot
    {
        get
        {
            var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return Path.Combine(programData, ServiceName);
        }
    }

    public static string LogsDirectory => Path.Combine(DataRoot, "logs");

    public static string LedgerFile => Path.Combine(DataRoot, "ledger.json");

    public static void EnsureDataRoot()
    {
        Directory.CreateDirectory(DataRoot);
        Directory.CreateDirectory(LogsDirectory);
    }
}
