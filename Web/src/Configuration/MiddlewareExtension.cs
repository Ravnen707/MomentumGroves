using Microsoft.AspNetCore.Mvc.Controllers;
using MomentumGroves.Controllers;
using MomentumGroves.Helper;
using MomentumGroves.Service;

namespace MomentumGroves.Configuration;

internal static class MiddlewareExtension
{
    /// <summary>
    /// Configures the request pipeline, versioned JavaScript assets, local database setup, and MVC routing.
    /// </summary>
    /// <param name="app">The application whose request pipeline is configured.</param>
    internal static void UseApplicationMiddleware(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/Home/Error");
            app.UseHsts();
        }

        ConfigureTransport(app);

        var modules = app.Services.GetRequiredService<JavaScriptModuleAssets>();
        app.Use(modules.ServeAsync);
#if STANDALONE_WEB
        var uploads =
 new Microsoft.Extensions.FileProviders.PhysicalFileProvider(Path.Combine(app.Environment.ContentRootPath, "TrainingImages"));
        app.Lifetime.ApplicationStopped.Register(uploads.Dispose);
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = uploads,
            RequestPath = "/TrainingImages",
            ContentTypeProvider =
 new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [".jpg"] = "image/jpeg",
                [".jpeg"] = "image/jpeg",
                [".png"] = "image/png",
                [".webp"] = "image/webp"
            })
        });
#endif
        app.UseStaticFiles();
        app.UseRouting();
        app.Use(async (context, next) =>
        {
            var action = context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
            if (action is null ||
                action.ControllerTypeInfo.AsType() == typeof(DatabaseInitializationController) ||
                !context.RequestServices.GetRequiredService<DatabaseInitializationService>().GetStatus()
                    .RequiresLocalSetup)
            {
                await next();
                return;
            }

            var route = action.AttributeRouteInfo?.Template;
            var isApi = route?.Split('/').Contains("api", StringComparer.OrdinalIgnoreCase) == true;
            if (!isApi && HttpMethods.IsGet(context.Request.Method))
            {
                var setupUrl = context.RequestServices.GetRequiredService<LinkGenerator>()
                    .GetPathByAction(context, "Index", "DatabaseInitialization")!;
                context.Response.Redirect(setupUrl);
                return;
            }

            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.WriteAsJsonAsync(new
                { message = "Create the local databases in Momentum Groves setup first." });
        });
        app.MapStaticAssets();
        app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}");
    }

    /// <summary>
    /// Restricts remote sync traffic to approved HTTPS endpoints or enables the default HTTPS redirect.
    /// </summary>
    /// <param name="app">The application receiving the transport middleware.</param>
    private static void ConfigureTransport(WebApplication app)
    {
        var mobileSyncPort = app.Configuration.GetValue<int?>("MobileSync:Port");
        if (mobileSyncPort is int port)
        {
            app.Use(async (context, next) =>
            {
                if (context.Connection.LocalPort == port && context.Connection.LocalIpAddress is { } ip &&
                    !System.Net.IPAddress.IsLoopback(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip))
                {
                    if (!context.Request.IsHttps || !IsMobileRequest(context.Request))
                    {
                        context.Response.StatusCode = StatusCodes.Status404NotFound;
                        return;
                    }
                }

                await next();
            });
        }
        else
        {
            app.UseHttpsRedirection();
        }
    }

    /// <summary>
    /// Matches the methods and paths exposed on the remote synchronization port.
    /// </summary>
    /// <param name="request">The incoming HTTPS request.</param>
    /// <returns>Whether this request is eligible for the mobile endpoints.</returns>
    private static bool IsMobileRequest(HttpRequest request)
    {
        var path = request.Path;
        var method = request.Method;
        return (HttpMethods.IsPost(method) &&
                (path == "/api/mobile/foods/import" || path == "/api/mobile/foods/catalogue")) ||
               ((HttpMethods.IsPost(method) || HttpMethods.IsGet(method)) &&
                path == "/api/mobile/training/sync") ||
               (HttpMethods.IsGet(method) && path.StartsWithSegments("/TrainingImages"));
    }
}