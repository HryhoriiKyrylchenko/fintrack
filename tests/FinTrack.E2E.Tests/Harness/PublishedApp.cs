namespace FinTrack.E2E.Tests.Harness;

/// <summary>The folder that <c>dotnet publish</c> filled: <c>api</c> and <c>web</c> in it.</summary>
internal sealed record PublishedApp(string ApiFolder, string WebRoot)
{
    /// <summary>The environment variable that names the folder.</summary>
    public const string FolderVariable = "FINTRACK_E2E_PUBLISH";

    /// <summary>The folder of <see cref="FolderVariable"/>, checked.</summary>
    public static PublishedApp FromEnvironment()
    {
        var folder = Environment.GetEnvironmentVariable(FolderVariable);
        if (string.IsNullOrWhiteSpace(folder))
        {
            throw new InvalidOperationException($"{FolderVariable} is not set: it names the folder with the published apps (api and web).");
        }

        return In(folder);
    }

    /// <summary>
    /// The apps in <paramref name="folder"/>. Refuses an Api folder with a <c>local.settings*.json</c>: Core Tools would read it, and
    /// the developer's names the real database.
    /// </summary>
    public static PublishedApp In(string folder)
    {
        var api = Path.GetFullPath(Path.Combine(folder, "api"));
        var web = Path.GetFullPath(Path.Combine(folder, "web", "wwwroot"));
        // Without host.json, Core Tools looks for one in the folders above.
        foreach (var file in new[] { Path.Combine(api, "host.json"), Path.Combine(api, "FinTrack.Api.dll"), Path.Combine(web, "index.html") })
        {
            if (!File.Exists(file))
            {
                throw new InvalidOperationException($"{file} is missing: publish the Api and the Web app first.");
            }
        }

        var anywhere = new EnumerationOptions { RecurseSubdirectories = true, MatchCasing = MatchCasing.CaseInsensitive, AttributesToSkip = FileAttributes.None };
        if (Directory.EnumerateFiles(api, "local.settings*.json", anywhere).FirstOrDefault() is { } settings)
        {
            throw new InvalidOperationException($"{settings} must not be there: the Api would take its database from it. Nothing was started.");
        }

        return new PublishedApp(api, web);
    }
}
