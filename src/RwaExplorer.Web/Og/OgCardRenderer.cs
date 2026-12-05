using System.Reflection;
using RwaExplorer.Core.Analytics;
using RwaExplorer.Core.Analytics.Insights;
using RwaExplorer.Web.Formatting;
using RwaExplorer.Web.Pulse;
using SkiaSharp;

namespace RwaExplorer.Web.Og;

/// <summary>
/// Colours of the share image. They copy the variables of wwwroot/css/design-tokens.css (same names): change both together.
/// </summary>
public static class OgPalette
{
    public static readonly SKColor Bg = SKColor.Parse("#f6f6f4");
    public static readonly SKColor Surface = SKColor.Parse("#ffffff");
    public static readonly SKColor Border = SKColor.Parse("#dcdee3");
    public static readonly SKColor Text = SKColor.Parse("#1c1c1a");
    public static readonly SKColor Muted = SKColor.Parse("#666660");
    public static readonly SKColor Accent = SKColor.Parse("#3a47a6");
    public static readonly SKColor Up = SKColor.Parse("#12704a");
    public static readonly SKColor Down = SKColor.Parse("#b92b2b");
}

/// <summary>
/// Draws the 1200×630 share image of a daily read (the card X, Telegram and Discord show for a link): date, total
/// value with its 7-day change, market counts and the first notable facts. Same read, same bytes.
/// </summary>
public static class OgCardRenderer
{
    public const int Width = 1200;
    public const int Height = 630;

    /// <summary>Raise when the drawing changes: cached images of an older version are then drawn again.</summary>
    public const int Version = 2;

    /// <summary>Most facts on the card; the page lists them all.</summary>
    public const int MaxInsights = 3;

    /// <summary>Most lines per fact; a longer fact ends with an ellipsis.</summary>
    public const int MaxLinesPerInsight = 2;

    private const float Pad = 72;
    private const float InsightLineHeight = 35;
    private const float InsightGap = 14;
    private const float InsightsBottom = 560;

    private static readonly Lazy<SKTypeface> Regular = new Lazy<SKTypeface>(() => LoadFont("Inter-400.ttf"));
    private static readonly Lazy<SKTypeface> Bold = new Lazy<SKTypeface>(() => LoadFont("Inter-700.ttf"));

    /// <summary>The card as a PNG file.</summary>
    public static byte[] Render(PulseDay pulse)
    {
        ArgumentNullException.ThrowIfNull(pulse);
        var info = new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using SKSurface surface = SKSurface.Create(info);
        SKCanvas canvas = surface.Canvas;

        DrawBackground(canvas);
        DrawHeader(canvas, pulse);
        DrawInsights(canvas, pulse.Insights);
        DrawFooter(canvas);

        using SKImage image = surface.Snapshot();
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>
    /// Splits <paramref name="text"/> into lines no wider than <paramref name="width"/>, at most
    /// <paramref name="maxLines"/>; when text is left over, the last line ends with an ellipsis.
    /// </summary>
    public static IReadOnlyList<string> Wrap(string text, SKFont font, float width, int maxLines)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(font);
        var lines = new List<string>();
        string current = "";
        foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = current.Length == 0 ? word : current + " " + word;
            if (current.Length == 0 || font.MeasureText(candidate) <= width)
            {
                current = candidate;
            }
            else
            {
                lines.Add(current);
                current = word;
            }
        }

        if (current.Length > 0)
        {
            lines.Add(current);
        }

        if (lines.Count <= maxLines)
        {
            return lines;
        }

