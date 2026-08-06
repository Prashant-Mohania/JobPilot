using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using JobPilot.Abstractions.Models;

namespace JobPilot.Core.Security;

public class JobPilotDbContext : DbContext
{
    public DbSet<JobPilotUser> Users => Set<JobPilotUser>();
    public DbSet<JobPilotRoleDefinition> Roles => Set<JobPilotRoleDefinition>();
    public DbSet<JobPilotUserRoleAssignment> UserAssignments => Set<JobPilotUserRoleAssignment>();
    public DbSet<JobGroupInfo> JobGroups => Set<JobGroupInfo>();
    public DbSet<JobPilotApiKey> ApiKeys => Set<JobPilotApiKey>();

    public JobPilotDbContext(DbContextOptions<JobPilotDbContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        
        modelBuilder.Entity<JobPilotUser>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.AllowedJobGroupIds)
                .HasConversion(
                    v => string.Join(',', v),
                    v => v.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList()
                );
            entity.Property(e => e.AllowedFunctions)
                .HasConversion(
                    v => string.Join(',', v),
                    v => v.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList()
                );
        });

        modelBuilder.Entity<JobPilotRoleDefinition>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.AllowedJobGroupIds)
                .HasConversion(
                    v => string.Join(',', v),
                    v => v.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList()
                );
            entity.Property(e => e.ResourcePermissions)
                .HasConversion(
                    v => System.Text.Json.JsonSerializer.Serialize(v, System.Text.Json.JsonSerializerOptions.Default),
                    v => System.Text.Json.JsonSerializer.Deserialize<List<JobResourcePermissionRule>>(v, System.Text.Json.JsonSerializerOptions.Default) ?? new List<JobResourcePermissionRule>()
                );
        });

        modelBuilder.Entity<JobPilotUserRoleAssignment>(entity =>
        {
            entity.HasKey(e => e.UserPrincipalName);
            entity.Property(e => e.AssignedRoleIds)
                .HasConversion(
                    v => string.Join(',', v),
                    v => v.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList()
                );
        });

        modelBuilder.Entity<JobGroupInfo>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Functions)
                .HasConversion(
                    v => string.Join(',', v),
                    v => v.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList()
                );
        });

        modelBuilder.Entity<JobPilotApiKey>(entity =>
        {
            entity.HasKey(e => e.Key);
            entity.Property(e => e.AllowedJobGroupIds)
                .HasConversion(
                    v => string.Join(',', v),
                    v => v.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList()
                );
        });
    }
}
