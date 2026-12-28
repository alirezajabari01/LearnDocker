using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace NotificationService;

public sealed class MissionNotificationConsumer(
    IServiceScopeFactory scopes, IConfiguration configuration,
    ILogger<MissionNotificationConsumer> logger) : BackgroundService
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
                await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
                await channel.QueueDeclareAsync(Queue, durable: true, exclusive: false,
                    autoDelete: false, cancellationToken: stoppingToken);
                await channel.BasicQosAsync(0, 1, false, stoppingToken);
                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += async (_, delivery) =>
                {
                    try
                    {
                        var message = JsonSerializer.Deserialize<MissionCreated>(delivery.Body.Span, Json);
                        if (message is null || message.MissionId <= 0 ||
                            string.IsNullOrWhiteSpace(message.Title) || message.Title.Length > 200 ||
                            string.IsNullOrWhiteSpace(message.Description) || message.Description.Length > 2000)
                            throw new JsonException("Invalid mission-created message.");

                        using var scope = scopes.CreateScope();
                        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                        if (!await db.Notifications.AnyAsync(
                            item => item.SourceMissionId == message.MissionId, stoppingToken))
                        {
                            db.Notifications.Add(new Notification
                            {
                                SourceMissionId = message.MissionId,
                                Title = message.Title,
                                Text = message.Description,
                                Type = NotificationType.NewMission
                            });
                            try { await db.SaveChangesAsync(stoppingToken); }
                            catch (DbUpdateException exception) when (
                                exception.InnerException is SqlException { Number: 2601 or 2627 })
                            {
                                // Another consumer already saved this mission's notification.
                            }
                        }
                        await channel.BasicAckAsync(delivery.DeliveryTag, false, stoppingToken);
                        logger.LogInformation("Processed notification for mission {MissionId}", message.MissionId);
                    }
                    catch (JsonException exception)
                    {
                        logger.LogError(exception, "Invalid message rejected.");
                        await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false,
                            cancellationToken: stoppingToken);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
                    catch (Exception exception)
                    {
                        logger.LogWarning(exception, "Notification failed; message will be requeued.");
                        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                        await channel.BasicNackAsync(delivery.DeliveryTag, false, requeue: true,
                            cancellationToken: stoppingToken);
                    }
                };
                await channel.BasicConsumeAsync(Queue, autoAck: false, consumer: consumer,
                    cancellationToken: stoppingToken);
                while (connection.IsOpen && channel.IsOpen && !stoppingToken.IsCancellationRequested)
                    await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Notification consumer disconnected; retrying.");
                try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            }
        }
    }

    private sealed record MissionCreated(int MissionId, string Title, string Description);
}
