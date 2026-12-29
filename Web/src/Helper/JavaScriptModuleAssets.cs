using System.Security.Cryptography;
using System.Text;

namespace MomentumGroves.Helper;

/// <summary>
/// Serves a snapshot of the JavaScript module tree under a shared content version.
/// </summary>
public sealed class JavaScriptModuleAssets
{
    private const string Prefix = "/js-modules";
    private const string CachePolicy = "public, max-age=31536000, immutable";
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);
    private readonly PathString _versionPath;

    /// <summary>
    /// Versions the JavaScript modules together with the loader that selects the fingerprinted Browser assembly.
    /// </summary>
    /// <param name="environment">The host environment containing the web root.</param>
    public JavaScriptModuleAssets(IWebHostEnvironment environment)
    {
        var directory = Path.Combine(environment.WebRootPath, "js");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in Directory.EnumerateFiles(directory, "*.js",
                     SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var path = "/" + Path.GetRelativePath(directory, file).Replace('\\', '/');
            var bytes = File.ReadAllBytes(file);
            _files.Add(path, bytes);
            hash.AppendData(Encoding.UTF8.GetBytes(path + "\0"));
            hash.AppendData(SHA256.HashData(bytes));
        }

        const string loader = "nutrition-runtime/_framework/dotnet.js";
        var bootstrap = environment.WebRootFileProvider.GetFileInfo(loader);
        if (bootstrap.Exists)
        {
            using var stream = bootstrap.CreateReadStream();
            hash.AppendData(Encoding.UTF8.GetBytes(loader + "\0"));
            hash.AppendData(SHA256.HashData(stream));
        }

        _versionPath = new PathString("/" + Convert.ToHexStringLower(hash.GetHashAndReset()));
    }

    /// <summary>
    /// Builds an application-relative URL from which imports inherit the same content version.
    /// </summary>
    /// <param name="file">The entry script path relative to the JavaScript directory.</param>
    /// <returns>The versioned entry URL for Razor to resolve against the application path.</returns>
    public string EntryUrl(string file)
    {
        return "~" + Prefix + _versionPath.Value + "/" + file;
    }

    /// <summary>
    /// Serves the matching snapshot and rejects cache misses for older versions.
    /// </summary>
    /// <param name="context">The request for a module or another application resource.</param>
    /// <param name="next">The next middleware for requests outside the module URL prefix.</param>
    /// <returns>A task that completes after serving or forwarding the request.</returns>
    public async Task ServeAsync(HttpContext context, RequestDelegate next)
    {
        if (!context.Request.Path.StartsWithSegments(Prefix, out var requestedVersion))
        {
            await next(context);
            return;
        }

        var isHead = HttpMethods.IsHead(context.Request.Method);
        if ((!isHead && !HttpMethods.IsGet(context.Request.Method)) ||
            !requestedVersion.StartsWithSegments(_versionPath, StringComparison.Ordinal,
                out var file) ||
            !_files.TryGetValue(file.Value ?? string.Empty, out var bytes))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            context.Response.Headers.CacheControl = "no-store";
            return;
        }

        context.Response.ContentType = "text/javascript; charset=utf-8";
        context.Response.ContentLength = bytes.Length;
        context.Response.Headers.CacheControl = CachePolicy;
        if (!isHead)
        {
            await context.Response.Body.WriteAsync(bytes, context.RequestAborted);
        }
    }
}
