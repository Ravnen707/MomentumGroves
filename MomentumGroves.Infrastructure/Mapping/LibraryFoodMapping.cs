using System.Buffers.Binary;
using System.Data.Common;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO;
using MomentumGroves.Models;

namespace MomentumGroves.Infrastructure.Mapping;

public static class LibraryFoodMapping
{
    /// <summary>Validates an explicit device food write and resolves blank fibre without changing loaded records.</summary>
    /// <param name="food">The draft being saved to the selected provider.</param>
    /// <exception cref="DataStoreException">The draft has an invalid unit or nutrient amount.</exception>
    public static void PrepareNutritionForSave(FoodDto food)
    {
        var values = NutrientValue.ResolveInput(new(food.Kcal, food.Protein, food.Carbs, food.Fat, food.Fiber));
        if (!NutrientValue.IsValidFood(food.Unit, values))
        {
            throw new DataStoreException("Check the food unit and nutrition values.");
        }

        food.Fiber = values.Fiber;
    }

    /// <summary>
    /// Maps the relational food projection to the shared library record.
    /// </summary>
    /// <param name="reader">The reader positioned at the food row.</param>
    /// <returns>The stored food and its optional concurrency version.</returns>
    public static LibraryFood Read(DbDataReader reader)
    {
        return new LibraryFood(Id: reader.GetInt64(0), Name: reader.GetString(1), Unit: reader.GetString(2),
            Kcal: reader.GetDouble(3), Protein: reader.GetDouble(4), Carbs: reader.GetDouble(5), Fat: reader.GetDouble(6),
            Fiber: reader.GetNullableDouble(7), Version: reader.IsDBNull(8) ? null : reader.GetString(8));
    }

    /// <summary>
    /// Maps a cloud library record to the device DTO using the stable cloud ID.
    /// </summary>
    /// <param name="item">The saved cloud food.</param>
    /// <returns>The device food with its stable client ID and cloud version.</returns>
    internal static FoodDto ToDeviceFood(LibraryFood item)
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
}
