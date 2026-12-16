using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ReleaseRadar.Web.Tests;

/// A stand-in for the identity provider a browser is sent to: it answers the token exchange and the user
/// information call the way a provider does, on loopback, so the external flow can be followed all the way
/// to a session without an internet connection or someone's credentials.
///
/// The provider's own <c>/authorize</c> page is never visited: the application only redirects the browser
/// there, and it is the test that plays the browser on the way back.
sealed class FakeIdentityProvider : IDisposable
{
    /// Where this provider is listening. The three endpoints under it are what a deployment configures.
    public readonly string Url;

    private readonly HttpListener listener;
    private readonly string tokenAnswer;
    private readonly string userInfoAnswer;

    public FakeIdentityProvider(
        string userInfo = """{"sub":"ext-1","name":"Ada Lovelace"}""",
        bool refusesTheCode = false)
    {
        var port = FreePort();

        Url = $"http://127.0.0.1:{port}";

        tokenAnswer = refusesTheCode
            ? """{"error":"invalid_grant"}"""
            : """{"access_token":"fake-access-token","token_type":"Bearer","expires_in":3600}""";
        userInfoAnswer = userInfo;

        listener = new HttpListener();
        listener.Prefixes.Add($"{Url}/");
        listener.Start();

        _ = Task.Run(() => AnswerRequests());
    }

    public void Dispose()
    {
        listener.Stop();
    }

    private async Task AnswerRequests()
    {
        while (true)
        {
            HttpListenerContext request;

            try
            {
                request = await listener.GetContextAsync();
            }
            catch (Exception)
            {
                // The listener is stopped: this test's provider is done answering.
                return;
            }

            // The code exchange and the account lookup are separate calls, and the account lookup is the one
            // that carries the claim paths, so they are answered apart from each other.
            switch (request.Request.Url?.PathAndQuery)
            {
                case "/token":
                    await Answer(request, tokenAnswer);
                    break;
                case "/userinfo":
                    await Answer(request, userInfoAnswer);
                    break;
                default:
                    await Answer(request, """{"error":"unknown endpoint"}""");
                    break;
            }
        }
    }

    private static async Task Answer(HttpListenerContext request, string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);

        request.Response.StatusCode = 200;
        request.Response.ContentType = "application/json";

        using var output = request.Response.OutputStream;
        await output.WriteAsync(bytes);
    }

    /// A port nothing else is holding at the moment. The probe is stopped before the provider starts with
    /// it, which is the usual way to find one.
    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);

        probe.Start();

        try
        {
            return ((IPEndPoint)probe.LocalEndpoint).Port;
        }
        finally
        {
            probe.Stop();
        }
    }
}
