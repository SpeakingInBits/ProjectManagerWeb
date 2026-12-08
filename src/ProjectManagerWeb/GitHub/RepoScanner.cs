using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using ProjectManagerWeb.Domain;

namespace ProjectManagerWeb.GitHub;

/// <summary>What a scan of a repo's files at one commit found.</summary>
public sealed record RepoScanData(
    string CommitSha,
    IReadOnlyList<string> TargetFrameworks,
    string? SdkVersion,
    int ProjectFileCount,
    bool UsesUserSecrets,
    bool UsesKeyVault,
    bool HasDependabotConfig,
    IReadOnlyList<string> Notes);

/// <summary>
/// Reads a repo's .NET project files at a commit: target frameworks, the SDK pinned in
/// global.json, whether it uses user-secrets or Azure Key Vault, and whether Dependabot
/// is configured. It lists the files once (git tree API), then fetches only the few it
/// needs in one GraphQL request. Runs only when the default branch has a new commit.
/// </summary>
public class RepoScanner(GitHubAppClient gitHub)
{
    /// <summary>
    /// Bump when the scan logic changes: stored scans from an older version are redone
    /// even if the repo hasn't changed.
    /// </summary>
    public const int Version = 2;

    /// <summary>At most this many files are read per scan (project files, props, global.json).</summary>
    public const int MaxFiles = 40;

    private static readonly string[] ProjectExtensions = [".csproj", ".fsproj", ".vbproj"];

    private static readonly string[] KeyVaultPackages =
    [
        "Azure.Extensions.AspNetCore.Configuration.Secrets",
        "Azure.Security.KeyVault.Secrets",
        "Microsoft.Extensions.Configuration.AzureKeyVault",
        "Aspire.Azure.Security.KeyVault",
    ];

    /// <summary>The scan, or an error explaining why the repo couldn't be scanned.</summary>
    public async Task<(RepoScanData? Scan, string? Error)> ScanAsync(long installationId, GitHubRepoReference repo, string commitSha, CancellationToken cancellationToken)
    {
        var tree = await gitHub.GetRestAsync(installationId,
            $"repos/{Uri.EscapeDataString(repo.Owner)}/{Uri.EscapeDataString(repo.Name)}/git/trees/{Uri.EscapeDataString(commitSha)}?recursive=1",
            cancellationToken);

        if (tree.Status != HttpStatusCode.OK || tree.Json is null)
        {
            return (null, tree.Status == HttpStatusCode.Forbidden
                ? "The repo's files couldn't be read: give the GitHub App read access to Contents."
                : $"The repo's files couldn't be listed (GitHub returned {(int)tree.Status}).");
        }

        var notes = new List<string>();
        List<string> paths;
        using (tree.Json)
        {
            paths = tree.Json.RootElement.GetProperty("tree").EnumerateArray()
                .Where(e => e.GetProperty("type").GetString() == "blob")
                .Select(e => e.GetProperty("path").GetString()!)
                .ToList();

            if (tree.Json.RootElement.TryGetProperty("truncated", out var truncated) && truncated.GetBoolean())
            {
                notes.Add("The repo has too many files for GitHub to list in one go; some project files may have been missed.");
            }
        }

        var projectFiles = paths.Where(p => ProjectExtensions.Any(ext => p.EndsWith(ext, StringComparison.OrdinalIgnoreCase))).ToList();
        var propsFiles = paths.Where(p => FileName(p).Equals("Directory.Build.props", StringComparison.OrdinalIgnoreCase)).ToList();
        var globalJson = paths.FirstOrDefault(p => p.Equals("global.json", StringComparison.OrdinalIgnoreCase));
        var hasDependabot = paths.Any(p => p.Equals(".github/dependabot.yml", StringComparison.OrdinalIgnoreCase)
            || p.Equals(".github/dependabot.yaml", StringComparison.OrdinalIgnoreCase));

        // Shared settings first: Directory.Build.props often sets TargetFramework for every project.
        var toRead = propsFiles.Concat(globalJson is null ? [] : [globalJson]).Concat(projectFiles).ToList();
        if (toRead.Count > MaxFiles)
        {
            notes.Add($"Only the first {MaxFiles} of {toRead.Count} project files were read.");
            toRead = toRead.Take(MaxFiles).ToList();
        }

        var contents = toRead.Count == 0
            ? new Dictionary<string, string>()
            : await ReadFilesAsync(installationId, repo, commitSha, toRead, notes, cancellationToken);

        var frameworks = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var usesUserSecrets = false;
        var usesKeyVault = false;
        string? sdkVersion = null;

        foreach (var (path, text) in contents)
        {
            if (path.Equals(globalJson, StringComparison.OrdinalIgnoreCase))
            {
                sdkVersion = ReadSdkVersion(text);
                continue;
            }

            if (!TryParseXml(text, out var document))
            {
                notes.Add($"{path} isn't valid XML and was skipped.");
                continue;
            }

            foreach (var tfm in ReadTargetFrameworks(document))
            {
                frameworks.Add(tfm);
            }

            usesUserSecrets |= document.Descendants().Any(e => e.Name.LocalName == "UserSecretsId" && !string.IsNullOrWhiteSpace(e.Value));
            usesKeyVault |= document.Descendants()
                .Where(e => e.Name.LocalName == "PackageReference")
                .Select(e => (string?)e.Attribute("Include") ?? (string?)e.Attribute("Update"))
                .Any(name => name is not null && KeyVaultPackages.Contains(name, StringComparer.OrdinalIgnoreCase));
        }

        return (new RepoScanData(commitSha, frameworks.ToList(), sdkVersion, projectFiles.Count, usesUserSecrets, usesKeyVault, hasDependabot, notes), null);
    }

