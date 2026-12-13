using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MomentumGrovesUpdates");
Directory.CreateDirectory(root);
var settings = Path.Combine(root, "endpoint.txt");
var provision = args[0] == "init";
var input = provision ? Console.ReadLine() : File.ReadAllText(settings).Split('|')[0];
if (!Uri.TryCreate(input, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
    uri.Port < 1 || !IPAddress.TryParse(uri.Host, out var address))
{
    throw new ArgumentException("Invalid private HTTPS configuration.");
}
if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || !new[] { "192.168.0.0/16", "10.0.0.0/8", "172.16.0.0/12" }.Any(range => System.Net.IPNetwork.Parse(range).Contains(address)))
{
    throw new ArgumentException("Select a private LAN IPv4 address.");
}

var key = Path.Combine(root, "server.pfx");
if (args[0] == "init" && !File.Exists(key))
{
    using var rsa = RSA.Create(3072);
    var request = new CertificateRequest("CN=MomentumGroves LAN", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    var names = new SubjectAlternativeNameBuilder();
    names.AddIpAddress(address);
    request.CertificateExtensions.Add(names.Build());
    using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(3));
    File.WriteAllBytes(key, created.Export(X509ContentType.Pfx));
}

using var certificate = X509CertificateLoader.LoadPkcs12FromFile(key, null);
var origin = $"https://{address}:{uri.Port}/";
var endpoint = origin + "|" + certificate.GetCertHashString(HashAlgorithmName.SHA256);
if (!certificate.MatchesHostname(address.ToString()) || DateTime.Now >= certificate.NotAfter)
{
    throw new InvalidOperationException("Restore the original LAN address or provision a new certificate and bootstrap via ADB.");
}
if (args[0] == "init")
{
    File.WriteAllText(settings, endpoint);
    Console.WriteLine("Private HTTPS configuration saved.");
    return;
}
if (File.ReadAllText(settings) != endpoint)
{
    throw new InvalidOperationException("Endpoint and certificate do not match.");
}

var latest = Path.Combine(root, "latest.json");
if (args[0] == "publish")
{
    using var publishLock = File.Open(Path.Combine(root, "publish.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
    var build = int.Parse(args[3]);
    if (File.Exists(latest) && JsonDocument.Parse(File.ReadAllBytes(latest)).RootElement.GetProperty("build").GetInt32() >= build)
    {
        Console.Error.WriteLine("The feed already contains this build or a newer one. Run mobile.ps1 publish again to allocate a new build.");
        Environment.ExitCode = 1;
        return;
    }
    var stage = Path.Combine(root, Guid.NewGuid() + ".tmp");
    try
    {
        File.Copy(args[1], stage);
        VerifyReleaseSigner(stage, root);
        using (var apk = ZipFile.OpenRead(stage))
        {
            var marker = apk.Entries.Single(entry => entry.FullName == "assets/distribution.txt");
            using var reader = new StreamReader(marker.Open());
            if (reader.ReadToEnd().Trim() != "Private")
            {
                throw new InvalidDataException("Only a Private APK can enter the LAN feed.");
            }
        }

        using var stream = File.OpenRead(stage);
        var size = stream.Length;
        var sha256 = Convert.ToHexString(SHA256.HashData(stream));
        stream.Close();
        var download = sha256 + ".apk";
        File.Move(stage, Path.Combine(root, download), true);
        File.WriteAllBytes(stage, JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = args[2], build, size, released = DateTimeOffset.UtcNow, download, sha256
        }));
        File.Move(stage, latest, true);
    }
    finally
    {
        File.Delete(stage);
    }
    return;
}

var builder = WebApplication.CreateSlimBuilder(Array.Empty<string>());
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(options => options.Listen(address, uri.Port, listener => listener.UseHttps(certificate)));
var app = builder.Build();
app.Use(async (context, next) =>
{
    var peer = context.Connection.RemoteIpAddress?.MapToIPv4();
    if (peer == null || !peer.GetAddressBytes().Take(3).SequenceEqual(address.GetAddressBytes().Take(3)))
    {
        context.Response.StatusCode = 403;
        return;
    }
    context.Response.Headers.CacheControl = "no-store";
    await next();
});
app.MapGet("/latest.json", () => File.Exists(latest) ? Results.Bytes(File.ReadAllBytes(latest), "application/json") : Results.NotFound());
app.MapGet("/{hash}.apk", (string hash) =>
{
    if (hash.Length != 64 || !hash.All(Uri.IsHexDigit))
    {
        return Results.NotFound();
    }
    var path = Path.Combine(root, hash + ".apk");
    return File.Exists(path) ? Results.File(path, "application/vnd.android.package-archive") : Results.NotFound();
});
app.Lifetime.ApplicationStarted.Register(() => Console.WriteLine("Private HTTPS update server started."));
try
{
    app.Run();
}
catch (IOException)
{
    Console.Error.WriteLine("Unable to start the private HTTPS listener. Check network and port availability.");
    Environment.ExitCode = 1;
}

/// <summary>Checks the staged APK against both the production and installed signing identities.</summary>
/// <param name="apk">The exact bytes about to enter the feed.</param>
/// <param name="feed">The local update directory containing the trusted installation record.</param>
static void VerifyReleaseSigner(string apk, string feed)
{
    var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    var production = File.ReadAllText(Path.Combine(local, "MomentumGrovesSigning", "release.sha256")).Trim();
    var installed = File.ReadAllText(Path.Combine(feed, "signer.txt")).Trim();
    if (production.Length != 64 || !production.All(Uri.IsHexDigit) ||
        !production.Equals(installed, StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException("The trusted installation is not ready for production releases.");
    }

    var jar = Path.Combine(local, "Android", "Sdk", "build-tools", "36.0.0", "lib", "apksigner.jar");
    var javaHome = Environment.GetEnvironmentVariable("JAVA_HOME") ?? throw new InvalidOperationException("Set JAVA_HOME.");
    var start = new ProcessStartInfo(Path.Combine(javaHome, "bin", "java.exe"))
    {
        UseShellExecute = false,
        RedirectStandardOutput = true,
        ArgumentList = { "-jar", jar, "verify", "--print-certs", apk }
    };
    using var verifier = Process.Start(start) ?? throw new InvalidOperationException("Cannot run APK verification.");
    var report = verifier.StandardOutput.ReadToEnd();
    verifier.WaitForExit();
    var signers = report.Split('\n').Where(line => line.Contains(" certificate SHA-256 digest: ")).ToArray();
    if (verifier.ExitCode != 0 || signers.Length != 1 ||
        !signers[0].Trim().Equals($"Signer #1 certificate SHA-256 digest: {production}", StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidDataException("Staged APK signature or signer mismatch.");
    }
}
