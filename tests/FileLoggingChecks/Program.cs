using Microsoft.Extensions.Logging;
using MissionService;

var directory = Path.Combine(Path.GetTempPath(), "dejban-log-test-" + Guid.NewGuid().ToString("N"));
try
{
    using var provider = new PersonnelFileLoggerProvider(directory);
    var logger = provider.CreateLogger(typeof(PersonnelResilience).FullName!);
    Parallel.For(0, 20, index =>
        logger.LogInformation("PersonnelCheck [TEST] Check={CheckId} | بررسی پرسنل", index));
    provider.CreateLogger("OtherCategory").LogInformation("This must not enter the file");
    var file = Directory.GetFiles(directory, "personnel-check-*.log").Single();
    string[] ReadBlocks() => File.ReadAllText(file).Split(new string('=', 72),
        StringSplitOptions.RemoveEmptyEntries);
    var blocks = ReadBlocks();
    if (blocks.Length != 20 || blocks.Any(block => !block.Contains("بررسی پرسنل") ||
        !block.Contains("سطح: Information") || !block.Contains("شناسه بررسی:") ||
        !block.Contains("توضیح:" + Environment.NewLine)))
        throw new Exception("UTF-8 logging, filtering or concurrent writes failed.");
    using var restarted = new PersonnelFileLoggerProvider(directory);
    restarted.CreateLogger(typeof(PersonnelResilience).FullName!).LogWarning("PersonnelCheck [RESTART]");
    if (ReadBlocks().Length != 21) throw new Exception("Existing file was overwritten.");
    var records = ReadBlocks().Take(20).Select(block =>
        block.Split(Environment.NewLine).Single(line => line.StartsWith("شناسه بررسی:")));
    if (records.Distinct().Count() != 20) throw new Exception("Concurrent blocks were mixed.");
    Console.WriteLine("PASS: readable multiline blocks, Persian UTF-8, structured fields, filtering, concurrent writes and append after restart.");
}
finally
{
    if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
}
