using System.Net;

namespace Hatch.Cli.Tests;

/// <summary>HA-3817: the helper binds first, so a port it hands back is already its own.</summary>
public class LoopbackListenerTests
{
    [Fact]
    public async Task Fifty_listeners_one_after_another_each_answer_on_a_url_of_their_own()
    {
        var listeners = new List<HttpListener>();
        var urls = new List<string>();
        try
        {
            using var client = new HttpClient();
            for (var i = 0; i < 50; i++)
            {
                var (listener, url) = LoopbackListener.Start();
                listeners.Add(listener);
                urls.Add(url);

                var serving = Task.Run(async () =>
                {
                    var context = await listener.GetContextAsync();
                    context.Response.StatusCode = 200;
                    context.Response.Close();
                });
                var response = await client.GetAsync(url + "/");
                await serving;

                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            Assert.Equal(50, urls.Distinct().Count());
        }
        finally
        {
            foreach (var listener in listeners) listener.Close();
        }
    }

    [Fact]
    public async Task Two_hundred_listeners_started_at_once_all_start_on_distinct_urls()
    {
        var listeners = new List<HttpListener>();
        try
        {
            var started = await Task.WhenAll(Enumerable.Range(0, 200).Select(_ => Task.Run(LoopbackListener.Start)));
            listeners.AddRange(started.Select(s => s.Listener));
            var urls = started.Select(s => s.Url).ToArray();

            Assert.Equal(200, urls.Distinct().Count());
            Assert.All(listeners, listener => Assert.True(listener.IsListening));
        }
        finally
        {
            foreach (var listener in listeners) listener.Close();
        }
    }
}
