using MissionService;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddProvider(new PersonnelFileLoggerProvider(
    Path.Combine(builder.Environment.ContentRootPath, "logs")));
builder.Services.AddCors(options => options.AddPolicy("Frontend", policy =>
    policy.WithOrigins("http://localhost:5500", "http://127.0.0.1:5500")
        .WithMethods("GET", "POST", "PUT").WithHeaders("Content-Type")));
builder.Services.AddSingleton<PersonnelResilience>();
builder.Services.AddHostedService<MissionNotificationPublisher>();
builder.Services.AddHttpClient("Personnel", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["PersonnelService:BaseUrl"]!);
    client.Timeout = Timeout.InfiniteTimeSpan;
});
builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("Database")));
var app = builder.Build();
app.UseCors("Frontend");
app.MapControllers();
app.Run();

