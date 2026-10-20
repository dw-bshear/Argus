using Argus.Web.Domain;
using Microsoft.EntityFrameworkCore;

namespace Argus.Web.Data;

public sealed class ArgusDbContext : DbContext
{
    public ArgusDbContext(DbContextOptions<ArgusDbContext> options) : base(options)
    {
    }

    public DbSet<SolarWindsNodeEntity> SolarWindsNodes => Set<SolarWindsNodeEntity>();
    public DbSet<ArgusLocationEntity> Locations => Set<ArgusLocationEntity>();
    public DbSet<NodeLocationAssignmentEntity> NodeLocationAssignments => Set<NodeLocationAssignmentEntity>();
    public DbSet<NodeAnnotationEntity> NodeAnnotations => Set<NodeAnnotationEntity>();
    public DbSet<ArgusUserEntity> Users => Set<ArgusUserEntity>();
    public DbSet<ArgusRoleEntity> Roles => Set<ArgusRoleEntity>();
    public DbSet<ArgusSettingEntity> Settings => Set<ArgusSettingEntity>();
    public DbSet<SyncRunEntity> SyncRuns => Set<SyncRunEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SolarWindsNodeEntity>(entity =>
        {
            entity.HasKey(node => node.SolarWindsNodeId);
            entity.Property(node => node.SolarWindsNodeId).ValueGeneratedNever();
            entity.Property(node => node.Caption).HasMaxLength(256).IsRequired();
            entity.Property(node => node.IpAddress).HasMaxLength(64).IsRequired();
            entity.Property(node => node.Vendor).HasMaxLength(128);
            entity.Property(node => node.MachineType).HasMaxLength(256);
            entity.Property(node => node.Status).HasConversion<int>();
        });

        modelBuilder.Entity<ArgusLocationEntity>(entity =>
        {
            entity.HasKey(location => location.Id);
            entity.Property(location => location.Name).HasMaxLength(160).IsRequired();
            entity.HasIndex(location => location.Name).IsUnique();
            entity.Property(location => location.Description).HasMaxLength(512);
            entity.Property(location => location.Latitude).HasPrecision(9, 6);
            entity.Property(location => location.Longitude).HasPrecision(9, 6);
        });

