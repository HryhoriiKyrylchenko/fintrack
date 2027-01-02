using System.Text.RegularExpressions;
using FinTrack.Web.Forms;

namespace FinTrack.Web.Tests.Forms;

/// <summary>Reads the Web app's sources: a link to a form carries where it came from, and only one place gives a message a button.</summary>
public partial class FormGuardTests
{
    private static readonly string WebRoot = Path.Combine(RepositoryRoot(), "src", "Web", "FinTrack.Web");

    [Fact]
    public void EveryAddressOfAForm_IsAFormLink_SoItCanOnlyBeUsedWithItsStart()
    {
        var literals = Lines().Where(line => FormAddress().IsMatch(line.Text)
            && !line.Text.StartsWith("@page ", StringComparison.Ordinal)
            && !line.Text.TrimStart().StartsWith("//", StringComparison.Ordinal)).ToList();

        literals.Count.ShouldBeGreaterThan(8, "the scan finds the links");
        literals.Where(line => !line.Text.Contains("new FormLink(", StringComparison.Ordinal)).Select(line => $"{line.File}: {line.Text.Trim()}").ShouldBeEmpty();
    }

    [Fact]
    public void OnlySavedMessage_GivesAMessageAButton()
    {
        var uses = Lines().Where(line => SnackbarAction().IsMatch(line.Text)).Select(line => line.File).Distinct().ToList();

        uses.ShouldBe([Path.Combine("Forms", "SavedMessage.cs")]);
    }

    [Fact]
    public void EveryRoute_IsEitherAPageToReturnTo_OrAForm_OrNotFound()
    {
        var routes = Lines()
            .Where(line => line.Text.StartsWith("@page \"/", StringComparison.Ordinal))
            .Select(line => line.Text.Split('"')[1].TrimStart('/'))
            .ToList();
        string[] notReturnedTo = ["entries/new", "allocate", "accounts/balances", "not-found", "plans/{IdText}"];

        routes.Except(notReturnedTo).Order(StringComparer.Ordinal).ShouldBe(ReturnAddress.Pages.Order(StringComparer.Ordinal));
        routes.ShouldContain("plans/{IdText}");
    }

    private static IEnumerable<(string File, string Text)> Lines()
    {
        var files = Directory.EnumerateFiles(WebRoot, "*.*", SearchOption.AllDirectories)
            .Where(file => file.EndsWith(".cs", StringComparison.Ordinal) || file.EndsWith(".razor", StringComparison.Ordinal))
            .Select(file => (Path: file, Name: Path.GetRelativePath(WebRoot, file)))
            .Where(file => file.Name.Split(Path.DirectorySeparatorChar)[0] is not ("bin" or "obj"));
        return files.SelectMany(file => File.ReadLines(file.Path).Select(text => (file.Name, text)));
    }

    private static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "FinTrack.sln")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new InvalidOperationException("FinTrack.sln was not found above the tests.");
    }

    // A string that is the address of a form, with or without its query.
    [GeneratedRegex("""["']/?(entries/new|allocate|accounts/balances)(?=["'?{#])""", RegexOptions.IgnoreCase)]
    private static partial Regex FormAddress();

    [GeneratedRegex(@"\.Action(Color)?\s*=(?!=)")]
    private static partial Regex SnackbarAction();
}
