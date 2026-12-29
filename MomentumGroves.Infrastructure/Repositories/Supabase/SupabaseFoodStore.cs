using MomentumGroves.Infrastructure.Mapping;
using MomentumGroves.Mobile.DTO;
using MomentumGroves.Mobile.Service.Supabase;
using MomentumGroves.Models;

namespace MomentumGroves.Mobile.Data.Supabase;

public sealed class SupabaseFoodStore(SupabaseSessionService session) : IFoodStore
{
    public async Task<List<FoodDto>> GetFoodsAsync(CancellationToken token = default)
    {
        var foods = new List<FoodDto>();
        long? cursor = null;
        List<LibraryFood> page;
        do
        {
            page = await session.RpcAsync<List<LibraryFood>>("mobile_foods", new { after_id = cursor }, token).ConfigureAwait(false);
            foreach (var item in page)
            {
                foods.Add(LibraryFoodMapping.ToDeviceFood(item));
                cursor = item.Id;
            }
        } while (page.Count == 100);

        return foods;
    }

    /// <summary>Saves a food and retains its acknowledged identity even if reloading the row fails.</summary>
    /// <param name="food">The validated food with a stable request ID.</param>
    /// <returns>The refreshed row, or null when only the write was acknowledged.</returns>
    /// <exception cref="DataStoreException">The food unit or nutrition is invalid, or the provider rejects the write.</exception>
    public async Task<FoodDto?> SaveAsync(FoodDto food)
    {
        LibraryFoodMapping.PrepareNutritionForSave(food);
        var result = await session.RpcAsync<Mutation>("mobile_save_food", new
        {
            food_id = food.CloudId, expected_version = food.CloudVersion, request_id = food.Id,
            food = new { name = food.Name, unit = food.Unit, kcal = food.Kcal, protein = food.Protein,
                carbs = food.Carbs, fat = food.Fat, fiber = food.Fiber }
        });
        Check(result);
        // The deployed mutation returns an ID but no row/version. Read only the
        // cursor page beginning at that row using the existing authorized RPC.
        if (result.Id is not long id || id == long.MinValue)
        {
            return null;
        }

        food.CloudId = id;
        try
        {
            var page = await session.RpcAsync<List<LibraryFood>>("mobile_foods",
                new { after_id = id - 1 }).ConfigureAwait(false);
            return page.FirstOrDefault(item => item.Id == id) is { } saved ? LibraryFoodMapping.ToDeviceFood(saved) : null;
        }
        catch (Exception exception) when (exception is DataStoreException or System.Text.Json.JsonException)
        {
            // The write was acknowledged. A failed follow-up read must not invite a second create.
            return null;
        }

    }

    /// <summary>Creates a serving against the reviewed source version using the authenticated nutrition contract.</summary>
    /// <param name="food">The selected cloud food.</param>
    /// <param name="serving">The stable request and reviewed serving definition.</param>
    /// <param name="account">The account that loaded the source.</param>
    /// <returns>The confirmed write task.</returns>
    /// <exception cref="DataStoreException">The association or acknowledgement is unavailable.</exception>
    public async Task CreateServingAsync(FoodDto food, ServingRequest serving, string account)
    {
        if (food.CloudId == null || string.IsNullOrEmpty(food.CloudVersion))
        {
            throw new DataStoreException("Reload the food before saving this serving.");
        }
        var result = await session.CallNutritionAsync<System.Text.Json.Nodes.JsonObject>("mobile_create_serving", new
        {
            request_id = serving.Id, source_id = food.CloudId, expected_version = food.CloudVersion,
            serving_name = serving.Name, grams = serving.Weight
        }, "saved", CancellationToken.None, account).ConfigureAwait(false);
        if (result["id"]?.GetValue<long>() is not > 0)
        {
            throw new DataStoreException("Serving not confirmed. Retry this save.");
        }
    }

    /// <summary>Captures the signed-in identity before loading eligible foods.</summary>
    /// <param name="token">Cancels an obsolete load.</param>
    /// <returns>The immutable Supabase user identifier.</returns>
    public async Task<string> ServingAccountAsync(CancellationToken token)
    {
        return (await session.GetImageSessionAsync(token).ConfigureAwait(false)).Account;
    }

    public async Task DeleteAsync(FoodDto food) =>
        Check(await session.RpcAsync<Mutation>("mobile_delete_food",
            new { food_id = food.CloudId, expected_version = food.CloudVersion }));

    private static void Check(Mutation result)
    {
        if (result.Status == "saved")
            return;

        throw new DataStoreException(result.Status switch
        {
            "duplicate" => "A food with this name already exists. Refresh to see it.",
            "conflict" => "This food changed. Refresh and reopen it before trying again.",
            "in_use" => "This food is used in a recipe and cannot be deleted.",
            "invalid" => "Check the food name, unit and nutrition values.",
            _ => "Supabase could not complete the food update."
        });
    }

    private sealed record Mutation(string Status, long? Id);
}
