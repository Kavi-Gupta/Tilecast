namespace Io.Nekohasekai.ScreenSharing.Update;

// The requests understood by the single-file launcher (cmd/tilecast), which waits for this process.
public static class Installation
{
    public static bool HasLauncher { get; } = Environment.GetEnvironmentVariable("TILECAST_LAUNCHER") == "1";

    public static void RestartAfterExit() => File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "launcher.restart"), "");

    public static void UpdateAfterExit(string package) =>
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "launcher.update"), package);
}
