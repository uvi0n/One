using System.IO;

namespace DynamicIsland.Services;

/// <summary>Separate user data and single-instance lock for an explicit, non-installed local One preview.</summary>
internal static class OneProfile
{
    internal static bool IsPreview { get; } = Environment.GetCommandLineArgs().Contains("--one-preview", StringComparer.Ordinal);
    internal static string MutexName => IsPreview ? "uvi0n.One.Preview.SingleInstance" : "DynamicIsland.SingleInstance";
    private static string DirectoryName => IsPreview ? "OnePreview" : "DynamicIsland";
    internal static string Roaming => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), DirectoryName);
    internal static string Local => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), DirectoryName);
}
