using System.Text.Json;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>ThirdPartyNotices.txt goes in the release zip and names every package that the program is built with (#152).</summary>
public sealed class NoticesTests
{
    [Fact]
    public void The_notices_name_every_package_the_program_uses()
    {
        var packages = Packages();
        Assert.Contains("ModelContextProtocol.Core", packages); // One that comes only through another package.
        Assert.DoesNotContain("xunit.v3", packages);            // The tests' own packages don't go in the exe.

        var named = File.ReadLines(Path.Combine(Root(), "ThirdPartyNotices.txt"))
            .Where(l => l.StartsWith("  ", StringComparison.Ordinal)).Select(l => l.Trim().Split(' ')).Where(w => w.Length == 2).Select(w => w[0]).ToHashSet();
        Assert.Equal([], packages.Where(p => !named.Contains(p)));
    }

    /// <summary>The packages VocabulaLab depends on, directly or through another one, from the dependencies of this build.</summary>
    private static List<string> Packages()
    {
        using var deps = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "VocabulaLab.Tests.deps.json")));
        var target = deps.RootElement.GetProperty("targets").EnumerateObject().First().Value;
        var libraries = target.EnumerateObject().ToDictionary(l => l.Name.Split('/')[0], l => (Key: l.Name, l.Value));
        var found = new HashSet<string>();
        var next = new Stack<string>(["VocabulaLab"]);
        while (next.TryPop(out var name))
            if (libraries.TryGetValue(name, out var library) && found.Add(name) && library.Value.TryGetProperty("dependencies", out var needs))
                foreach (var need in needs.EnumerateObject()) next.Push(need.Name);
        return [.. found.Where(n => deps.RootElement.GetProperty("libraries").GetProperty(libraries[n].Key).GetProperty("type").GetString() == "package").Order()];
    }

    private static string Root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "vocabulaLab.sln"))) folder = folder.Parent;
        return folder?.FullName ?? throw new InvalidOperationException("vocabulaLab.sln isn't above the tests.");
    }
}
