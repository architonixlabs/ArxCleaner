using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ArxCleaner.Core;

public enum RuleKind
{
    /// <summary>A folder at a fixed place relative to a folder holding a project file.</summary>
    ProjectDirectory,
    /// <summary>A folder recognised by its trailing path. Never eligible, because a name proves nothing.</summary>
    KnownDirectory,
    /// <summary>Files with a listed extension. Never eligible.</summary>
    FileType,
}

public sealed record RuleExample
{
    public required string Description { get; init; }
    /// <summary>Files to create, relative to an imaginary root.</summary>
    public required IReadOnlyList<string> Files { get; init; }
    public required string Candidate { get; init; }
    /// <summary>True if the candidate must become eligible, false if it must not.</summary>
    public required bool Eligible { get; init; }
}

/// <summary>
/// A declarative rule. There is no field for a command, script, regular expression, absolute path or
/// recursive wildcard, and unknown fields are rejected.
/// </summary>
public sealed record Rule
{
    public required string Id { get; init; }
    public required string Version { get; init; }
    public required string Title { get; init; }
    public required string Author { get; init; }
    public required string Source { get; init; }
    public required RuleKind Kind { get; init; }
    public required FindingCategory Category { get; init; }
    public required Disposition Disposition { get; init; }
    public required Risk Risk { get; init; }
    public required RecoveryOption Recovery { get; init; }
    public required NetworkNeed Network { get; init; }
    public required string Reason { get; init; }
    public required string Consequence { get; init; }
    /// <summary>File names, or "*.ext", that must sit in the project folder.</summary>
    public IReadOnlyList<string> ProjectMarkers { get; init; } = [];
    /// <summary>Literal folder path, forward slashes, at most four segments.</summary>
    public string? RelativePath { get; init; }
    /// <summary>
    /// At least one of these must be directly inside the folder to prove who made it.
    /// "&lt;version&gt;" matches a name such as 20.3.12.
    /// </summary>
    public IReadOnlyList<string> RequireInside { get; init; } = [];
    /// <summary>Extensions for <see cref="RuleKind.FileType"/>.</summary>
    public IReadOnlyList<string> Extensions { get; init; } = [];
    /// <summary>Extra extensions that protect the whole folder. These add to the built-in list and cannot replace it.</summary>
    public IReadOnlyList<string> ProtectedExtensions { get; init; } = [];
    public required IReadOnlyList<RuleExample> Examples { get; init; }

    [JsonIgnore]
    public IReadOnlyList<string> Segments => field ??= RelativePath?.Split('/') ?? [];
}

public sealed class RuleValidationException(string message) : Exception(message);

