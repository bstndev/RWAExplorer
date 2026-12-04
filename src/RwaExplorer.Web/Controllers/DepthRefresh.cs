using RwaExplorer.Infrastructure.Depth;

namespace RwaExplorer.Web.Controllers;

/// <summary>Background refresh of the market depth, started by the RWA and token pages.</summary>
internal static class DepthRefresh
{
    /// <summary>
    /// Asks <see cref="DepthService.RefreshIfStaleAsync"/> to refresh the RWA's depth, without waiting: the page shows
    /// the last known depth at once, and a refresh only shows on the next view. The request's cancellation token is not
    /// passed on, so leaving the page does not abort a fetch halfway.
    /// </summary>
    public static void Start(DepthService depth, string rwaId, ILogger logger)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await depth.RefreshIfStaleAsync(rwaId, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogWarning("Background depth refresh failed: {Error}", ex.Message);
            }
        });
    }
}
