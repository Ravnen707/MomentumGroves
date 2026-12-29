namespace MomentumGroves.Mobile.Tests.Infrastructure;

public class TemporaryAppFiles : IFileSystem, IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("MomentumGroves-");

    /// <summary>Initializes the private directories supplied by a device at startup.</summary>
    public TemporaryAppFiles()
    {
        Directory.CreateDirectory(CacheDirectory);
        Directory.CreateDirectory(AppDataDirectory);
    }

    public string CacheDirectory => Path.Combine(_root.FullName, "cache");
    public string AppDataDirectory => Path.Combine(_root.FullName, "data");

    /// <summary>Reports that the empty fixture has no packaged assets.</summary>
    /// <param name="filename">Requested asset name.</param>
    /// <returns>False for every asset.</returns>
    public Task<bool> AppPackageFileExistsAsync(string filename)
    {
        return Task.FromResult(false);
    }

    /// <summary>Rejects requests for assets outside the temporary store.</summary>
    /// <param name="filename">Requested asset name.</param>
    /// <returns>A failed file read.</returns>
    public Task<Stream> OpenAppPackageFileAsync(string filename)
    {
        return Task.FromException<Stream>(new FileNotFoundException("No packaged assets.", filename));
    }

    /// <summary>Deletes only the directory allocated by this instance.</summary>
    public void Dispose()
    {
        _root.Delete(true);
    }
}
