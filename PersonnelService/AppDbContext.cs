using Microsoft.EntityFrameworkCore;

namespace PersonnelService;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Personnel> Personnel => Set<Personnel>();
}

