using System.IO;

namespace DynamicIsland.Services;

/// <summary>Separate user data and single-instance lock for an explicit, non-installed local One preview.</summary>
internal static class OneProfile
{
    internal static bool IsPreview { get; } = Environment.GetCommandLineArgs().Contains("--one-preview", StringComparer.Ordinal);
    internal static string MutexName => MutexFor(IsPreview);
    internal static string MutexFor(bool preview) => preview ? "uvi0n.One.Preview.SingleInstance" : "uvi0n.One.SingleInstance";
    internal static string RunValueFor(bool preview) => preview ? "uvi0n.One.Preview" : "uvi0n.One";
    private static string DirectoryName => DirectoryFor(IsPreview);
    internal static string DirectoryFor(bool preview) => preview ? "OnePreview" : "uvi0n.One";
    internal static string Roaming => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), DirectoryName);
    internal static string Local => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), DirectoryName);
}