        modelBuilder.Entity<NodeLocationAssignmentEntity>(entity =>
        {
            entity.HasKey(assignment => assignment.Id);
            entity.HasIndex(assignment => assignment.SolarWindsNodeId).IsUnique();
            entity.HasOne(assignment => assignment.Node)
                .WithMany()
                .HasForeignKey(assignment => assignment.SolarWindsNodeId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(assignment => assignment.Location)
                .WithMany(location => location.Assignments)
                .HasForeignKey(assignment => assignment.LocationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<NodeAnnotationEntity>(entity =>
        {
            entity.HasKey(annotation => annotation.SolarWindsNodeId);
            entity.Property(annotation => annotation.FriendlyName).HasMaxLength(256);
            entity.Property(annotation => annotation.Notes).HasMaxLength(2000);
            entity.HasOne(annotation => annotation.Node)
                .WithOne()
                .HasForeignKey<NodeAnnotationEntity>(annotation => annotation.SolarWindsNodeId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ArgusRoleEntity>(entity =>
        {
            entity.HasKey(role => role.Id);
            entity.Property(role => role.Id).ValueGeneratedNever();
            entity.Property(role => role.Name).HasMaxLength(80).IsRequired();
            entity.HasIndex(role => role.Name).IsUnique();
        });

        modelBuilder.Entity<ArgusUserEntity>(entity =>
        {
            entity.HasKey(user => user.Id);
            entity.Property(user => user.UserKey).HasMaxLength(256).IsRequired();
            entity.Property(user => user.DisplayName).HasMaxLength(256).IsRequired();
            entity.Property(user => user.Email).HasMaxLength(256);
            entity.HasIndex(user => user.UserKey).IsUnique();
            entity.Property(user => user.NormalizedUsername).HasMaxLength(256).IsRequired();
            entity.HasIndex(user => user.NormalizedUsername).IsUnique();
            entity.Property(user => user.Source).HasMaxLength(32).IsRequired();
            entity.Property(user => user.PasswordHash).HasMaxLength(1024);
            entity.Property(user => user.SecurityStamp).HasMaxLength(64).IsConcurrencyToken();
            entity.Property(user => user.DirectorySourceId).HasMaxLength(64);
            entity.Property(user => user.DirectoryObjectId).HasMaxLength(256);
            entity.Property(user => user.DirectoryDn).HasMaxLength(2048);
            entity.Property(user => user.DirectoryUpn).HasMaxLength(256);
            entity.HasIndex(user => new { user.DirectorySourceId, user.DirectoryObjectId }).IsUnique().HasFilter("[DirectorySourceId] IS NOT NULL AND [DirectoryObjectId] IS NOT NULL");
            entity.HasOne(user => user.Role)
                .WithMany(role => role.Users)
                .HasForeignKey(user => user.RoleId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ArgusSettingEntity>(entity =>
        {
            entity.HasKey(setting => setting.Key);
            entity.Property(setting => setting.Key).HasMaxLength(160);
            entity.Property(setting => setting.Value).HasMaxLength(4000).IsRequired();
            entity.Property(setting => setting.Description).HasMaxLength(512);
        });

        modelBuilder.Entity<SyncRunEntity>(entity =>
        {
            entity.HasKey(run => run.Id);
            entity.Property(run => run.Source).HasMaxLength(80).IsRequired();
            entity.Property(run => run.Status).HasMaxLength(80).IsRequired();
            entity.Property(run => run.Message).HasMaxLength(2000);
        });
    }
}

public sealed class SolarWindsNodeEntity
{
    public int SolarWindsNodeId { get; set; }
    public string Caption { get; set; } = string.Empty;
    public string IpAddress { get; set; } = string.Empty;
    public NodeStatus Status { get; set; }
    public string? Vendor { get; set; }
    public string? MachineType { get; set; }
    public DateTimeOffset? LastPolledUtc { get; set; }
    public DateTimeOffset LastImportedUtc { get; set; }
}

public sealed class ArgusLocationEntity
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal Latitude { get; set; }
    public decimal Longitude { get; set; }
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
    public ICollection<NodeLocationAssignmentEntity> Assignments { get; } = new List<NodeLocationAssignmentEntity>();
}

public sealed class NodeLocationAssignmentEntity
{
    public int Id { get; set; }
    public int SolarWindsNodeId { get; set; }
    public SolarWindsNodeEntity Node { get; set; } = null!;
    public int LocationId { get; set; }
    public ArgusLocationEntity Location { get; set; } = null!;
    public string AssignmentMethod { get; set; } = "Manual";
    public DateTimeOffset AssignedUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class NodeAnnotationEntity
{
    public int SolarWindsNodeId { get; set; }
    public SolarWindsNodeEntity Node { get; set; } = null!;
    public string? FriendlyName { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class ArgusRoleEntity
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool CanManageLocations { get; set; }
    public bool CanManageSettings { get; set; }
    public ICollection<ArgusUserEntity> Users { get; } = new List<ArgusUserEntity>();
}

public sealed class ArgusUserEntity
{
    public int Id { get; set; }
    public string UserKey { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public bool IsActive { get; set; } = true;
    public int RoleId { get; set; }
    public ArgusRoleEntity Role { get; set; } = null!;
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public string NormalizedUsername { get; set; } = string.Empty;
    public string Source { get; set; } = "Local";
    public string? PasswordHash { get; set; }
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");
    public int FailedLoginCount { get; set; }
    public DateTimeOffset? LockoutUntilUtc { get; set; }
    public string? DirectorySourceId { get; set; }
    public string? DirectoryObjectId { get; set; }
    public string? DirectoryDn { get; set; }
    public string? DirectoryUpn { get; set; }
    public bool DirectoryDisabled { get; set; }
}

public sealed class ArgusSettingEntity
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

public sealed class SyncRunEntity
{
    public int Id { get; set; }
    public string Source { get; set; } = "SolarWinds";
    public string Status { get; set; } = "Pending";
    public string? Message { get; set; }
    public int ImportedNodeCount { get; set; }
    public DateTimeOffset StartedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? FinishedUtc { get; set; }
}

public static class ArgusSettingKeys
{
    public const string MapInitialZoom = "Map:InitialZoom";
    public const string MapMaximumZoom = "Map:MaximumZoom";
    public const string MapLocationFocusZoom = "Map:LocationFocusZoom";
    public const string SolarWindsEndpoint = "SolarWinds:Endpoint";
    public const string SolarWindsWebConsoleUrl = "SolarWinds:WebConsoleUrl";
    public const string SolarWindsPollIntervalSeconds = "SolarWinds:PollIntervalSeconds";
}