    /// <summary>Reads several files at a commit in one GraphQL request (one aliased field each).</summary>
    private async Task<Dictionary<string, string>> ReadFilesAsync(
        long installationId, GitHubRepoReference repo, string commitSha, List<string> paths, List<string> notes, CancellationToken cancellationToken)
    {
        var parameters = new StringBuilder("$owner: String!, $name: String!");
        var fields = new StringBuilder();
        var variables = new Dictionary<string, string> { ["owner"] = repo.Owner, ["name"] = repo.Name };

        for (var i = 0; i < paths.Count; i++)
        {
            parameters.Append($", $e{i}: String!");
            variables[$"e{i}"] = $"{commitSha}:{paths[i]}";
            fields.Append($"    f{i}: object(expression: $e{i}) {{ ... on Blob {{ text isBinary }} }}\n");
        }

        var query = $"query({parameters}) {{\n  repository(owner: $owner, name: $name) {{\n{fields}  }}\n}}";
        using var response = await gitHub.GraphQLAsync(installationId, query, variables, cancellationToken);

        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!response.RootElement.TryGetProperty("data", out var data)
            || !data.TryGetProperty("repository", out var repository)
            || repository.ValueKind != JsonValueKind.Object)
        {
            notes.Add("The project files couldn't be read.");
            return files;
        }

        for (var i = 0; i < paths.Count; i++)
        {
            if (repository.TryGetProperty($"f{i}", out var blob) && blob.ValueKind == JsonValueKind.Object
                && blob.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
            {
                files[paths[i]] = text.GetString()!;
            }
        }

        return files;
    }

    /// <summary>
    /// TargetFramework / TargetFrameworks (SDK-style), or TargetFrameworkVersion v4.x
    /// (old-style .NET Framework projects, reported as net4x).
    /// </summary>
    public static IEnumerable<string> ReadTargetFrameworks(XDocument project)
    {
        foreach (var element in project.Descendants())
        {
            switch (element.Name.LocalName)
            {
                case "TargetFramework":
                case "TargetFrameworks":
                    foreach (var tfm in element.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        yield return tfm;
                    }
                    break;

                case "TargetFrameworkVersion" when element.Value.Trim().StartsWith('v'):
                    yield return "net" + element.Value.Trim()[1..].Replace(".", "");
                    break;
            }
        }
    }

    public static string? ReadSdkVersion(string globalJson)
    {
        try
        {
            using var json = JsonDocument.Parse(globalJson, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return json.RootElement.TryGetProperty("sdk", out var sdk) && sdk.TryGetProperty("version", out var version)
                ? version.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static bool TryParseXml(string text, out XDocument document)
    {
        try
        {
            // Files saved with a UTF-8 byte-order mark (dotnet new does this) arrive with a
            // leading U+FEFF, which the XML parser rejects as content before the root.
            document = XDocument.Parse(text.TrimStart('﻿'));
            return true;
        }
        catch (XmlException)
        {
            document = new XDocument();
            return false;
        }
    }

    private static string FileName(string path) => path[(path.LastIndexOf('/') + 1)..];
}
