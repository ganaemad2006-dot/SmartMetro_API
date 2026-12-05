using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace SmartMetro.API.Data
{
    public class UserAccess
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.None)]
        public int UserId { get; set; }
        public bool IsDisabled { get; set; }
        public bool CanValidateTickets { get; set; } = true;
        public bool CanViewTickets { get; set; } = true;
        public bool CanViewStations { get; set; } = true;
    }

    public class MetroLine
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.None)]
        public int LineNumber { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
    }

    public class AdminDbContext : DbContext
    {
        public AdminDbContext(DbContextOptions<AdminDbContext> options) : base(options) { }

        public DbSet<UserAccess> UserAccess { get; set; } = null!;
        public DbSet<MetroLine> MetroLines { get; set; } = null!;

        public void EnsureTables()
        {
            Database.ExecuteSqlRaw(@"CREATE TABLE IF NOT EXISTS UserAccess (
                UserId INTEGER NOT NULL PRIMARY KEY,
                IsDisabled INTEGER NOT NULL,
                CanValidateTickets INTEGER NOT NULL,
                CanViewTickets INTEGER NOT NULL,
                CanViewStations INTEGER NOT NULL);");

            Database.ExecuteSqlRaw(@"CREATE TABLE IF NOT EXISTS MetroLines (
                LineNumber INTEGER NOT NULL PRIMARY KEY,
                Name TEXT NOT NULL,
                IsActive INTEGER NOT NULL);");

            if (!MetroLines.Any())
            {
                MetroLines.AddRange(
                    new MetroLine { LineNumber = 1, Name = "Helwan to New El-Marg" },
                    new MetroLine { LineNumber = 2, Name = "Shubra El-Kheima to El-Mounib" },
                    new MetroLine { LineNumber = 3, Name = "Adly Mansour to Rod El-Farag / Cairo University" });
                SaveChanges();
            }
        }
    }
}
