using Microsoft.AspNetCore.Mvc;
using RwaExplorer.Web.Og;
using RwaExplorer.Web.Pulse;

namespace RwaExplorer.Web.Controllers;

/// <summary>Share image of a daily read, drawn on demand from the snapshots and cached on disk once the day is settled.</summary>
[Route("og")]
public sealed class OgController : Controller
{
    /// <summary>
    /// A day is settled this long after its midnight: by then no snapshot dated at or before midnight can still be
    /// written, so its image can no longer change and is cached on disk.
    /// </summary>
    public static readonly TimeSpan SettleDelay = TimeSpan.FromMinutes(30);

    private readonly PulseService _pulse;
    private readonly OgImageStore _store;
    private readonly TimeProvider _time;

    public OgController(PulseService pulse, OgImageStore store, TimeProvider time)
    {
        _pulse = pulse;
        _store = store;
        _time = time;
    }

    /// <summary><c>/og/2026-12-05.png</c>: 1200×630 PNG. 404 for a malformed or future day, or a day without data.</summary>
    [HttpGet("{day}.png")]
    public async Task<IActionResult> Card(string day, CancellationToken ct)
    {
        DateOnly date;
        if (!PulseLinks.TryParseDay(day, out date))
        {
            return NotFound();
        }

        DateTime nowUtc = _time.GetUtcNow().UtcDateTime;
        DateTime start = PulseService.StartUtc(date);
        if (start > nowUtc)
        {
            return NotFound();
        }

        bool settled = nowUtc >= start + SettleDelay;
        byte[]? png = null;
        if (settled)
        {
            png = _store.TryRead(date);
        }

        if (png == null)
        {
            PulseDay? pulse = await _pulse.ForDayAsync(date, ct);
            if (pulse == null)
            {
                return NotFound();
            }

            png = OgCardRenderer.Render(pulse);
            if (settled)
            {
                _store.Save(date, png);
            }
        }

        Response.Headers.CacheControl = settled ? "public, max-age=86400" : "public, max-age=600";
        return File(png, "image/png");
    }
}
