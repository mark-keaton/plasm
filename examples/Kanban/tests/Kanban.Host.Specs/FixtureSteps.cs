using System.Text.RegularExpressions;
using Reqnroll;

namespace Kanban.Host.Specs;

/// Feature: A scenario's seeded cards mean the same whatever day it runs
/// (fixtures.feature): the host's feature files, read as text.
[Binding]
public sealed class FixtureSteps
{
    string[] files = [];

    /// features/host, found from the test's output upward.
    static string FeatureFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var host = Path.Combine(dir.FullName, "features", "host");
            if (Directory.Exists(host)) return host;
        }
        throw new DirectoryNotFoundException("no features/host above " + AppContext.BaseDirectory);
    }

    [When("I read the host's feature files")]
    public void Read() => files = Directory.GetFiles(FeatureFolder(), "*.feature");

    [Then("each that seeds a card in progress starts the host's clock at a fixed instant")]
    public void Pinned()
    {
        // A table row of seeded cards whose stage cell is doing.
        var seedsDoing = new Regex(@"^\s*\|[^|\n]*\|\s*doing\s*\|", RegexOptions.Multiline);
        var pins = new Regex(@"^\s*(Given|And) the host's clock starts at ""[^""]+""", RegexOptions.Multiline);
        var unpinned = files
            .Where(f => seedsDoing.IsMatch(File.ReadAllText(f)) && !pins.IsMatch(File.ReadAllText(f)))
            .Select(Path.GetFileName)
            .OrderBy(n => n)
            .ToArray();
        if (files.Length == 0) throw new Exception("no feature files read");
        if (unpinned.Length > 0)
            throw new Exception("seeds a card in progress without pinning the host's clock: " + string.Join(", ", unpinned));
    }
}
