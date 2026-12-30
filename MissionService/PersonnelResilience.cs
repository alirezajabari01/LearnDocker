using System.Net;
using Polly;
using Polly.Timeout;
using Polly.CircuitBreaker;
using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace MissionService;

public sealed class PersonnelResilience
{
    public IAsyncPolicy<HttpResponseMessage> Policy { get; }
    private readonly ILogger<PersonnelResilience> logger;
    private readonly AsyncCircuitBreakerPolicy<HttpResponseMessage> breaker;

    public PersonnelResilience(ILogger<PersonnelResilience>? log = null)
    {
        logger = log ?? NullLogger<PersonnelResilience>.Instance;
        breaker = Polly.Policy<HttpResponseMessage>.Handle<HttpRequestException>()
            .Or<TimeoutRejectedException>()
            .OrResult(IsTransient)
            .CircuitBreakerAsync(5, TimeSpan.FromSeconds(15),
                onBreak: (outcome, duration, context) => logger.LogWarning(
                    "PersonnelCheck [CIRCUIT-OPEN] Check={CheckId} Reason={Reason} BlockSeconds={Seconds} | پنج بررسی کامل متوالی شکست خورد؛ در این مدت درخواست جدید به پرسنل ارسال نمی‌شود.",
                    context.OperationKey, Describe(outcome), duration.TotalSeconds),
                onReset: context => logger.LogInformation(
                    "PersonnelCheck [CIRCUIT-CLOSED] Check={CheckId} | درخواست آزمایشی پاسخ غیرموقت گرفت؛ مسیر عادی دوباره باز شد.",
                    context.OperationKey),
                onHalfOpen: () => logger.LogInformation(
                    "PersonnelCheck [CIRCUIT-HALF-OPEN] | مهلت قطع تمام شد و یک بررسی وارد حالت آزمایشی شد؛ فقط یک تلاش، بدون Retry. درخواست‌های هم‌زمان دیگر رد می‌شوند."));
        var retry = Polly.Policy<HttpResponseMessage>.Handle<HttpRequestException>(
                _ => breaker.CircuitState != CircuitState.HalfOpen)
            .Or<TimeoutRejectedException>(_ => breaker.CircuitState != CircuitState.HalfOpen)
            .OrResult(response => breaker.CircuitState != CircuitState.HalfOpen && IsTransient(response))
            // Three attempts in total; retries only repeat the personnel GET.
            .WaitAndRetryAsync(2, attempt => TimeSpan.FromMilliseconds(200 * Math.Pow(2, attempt - 1)),
                onRetry: (outcome, delay, retryNumber, context) =>
                {
                    logger.LogWarning(
                        "PersonnelCheck [RETRY] Check={CheckId} Reason={Reason} Retry={Retry}/2 NextAttempt={NextAttempt}/3 WaitMs={WaitMs} | فقط GET پرسنل تکرار می‌شود؛ هر تلاش 5 ثانیه و سقف کل 20 ثانیه است.",
                        context.OperationKey, Describe(outcome), retryNumber, retryNumber + 1,
                        delay.TotalMilliseconds);
                    outcome.Result?.Dispose();
                });
        var attemptTimeout = Polly.Policy.TimeoutAsync<HttpResponseMessage>(
            TimeSpan.FromSeconds(5),
            onTimeoutAsync: (context, duration, task) =>
            {
                logger.LogWarning(
                    "PersonnelCheck [ATTEMPT-TIMEOUT] Check={CheckId} | مهلت 5 ثانیه‌ای این تلاش تمام شد؛ اگر تلاش دیگری مجاز باشد RETRY را می‌بینید.",
                    context.OperationKey);
                return Task.CompletedTask;
            });
        var totalTimeout = Polly.Policy.TimeoutAsync<HttpResponseMessage>(TimeSpan.FromSeconds(20));

        // Count consecutive failed lookups, including timeouts. One half-open lookup is allowed.
        // Each attempt has five seconds; the full lookup has twenty seconds.
        Policy = Polly.Policy.WrapAsync(breaker, totalTimeout, retry, attemptTimeout);
        logger.LogInformation(
            "PersonnelCheck [CONFIG] | هر تلاش 5 ثانیه، سقف کل 20 ثانیه؛ حداکثر 3 تلاش با فاصله‌های 200 و 400 میلی‌ثانیه؛ Timeout هر تلاش نیز تکرار می‌شود. مدار پس از 5 بررسی ناموفق متوالی برای 15 ثانیه باز می‌شود. مدار بین همهٔ درخواست‌های این نمونهٔ سرویس مشترک است.");
    }

