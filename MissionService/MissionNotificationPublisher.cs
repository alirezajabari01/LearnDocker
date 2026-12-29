using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;

namespace MissionService;

public sealed class MissionNotificationPublisher(
    IServiceScopeFactory scopes, IConfiguration configuration,
    ILogger<MissionNotificationPublisher> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var queue = configuration["RabbitMQ:Queue"] ?? "dejban.mission-created";
        var factory = new ConnectionFactory
        {
            HostName = configuration["RabbitMQ:Host"] ?? "localhost",
            UserName = configuration["RabbitMQ:Username"] ?? "dejban",
            Password = configuration["RabbitMQ:Password"]
                ?? throw new InvalidOperationException("Set RabbitMQ__Password."),
            AutomaticRecoveryEnabled = false
        };
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = await factory.CreateConnectionAsync(stoppingToken);
                await using var channel = await connection.CreateChannelAsync(
                    new CreateChannelOptions(publisherConfirmationsEnabled: true,
                        publisherConfirmationTrackingEnabled: true), stoppingToken);
                await channel.QueueDeclareAsync(queue, durable: true, exclusive: false,
                    autoDelete: false, cancellationToken: stoppingToken);

                while (!stoppingToken.IsCancellationRequested && channel.IsOpen)
                {
                    using var scope = scopes.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    var pending = await db.MissionEvents.Where(item => !item.Published)
                        .OrderBy(item => item.CreatedAtUtc).ThenBy(item => item.Id)
                        .Take(20).ToListAsync(stoppingToken);
                    foreach (var missionEvent in pending)
                    {
                        var body = JsonSerializer.SerializeToUtf8Bytes(
                            new MissionMessage(missionEvent.Id.ToString(), missionEvent.MissionId,
                                missionEvent.Title, missionEvent.Description, missionEvent.Type.ToString()), Json);
                        var properties = new BasicProperties
                        {
                            Persistent = true,
                            ContentType = "application/json",
                            MessageId = missionEvent.Id.ToString()
                        };
                        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                        timeout.CancelAfter(TimeSpan.FromSeconds(10));
                        await channel.BasicPublishAsync("", queue, mandatory: true,
                            basicProperties: properties, body: body, cancellationToken: timeout.Token);
                        // Only mark sent after broker confirmation. A repeat is safe for the consumer.
                        missionEvent.Published = true;
                        await db.SaveChangesAsync(stoppingToken);
                        logger.LogInformation("Published {Type} for mission {MissionId}",
                            missionEvent.Type, missionEvent.MissionId);
                    }
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Notification publishing failed; unsent missions will be retried.");
                try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            }
        }
    }

    private sealed record MissionMessage(string EventId, int MissionId, string Title, string Description, string Type);
}
