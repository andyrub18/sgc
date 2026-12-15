using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Sgc.IntegrationTests;

/// <summary>Requests as the SPA sends them, for the test Hosts (<see cref="ApiHost"/>, <c>HostFactory</c>).</summary>
internal static class SpaRequest
{
    /// <summary>
    /// A JSON request, with <c>X-CSRF: 1</c> unless <paramref name="csrf"/> is false, and signed in as <paramref name="user"/> through
    /// <see cref="TestAuthentication"/>, or anonymous. <paramref name="headers"/> adds the browser's own headers.
    /// A <paramref name="body"/> that is already <see cref="HttpContent"/>, such as a multipart form (B7), is sent as it is.
    /// </summary>
    public static HttpRequestMessage Create(
        HttpMethod method, string path, TestUser? user, object? body = null, bool csrf = true, Action<HttpRequestHeaders>? headers = null)
    {
        var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        request.Headers.Accept.ParseAdd("application/json");
        headers?.Invoke(request.Headers);
        if (csrf)
        {
            request.Headers.Add("X-CSRF", "1");
        }

        if (user is not null)
        {
            request.Headers.Add(TestAuthentication.UserHeader, user.Id.ToString());
            request.Headers.Add(TestAuthentication.RolesHeader, string.Join(',', user.Roles));
        }

        request.Content = body switch
        {
            null => null,
            HttpContent content => content,
            _ => new StringContent(JsonSerializer.Serialize(body, JsonSerializerOptions.Web), Encoding.UTF8, "application/json"),
        };

        return request;
    }
}
