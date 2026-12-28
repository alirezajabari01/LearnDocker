using Microsoft.EntityFrameworkCore;

namespace NotificationService;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Notification> Notifications => Set<Notification>();
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Notification>().HasIndex(item => item.SourceMissionId)
            .IsUnique().HasFilter("[SourceMissionId] IS NOT NULL");
}

