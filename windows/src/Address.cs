using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace MyApps;

/// <summary>
/// The store has two addresses. The second is used when the first can't be reached, or My Apps could not even get the update that repairs it.
/// What comes from either one is checked the same way (see Trust).
/// </summary>
sealed class Address() : DelegatingHandler(new HttpClientHandler())
{
    static volatile bool second;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage ask, CancellationToken stop)
    {
        var path = ask.RequestUri.PathAndQuery;
        async Task<HttpResponseMessage> To(string server, CancellationToken t) { ask.RequestUri = new Uri(new Uri(server), path); var a = await base.SendAsync(ask, t).ConfigureAwait(false); if ((int)a.StatusCode < 500) return a; a.Dispose(); throw new HttpRequestException("The store answered " + (int)a.StatusCode); }
        if (!second)
        {
            // Only until it answers: a download may take long.
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop); limit.CancelAfter(TimeSpan.FromSeconds(8));
            try { var a = await To(Places.Server, limit.Token).ConfigureAwait(false); limit.CancelAfter(Timeout.InfiniteTimeSpan); return a; }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !stop.IsCancellationRequested) { Log.Write("The store's address: " + e.Message); }
        }
        var other = await To(Places.SecondServer, stop).ConfigureAwait(false); second = true; return other;
    }
}
