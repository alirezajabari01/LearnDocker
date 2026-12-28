using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;

namespace MissionService;

public sealed class MissionNotificationPublisher(
    IServiceScopeFactory scopes, IConfiguration configuration,
    ILogger<MissionNotificationPublisher> logger) : BackgroundService
{
    private const string Queue = "dejban.mission-created";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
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
                await channel.QueueDeclareAsync(Queue, durable: true, exclusive: false,
                    autoDelete: false, cancellationToken: stoppingToken);

                while (!stoppingToken.IsCancellationRequested && channel.IsOpen)
                {
                    using var scope = scopes.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    var pending = await db.Missions.Where(item => !item.NotificationPublished)
                        .OrderBy(item => item.Id).Take(20).ToListAsync(stoppingToken);
                    foreach (var mission in pending)
                    {
                        var body = JsonSerializer.SerializeToUtf8Bytes(
                            new MissionCreated(mission.Id, mission.Title, mission.Description), Json);
                        var properties = new BasicProperties
                        {
                            Persistent = true,
                            ContentType = "application/json",
                            MessageId = $"mission-created:{mission.Id}"
                        };
                        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                        timeout.CancelAfter(TimeSpan.FromSeconds(10));
                        await channel.BasicPublishAsync("", Queue, mandatory: true,
                            basicProperties: properties, body: body, cancellationToken: timeout.Token);
                        // Only mark sent after broker confirmation. A repeat is safe for the consumer.
                        mission.NotificationPublished = true;
                        await db.SaveChangesAsync(stoppingToken);
                        logger.LogInformation("Published notification for mission {MissionId}", mission.Id);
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

    private sealed record MissionCreated(int MissionId, string Title, string Description);
}
