using Microsoft.EntityFrameworkCore;

namespace MissionService;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Mission> Missions => Set<Mission>();
    public DbSet<MissionEvent> MissionEvents => Set<MissionEvent>();
}