public sealed partial class RuleSet
{
    public const int MaxRules = 64;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        RespectNullableAnnotations = true,
        MaxDepth = 8,
    };

    private RuleSet(string version, IReadOnlyList<Rule> rules)
    {
        Version = version;
        Rules = rules;
    }

    public string Version { get; }
    public IReadOnlyList<Rule> Rules { get; }

    private sealed record RuleFile
    {
        public required int SchemaVersion { get; init; }
        public required string Version { get; init; }
        public required IReadOnlyList<Rule> Rules { get; init; }
    }

    public static RuleSet LoadBundled()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("rules/core.json")
            ?? throw new RuleValidationException("The bundled rule file is missing.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    public static RuleSet Parse(string json)
    {
        RuleFile? file;
        try { file = JsonSerializer.Deserialize<RuleFile>(json, Options); }
        catch (JsonException e) { throw new RuleValidationException($"The rule file is not valid: {e.Message}"); }
        if (file is null) throw new RuleValidationException("The rule file is empty.");
        if (file.SchemaVersion != 1) throw new RuleValidationException($"Unsupported rule schema version {file.SchemaVersion}.");
        Require(SemanticVersion().IsMatch(file.Version), "file", "version must look like 1.2.3");
        Require(file.Rules.Count is > 0 and <= MaxRules, "file", $"must contain 1 to {MaxRules} rules");
        foreach (var rule in file.Rules) Validate(rule);
        var duplicate = file.Rules.GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null) throw new RuleValidationException($"Rule id {duplicate.Key} is used twice.");
        return new RuleSet(file.Version, file.Rules);
    }

    private static void Validate(Rule rule)
    {
        Require(RuleId().IsMatch(rule.Id), rule.Id, "id must be lower-case words separated by dots");
        Require(SemanticVersion().IsMatch(rule.Version), rule.Id, "version must look like 1.2.3");
        foreach (var text in new[] { rule.Title, rule.Author, rule.Source, rule.Reason, rule.Consequence })
            Require(text.Length is > 0 and <= 500, rule.Id, "text fields must have 1 to 500 characters");
        foreach (var list in new[] { rule.ProjectMarkers, rule.RequireInside, rule.Extensions, rule.ProtectedExtensions })
            Require(list.Count <= 32, rule.Id, "lists may have at most 32 entries");
        Require(rule.ProjectMarkers.Concat(rule.RequireInside).All(p => NameOrExtension().IsMatch(p)), rule.Id,
            "patterns must be a plain name, *.ext or <version>");
        Require(rule.Extensions.Concat(rule.ProtectedExtensions).All(e => Extension().IsMatch(e)), rule.Id, "extensions must look like .ext");
        Require(rule.Segments.Count <= 4 && rule.Segments.All(s => PlainName().IsMatch(s) && s is not "." and not ".."), rule.Id,
            "relativePath must have at most four plain folder names");
        Require(rule.Examples.Any(e => !e.Eligible), rule.Id, "at least one protected counterexample is required");

        switch (rule.Kind)
        {
            case RuleKind.ProjectDirectory:
                Require(rule.ProjectMarkers.Count > 0 && rule.Segments.Count > 0 && rule.Extensions.Count == 0, rule.Id,
                    "a project folder rule needs projectMarkers and relativePath");
                if (rule.Disposition == Disposition.Eligible)
                {
                    Require(rule.RequireInside.Count > 0, rule.Id, "an eligible rule needs requireInside, because a name alone proves nothing");
                    Require(rule.Recovery != RecoveryOption.Irreversible && rule.Risk != Risk.High, rule.Id, "irreversible or high-risk data cannot be eligible");
                    Require(rule.Examples.Any(e => e.Eligible), rule.Id, "an eligible rule needs a positive example");
                }

                break;
            case RuleKind.KnownDirectory:
                Require(rule.Segments.Count > 0 && rule.ProjectMarkers.Count == 0 && rule.Extensions.Count == 0, rule.Id, "a known folder rule needs only relativePath");
                Require(rule.Disposition != Disposition.Eligible, rule.Id, "a known folder rule can never be eligible");
                break;
            case RuleKind.FileType:
                Require(rule.Extensions.Count > 0 && rule.Segments.Count == 0 && rule.ProjectMarkers.Count == 0, rule.Id, "a file type rule needs only extensions");
                Require(rule.Disposition != Disposition.Eligible, rule.Id, "a file type rule can never be eligible");
                break;
        }
    }

    private static void Require(bool condition, string rule, string message)
    {
        if (!condition) throw new RuleValidationException($"Rule {rule}: {message}.");
    }

    /// <summary>Matches one name against a literal name, "*.ext" or "&lt;version&gt;". There is no other pattern syntax.</summary>
    public static bool Matches(string pattern, string name, StringComparison comparison) =>
        pattern == "<version>" ? SemanticVersion().IsMatch(name)
        : pattern.StartsWith("*.", StringComparison.Ordinal) ? name.Length > pattern.Length - 1 && name.EndsWith(pattern[1..], comparison)
        : name.Equals(pattern, comparison);

    [GeneratedRegex(@"\A[a-z0-9]+(?:[.-][a-z0-9]+)*\z")]
    private static partial Regex RuleId();
    [GeneratedRegex(@"\A[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z")]
    private static partial Regex SemanticVersion();
    [GeneratedRegex(@"\A[A-Za-z0-9_.][A-Za-z0-9_. -]{0,63}\z")]
    private static partial Regex PlainName();
    [GeneratedRegex(@"\A(?:<version>|\*\.[A-Za-z0-9.]{1,32}|[A-Za-z0-9_.@][A-Za-z0-9_. -]{0,63})\z")]
    private static partial Regex NameOrExtension();
    [GeneratedRegex(@"\A\.[A-Za-z0-9]{1,16}\z")]
    private static partial Regex Extension();
}

/// <summary>Protections compiled into the program. No rule file can remove or weaken them.</summary>
public static class CoreProtections
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        // Databases
        ".db", ".db3", ".sqlite", ".sqlite3", ".mdf", ".ndf", ".ldf", ".mdb", ".accdb", ".bak", ".dump",
        // Keys, certificates and password stores
        ".pem", ".key", ".pfx", ".p12", ".ppk", ".kdbx", ".jks", ".keystore", ".gpg", ".asc",
        // Disk images
        ".vhd", ".vhdx", ".vmdk", ".vdi", ".qcow2", ".iso",
        // Model weights and checkpoints
        ".gguf", ".ggml", ".safetensors", ".ckpt", ".pt", ".pth", ".onnx", ".h5", ".tflite", ".mlmodel",
        // Personal documents and mail
        ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".odt", ".ods", ".pst", ".ost", ".psd", ".raw", ".heic",
    };

    private static readonly HashSet<string> Directories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".hg", ".svn", ".jj", ".ssh", ".gnupg",
    };

    public static bool IsProtectedFile(string name) =>
        Extensions.Contains(Path.GetExtension(name)) ||
        name.StartsWith(".env", StringComparison.OrdinalIgnoreCase) ||
        // Older PyTorch downloads use the generic .bin extension.
        name.StartsWith("pytorch_model", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("id_rsa", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("id_ed25519", StringComparison.OrdinalIgnoreCase);

    public static bool IsProtectedDirectory(string name) => Directories.Contains(name);
}
