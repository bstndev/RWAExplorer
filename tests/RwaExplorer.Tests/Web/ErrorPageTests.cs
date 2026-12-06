using RwaExplorer.Web.Models;

namespace RwaExplorer.Tests.Web;

public class ErrorPageTests
{
    [Fact]
    public void Not_found_has_its_own_title_and_no_request_id()
    {
        ErrorViewModel model = ErrorViewModel.ForStatus(404, "abc");

        Assert.Equal(404, model.StatusCode);
        Assert.Equal("Page not found", model.Title);
        Assert.True(model.IsNotFound);
        Assert.False(model.ShowRequestId);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(503)]
    public void Server_errors_show_the_request_id(int statusCode)
    {
        ErrorViewModel model = ErrorViewModel.ForStatus(statusCode, "abc");

        Assert.Equal(statusCode, model.StatusCode);
        Assert.Equal("Something went wrong", model.Title);
        Assert.True(model.ShowRequestId);
    }

    [Fact]
    public void Server_error_without_request_id_hides_it()
    {
        Assert.False(ErrorViewModel.ForStatus(500, null).ShowRequestId);
    }

    [Fact]
    public void Too_many_requests_asks_to_wait()
    {
        ErrorViewModel model = ErrorViewModel.ForStatus(429, null);

        Assert.Equal("Too many requests", model.Title);
        Assert.Contains("Wait a minute", model.Message);
    }

    [Fact]
    public void Other_client_errors_quote_the_code()
    {
        ErrorViewModel model = ErrorViewModel.ForStatus(405, null);

        Assert.Equal("This page cannot be shown", model.Title);
        Assert.Contains("405", model.Message);
        Assert.False(model.IsNotFound);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(302)]
    [InlineData(0)]
    [InlineData(1000)]
    public void A_code_that_is_not_an_error_is_an_unknown_page(int statusCode)
    {
        Assert.Equal(404, ErrorViewModel.ForStatus(statusCode, null).StatusCode);
    }
}
