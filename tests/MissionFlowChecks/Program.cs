using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MissionService;
using NotificationService;
using RabbitMQ.Client;
using MissionDb = MissionService.AppDbContext;
using NotificationDb = NotificationService.AppDbContext;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
var suffix = Guid.NewGuid().ToString("N");
var queue = "dejban-test-" + suffix;
string Connection(string name) => new SqlConnectionStringBuilder
{
    DataSource = "127.0.0.1,14330", InitialCatalog = "DejbanTest_" + name + "_" + suffix,
    UserID = "sa", Password = Environment.GetEnvironmentVariable("DEJBAN_TEST_SQL_PASSWORD"),
    Encrypt = true, TrustServerCertificate = true
}.ConnectionString;
var missionConnection = Connection("Mission");
var notificationConnection = Connection("Notification");
using var missionServices = new ServiceCollection()
    .AddDbContext<MissionDb>(options => options.UseSqlServer(missionConnection)).BuildServiceProvider();
using var notificationServices = new ServiceCollection()
    .AddDbContext<NotificationDb>(options => options.UseSqlServer(notificationConnection)).BuildServiceProvider();
var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
{
    ["RabbitMQ:Host"] = "localhost", ["RabbitMQ:Username"] = "dejban",
    ["RabbitMQ:Password"] = Environment.GetEnvironmentVariable("DEJBAN_TEST_RABBIT_PASSWORD"),
    ["RabbitMQ:Queue"] = queue
}).Build();
using var publisher = new MissionNotificationPublisher(missionServices.GetRequiredService<IServiceScopeFactory>(),
    configuration, NullLogger<MissionNotificationPublisher>.Instance);
using var consumer = new MissionNotificationConsumer(notificationServices.GetRequiredService<IServiceScopeFactory>(),
    configuration, NullLogger<MissionNotificationConsumer>.Instance);
var factory = new ConnectionFactory
{
    HostName = "localhost", UserName = "dejban", Password = configuration["RabbitMQ:Password"]!
};
IConnection? broker = null;
IChannel? channel = null;
try
{
    using (var scope = missionServices.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<MissionDb>();
        await db.GetService<IMigrator>().MigrateAsync("20261228190943_TrackNotificationPublishing");
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO Missions (Title, Description, PersonnelId, Type, NotificationPublished)
            VALUES ('Legacy pending', 'Pending event', 1, 1, 0), ('Legacy sent', 'Already sent', 1, 1, 1)
            """);
        await db.Database.MigrateAsync();
        Check(await db.MissionEvents.CountAsync() == 1, "Pending legacy event was lost or sent mission replayed");
        Check((await db.MissionEvents.SingleAsync()).Id == "mission-created:1", "Legacy event identity");
    }
    using (var scope = notificationServices.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<NotificationDb>();
        await db.GetService<IMigrator>().MigrateAsync("20261228190952_DeduplicateMissionNotifications");
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO Notifications (Title, Text, Type, SourceMissionId) VALUES ('Legacy', 'Already saved', 1, 1)
            """);
        await db.Database.MigrateAsync();
        Check((await db.Notifications.SingleAsync()).SourceEventId == "mission-created:1", "Legacy notification identity");
    }
    int missionId;
    using (var scope = missionServices.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<MissionDb>();
        var controller = new MissionsController(db, new PersonnelClients(), new PersonnelResilience())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        MissionInput Input(string title, int person = 1) => new()
        {
            Title = title, Description = "Test description", PersonnelId = person, Type = MissionType.Support
        };
        Check((await controller.Create(Input("Invalid", 999))).Result is BadRequestObjectResult, "Invalid personnel");
        var created = (await controller.Create(Input("Created"))).Result as CreatedAtActionResult;
        Check(created?.Value is Mission, "Mission creation failed");
        missionId = ((Mission)created!.Value!).Id;
        Check((await controller.Update(999999, Input("Missing"))).Result is NotFoundResult, "Missing mission");
        Check((await controller.Update(missionId, Input("Invalid edit", 999))).Result is BadRequestObjectResult,
            "Invalid personnel on edit");
        Check((await controller.Update(missionId, Input("First edit"))).Result is OkObjectResult, "First edit");
        Check((await controller.Update(missionId, Input("Second edit"))).Result is OkObjectResult, "Second edit");
        var events = await db.MissionEvents.Where(item => item.MissionId == missionId).ToListAsync();
        Check(events.Count == 3 && events.Select(item => item.Id).Distinct().Count() == 3, "Independent events");
        Check(events.Any(item => item.Title == "First edit") && events.Any(item => item.Title == "Second edit"),
            "Rapid changes lost their snapshots");
    }
    broker = await factory.CreateConnectionAsync();
    channel = await broker.CreateChannelAsync(new CreateChannelOptions(true, true));
    await publisher.StartAsync(CancellationToken.None);
    // Keep the consumer offline: publisher must leave durable messages in the queue.
    await WaitFor(async () =>
    {
        using var scope = missionServices.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<MissionDb>().MissionEvents.AllAsync(item => item.Published);
    });
    Check(await channel.MessageCountAsync(queue) == 4, "Messages did not wait for offline consumer");
    await consumer.StartAsync(CancellationToken.None);
    await WaitFor(async () =>
    {
        using var scope = notificationServices.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<NotificationDb>().Notifications.CountAsync() == 4;
    });
    using (var scope = notificationServices.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<NotificationDb>();
        var notifications = await db.Notifications.Where(item => item.SourceMissionId == missionId).ToListAsync();
        Check(notifications.Count(item => item.Type == NotificationType.NewMission) == 1, "Creation event");
        Check(notifications.Count(item => item.Type == NotificationType.MissionChanged) == 2, "Edit events");
        var duplicate = notifications.First(item => item.Type == NotificationType.MissionChanged);
        var body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            eventId = duplicate.SourceEventId, missionId,
            title = duplicate.Title, description = duplicate.Text, type = "MissionChanged"
        });
        await channel.BasicPublishAsync("", queue, true, new BasicProperties { Persistent = true }, body);
        await Task.Delay(1500);
        Check(await db.Notifications.CountAsync() == 4, "Duplicate delivery created another notification");
    }
    Console.WriteLine("PASS: real SQL migrations, legacy preservation, create/edit validation, rapid edits, offline consumer, RabbitMQ delivery and deduplication.");
}
finally
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    await publisher.StopAsync(timeout.Token);
    await consumer.StopAsync(timeout.Token);
    if (channel is not null)
    {
        await channel.QueueDeleteAsync(queue, false, false);
        await channel.DisposeAsync();
    }
    if (broker is not null) await broker.DisposeAsync();
    using var missionScope = missionServices.CreateScope();
    using var notificationScope = notificationServices.CreateScope();
    await missionScope.ServiceProvider.GetRequiredService<MissionDb>().Database.EnsureDeletedAsync();
    await notificationScope.ServiceProvider.GetRequiredService<NotificationDb>().Database.EnsureDeletedAsync();
}

static async Task WaitFor(Func<Task<bool>> condition)
{
    for (var attempt = 0; attempt < 100; attempt++)
    {
        if (await condition()) return;
        await Task.Delay(200);
    }
    throw new Exception("Timed out waiting for background processing");
}

sealed class PersonnelClients : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new(new PersonnelHandler()) { BaseAddress = new Uri("http://personnel/") };
}
sealed class PersonnelHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
        Task.FromResult(new HttpResponseMessage(request.RequestUri!.AbsolutePath.EndsWith("/999")
            ? HttpStatusCode.NotFound : HttpStatusCode.OK));
}
