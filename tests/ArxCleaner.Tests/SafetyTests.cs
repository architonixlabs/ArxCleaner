using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using ArxCleaner.Application;
using ArxCleaner.Core;
using ArxCleaner.FileSystem;
using ArxCleaner.Storage;

namespace ArxCleaner.Tests;

/// <summary>
/// Reads the compiled assemblies and fails if the scanner or planner gains the ability to change files,
/// start programs or use the network. A reviewer has to change this test to change that promise.
/// </summary>
public class SafetyTests
{
    private static readonly string[] Mutators =
    [
        "Delete", "Move", "MoveTo", "Replace", "Copy", "CopyTo", "Create", "CreateText", "CreateDirectory", "CreateSubdirectory", "CreateTempSubdirectory", "CreateSymbolicLink",
        "WriteAllBytes", "WriteAllText", "WriteAllLines", "AppendAllText", "AppendAllBytes", "OpenWrite", "AppendText", "SetAttributes", "SetLastWriteTimeUtc", "SetLastWriteTime",
        "SetCreationTimeUtc", "SetLastAccessTimeUtc", "SetUnixFileMode", "Encrypt", "Decrypt", "SetLength", "Write", "WriteByte",
    ];

    private static readonly string[] FileTypes = ["File", "Directory", "FileInfo", "DirectoryInfo", "FileSystemInfo", "FileStream", "RandomAccess"];

    private static (List<string> Members, List<string> References, List<string> Imports) Inspect(Assembly assembly)
    {
        using var stream = File.OpenRead(assembly.Location);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        var members = new List<string>();
        foreach (var handle in reader.MemberReferences)
        {
            var member = reader.GetMemberReference(handle);
            if (member.Parent.Kind != HandleKind.TypeReference) continue;
            var type = reader.GetTypeReference((TypeReferenceHandle)member.Parent);
            members.Add($"{reader.GetString(type.Namespace)}.{reader.GetString(type.Name)}.{reader.GetString(member.Name)}");
        }

        var references = reader.AssemblyReferences.Select(h => reader.GetString(reader.GetAssemblyReference(h).Name)).ToList();
        var imports = reader.MethodDefinitions.Select(reader.GetMethodDefinition).Where(m => m.Attributes.HasFlag(MethodAttributes.PinvokeImpl))
            .Select(m => reader.GetString(m.GetImport().Name)).Distinct().Order(StringComparer.Ordinal).ToList();
        return (members, references, imports);
    }

    [Fact]
    public void Scanner_and_planner_cannot_change_files()
    {
        foreach (var assembly in new[] { typeof(Planner).Assembly, typeof(Scanner).Assembly })
        {
            var forbidden = FileTypes.SelectMany(t => Mutators.Select(m => $"System.IO.{t}.{m}")).ToHashSet();
            Assert.DoesNotContain(Inspect(assembly).Members, forbidden.Contains);
        }
    }

    [Fact]
    public void Native_calls_are_limited_to_reading()
    {
        string[] allowed =
        [
            "CreateFileW", "GetFileInformationByHandleEx", "GetFinalPathNameByHandleW",
            "close", "closedir", "dirfd", "fdopendir", "free", "fstat", "fstatat", "open", "readdir", "realpath", "statx",
        ];
        Assert.Equal(allowed.Order(StringComparer.Ordinal), Inspect(typeof(Scanner).Assembly).Imports);
    }

    [Fact]
    public void Nothing_starts_programs_or_uses_the_network()
    {
        foreach (var assembly in new[] { typeof(Planner).Assembly, typeof(Scanner).Assembly, typeof(StateStore).Assembly, typeof(ArxService).Assembly, typeof(Cli.CommandLine).Assembly })
        {
            var (members, references, _) = Inspect(assembly);
            Assert.DoesNotContain(references, r => r.StartsWith("System.Net", StringComparison.Ordinal));
            Assert.DoesNotContain(members, m => m.StartsWith("System.Diagnostics.Process.", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Only_the_demo_and_the_data_folder_write_to_disk()
    {
        // Storage writes its own database folder. The application layer writes only through DemoWorkspace.
        var forbidden = FileTypes.SelectMany(t => Mutators.Select(m => $"System.IO.{t}.{m}")).ToHashSet();
        var used = Inspect(typeof(ArxService).Assembly).Members.Where(forbidden.Contains).Order(StringComparer.Ordinal);
        Assert.Equal(["System.IO.Directory.CreateDirectory", "System.IO.Directory.CreateTempSubdirectory", "System.IO.Directory.Delete",
            "System.IO.File.SetLastWriteTimeUtc", "System.IO.File.WriteAllBytes"], used);
        Assert.DoesNotContain(Inspect(typeof(StateStore).Assembly).Members, m => m.EndsWith(".Delete", StringComparison.Ordinal) && m.StartsWith("System.IO", StringComparison.Ordinal));
    }

    [Fact]
    public void Ordinary_scans_are_never_given_a_content_reader() => Assert.Null(new ScanOptions().DuplicateReader);
}
