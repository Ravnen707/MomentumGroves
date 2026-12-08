using static MomentumGroves.Mobile.DTO.TrainingData;

namespace MomentumGroves.Mobile.Data;

public interface ITrainingStore
{
    Task<TrainingState> ReadAsync(CancellationToken token = default);
    Task<WeightSave> SaveWeightAsync(string exerciseId, decimal kg, decimal baseline);
    Task<IReadOnlyList<WeightEdit>> DiscardConflictsAsync();
}
