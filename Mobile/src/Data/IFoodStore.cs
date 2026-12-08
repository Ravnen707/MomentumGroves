using MomentumGroves.Mobile.DTO;

namespace MomentumGroves.Mobile.Data;

public interface IFoodStore
{
    Task<List<FoodDto>> GetFoodsAsync(CancellationToken token = default);
    Task<FoodDto?> SaveAsync(FoodDto food);
    Task DeleteAsync(FoodDto food);
}
