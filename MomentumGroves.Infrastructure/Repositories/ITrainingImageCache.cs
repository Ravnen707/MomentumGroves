namespace MomentumGroves.Mobile.Data;

public interface ITrainingImageCache
{
    /// <summary>
    /// Resolves a training image to a local file accessible to the application.
    /// </summary>
    /// <param name="reference">The image reference stored in the training programme.</param>
    /// <param name="token">Cancels the request for the local image.</param>
    /// <returns>The local file path, or null if the image is unavailable.</returns>
    Task<string?> GetAsync(string reference, CancellationToken token);
}