    public async Task<HttpResponseMessage> CheckAsync(
        HttpClient client, int personnelId, string checkId, CancellationToken cancellationToken)
    {
        var context = new Context(checkId);
        var total = Stopwatch.StartNew();
        var attempt = 0;
        logger.LogInformation(
            "PersonnelCheck [START] Check={CheckId} Personnel={PersonnelId} Circuit={CircuitState} | شروع بررسی وجود پرسنل.",
            checkId, personnelId, breaker.CircuitState);
        try
        {
            var response = await Policy.ExecuteAsync(async (_, token) =>
            {
                var currentAttempt = ++attempt;
                var elapsed = Stopwatch.StartNew();
                logger.LogInformation(
                    "PersonnelCheck [ATTEMPT] Check={CheckId} Attempt={Attempt}/3 Circuit={CircuitState} GET=api/personnel/{PersonnelId} | یک درخواست واقعی به پرسنل ارسال می‌شود.",
                    checkId, currentAttempt, breaker.CircuitState, personnelId);
                try
                {
                    var result = await client.GetAsync($"api/personnel/{personnelId}", token);
                    logger.LogInformation(
                        "PersonnelCheck [RESPONSE] Check={CheckId} Attempt={Attempt} HTTP={StatusCode} ElapsedMs={ElapsedMs} Transient={Transient}",
                        checkId, currentAttempt, (int)result.StatusCode, elapsed.ElapsedMilliseconds,
                        IsTransient(result));
                    return result;
                }
                catch (HttpRequestException exception)
                {
                    logger.LogWarning(
                        "PersonnelCheck [NETWORK-ERROR] Check={CheckId} Attempt={Attempt} Error={Error} ElapsedMs={ElapsedMs} | پاسخ HTTP دریافت نشد؛ خطای ارتباطی رخ داد.",
                        checkId, currentAttempt, exception.GetType().Name, elapsed.ElapsedMilliseconds);
                    throw;
                }
                catch (OperationCanceledException)
                {
                    logger.LogWarning(
                        "PersonnelCheck [ATTEMPT-CANCELED] Check={CheckId} Attempt={Attempt} ElapsedMs={ElapsedMs} | این تلاش لغو شد؛ علت در ATTEMPT-TIMEOUT، TIMEOUT یا CANCELED مشخص می‌شود.",
                        checkId, currentAttempt, elapsed.ElapsedMilliseconds);
                    throw;
                }
            }, context, cancellationToken);

            var explanation = response.IsSuccessStatusCode
                ? "پرسنل تأیید شد؛ ثبت یا ویرایش مأموریت می‌تواند ادامه پیدا کند."
                : response.StatusCode == HttpStatusCode.NotFound
                    ? "پرسنل وجود ندارد؛ 404 تکرار نمی‌شود و پاسخ API مأموریت 400 خواهد بود."
                    : IsTransient(response)
                        ? "بررسی پس از تلاش‌های مجاز شکست خورد؛ یک شکست کامل برای مدار محسوب می‌شود؛ پاسخ API مأموریت 503."
                        : "پاسخ غیرموفق و غیرموقت؛ Retry نمی‌شود؛ پاسخ API مأموریت 503.";
            logger.LogInformation(
                "PersonnelCheck [END] Check={CheckId} Personnel={PersonnelId} HTTP={StatusCode} Attempts={Attempts} TotalMs={TotalMs} Circuit={CircuitState} | {Explanation}",
                checkId, personnelId, (int)response.StatusCode, attempt, total.ElapsedMilliseconds,
                breaker.CircuitState, explanation);
            return response;
        }
        catch (BrokenCircuitException)
        {
            logger.LogWarning(
                "PersonnelCheck [BLOCKED] Check={CheckId} Attempts={Attempts} TotalMs={TotalMs} | مدار اجازه نداد؛ هیچ درخواست HTTP از این بررسی ارسال نشد؛ پاسخ API مأموریت 503. پس از پایان مهلت، درخواست بعدی آزمایشی است.",
                checkId, attempt, total.ElapsedMilliseconds);
            throw;
        }
        catch (TimeoutRejectedException)
        {
            logger.LogWarning(
                "PersonnelCheck [TIMEOUT] Check={CheckId} Attempts={Attempts} TotalMs={TotalMs} | بررسی با Timeout نهایی تمام شد؛ هر تلاش 5 ثانیه و سقف کل 20 ثانیه است؛ یک شکست کامل؛ پاسخ API مأموریت 504.",
                checkId, attempt, total.ElapsedMilliseconds);
            throw;
        }
        catch (HttpRequestException)
        {
            logger.LogWarning(
                "PersonnelCheck [FAILED] Check={CheckId} Attempts={Attempts} TotalMs={TotalMs} | بررسی با خطای ارتباطی نهایی تمام شد؛ یک شکست کامل؛ پاسخ API مأموریت 503.",
                checkId, attempt, total.ElapsedMilliseconds);
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogInformation(
                "PersonnelCheck [CANCELED] Check={CheckId} Attempts={Attempts} TotalMs={TotalMs} | درخواست ورودی لغو شد؛ این لغو، خطای سرویس پرسنل محسوب نمی‌شود.",
                checkId, attempt, total.ElapsedMilliseconds);
            throw;
        }
    }

    private static bool IsTransient(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.RequestTimeout || (int)response.StatusCode >= 500;

    private static string Describe(DelegateResult<HttpResponseMessage> outcome) =>
        outcome.Exception?.GetType().Name ?? $"HTTP {(int)outcome.Result.StatusCode}";
}
