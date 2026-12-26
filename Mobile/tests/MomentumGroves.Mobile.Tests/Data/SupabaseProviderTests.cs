using System.Net;
using System.Net.Http.Headers;
using static MomentumGroves.Mobile.DTO.TrainingData;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Data.Supabase;
using MomentumGroves.Mobile.Data.Weight;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.ViewModels;
using MomentumGroves.Mobile.Infrastructure.Supabase;
using MomentumGroves.Mobile.Service.Supabase;
using MomentumGroves.Mobile.Tests.Infrastructure;
using Supabase.Gotrue;

namespace MomentumGroves.Mobile.Tests.Data;

public sealed partial class SupabaseProviderTests
{
    private static readonly SupabaseConfiguration Config =
        SupabaseConfiguration.Parse("https://momentum.invalid", "sb_publishable_example");

    private const string SignedIn = """
                                    {"access_token":"header.eyJleHAiOjQxMDI0NDQ4MDB9.signature","refresh_token":"fake-refresh",
                                     "token_type":"bearer","expires_in":3600,
                                     "user":{"id":"11111111-1111-1111-1111-111111111111","email":"owner@example.invalid","email_confirmed_at":"2024-01-01T00:00:00Z"}}
                                    """;

    [Test]
    public async Task SignedInCloudFoodReadUsesAuthenticatedCustomSchemaAndSecureStorage()
    {
        var secureStorage = new MemorySecureStorage();
        var handler = new ScriptedHttpHandler(
            request =>
            {
                Assert.That(request.RequestUri!.PathAndQuery, Is.EqualTo("/auth/v1/token?grant_type=password"));
                return ScriptedHttpHandler.Json(SignedIn);
            },
            request =>
            {
                Assert.Multiple(() =>
                {
                    Assert.That(request.RequestUri!.AbsolutePath, Is.EqualTo("/rest/v1/rpc/mobile_foods"));
                    Assert.That(request.Headers.GetValues("Content-Profile").Single(), Is.EqualTo("momentum_groves"));
                    Assert.That(request.Headers.Authorization!.Parameter, Does.EndWith(".signature"));
                });
                return ScriptedHttpHandler.Json("""
                                                [{"id":4294967296,"version":"test","name":"Oats","unit":"g","kcal":370,
                                                  "protein":13,"carbs":60,"fat":7,"fiber":null}]
                                                """);
            });
        using var http = new HttpClient(handler);
        var persistence = new SupabaseSessionStorage(secureStorage, Config);
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");

        var item = (await new SupabaseFoodStore(session).GetFoodsAsync()).Single();

        Assert.Multiple(() =>
        {
            Assert.That(item.CloudId, Is.EqualTo(4294967296L));
            Assert.That(item.Name, Is.EqualTo("Oats"));
            Assert.That(secureStorage.Count, Is.EqualTo(1));
            Assert.That(handler.Remaining, Is.Zero);
        });
        Assert.That((await persistence.LoadSessionAsync())?.RefreshToken, Is.EqualTo("fake-refresh"));
    }

    [Test]
    public void SignedOutCloudTrainingReadDoesNotSendADataApiRequest()
    {
        using var http = new HttpClient(new ScriptedHttpHandler());
        var session =
            new SupabaseSessionService(Config, new SupabaseSessionStorage(new MemorySecureStorage(), Config), http);

        var error = Assert.ThrowsAsync<DataStoreException>(() => new SupabaseTrainingStore(session).ReadAsync());

        Assert.That(error!.Message, Does.Contain("Sign in"));
    }

