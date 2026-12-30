using System.Diagnostics;
using System.Net;
using MissionService;
using Polly.CircuitBreaker;
using Polly.Timeout;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;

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
catch (TimeoutRejectedException) { Check(timer.Elapsed.TotalSeconds is >= 15 and < 19, "Three five-second attempts"); }

var circuitLog = new RecordingLogger();
var policy = new PersonnelResilience(circuitLog).Policy;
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
Check(circuitLog.Messages.Count(line => line.Contains("[CIRCUIT-OPEN]")) == 2, "Open transitions logged");
Check(circuitLog.Messages.Count(line => line.Contains("[CIRCUIT-HALF-OPEN]")) == 2, "Probe transitions logged");
Check(circuitLog.Messages.Any(line => line.Contains("[CIRCUIT-CLOSED]")), "Recovery transition logged");

foreach (var code in new[] { 200, 404, 400, 408, 500, 503 })
{
    var log = new RecordingLogger();
    var resilience = new PersonnelResilience(log);
    using var client = new HttpClient(new StubHandler(_ =>
        Task.FromResult(new HttpResponseMessage((HttpStatusCode)code))))
        { BaseAddress = new Uri("http://personnel/") };
    using var response = await resilience.CheckAsync(client, 5, "check-" + code, CancellationToken.None);
    var expected = code is 408 or >= 500 ? 3 : 1;
    Check(log.Messages.Count(line => line.Contains("[ATTEMPT]")) == expected, $"Logged attempts {code}");
    Check(log.Messages.Count(line => line.Contains("[RETRY]")) == expected - 1, $"Logged retries {code}");
    Check(log.Messages.Any(line => line.Contains("[START]") && line.Contains("Personnel=5")), "Lookup identity");
    Check(log.Messages.Any(line => line.Contains("[END]") && line.Contains($"Attempts={expected}")), "Final count");
    Check(log.Messages.Where(line => !line.Contains("[CONFIG]")).All(line => line.Contains("check-" + code)),
        "Each lookup log is correlated");
}

var failedLog = new RecordingLogger();
var blockedResilience = new PersonnelResilience(failedLog);
using (var client = new HttpClient(new StubHandler(_ =>
    Task.FromException<HttpResponseMessage>(new HttpRequestException("Simulated network failure"))))
    { BaseAddress = new Uri("http://personnel/") })
{
    for (var i = 0; i < 5; i++)
    {
        try { await blockedResilience.CheckAsync(client, 5, "failure-" + i, CancellationToken.None); }
        catch (HttpRequestException) { }
    }
    var sentBefore = failedLog.Messages.Count(line => line.Contains("[ATTEMPT]"));
    try { await blockedResilience.CheckAsync(client, 5, "blocked", CancellationToken.None); }
    catch (BrokenCircuitException) { }
    Check(sentBefore == 15 && failedLog.Messages.Count(line => line.Contains("[ATTEMPT]")) == sentBefore,
        "Open circuit logged no HTTP attempt");
    Check(failedLog.Messages.Any(line => line.Contains("[BLOCKED]") && line.Contains("Attempts=0")), "Fast rejection");
    Check(failedLog.Messages.Count(line => line.Contains("[FAILED]")) == 5, "Failed lookup totals");
}

var timeoutLog = new RecordingLogger();
using (var client = new HttpClient(new StubHandler(async token =>
{
    await Task.Delay(TimeSpan.FromSeconds(30), token);
    return new HttpResponseMessage(HttpStatusCode.OK);
})) { BaseAddress = new Uri("http://personnel/") })
{
    var resilience = new PersonnelResilience(timeoutLog);
    try { await resilience.CheckAsync(client, 5, "slow", CancellationToken.None); }
    catch (TimeoutRejectedException) { }
    Check(timeoutLog.Messages.Any(line => line.Contains("[TIMEOUT]") && line.Contains("Check=slow")), "Timeout log");
    Check(timeoutLog.Messages.Count(line => line.Contains("[ATTEMPT-TIMEOUT]")) == 3, "Three attempt timeouts");
    Check(timeoutLog.Messages.Count(line => line.Contains("[RETRY]")) == 2, "Timeouts trigger two retries");
    using var canceled = new CancellationTokenSource();
    canceled.Cancel();
    try { await resilience.CheckAsync(client, 5, "canceled", canceled.Token); }
    catch (OperationCanceledException) { }
    Check(timeoutLog.Messages.Any(line => line.Contains("[CANCELED]") && line.Contains("Check=canceled")), "Caller cancellation");
}
Console.WriteLine("PASS: resilience behavior and educational logs for attempts, retry delays, correlation, final results, network failures, timeout, cancellation and all circuit transitions.");

sealed class RecordingLogger : ILogger<PersonnelResilience>
{
    public ConcurrentQueue<string> Messages { get; } = new();
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
        Exception? exception, Func<TState, Exception?, string> formatter) =>
        Messages.Enqueue(formatter(state, exception));
}

sealed class StubHandler(Func<CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
        send(token);
}
