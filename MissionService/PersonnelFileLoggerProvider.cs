using System.Text;
using Microsoft.Extensions.Logging.Abstractions;

namespace MissionService;

// Only the educational personnel-check logs are written here.
public sealed class PersonnelFileLoggerProvider(string directory) : ILoggerProvider
{
    private readonly object gate = new();
    private bool reportedWriteError;

    public ILogger CreateLogger(string categoryName) =>
        categoryName == typeof(PersonnelResilience).FullName
            ? new FileLogger(this) : NullLogger.Instance;

    public void Dispose() { }

    private void Write(LogLevel level, string message, IEnumerable<KeyValuePair<string, object?>> fields)
    {
        lock (gate)
        {
            try
            {
                Directory.CreateDirectory(directory);
                var now = DateTimeOffset.Now;
                var path = Path.Combine(directory, $"personnel-check-{now:yyyy-MM-dd}.log");
                var start = message.IndexOf('[');
                var end = start >= 0 ? message.IndexOf(']', start) : -1;
                var tag = end > start ? message[(start + 1)..end] : "LOG";
                var block = new StringBuilder()
                    .AppendLine(new string('=', 72))
                    .AppendLine($"رویداد: {EventTitle(tag)} [{tag}]")
                    .AppendLine($"زمان: {now:yyyy-MM-dd HH:mm:ss.fff zzz}")
                    .AppendLine($"سطح: {level}")
                    .AppendLine();
                foreach (var field in fields)
                {
                    if (field.Key == "{OriginalFormat}") continue;
                    block.AppendLine($"{FieldTitle(field.Key)}: {field.Value}");
                }
                var explanation = message.IndexOf(" | ", StringComparison.Ordinal);
                if (explanation >= 0)
                    block.AppendLine().AppendLine("توضیح:").AppendLine(message[(explanation + 3)..]);
                else if (tag == "LOG")
                    block.AppendLine().AppendLine(message);
                block.AppendLine();
                File.AppendAllText(path, block.ToString(), new UTF8Encoding(false));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A disk problem must not change the result of personnel validation.
                if (!reportedWriteError)
                {
                    Console.Error.WriteLine($"PersonnelCheck [FILE-ERROR] Cannot write log directory '{directory}': {exception.Message}");
                    reportedWriteError = true;
                }
            }
        }
    }

    private static string EventTitle(string tag) => tag switch
    {
        "CONFIG" => "تنظیمات بررسی پرسنل",
        "START" => "شروع بررسی پرسنل",
        "ATTEMPT" => "ارسال یک درخواست واقعی",
        "RESPONSE" => "دریافت پاسخ سرویس پرسنل",
        "RETRY" => "انتظار برای تلاش مجدد",
        "NETWORK-ERROR" => "خطای ارتباط با سرویس پرسنل",
        "ATTEMPT-CANCELED" => "لغو تلاش جاری",
        "ATTEMPT-TIMEOUT" => "پایان مهلت یک تلاش",
        "END" => "نتیجه نهایی بررسی",
        "FAILED" => "شکست نهایی ارتباط",
        "TIMEOUT" => "پایان بررسی با خطای زمان انتظار",
        "CANCELED" => "لغو درخواست توسط فراخواننده",
        "CIRCUIT-OPEN" => "مدار باز شد؛ ارسال درخواست متوقف است",
        "CIRCUIT-HALF-OPEN" => "آزمایش دوباره سرویس با یک درخواست",
        "CIRCUIT-CLOSED" => "مدار بسته شد؛ ارتباط عادی برقرار است",
        "BLOCKED" => "رد درخواست بدون تماس با سرویس پرسنل",
        _ => tag
    };

    private static string FieldTitle(string name) => name switch
    {
        "CheckId" => "شناسه بررسی",
        "PersonnelId" => "شناسه پرسنل",
        "CircuitState" => "وضعیت مدار",
        "Attempt" => "شماره تلاش",
        "Attempts" => "تعداد تلاش‌های انجام‌شده",
        "StatusCode" => "کد پاسخ HTTP",
        "ElapsedMs" => "زمان این تلاش (میلی‌ثانیه)",
        "TotalMs" => "زمان کل بررسی (میلی‌ثانیه)",
        "Transient" => "پاسخ موقت و قابل تلاش مجدد",
        "Reason" => "علت",
        "Retry" => "شماره تکرار",
        "NextAttempt" => "شماره تلاش بعدی",
        "WaitMs" => "انتظار تا تلاش بعدی (میلی‌ثانیه)",
        "Seconds" => "مدت توقف درخواست‌ها (ثانیه)",
        "Error" => "نوع خطا",
        "Explanation" => "نتیجه",
        _ => name
    };

    private sealed class FileLogger(PersonnelFileLoggerProvider provider) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
                provider.Write(logLevel, formatter(state, exception),
                    state as IEnumerable<KeyValuePair<string, object?>>
                        ?? Array.Empty<KeyValuePair<string, object?>>());
        }
    }
}
