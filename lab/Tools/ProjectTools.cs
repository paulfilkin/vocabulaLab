using System.ComponentModel;
using System.Globalization;
using System.Text;
using ModelContextProtocol.Server;
using Vocabula.Terminology.Extraction;

namespace VocabulaLab.Tools;

/// <summary>The Studio project tools.  Descriptions are for the model, in English.</summary>
[McpServerToolType]
public static class ProjectTools
{
    [McpServerTool(Name = "list_studio_projects", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Lists the Trados Studio projects on this computer, without Studio: each installed Studio version's projects list, newest project first, with its name, status, creation date and the full path of its .sdlproj file (Trados Cloud projects whose files aren't on this computer are left out).  With a folder, lists the .sdlproj files in it and the folders under it instead.  Use it when the person wants to check a Studio project and hasn't given its path: show them the projects and let them choose, then give that path to check_document.")]
    public static string ListStudioProjects(
        [Description("Optional folder to search for .sdlproj files instead of Studio's projects lists.")] string? folder = null,
        [Description("The most projects to list per Studio version (default 50).")] int limit = 50) =>
        folder is null ? Describe(StudioProjects.Installed(), limit) : DescribeScan(folder, limit);

    /// <summary>The projects lists in words.</summary>
    internal static string Describe(IReadOnlyList<StudioProjectList> lists, int limit)
    {
        if (lists.Count == 0) return "No Trados Studio projects list was found on this computer.  Ask the person for the project's .sdlproj path, or a folder to search.";
        var sb = new StringBuilder();
        foreach (var list in lists)
        {
            var projects = list.Projects.OrderByDescending(p => p.CreatedAt ?? DateTime.MinValue).ToList();
            sb.Append(CultureInfo.InvariantCulture, $"{list.Version} ({list.Folder}): {projects.Count} project{(projects.Count == 1 ? "" : "s")}{(projects.Count > limit ? $", the newest {limit} shown" : "")}\n");
            foreach (var p in projects.Take(Math.Max(1, limit)))
            {
                var details = new List<string>();
                if (p.Status.Length > 0) details.Add(p.Status);
                if (p.CreatedAt is { } created) details.Add("created " + created.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                if (!p.Exists) details.Add("its project file isn't there");
                sb.Append(CultureInfo.InvariantCulture, $"- {p.Name}{(details.Count > 0 ? $" ({string.Join(", ", details)})" : "")}: {p.Path}\n");
            }
            sb.Append('\n');
        }
        return sb.ToString().TrimEnd() + "\n";
    }

    /// <summary>The .sdlproj files in a folder and the folders under it, in words.</summary>
    internal static string DescribeScan(string folder, int limit)
    {
        if (!Directory.Exists(folder)) return $"There is no folder {folder}.";
        var found = StudioProjects.Scan(folder).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (found.Count == 0) return $"No .sdlproj file is in {folder} or the folders under it.";
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"{found.Count} Studio project file{(found.Count == 1 ? "" : "s")} in {folder}{(found.Count > limit ? $", the first {limit} shown" : "")}:\n");
        foreach (var path in found.Take(Math.Max(1, limit))) sb.Append("- ").Append(path).Append('\n');
        return sb.ToString();
    }
}
