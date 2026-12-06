namespace RwaExplorer.Web.Models;

/// <summary>Error page: unknown address (404), server error (500) and any other HTTP error without a body.</summary>
public sealed class ErrorViewModel
{
    public int StatusCode { get; private set; }

    public string Title { get; private set; } = "";

    public string Message { get; private set; } = "";

    /// <summary>Shown on server errors only, so a visitor can quote it when reporting the problem.</summary>
    public string? RequestId { get; private set; }

    public bool IsNotFound
    {
        get { return StatusCode == 404; }
    }

    public bool ShowRequestId
    {
        get { return StatusCode >= 500 && !string.IsNullOrEmpty(RequestId); }
    }

    /// <summary>
    /// Title and message for an HTTP status code. A code that is not an error (e.g. "/error/200" typed by hand)
    /// is treated as an unknown page.
    /// </summary>
    public static ErrorViewModel ForStatus(int statusCode, string? requestId)
    {
        var model = new ErrorViewModel { StatusCode = statusCode, RequestId = requestId };
        if (statusCode < 400 || statusCode > 599)
        {
            model.StatusCode = 404;
        }

        if (model.StatusCode == 404)
        {
            model.Title = "Page not found";
            model.Message = "There is no page at this address. The link may be mistyped, or the page may have moved.";
        }
        else if (model.StatusCode == 429)
        {
            model.Title = "Too many requests";
            model.Message = "Too many requests came from your connection in a short time. Wait a minute, then try again.";
        }
        else if (model.StatusCode >= 500)
        {
            model.Title = "Something went wrong";
            model.Message = "The page could not be shown because of an error on our side. Try again in a moment.";
        }
        else
        {
            model.Title = "This page cannot be shown";
            model.Message = "The request could not be handled (HTTP " + model.StatusCode + "). Check the address, or start again from the dashboard.";
        }

        return model;
    }
}
