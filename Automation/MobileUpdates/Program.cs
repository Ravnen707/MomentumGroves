using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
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

if (!OperatingSystem.IsWindows())
{
    throw new PlatformNotSupportedException("The private update server requires Windows user-scoped DPAPI.");
}

using var certificate = LoadServerCertificate(root, address, provision);
var origin = $"https://{address}:{uri.Port}/";
var endpoint = origin + "|" + certificate.GetCertHashString(HashAlgorithmName.SHA256);
if (!certificate.HasPrivateKey || !certificate.MatchesHostname(address.ToString()) || DateTime.Now >= certificate.NotAfter)
{
    throw new InvalidOperationException("Restore the original LAN address or provision a new certificate and bootstrap via ADB.");
}
if (args[0] == "init")
{
    if (!File.Exists(settings) || File.ReadAllText(settings) != endpoint)
    {
        File.WriteAllText(settings, endpoint);
    }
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

/// <summary>Loads the LAN identity, upgrading a passwordless PFX in place under the current Windows account.</summary>
/// <param name="directory">Local update configuration directory.</param>
/// <param name="address">LAN address used when provisioning a new identity.</param>
/// <param name="provision">Whether explicit initialization permits creating a missing certificate.</param>
/// <returns>The password-protected server certificate with its private key.</returns>
[SupportedOSPlatform("windows")]
static X509Certificate2 LoadServerCertificate(string directory, IPAddress address, bool provision)
{
    using var gate = File.Open(Path.Combine(directory, "server.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
    var pfx = new FileInfo(Path.Combine(directory, "server.pfx"));
    var secret = new FileInfo(Path.Combine(directory, "server.password.dpapi"));
    using var identity = WindowsIdentity.GetCurrent();
    var owner = identity.User ?? throw new InvalidOperationException("Cannot identify the Windows account.");
    var acl = new FileSecurity();
    acl.SetAccessRuleProtection(true, false);
    acl.AddAccessRule(new FileSystemAccessRule(owner, FileSystemRights.FullControl, AccessControlType.Allow));
    if (!pfx.Exists && !provision)
    {
        throw new FileNotFoundException("Restore the LAN certificate and its DPAPI password file.");
    }

    if (pfx.Exists)
    {
        pfx.SetAccessControl(acl);
    }
    if (secret.Exists)
    {
        secret.SetAccessControl(acl);
    }

    var existingPassword = secret.Exists && pfx.Exists;
    var bytes = existingPassword
        ? ProtectedData.Unprotect(File.ReadAllBytes(secret.FullName), null, DataProtectionScope.CurrentUser)
        : RandomNumberGenerator.GetBytes(32);
    try
    {
        var password = Convert.ToHexString(bytes);
        if (existingPassword)
        {
            try
            {
                return X509CertificateLoader.LoadPkcs12FromFile(pfx.FullName, password);
            }
            catch (CryptographicException)
            {
                // A previous upgrade may have stopped after saving the DPAPI file but before replacing the legacy PFX.
                // Only a genuinely passwordless original can pass the import below. Never serve it directly.
            }
        }

        using var source = pfx.Exists
            ? X509CertificateLoader.LoadPkcs12FromFile(pfx.FullName, null, X509KeyStorageFlags.Exportable | X509KeyStorageFlags.EphemeralKeySet)
            : CreateServerCertificate(address);
        if (!source.HasPrivateKey)
        {
            throw new CryptographicException("The LAN certificate has no private key.");
        }
        var encrypted = source.ExportPkcs12(Pkcs12ExportPbeParameters.Pbes2Aes256Sha256, password);
        using var check = X509CertificateLoader.LoadPkcs12(encrypted, password, X509KeyStorageFlags.EphemeralKeySet);
        if (!check.HasPrivateKey || !check.RawDataMemory.Span.SequenceEqual(source.RawDataMemory.Span))
        {
            throw new CryptographicException("The protected LAN certificate did not preserve the original identity.");
        }

        if (!existingPassword)
        {
            WritePrivateFile(secret, ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser), acl);
            var recovered = ProtectedData.Unprotect(File.ReadAllBytes(secret.FullName), null, DataProtectionScope.CurrentUser);
            try
            {
                if (!CryptographicOperations.FixedTimeEquals(bytes, recovered))
                {
                    throw new CryptographicException("Cannot recover the LAN certificate password.");
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(recovered);
            }
        }

        WritePrivateFile(pfx, encrypted, acl);
        return X509CertificateLoader.LoadPkcs12FromFile(pfx.FullName, password);
    }
    finally
    {
        CryptographicOperations.ZeroMemory(bytes);
    }
}

/// <summary>Stages protected bytes with a user-only ACL before atomically renaming them in the same directory.</summary>
/// <param name="destination">Credential file to create or replace.</param>
/// <param name="contents">Encrypted PFX or Windows-protected password bytes.</param>
/// <param name="acl">Non-inherited permissions for the provisioning user.</param>
[SupportedOSPlatform("windows")]
static void WritePrivateFile(FileInfo destination, byte[] contents, FileSecurity acl)
{
    var stage = new FileInfo(Path.Combine(destination.DirectoryName!, Path.GetRandomFileName()));
    try
    {
        using (var stream = stage.Create(FileMode.CreateNew, FileSystemRights.FullControl, FileShare.None, 4096, FileOptions.None, acl))
        {
            stream.Write(contents);
            stream.Flush(true);
        }
        File.Move(stage.FullName, destination.FullName, true);
    }
    finally
    {
        File.Delete(stage.FullName);
    }
}

/// <summary>Creates a LAN identity only during explicit initialization without an existing PFX.</summary>
/// <param name="address">Private IPv4 address to bind to the certificate.</param>
/// <returns>A self-signed certificate containing the newly generated private key.</returns>
static X509Certificate2 CreateServerCertificate(IPAddress address)
{
    using var rsa = RSA.Create(3072);
    var request = new CertificateRequest("CN=MomentumGroves LAN", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    var names = new SubjectAlternativeNameBuilder();
    names.AddIpAddress(address);
    request.CertificateExtensions.Add(names.Build());
    return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(3));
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
