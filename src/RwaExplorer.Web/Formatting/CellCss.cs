namespace RwaExplorer.Web.Formatting;

/// <summary>CSS classes of table cells and figures: a missing value ("n/a") gets the muted "na" look.</summary>
public static class CellCss
{
    /// <summary>Class of a numeric cell: "is-num", or "is-num na" when its text is "n/a".</summary>
    public static string Num(string text)
    {
        if (text == DisplayFormat.NotAvailable)
        {
            return "is-num na";
        }

        return "is-num";
    }

    /// <summary>Class of a numeric cell that also carries a change colour ("is-pos", "is-neg" or "").</summary>
    public static string Num(string text, string toneClass)
    {
        string css = Num(text);
        if (string.IsNullOrEmpty(toneClass))
        {
            return css;
        }

        return css + " " + toneClass;
    }
}
