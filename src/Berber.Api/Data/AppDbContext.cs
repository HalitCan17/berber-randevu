using Berber.Api.Auth;
using Berber.Api.Domain;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Berber.Api.Data;

/// <summary>
/// Domain tables, ASP.NET Core Identity tables (users, roles, claims) and the Data Protection key ring,
/// all in one database.
/// </summary>
public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser>(options), IDataProtectionKeyContext
{
    /// <summary>
    /// Keys that encrypt auth cookies and stored manage-link tokens. Kept in the database so they
    /// survive container restarts (otherwise everyone would be signed out and old links would break).
    /// </summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    /// <summary>Name of the exclusion constraint that forbids overlapping active appointments.</summary>
    public const string NoOverlapConstraint = "no_overlap";

    public DbSet<ShopSettings> ShopSettings => Set<ShopSettings>();
    public DbSet<ShopHoliday> ShopHolidays => Set<ShopHoliday>();
    public DbSet<Barber> Barbers => Set<Barber>();
    public DbSet<Service> Services => Set<Service>();
    public DbSet<BarberService> BarberServices => Set<BarberService>();
    public DbSet<WorkingHours> WorkingHours => Set<WorkingHours>();
    public DbSet<BreakPeriod> BreakPeriods => Set<BreakPeriod>();
    public DbSet<TimeOff> TimeOffs => Set<TimeOff>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<ReminderLog> ReminderLogs => Set<ReminderLog>();
    public DbSet<Invite> Invites => Set<Invite>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Enums are stored as readable text ("Booked"), which the SQL constraint below relies on.
        configurationBuilder.Properties<AppointmentStatus>().HaveConversion<string>().HaveMaxLength(32);
        configurationBuilder.Properties<NotificationKind>().HaveConversion<string>().HaveMaxLength(32);
        configurationBuilder.Properties<DayOfWeek>().HaveConversion<string>().HaveMaxLength(16);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b); // Identity tables

        b.Entity<ShopSettings>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.Address).HasMaxLength(300);
            e.Property(x => x.Phone).HasMaxLength(32);
            e.Property(x => x.TimeZoneId).HasMaxLength(64);
            e.ToTable(t => t.HasCheckConstraint("ck_shop_settings_singleton", $"id = {Domain.ShopSettings.SingletonId}"));
            // The single settings row exists from the first migration; the owner edits it later.
            e.HasData(new Domain.ShopSettings { Id = Domain.ShopSettings.SingletonId, Name = "Berber Dükkânı" });
        });

        b.Entity<ShopHoliday>(e =>
        {
            e.HasKey(x => x.Date);
            e.Property(x => x.Name).HasMaxLength(120);
        });

        b.Entity<Barber>(e =>
        {
            e.Property(x => x.DisplayName).HasMaxLength(80);
            e.Property(x => x.UserId).HasMaxLength(450);
            e.HasIndex(x => x.UserId).IsUnique();
            e.HasOne<AppUser>().WithOne().HasForeignKey<Barber>(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(x => x.Services).WithOne().HasForeignKey(x => x.BarberId);
            e.HasMany(x => x.WorkingHours).WithOne().HasForeignKey(x => x.BarberId);
            e.HasMany(x => x.Breaks).WithOne().HasForeignKey(x => x.BarberId);
            e.HasMany(x => x.TimeOffs).WithOne().HasForeignKey(x => x.BarberId);
        });

        b.Entity<Service>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(80);
            e.Property(x => x.PriceTry).HasPrecision(10, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_services_duration", "duration_minutes > 0"));
        });

        b.Entity<BarberService>(e => e.HasKey(x => new { x.BarberId, x.ServiceId }));

        b.Entity<WorkingHours>(e =>
            e.ToTable(t => t.HasCheckConstraint("ck_working_hours_range", "\"end\" > start")));

        b.Entity<BreakPeriod>(e =>
            e.ToTable(t => t.HasCheckConstraint("ck_break_periods_range", "\"end\" > start")));

        b.Entity<TimeOff>(e =>
        {
            e.Property(x => x.Reason).HasMaxLength(200);
            e.HasIndex(x => new { x.BarberId, x.StartUtc });
            e.ToTable(t => t.HasCheckConstraint("ck_time_offs_range", "end_utc > start_utc"));
        });

        b.Entity<Appointment>(e =>
        {
            e.Property(x => x.CustomerName).HasMaxLength(100);
            e.Property(x => x.CustomerPhone).HasMaxLength(20);
            e.Property(x => x.CustomerEmail).HasMaxLength(254);
            e.Property(x => x.ManageTokenHash).HasMaxLength(64);
            e.Property(x => x.ManageTokenProtected).HasMaxLength(512);
            e.HasIndex(x => x.ManageTokenHash).IsUnique();
            e.HasIndex(x => new { x.BarberId, x.StartUtc });
            e.HasIndex(x => new { x.CustomerPhone, x.Status });
            e.HasOne(x => x.Barber).WithMany().HasForeignKey(x => x.BarberId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Service).WithMany().HasForeignKey(x => x.ServiceId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_appointments_range", "end_utc > start_utc"));
            // The no_overlap exclusion constraint is added in raw SQL in the migration:
            // EF Core has no model API for PostgreSQL exclusion constraints.
        });

        b.Entity<OutboxMessage>(e =>
        {
            e.Property(x => x.Channel).HasMaxLength(16);
            e.Property(x => x.To).HasMaxLength(254);
            e.Property(x => x.Subject).HasMaxLength(200);
            e.Property(x => x.LastError).HasMaxLength(2000);
            // The dispatcher scans for unsent messages that are due.
            e.HasIndex(x => x.DueUtc).HasFilter("sent_utc IS NULL");
        });

        b.Entity<ReminderLog>(e => e.HasKey(x => new { x.AppointmentId, x.Kind }));

        b.Entity<Invite>(e =>
        {
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.Property(x => x.Email).HasMaxLength(254);
            e.HasIndex(x => x.TokenHash).IsUnique();
        });
    }
}
