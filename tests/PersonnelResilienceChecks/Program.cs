using System.Diagnostics;
using System.Net;
using MissionService;
using Polly.CircuitBreaker;
using Polly.Timeout;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

foreach (var code in new[] { 404, 400, 408, 500, 503 })
{
    var calls = 0;
    var watch = Stopwatch.StartNew();
    using var response = await new PersonnelResilience().Policy.ExecuteAsync(_ =>
    {
        calls++;
        return Task.FromResult(new HttpResponseMessage((HttpStatusCode)code));
    }, CancellationToken.None);
    Check(calls == (code is 404 or 400 ? 1 : 3), $"Retry {code}");
    if (calls == 3) Check(watch.ElapsedMilliseconds >= 580, "Increasing delays");
}
var networkCalls = 0;
using (var response = await new PersonnelResilience().Policy.ExecuteAsync(_ =>
{
    if (++networkCalls < 3) throw new HttpRequestException();
    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
}, CancellationToken.None))
    Check(networkCalls == 3, "Network retry recovery");

var timer = Stopwatch.StartNew();
try
{
    await new PersonnelResilience().Policy.ExecuteAsync(async token =>
    {
        await Task.Delay(TimeSpan.FromSeconds(30), token);
        return new HttpResponseMessage(HttpStatusCode.OK);
    }, CancellationToken.None);
    throw new Exception("Timeout missing");
}
catch (TimeoutRejectedException) { Check(timer.Elapsed.TotalSeconds is >= 4.8 and < 6, "Timeout budget"); }

var policy = new PersonnelResilience().Policy;
var sent = 0;
var status = HttpStatusCode.ServiceUnavailable;
Task<HttpResponseMessage> Send(CancellationToken _) { sent++; return Task.FromResult(new HttpResponseMessage(status)); }
// A successful lookup resets the consecutive failure count.
for (var i = 0; i < 4; i++) { using var response = await policy.ExecuteAsync(Send, CancellationToken.None); }
status = HttpStatusCode.OK;
using (var response = await policy.ExecuteAsync(Send, CancellationToken.None)) { }
status = HttpStatusCode.ServiceUnavailable;
for (var i = 0; i < 5; i++) { using var response = await policy.ExecuteAsync(Send, CancellationToken.None); }
var before = sent;
try { await policy.ExecuteAsync(Send, CancellationToken.None); throw new Exception("Circuit did not open"); }
catch (BrokenCircuitException) { Check(sent == before, "Open circuit sent a request"); }
await Task.Delay(TimeSpan.FromSeconds(15.1));
// A failing half-open probe must send exactly one request, without retry.
using (var response = await policy.ExecuteAsync(Send, CancellationToken.None)) { }
Check(sent == before + 1, "Half-open probe repeated");
await Task.Delay(TimeSpan.FromSeconds(15.1));
status = HttpStatusCode.OK;
using (var response = await policy.ExecuteAsync(Send, CancellationToken.None)) { }
using (var response = await policy.ExecuteAsync(Send, CancellationToken.None)) { }
Console.WriteLine("PASS: retries, 4xx exclusion, network recovery, 5s timeout, consecutive failures, 15s break, single probe and recovery.");
