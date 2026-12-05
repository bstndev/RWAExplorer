using System.Globalization;

namespace RwaExplorer.Web.Formatting;

/// <summary>Width of the tinted bar behind a figure of the depth table.</summary>
public static class DepthBar
{
    /// <summary>The value as a percentage of the column maximum, for a CSS width ("0" when missing or not positive).</summary>
    public static string Width(double? value, double columnMax)
    {
        if (value == null || double.IsNaN(value.Value) || double.IsInfinity(value.Value) || value.Value <= 0 || columnMax <= 0)
        {
            return "0";
        }

        double percent = value.Value / columnMax * 100;
        if (percent > 100)
        {
            percent = 100;
        }

        return percent.ToString("0.#", CultureInfo.InvariantCulture);
    }
}
