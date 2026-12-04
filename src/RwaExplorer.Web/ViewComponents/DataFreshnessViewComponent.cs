using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using RwaExplorer.Infrastructure.Persistence;
using RwaExplorer.Web.Models;

namespace RwaExplorer.Web.ViewComponents;

/// <summary>"Updated 12 min ago" in the footer of every page. The time of the latest snapshot is cached for 60 s.</summary>
public sealed class DataFreshnessViewComponent : ViewComponent
{
    private const string CacheKey = "data-freshness:as-of";
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(60);

    private readonly MarketReader _reader;
    private readonly IMemoryCache _cache;
    private readonly TimeProvider _time;

    public DataFreshnessViewComponent(MarketReader reader, IMemoryCache cache, TimeProvider time)
    {
        _reader = reader;
        _cache = cache;
        _time = time;
    }

    public async Task<IViewComponentResult> InvokeAsync()
    {
        DateTime? asOf;
        if (_cache.TryGetValue(CacheKey, out DateTime? cached))
        {
            asOf = cached;
        }
        else
        {
            asOf = await _reader.DataAsOfAsync(HttpContext.RequestAborted);
            _cache.Set(CacheKey, asOf, CacheDuration);
        }

        if (asOf != null)
        {
            asOf = DateTime.SpecifyKind(asOf.Value, DateTimeKind.Utc);
        }

        return View(new DataFreshness(asOf, _time.GetUtcNow().UtcDateTime));
    }
}
