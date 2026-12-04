using Microsoft.AspNetCore.Http;

namespace RwaExplorer.Web.Navigation;

/// <summary>One entry of the top navigation. It is active on its own path and on the detail pages listed in <see cref="Prefixes"/>.</summary>
public sealed record NavItem(string Label, string Href, IReadOnlyList<string> Prefixes);

/// <summary>Top navigation of the site.</summary>
public static class SiteNav
{
    public static IReadOnlyList<NavItem> Items { get; } = new List<NavItem>
    {
        new NavItem("Dashboard", "/", new[] { "/home" }),
        new NavItem("RWAs", "/rwas", new[] { "/rwas", "/rwa" }),
        new NavItem("Issuers", "/issuers", new[] { "/issuers", "/issuer" }),
        new NavItem("Tokens", "/tokens", new[] { "/tokens", "/token" }),
        new NavItem("Matrix", "/matrix", new[] { "/matrix" }),
        new NavItem("Wallet", "/wallet", new[] { "/wallet" }),
        new NavItem("Pulse", "/report", new[] { "/report" }),
    };

    /// <summary>True when the request path belongs to this entry ("/rwa/nvidia" activates "RWAs").</summary>
    public static bool IsActive(NavItem item, PathString path)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Href == "/" && (!path.HasValue || path.Value == "/"))
        {
            return true;
        }

        foreach (string prefix in item.Prefixes)
        {
            if (path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
