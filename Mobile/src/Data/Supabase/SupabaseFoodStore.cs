using System.Buffers.Binary;
using MomentumGroves.Mobile.DTO;
using MomentumGroves.Mobile.Service.Supabase;

namespace MomentumGroves.Mobile.Data.Supabase;

internal sealed class SupabaseFoodStore(SupabaseSessionService session) : IFoodStore
{
    public async Task<List<FoodDto>> GetFoodsAsync(CancellationToken token = default)
    {
        var foods = new List<FoodDto>();
        long? cursor = null;
        List<CloudFood> page;
        do
        {
            page = await session.RpcAsync<List<CloudFood>>("mobile_foods", new { after_id = cursor }, token).ConfigureAwait(false);
            foreach (var item in page)
            {
                foods.Add(ToFood(item));
                cursor = item.Id;
            }
        } while (page.Count == 100);

        return foods;
    }

    public async Task<FoodDto?> SaveAsync(FoodDto food)
    {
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
            return null;

        try
        {
            var page = await session.RpcAsync<List<CloudFood>>("mobile_foods",
                new { after_id = id - 1 }).ConfigureAwait(false);
            return page.FirstOrDefault(item => item.Id == id) is { } saved ? ToFood(saved) : null;
        }
        catch (Exception exception) when (exception is DataStoreException or System.Text.Json.JsonException)
        {
            // The write was acknowledged. A failed follow-up read must not invite a second create.
            return null;
        }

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

    private static FoodDto ToFood(CloudFood item)
    {
        Span<byte> id = stackalloc byte[16];
        id.Clear();
        BinaryPrimitives.WriteInt64LittleEndian(id, item.Id);
        return new()
        {
            Id = new Guid(id), CloudId = item.Id, CloudVersion = item.Version,
            Name = item.Name, Unit = item.Unit, Kcal = item.Kcal, Protein = item.Protein,
            Carbs = item.Carbs, Fat = item.Fat, Fiber = item.Fiber
        };
    }

    private sealed record Mutation(string Status, long? Id);
    private sealed record CloudFood(long Id, string Version, string Name, string Unit, double Kcal,
        double Protein, double Carbs, double Fat, double? Fiber);
}
