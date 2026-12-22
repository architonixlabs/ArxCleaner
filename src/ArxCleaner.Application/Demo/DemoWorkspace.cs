namespace ArxCleaner.Application.Demo;

/// <summary>
/// A handful of small real files in a newly created private temporary folder. This is the only code in the
/// product that creates or removes files outside the data folder, and it only touches the folder it made.
/// </summary>
internal sealed class DemoWorkspace : IDisposable
{
    private DemoWorkspace(string path) => Path = path;

    public string Path { get; }

    public static DemoWorkspace Create(DateTimeOffset now)
    {
        // Creates a uniquely named folder, readable only by this user.
        var workspace = new DemoWorkspace(Directory.CreateTempSubdirectory("arxcleaner-demo-").FullName);
        try
        {
            var idle = now.AddDays(-120);
            workspace.Write("FinishedApi/FinishedApi.csproj", 200, idle);
            workspace.Write("FinishedApi/bin/Release/FinishedApi.dll", 40_000, idle);
            workspace.Write("FinishedApi/obj/project.assets.json", 5_000, idle);
            workspace.Write("FinishedShop/angular.json", 200, idle);
            workspace.Write("FinishedShop/.angular/cache/20.3.4/shop/pack.bin", 60_000, idle);
            workspace.Write("ActiveShop/angular.json", 200, idle);
            workspace.Write("ActiveShop/src/main.ts", 200, now);
            workspace.Write("ActiveShop/node_modules/.package-lock.json", 30_000, idle);
            workspace.Write("not-a-project/bin/Release/keep.txt", 20_000, idle);
            workspace.Write("ଫଟୋ/album.jpg", 100_000, now.AddDays(-900));
            return workspace;
        }
        catch
        {
            workspace.Dispose();
            throw;
        }
    }

    private void Write(string relative, int bytes, DateTimeOffset modified)
    {
        var file = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, new byte[bytes]);
        File.SetLastWriteTimeUtc(file, modified.UtcDateTime);
    }

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Left for the OS to clean with its temporary folder. */ }
    }
}