    [Test]
    public async Task FoodSaveReadsOnlyThePageContainingTheCommittedRow()
    {
        var handler = new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(SignedIn),
            request =>
            {
                Assert.That(request.RequestUri!.AbsolutePath, Does.EndWith("/mobile_save_food"));
                return ScriptedHttpHandler.Json("""{"status":"saved","id":420}""");
            },
            request =>
            {
                Assert.That(request.RequestUri!.AbsolutePath, Does.EndWith("/mobile_foods"));
                using var args =
                    System.Text.Json.JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
                Assert.That(args.RootElement.GetProperty("after_id").GetInt64(), Is.EqualTo(419));
                return ScriptedHttpHandler.Json(
                    """[{"id":420,"version":"committed-version","name":"Server name","unit":"g","kcal":10}]""");
            });
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config,
            new SupabaseSessionStorage(new MemorySecureStorage(), Config), http);
        await session.SignInAsync("owner@example.invalid", "fake-password");

        var saved = await new SupabaseFoodStore(session).SaveAsync(new() { Name = "Input" });

        Assert.Multiple(() =>
        {
            Assert.That(saved?.CloudId, Is.EqualTo(420));
            Assert.That(saved?.CloudVersion, Is.EqualTo("committed-version"));
            Assert.That(saved?.Name, Is.EqualTo("Server name"));
            Assert.That(handler.Remaining, Is.Zero);
        });
    }

    [Test]
    public async Task WeightSaveUsesTheAcknowledgedWeightWithoutReloadingProgrammes()
    {
        var handler = new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(SignedIn),
            request =>
            {
                Assert.That(request.RequestUri!.AbsolutePath, Does.EndWith("/mobile_save_weight"));
                return ScriptedHttpHandler.Json("""{"status":"saved","kg":12.5}""");
            });
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config,
            new SupabaseSessionStorage(new MemorySecureStorage(), Config), http);
        await session.SignInAsync("owner@example.invalid", "fake-password");

        var saved = await new SupabaseTrainingStore(session).SaveWeightAsync("exercise", 12, 10);

        Assert.That(saved.Kg, Is.EqualTo(12.5m));
        Assert.That(handler.Remaining, Is.Zero);
    }

    [Test]
    public void CancelledReadDoesNotInitializeOrSendAnRpc()
    {
        using var http = new HttpClient(new ScriptedHttpHandler());
        var session = new SupabaseSessionService(Config,
            new SupabaseSessionStorage(new MemorySecureStorage(), Config), http);
        Assert.CatchAsync<OperationCanceledException>(() =>
            new SupabaseFoodStore(session).GetFoodsAsync(new CancellationToken(canceled: true)));
    }

    [Test]
    public async Task ImageLookupCachesHitsAndSkipsClearedReferences()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var handler = new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(SignedIn),
                request => Picture(request, "first.png"), request => Picture(request, "replacement.png"));
            using var http = new HttpClient(handler);
            var session = new SupabaseSessionService(Config,
                new SupabaseSessionStorage(new MemorySecureStorage(), Config), http);
            var cache = new SupabaseTrainingImageCache(Config, session, http, directory.FullName);
            await session.SignInAsync("owner@example.invalid", "fake-password");

            var first = await cache.GetAsync("/TrainingImages/first.png", default);
            var repeat = await cache.GetAsync("/TrainingImages/first.png", default);
            var replacement = await cache.GetAsync("/TrainingImages/replacement.png", default);
            var cleared = await cache.GetAsync("", default);

            Assert.Multiple(() =>
            {
                Assert.That(first, Is.Not.Null);
                Assert.That(repeat, Is.EqualTo(first));
                Assert.That(replacement, Is.Not.Null.And.Not.EqualTo(first));
                Assert.That(cleared, Is.Null);
                Assert.That(handler.Remaining, Is.Zero);
            });
        }
        finally
        {
            directory.Delete(recursive: true);
        }

        static HttpResponseMessage Picture(HttpRequestMessage request, string filename)
        {
            Assert.That(request.RequestUri!.AbsolutePath,
                Is.EqualTo("/storage/v1/object/authenticated/momentum-training-images/" + filename));
            Assert.That(request.Headers.Authorization?.Parameter, Does.EndWith(".signature"));
            var reply = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Convert.FromBase64String(
                    "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+j6yQAAAAASUVORK5CYII="))
            };
            reply.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            return reply;
        }
    }

    [Test]
    public async Task CloudTrainingStillLoadsWithMalformedAndMissingImages()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var handler = new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(SignedIn),
                _ => ScriptedHttpHandler.Json("""
                                              {"groups":[{"id":"g","name":"Group","programmes":[{"id":"p","title":"Programme",
                                              "exercises":[{"id":"a","name":"Press","kg":12,"image":{"legacy":true}},
                                                           {"id":"b","name":"Row","kg":15,"image":"/TrainingImages/missing.png"}]}]}]}
                                              """),
                request =>
                {
                    Assert.That(request.RequestUri!.AbsolutePath, Does.EndWith("/missing.png"));
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                });
            using var http = new HttpClient(handler);
            var session = new SupabaseSessionService(Config,
                new SupabaseSessionStorage(new MemorySecureStorage(), Config), http);
            var cache = new SupabaseTrainingImageCache(Config, session, http, directory.FullName);
            await session.SignInAsync("owner@example.invalid", "fake-password");

            var store = new SupabaseTrainingStore(session, cache);
            var state = await store.ReadAsync();
            Assert.That(state.Programmes!.Groups[0].Programmes[0].Exercises.Select(exercise => exercise.Kg),
                Is.EqualTo(new decimal[] { 12, 15 }));
            Assert.That(handler.Remaining, Is.EqualTo(1));
            Assert.That(await store.GetImageAsync("/TrainingImages/missing.png", default), Is.Null);
            Assert.That(handler.Remaining, Is.Zero);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>Checks that signed-out or obsolete accounts cannot dispatch management writes.</summary>
    /// <returns>Completion of both account guard checks.</returns>
    [Test]
    public async Task LibraryWritesRequireTheOriginalSignedInAccount()
    {
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var handler = new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(SignedIn));
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, persistence, http);
        var library = new SupabaseNutritionStore(session, new NutritionOfflineStorage(persistence, storage, Config));
        var original = new NutritionServing(7, "Glass", 200, 1, null, "Water", null, "ml");
        Assert.ThrowsAsync<DataStoreException>(() =>
            library.ManageAsync(Guid.NewGuid(), NutritionLibraryKind.Servings, original, null, () => true));
        Assert.That(handler.Remaining, Is.EqualTo(1));
        await session.SignInAsync("owner@example.invalid", "fake-password");
        Assert.ThrowsAsync<DataStoreException>(() =>
            library.ManageAsync(Guid.NewGuid(), NutritionLibraryKind.Servings, original, null, () => false));
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Checks authenticated management routing, committed saves and rejected stale or invalid mutations.</summary>
    /// <returns>Completion of the scripted provider exchanges.</returns>
    [Test]
    public async Task LibraryWritesSurfaceConflictsAndInvalidSources()
    {
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var handler = new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(SignedIn), request =>
        {
            Assert.That(request.RequestUri!.AbsolutePath, Is.EqualTo("/rest/v1/rpc/mobile_manage_library"));
            Assert.That(request.Headers.Authorization!.Parameter, Does.EndWith(".signature"));
            Assert.That(request.Headers.GetValues("Content-Profile").Single(), Is.EqualTo("momentum_groves"));
            return ScriptedHttpHandler.Json("""{"status":"saved","id":7}""");
        }, _ => ScriptedHttpHandler.Json("""{"status":"conflict"}"""),
            _ => ScriptedHttpHandler.Json("""{"status":"invalid"}"""));
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        var library = new SupabaseNutritionStore(session, new NutritionOfflineStorage(persistence, storage, Config));
        var draft = new NutritionServing(0, "Glass", 200, 1, null, "Water", null, "ml");
        var source = new NutritionFood(1, "Water", "ml", 0, 0, 0, 0, 0);
        await library.ManageAsync(Guid.NewGuid(), NutritionLibraryKind.Servings, null, draft, () => true, source);
        Assert.ThrowsAsync<NutritionConflictException>(() =>
            library.ManageAsync(Guid.NewGuid(), NutritionLibraryKind.Servings, draft with { Id = 7 }, null, () => true));
        Assert.ThrowsAsync<DataStoreException>(() =>
            library.ManageAsync(Guid.NewGuid(), NutritionLibraryKind.Servings, null, draft with { FoodId = null }, () => true));
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Computes a trend across a skipped date and protects the last confirmed state after conflicts.</summary>
    /// <returns>Completion of the weight read and attempted changes.</returns>
    [Test]
    public async Task WeightHistoryUsesElapsedDaysAndRejectsStaleUpdates()
    {
        var handler = new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(SignedIn), request =>
        {
            Assert.That(request.RequestUri!.AbsolutePath, Does.EndWith("/mobile_weight_progress"));
            return ScriptedHttpHandler.Json("""
                {"status":"ok","version":"first","goals":{"mode":"milestone","milestones":[75]},
                 "history":{"2026-01-01":{"status":"weighed","weight":90},"2026-01-02":{"status":"skipped"},
                            "2026-01-03":{"status":"weighed","weight":80}}}
                """);
        }, _ => ScriptedHttpHandler.Json("""{"status":"conflict"}"""));
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, new SupabaseSessionStorage(new MemorySecureStorage(), Config), http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        var model = new WeightProgressViewModel(new WeightStore(session), new DataProvider(true));
        var date = new DateOnly(2026, 1, 3);
        await model.ApplyAsync("read", date, null);
        Assert.That(model.Days, Has.Length.EqualTo(3));
        Assert.That(model.Points, Has.Count.EqualTo(2));
        Assert.That(model.Latest!.Trend, Is.EqualTo(88.1).Within(1e-12));
        Assert.That(model.Goals.Target, Is.EqualTo(75));
        Assert.ThrowsAsync<DataStoreException>(() => model.ApplyAsync("weighed", date, double.NaN));
        Assert.That(handler.Remaining, Is.EqualTo(1));
        Assert.ThrowsAsync<NutritionConflictException>(() => model.ApplyAsync("weighed", date, 81));
        Assert.That(model.Latest.Kg, Is.EqualTo(80));
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Accepts the cross-year Sunday confirmation and rejects it for the following Monday.</summary>
    /// <returns>Completion of the two weekly completion writes.</returns>
    [Test]
    public async Task ProgrammeCompletionCannotCarryOverToTheNextMonday()
    {
        const string saved = """{"status":"saved","programmeId":"strength","weekStart":"2025-12-29","completed":true}""";
        var handler = new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(SignedIn),
            _ => ScriptedHttpHandler.Json(saved), _ => ScriptedHttpHandler.Json(saved));
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, new SupabaseSessionStorage(new MemorySecureStorage(), Config), http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        var programmes = new SupabaseTrainingStore(session);
        var sunday = new DateOnly(2026, 1, 4);
        var confirmation = await programmes.SaveCompletionAsync("strength", sunday, true);
        Assert.That(confirmation.Completed, Is.True);
        Assert.That(confirmation.WeekStart, Is.EqualTo("2025-12-29"));
        Assert.ThrowsAsync<DataStoreException>(() => programmes.SaveCompletionAsync("strength", sunday.AddDays(1), true));
        Assert.That(handler.Remaining, Is.Zero);
    }

    /// <summary>Propagates a denied recipe mutation without retrying as another identity or writing locally.</summary>
    /// <returns>Completion of the signed-in account rejection check.</returns>
    [Test]
    public async Task DeniedRecipeMutationReportsAccountAccessFailure()
    {
        var storage = new MemorySecureStorage();
        var persistence = new SupabaseSessionStorage(storage, Config);
        var handler = new ScriptedHttpHandler(_ => ScriptedHttpHandler.Json(SignedIn), request =>
        {
            Assert.That(request.RequestUri!.AbsolutePath, Does.EndWith("/mobile_manage_library"));
            var response = ScriptedHttpHandler.Json("""{"code":"42501","message":"Account is not authorized"}""");
            response.StatusCode = HttpStatusCode.Forbidden;
            return response;
        });
        using var http = new HttpClient(handler);
        var session = new SupabaseSessionService(Config, persistence, http);
        await session.SignInAsync("owner@example.invalid", "fake-password");
        var library = new SupabaseNutritionStore(session, new NutritionOfflineStorage(persistence, storage, Config));
        var recipe = NutritionLibraryViewModel.PrepareRecipe("Soup", 200,
            [new RecipeIngredient(null, "Water", "ml", 250, null, null, null, null, null)]);
        var denial = Assert.ThrowsAsync<DataStoreException>(() =>
            library.ManageAsync(Guid.NewGuid(), NutritionLibraryKind.Recipes, null, recipe, () => true));
        Assert.That(denial!.Message, Does.Contain("cannot access"));
        Assert.That(handler.Remaining, Is.Zero);
    }
}
