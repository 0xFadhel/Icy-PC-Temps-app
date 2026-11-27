namespace FanCtl;

/// <summary>Central app identity and version — used by the About screen and the update checker.
/// Bump <see cref="Version"/> before cutting a new GitHub release (tag it v&lt;Version&gt;).</summary>
public static class AppInfo
{
    public const string Name = "Icy PC Temps";
    public const string Version = "1.2.2";

    public const string GitHubOwner = "0xFadhel";
    public const string GitHubRepo = "Icy-PC-Temps-app";

    public static string RepoUrl => $"https://github.com/{GitHubOwner}/{GitHubRepo}";
    public static string LatestReleaseApi => $"https://api.github.com/repos/{GitHubOwner}/{GitHubRepo}/releases/latest";
    public static string ReleasesPage => $"{RepoUrl}/releases/latest";
}
