using League_Backend.Models;
using Microsoft.EntityFrameworkCore;

namespace League_Backend.Contexts
{
    public class MainContext : DbContext
    {
        public MainContext(DbContextOptions<MainContext> options): base(options)
        {
        }
        public DbSet<User> Users { get; set; }
        public DbSet<LpSnapshot> LpSnapshots { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<LpSnapshot>(e =>
            {
                e.HasIndex(s => new { s.UserId, s.QueueType, s.TakenAtUtc });
                e.HasOne<User>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
                e.Ignore(s => s.GamesPlayed);
            });
        }
    }
}
