using System.Text.RegularExpressions;

namespace FinTrack.E2E.Tests.Harness;

/// <summary>Where a run leaves its logs, traces and screenshots: <c>TestResults/e2e</c>, which git ignores.</summary>
internal static partial class SuiteOutput
{
    /// <summary>The environment variable that names another folder.</summary>
    public const string FolderVariable = "FINTRACK_E2E_OUTPUT";

    /// <summary>The folder, created when it is missing.</summary>
    public static string Folder()
    {
        var folder = Environment.GetEnvironmentVariable(FolderVariable);
        return Directory.CreateDirectory(string.IsNullOrWhiteSpace(folder) ? Path.Combine(RepositoryRoot(), "TestResults", "e2e") : folder).FullName;
    }

    /// <summary>A test's display name as a file name.</summary>
    public static string FileName(string testName)
    {
        var name = NotForFiles().Replace(testName, "_").Trim('_');
        return name.Length > 120 ? name[..120] : name;
    }

    private static string RepositoryRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "FinTrack.sln")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException($"The repository was not found above {AppContext.BaseDirectory}: set {FolderVariable}.");
    }

    [GeneratedRegex("[^A-Za-z0-9_-]+")]
    private static partial Regex NotForFiles();
}
