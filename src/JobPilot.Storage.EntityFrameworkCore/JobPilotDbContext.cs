using System.Text.Json;
using JobPilot.Access;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace JobPilot.Storage;

public sealed class JobPilotDbContext : DbContext
{
    public JobPilotDbContext(DbContextOptions<JobPilotDbContext> options) : base(options)
    {
    }

    public DbSet<JobPilotUser> Users => Set<JobPilotUser>();
    public DbSet<JobPilotRole> Roles => Set<JobPilotRole>();
    public DbSet<JobGroup> JobGroups => Set<JobGroup>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
    public DbSet<UserPreference> Preferences => Set<UserPreference>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<JobPilotUser>(e =>
        {
            e.ToTable("jp_users");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.Username).HasMaxLength(100).IsRequired();
            e.Property(x => x.NormalizedUsername).HasMaxLength(100).IsRequired();
            e.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
            e.Property(x => x.Email).HasMaxLength(256);
            e.Property(x => x.NormalizedEmail).HasMaxLength(256);
            e.Property(x => x.Source).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.ExternalId).HasMaxLength(256);
            e.Property(x => x.PasswordHash).HasMaxLength(512);
            e.Property(x => x.RoleId).HasMaxLength(64).IsRequired();
            e.Property(x => x.SecurityStamp).HasMaxLength(64).IsRequired();
            e.Property(x => x.GroupIds).HasConversion(ListConverter.Instance, ListConverter.Comparer);
            e.HasIndex(x => x.NormalizedUsername).IsUnique();
            e.HasIndex(x => new { x.Source, x.ExternalId });
            e.HasIndex(x => x.NormalizedEmail);
        });

        modelBuilder.Entity<JobPilotRole>(e =>
        {
            e.ToTable("jp_roles");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.Rules).HasConversion(RulesConverter.Instance, RulesConverter.Comparer);
        });

        modelBuilder.Entity<JobGroup>(e =>
        {
            e.ToTable("jp_job_groups");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(100);
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.Color).HasMaxLength(16);
            e.Property(x => x.CodeFunctions).HasConversion(ListConverter.Instance, ListConverter.Comparer);
            e.Property(x => x.ManualFunctions).HasConversion(ListConverter.Instance, ListConverter.Comparer);
            e.Ignore(x => x.AllFunctions);
        });

        modelBuilder.Entity<ApiKey>(e =>
        {
            e.ToTable("jp_api_keys");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Prefix).HasMaxLength(32).IsRequired();
            e.Property(x => x.Hash).HasMaxLength(128).IsRequired();
            e.Property(x => x.RoleId).HasMaxLength(64).IsRequired();
            e.Property(x => x.CreatedBy).HasMaxLength(200);
            e.Property(x => x.GroupIds).HasConversion(ListConverter.Instance, ListConverter.Comparer);
            e.HasIndex(x => x.Hash).IsUnique();
        });

        modelBuilder.Entity<UserPreference>(e =>
        {
            e.ToTable("jp_user_preferences");
            e.HasKey(x => x.UserId);
            e.Property(x => x.UserId).HasMaxLength(64);
            e.Property(x => x.Mode).HasMaxLength(16);
            e.Property(x => x.Scheme).HasMaxLength(32);
            e.Property(x => x.TimeZoneId).HasMaxLength(100);
        });
    }

    /// <summary>Stores string lists as a JSON array in one text column, the same on every database.</summary>
    private static class ListConverter
    {
        public static readonly Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<List<string>, string> Instance = new(
            v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
            v => string.IsNullOrEmpty(v) ? new List<string>() : JsonSerializer.Deserialize<List<string>>(v, (JsonSerializerOptions?)null) ?? new List<string>());

        public static readonly ValueComparer<List<string>> Comparer = new(
            (a, b) => (a ?? new List<string>()).SequenceEqual(b ?? new List<string>()),
            v => v.Aggregate(0, (h, s) => HashCode.Combine(h, s.GetHashCode())),
            v => v.ToList());
    }

    private static class RulesConverter
    {
        public static readonly Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<List<RoleRule>, string> Instance = new(
            v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
            v => string.IsNullOrEmpty(v) ? new List<RoleRule>() : JsonSerializer.Deserialize<List<RoleRule>>(v, (JsonSerializerOptions?)null) ?? new List<RoleRule>());

        public static readonly ValueComparer<List<RoleRule>> Comparer = new(
            (a, b) => JsonSerializer.Serialize(a, (JsonSerializerOptions?)null) == JsonSerializer.Serialize(b, (JsonSerializerOptions?)null),
            v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null).GetHashCode(),
            v => v.Select(r => new RoleRule { Pattern = r.Pattern, Permissions = r.Permissions }).ToList());
    }
}
