using MomentumGroves.Mobile.DTO;

namespace MomentumGroves.Mobile.Service;

/// <summary>Defines the transport and metadata contract selected at build time.</summary>
internal interface IUpdateSource
{
    /// <summary>
    /// Creates a client with the distribution's transport policy.
    /// </summary>
    /// <returns>A client owned by the calling operation.</returns>
    HttpClient CreateClient();

    /// <summary>
    /// Resolves the latest eligible release without fetching APK bytes.
    /// </summary>
    /// <param name="client">Client configured for this source.</param>
    /// <returns>The release, or null when the repository has no stable release.</returns>
    Task<UpdateRelease?> CheckAsync(HttpClient client);

    /// <summary>
    /// Opens the APK response without buffering the package in memory.
    /// </summary>
    /// <param name="client">Client configured for this source.</param>
    /// <param name="release">Release selected by the update check.</param>
    /// <returns>A streaming response owned by the caller.</returns>
    Task<HttpResponseMessage> OpenAsync(HttpClient client, UpdateRelease release);
}
