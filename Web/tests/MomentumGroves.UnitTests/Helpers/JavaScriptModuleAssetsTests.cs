using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using MomentumGroves.Helper;
using MomentumGroves.Tests.Services;

namespace MomentumGroves.Tests.Helpers;

[TestFixture]
public sealed class JavaScriptModuleAssetsTests : DatabaseServiceTests
{
    private const string Entry = "import './nested/dependency.js';";
    private const string Dependency = "export const value = 42;";
    private JavaScriptModuleAssets _assets = null!;

    /// <summary>Checks that changing only the WASM boot manifest invalidates the module snapshot.</summary>
    [Test]
    public void EntryUrl_BrowserAssemblyChanges_VersionsTheLoaderWithItsCallers()
    {
        var framework = Directory.CreateDirectory(Path.Combine(Environment.WebRootPath, "nutrition-runtime", "_framework"));
        var loader = Path.Combine(framework.FullName, "dotnet.js");
        using var provider = new PhysicalFileProvider(Environment.WebRootPath);
        Environment.WebRootFileProvider = provider;
        File.WriteAllText(loader, "MomentumGroves.Browser.first.wasm");
        var original = new JavaScriptModuleAssets(Environment).EntryUrl("app.js");
        Assert.That(new JavaScriptModuleAssets(Environment).EntryUrl("app.js"), Is.EqualTo(original));
        File.WriteAllText(loader, "MomentumGroves.Browser.other.wasm");
        Assert.That(new JavaScriptModuleAssets(Environment).EntryUrl("app.js"), Is.Not.EqualTo(original));
    }

    /// <summary>
    /// Creates a module tree with a relative import and a non-JavaScript file.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        Environment.WebRootPath = Path.Combine(Environment.ContentRootPath, "wwwroot");
        Directory.CreateDirectory(Path.Combine(Environment.WebRootPath, "js", "nested"));
        File.WriteAllText(Path.Combine(Environment.WebRootPath, "js", "app.js"), Entry);
        File.WriteAllText(Path.Combine(Environment.WebRootPath, "js", "nested", "dependency.js"), Dependency);
        File.WriteAllText(Path.Combine(Environment.WebRootPath, "js", "notes.txt"), "not a module");
        _assets = new JavaScriptModuleAssets(Environment);
    }

    /// <summary>
    /// Checks that entry and dependency requests share the same cached snapshot.
    /// </summary>
    /// <param name="file">The path relative to the module root.</param>
    /// <param name="method">The HTTP method used to request the file.</param>
    /// <param name="content">The captured module text.</param>
    /// <returns>A task that completes after checking the response.</returns>
    [TestCase("app.js", "GET", Entry)]
    [TestCase("nested/dependency.js", "GET", Dependency)]
    [TestCase("app.js", "HEAD", Entry)]
    public async Task ServeAsync_CurrentVersion_ReturnsModuleMetadataAndExpectedBody(string file, string method,
        string content)
    {
        var request = new DefaultHttpContext();
        request.Request.Path = _assets.EntryUrl(file)[1..];
        request.Request.Method = method;
        using var body = new MemoryStream();
        request.Response.Body = body;

        await _assets.ServeAsync(request, _ => throw new AssertionException("Module requests must be handled here."));

        Assert.That(request.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        Assert.That(request.Response.ContentType, Is.EqualTo("text/javascript; charset=utf-8"));
        Assert.That(request.Response.ContentLength, Is.EqualTo(Encoding.UTF8.GetByteCount(content)));
        Assert.That(request.Response.Headers.CacheControl.ToString(),
            Is.EqualTo("public, max-age=31536000, immutable"));
        Assert.That(Encoding.UTF8.GetString(body.ToArray()), Is.EqualTo(method == "HEAD" ? "" : content));
    }

    /// <summary>
    /// Checks that unresolved module requests return an uncached 404.
    /// </summary>
    /// <param name="target">The module path or stale URL to request.</param>
    /// <param name="method">The HTTP method used to request the file.</param>
    /// <returns>A task that completes after checking the response.</returns>
    [TestCase("missing.js", "GET")]
    [TestCase("notes.txt", "GET")]
    [TestCase("app.js", "POST")]
    [TestCase("/js-modules/stale/app.js", "GET")]
    [TestCase("/js-modules", "GET")]
    public async Task ServeAsync_UnresolvedModule_ReturnsUncachedNotFound(string target, string method)
    {
        var request = new DefaultHttpContext();
        request.Request.Path = target.StartsWith('/') ? target : _assets.EntryUrl(target)[1..];
        request.Request.Method = method;

        await _assets.ServeAsync(request, _ => throw new AssertionException("Module requests must be handled here."));

        Assert.That(request.Response.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        Assert.That(request.Response.Headers.CacheControl.ToString(), Is.EqualTo("no-store"));
    }

    /// <summary>
    /// Checks that other resources reach the next middleware with the same context.
    /// </summary>
    /// <param name="path">The requested path outside the module route.</param>
    /// <returns>A task that completes after checking forwarding.</returns>
    [TestCase("/js/app.js")]
    [TestCase("/js-modules-other/app.js")]
    public async Task ServeAsync_UnrelatedPath_ForwardsRequest(string path)
    {
        var request = new DefaultHttpContext();
        request.Request.Path = path;
        HttpContext? forwarded = null;

        await _assets.ServeAsync(request, context =>
        {
            forwarded = context;
            return Task.CompletedTask;
        });

        Assert.That(forwarded, Is.SameAs(request));
    }

    /// <summary>
    /// Checks that a dependency edit changes the next snapshot while the old snapshot retains its bytes.
    /// </summary>
    /// <returns>A task that completes after reading the old snapshot.</returns>
    [Test]
    public async Task EntryUrl_DependencyChanges_NewSnapshotChangesVersionAndOldSnapshotKeepsContent()
    {
        var originalUrl = _assets.EntryUrl("app.js");
        Assert.That(new JavaScriptModuleAssets(Environment).EntryUrl("app.js"), Is.EqualTo(originalUrl));
        File.WriteAllText(Path.Combine(Environment.WebRootPath, "js", "nested", "dependency.js"),
            "export const value = 43;");
        var refreshed = new JavaScriptModuleAssets(Environment);
        var request = new DefaultHttpContext();
        request.Request.Method = HttpMethods.Get;
        request.Request.Path = _assets.EntryUrl("nested/dependency.js")[1..];
        using var body = new MemoryStream();
        request.Response.Body = body;

        await _assets.ServeAsync(request, _ => throw new AssertionException("Module requests must be handled here."));

        Assert.That(refreshed.EntryUrl("app.js"), Is.Not.EqualTo(originalUrl));
        Assert.That(Encoding.UTF8.GetString(body.ToArray()), Is.EqualTo(Dependency));
    }
}
