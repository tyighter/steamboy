namespace FakeSteam;

internal static class PortableStorage
{
    internal static string RuntimeDirectory { get; private set; } = Path.GetDirectoryName(App.DefaultConfig(Environment.ProcessPath!))!;
    internal static string TempDirectory => Path.Combine(RuntimeDirectory,"temp");
    internal static void Configure(string directory)
    {
        RuntimeDirectory=Path.GetFullPath(directory);
        Directory.CreateDirectory(TempDirectory);
        Environment.SetEnvironmentVariable("TEMP",TempDirectory);
        Environment.SetEnvironmentVariable("TMP",TempDirectory);
        Environment.SetEnvironmentVariable("PSModuleAnalysisCachePath",Path.Combine(RuntimeDirectory,"powershell-analysis.cache"));
    }
}
