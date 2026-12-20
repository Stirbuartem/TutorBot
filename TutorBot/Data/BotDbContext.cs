using Microsoft.EntityFrameworkCore;
using TutorBot.Models;

namespace TutorBot.Data;

public class BotDbContext : DbContext
{
    private readonly string _connectionString;

    public BotDbContext(string connectionString)
    {
        _connectionString = connectionString;
    }

    public DbSet<Application> Applications => Set<Application>();
    public DbSet<Student> Students => Set<Student>();
    public DbSet<ScheduleTemplate> ScheduleTemplates => Set<ScheduleTemplate>();
    public DbSet<Lesson> Lessons => Set<Lesson>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.UseSqlServer(_connectionString);
    }
}