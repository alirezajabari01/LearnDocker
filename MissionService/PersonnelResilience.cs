using System.Net;
using Polly;
using Polly.Timeout;
using Polly.CircuitBreaker;

namespace MissionService;

public sealed class PersonnelResilience
{
    public IAsyncPolicy<HttpResponseMessage> Policy { get; }

    public PersonnelResilience()
    {
        static bool IsTransient(HttpResponseMessage response) =>
            response.StatusCode == HttpStatusCode.RequestTimeout || (int)response.StatusCode >= 500;

        var breaker = Polly.Policy<HttpResponseMessage>.Handle<HttpRequestException>()
            .Or<TimeoutRejectedException>()
            .OrResult(IsTransient)
            .CircuitBreakerAsync(5, TimeSpan.FromSeconds(15));
        var retry = Polly.Policy<HttpResponseMessage>.Handle<HttpRequestException>(
                _ => breaker.CircuitState != CircuitState.HalfOpen)
            .OrResult(response => breaker.CircuitState != CircuitState.HalfOpen && IsTransient(response))
            // Three attempts in total; retries only repeat the personnel GET.
            .WaitAndRetryAsync(2, attempt => TimeSpan.FromMilliseconds(200 * Math.Pow(2, attempt - 1)),
                onRetry: (outcome, _) => outcome.Result?.Dispose());
        var timeout = Polly.Policy.TimeoutAsync<HttpResponseMessage>(TimeSpan.FromSeconds(5));

        // Count consecutive failed lookups, including timeouts. One half-open lookup is allowed.
        // The five-second budget includes retries and their delays.
        Policy = Polly.Policy.WrapAsync(breaker, timeout, retry);
    }
}