        List<string> kept = lines.Take(maxLines).ToList();
        kept[maxLines - 1] = Ellipsize(kept[maxLines - 1], font, width);
        return kept;
    }

    private static string Ellipsize(string line, SKFont font, float width)
    {
        string kept = line.TrimEnd(' ', ',', '.', ':', ';');
        while (kept.Length > 0 && font.MeasureText(kept + "…") > width)
        {
            kept = kept.Substring(0, kept.Length - 1).TrimEnd(' ', ',', '.', ':', ';');
        }

        return kept + "…";
    }

    private static void DrawBackground(SKCanvas canvas)
    {
        canvas.Clear(OgPalette.Bg);

        // White panel with a thin border and an accent bar on the left, like the cards of the app.
        const float margin = 24;
        var panel = new SKRect(margin, margin, Width - margin, Height - margin);
        using SKPaint fill = NewPaint(OgPalette.Surface);
        canvas.DrawRoundRect(panel, 12, 12, fill);
        using SKPaint line = NewPaint(OgPalette.Border);
        line.Style = SKPaintStyle.Stroke;
        line.StrokeWidth = 2;
        canvas.DrawRoundRect(panel, 12, 12, line);
        using SKPaint bar = NewPaint(OgPalette.Accent);
        canvas.DrawRect(margin + 1, margin + 12, 8, Height - 2 * margin - 24, bar);
    }

    private static void DrawHeader(SKCanvas canvas, PulseDay pulse)
    {
        MarketAggregate totals = pulse.Now.Summary.Totals;

        using SKFont titleFont = NewFont(Bold.Value, 30);
        using SKPaint accent = NewPaint(OgPalette.Accent);
        canvas.DrawText("Solana RWA Pulse · " + PulseLinks.DisplayDate(pulse.Day), Pad, 100, SKTextAlign.Left, titleFont, accent);

        using SKFont valueFont = NewFont(Bold.Value, 100);
        using SKPaint text = NewPaint(OgPalette.Text);
        string value = DisplayFormat.Usd(pulse.ValueUsd);
        canvas.DrawText(value, Pad, 220, SKTextAlign.Left, valueFont, text);

        double? change = pulse.ValueChangePct;
        if (change != null)
        {
            using SKFont changeFont = NewFont(Bold.Value, 40);
            using SKPaint changePaint = NewPaint(change.Value < 0 ? OgPalette.Down : OgPalette.Up);
            float x = Pad + valueFont.MeasureText(value) + 28;
            canvas.DrawText(DisplayFormat.Change(change) + " w/w", x, 220, SKTextAlign.Left, changeFont, changePaint);
        }

        using SKFont metaFont = NewFont(Regular.Value, 28);
        using SKPaint muted = NewPaint(OgPalette.Muted);
        string meta = "tokenized on Solana · " + Plural(totals.TokenCount, "token") + " · "
            + Plural(totals.RwaCount, "RWA") + " · " + Plural(totals.IssuerCount, "issuer");
        canvas.DrawText(meta, Pad, 268, SKTextAlign.Left, metaFont, muted);

        using SKPaint rule = NewPaint(OgPalette.Border);
        rule.StrokeWidth = 2;
        canvas.DrawLine(Pad, 300, Width - Pad, 300, rule);
    }

    private static void DrawInsights(SKCanvas canvas, IReadOnlyList<Insight> insights)
    {
        using SKFont font = NewFont(Regular.Value, 26);
        using SKPaint text = NewPaint(OgPalette.Text);
        using SKPaint dot = NewPaint(OgPalette.Accent);
        float textX = Pad + 26;
        float width = Width - Pad - textX;
        float baseline = 345;

        if (insights.Count == 0)
        {
            using SKPaint muted = NewPaint(OgPalette.Muted);
            canvas.DrawText("A quiet week: no rule reached its threshold.", Pad, baseline, SKTextAlign.Left, font, muted);
            return;
        }

        int drawn = 0;
        foreach (Insight insight in insights)
        {
            if (drawn == MaxInsights)
            {
                break;
            }

            IReadOnlyList<string> lines = Wrap(insight.Headline, font, width, MaxLinesPerInsight);
            float last = baseline + (lines.Count - 1) * InsightLineHeight;
            if (last > InsightsBottom)
            {
                break;
            }

            canvas.DrawCircle(Pad + 6, baseline - 9, 6, dot);
            foreach (string line in lines)
            {
                canvas.DrawText(line, textX, baseline, SKTextAlign.Left, font, text);
                baseline += InsightLineHeight;
            }

            baseline += InsightGap;
            drawn++;
        }
    }

    private static void DrawFooter(SKCanvas canvas)
    {
        using SKFont brandFont = NewFont(Bold.Value, 24);
        using SKPaint text = NewPaint(OgPalette.Text);
        canvas.DrawText("RWAExplorer", Pad, 594, SKTextAlign.Left, brandFont, text);

        using SKFont noteFont = NewFont(Regular.Value, 22);
        using SKPaint muted = NewPaint(OgPalette.Muted);
        canvas.DrawText("Data: CoinGecko · Not financial advice", Width - Pad, 594, SKTextAlign.Right, noteFont, muted);
    }

    private static string Plural(int count, string noun)
    {
        return DisplayFormat.Count(count) + " " + noun + (count == 1 ? "" : "s");
    }

    private static SKFont NewFont(SKTypeface typeface, float size)
    {
        var font = new SKFont(typeface, size);
        font.Edging = SKFontEdging.Antialias;
        font.Subpixel = true;
        return font;
    }

    private static SKPaint NewPaint(SKColor color)
    {
        var paint = new SKPaint();
        paint.Color = color;
        paint.IsAntialias = true;
        return paint;
    }

    private static SKTypeface LoadFont(string fileName)
    {
        string name = "RwaExplorer.Web.Og.Fonts." + fileName;
        Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        if (stream == null)
        {
            throw new InvalidOperationException("Embedded font not found: " + name);
        }

        SKTypeface? typeface = SKTypeface.FromStream(stream);
        if (typeface == null)
        {
            throw new InvalidOperationException("Embedded font could not be read: " + name);
        }

        return typeface;
    }
}
