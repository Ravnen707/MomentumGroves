using MomentumGroves.Data.TrainingImages;
using MomentumGroves.Data;
using MomentumGroves.Configuration;
using Microsoft.AspNetCore.DataProtection;

#if STANDALONE_WEB
Environment.ExitCode =
 args is ["--apply-web-update"] ? MomentumGroves.Service.WebInstaller.Apply() : await WindowsHost.RunAsync();
#else
MomentumGroves.Helper.DotEnvLoader.Load(Path.Combine(Directory.GetCurrentDirectory(), ".env"));
var migrate = args.FirstOrDefault() == "migrate-sqlite";
var migrateImages = args.FirstOrDefault() == "migrate-training-images";
var builder = WebApplication.CreateBuilder(migrate || migrateImages ? [] : args);
if (migrate)
{
    Environment.ExitCode = SqliteDataMigration.Run(args[1..], builder.Configuration);
    return;
}

if (!migrateImages)
{
    WebListeners.Configure(builder);
}

builder.Services.AddApplicationServices();
if (builder.Environment.IsEnvironment("Testing"))
{
    builder.WebHost.UseStaticWebAssets();
    builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
}

var app = builder.Build();

if (migrateImages)
{
    Environment.ExitCode = await TrainingImageMigration.RunAsync(app.Services, args[1..]);
    return;
}

app.InitializeApplicationDatabase();
app.UseApplicationMiddleware();
app.OpenBrowserOnStartup();

await WebListeners.RunAsync(app);
#endif
