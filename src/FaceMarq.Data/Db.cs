using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using FaceMarq.Core.Attendance;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace FaceMarq.Data;

/// <summary>Who is changing something, for the audit trail.</summary>
public sealed record Actor(int? UserId, string Name, string? Address = null)
{
    public static readonly Actor System = new(null, "FaceMarQ");
}

/// <remarks>
/// Local clock times are <see cref="DateTime"/>, moments are <see cref="DateTimeOffset"/>. Every query about people,
/// punches, days or terminals is limited to <see cref="VisibleUnits"/> by itself, so a page cannot forget to check.
/// </remarks>
public sealed class Db(DbContextOptions<Db> options) : DbContext(options)
{
    /// <summary>Units the signed-in user may see. Null means all of them, which is what background work uses.</summary>
    public int[]? VisibleUnits { get; set; }
    public Actor Actor { get; set; } = Actor.System;

    public DbSet<UnitType> UnitTypes => Set<UnitType>();
    public DbSet<Contact> Contacts => Set<Contact>();
    public DbSet<Unit> Units => Set<Unit>();
    public DbSet<UnitTerminal> UnitTerminals => Set<UnitTerminal>();
    public DbSet<ListItem> ListItems => Set<ListItem>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<EmployeePrivate> EmployeePrivates => Set<EmployeePrivate>();
    public DbSet<WorkRule> WorkRules => Set<WorkRule>();
    public DbSet<EmployeeUnit> EmployeeUnits => Set<EmployeeUnit>();
    public DbSet<Leaving> Leavings => Set<Leaving>();
    public DbSet<EmployeeDocument> EmployeeDocuments => Set<EmployeeDocument>();
    public DbSet<Face> Faces => Set<Face>();
    public DbSet<DeviceTemplate> DeviceTemplates => Set<DeviceTemplate>();
    public DbSet<Consent> Consents => Set<Consent>();
    public DbSet<StoredFile> StoredFiles => Set<StoredFile>();
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<AutoGroup> AutoGroups => Set<AutoGroup>();
    public DbSet<RosterDay> RosterDays => Set<RosterDay>();
    public DbSet<HolidayGroup> HolidayGroups => Set<HolidayGroup>();
    public DbSet<Holiday> Holidays => Set<Holiday>();
    public DbSet<OvertimeRange> OvertimeRanges => Set<OvertimeRange>();
    public DbSet<Punch> Punches => Set<Punch>();
    public DbSet<PunchIssue> PunchIssues => Set<PunchIssue>();
    public DbSet<Correction> Corrections => Set<Correction>();
    public DbSet<Day> Days => Set<Day>();
    public DbSet<LeaveType> LeaveTypes => Set<LeaveType>();
    public DbSet<LeaveGrant> LeaveGrants => Set<LeaveGrant>();
    public DbSet<Request> Requests => Set<Request>();
    public DbSet<DayAllowance> DayAllowances => Set<DayAllowance>();
    public DbSet<Approver> Approvers => Set<Approver>();
    public DbSet<MonthLock> MonthLocks => Set<MonthLock>();
    public DbSet<Terminal> Terminals => Set<Terminal>();
    public DbSet<TerminalPerson> TerminalPeople => Set<TerminalPerson>();
    public DbSet<TerminalJob> TerminalJobs => Set<TerminalJob>();
    public DbSet<UnknownTerminal> UnknownTerminals => Set<UnknownTerminal>();
    public DbSet<SharingGroup> SharingGroups => Set<SharingGroup>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<SignIn> SignIns => Set<SignIn>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<Alert> Alerts => Set<Alert>();
    public DbSet<ReportSchedule> ReportSchedules => Set<ReportSchedule>();
    public DbSet<TaskRun> TaskRuns => Set<TaskRun>();
    public DbSet<OldLink> OldLinks => Set<OldLink>();

    protected override void ConfigureConventions(ModelConfigurationBuilder c)
    {
        c.Properties<DateTime>().HaveColumnType("timestamp without time zone");
        c.Properties<Enum>().HaveConversion<string>().HaveMaxLength(24);
        c.Properties<decimal>().HavePrecision(8, 2);
    }

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<Unit>(e => { e.HasIndex(x => x.Code).IsUnique(); e.HasOne(x => x.Parent).WithMany().OnDelete(DeleteBehavior.Restrict); });
        m.Entity<UnitTerminal>().HasKey(x => new { x.UnitId, x.TerminalId });
        m.Entity<ListItem>(e => { e.HasIndex(x => new { x.Kind, x.Code }).IsUnique(); e.HasIndex(x => new { x.Kind, x.Name }).IsUnique(); });

        m.Entity<Employee>(e =>
        {
            e.HasIndex(x => x.EmpNo).IsUnique();
            e.HasIndex(x => x.DeviceNo).IsUnique();
            e.HasIndex(x => x.CardNo).IsUnique();
            e.HasOne(x => x.Unit).WithMany().OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Private).WithOne().HasForeignKey<EmployeePrivate>(x => x.EmployeeId);
            e.HasMany(x => x.Rules).WithOne().HasForeignKey(x => x.EmployeeId);
            e.HasMany(x => x.Units).WithOne().HasForeignKey(x => x.EmployeeId);
        });
        m.Entity<EmployeePrivate>(e => { e.HasKey(x => x.EmployeeId); e.HasIndex(x => x.AadhaarHash); });
        m.Entity<WorkRule>().HasKey(x => new { x.EmployeeId, x.Since });
        m.Entity<EmployeeUnit>().HasKey(x => new { x.EmployeeId, x.Since });
        m.Entity<StoredFile>().Property(x => x.Id).ValueGeneratedNever();

        m.Entity<Shift>().HasIndex(x => x.Code).IsUnique();
        m.Entity<AutoGroup>(e =>
        {
            e.HasMany(x => x.Windows).WithOne().HasForeignKey(x => x.GroupId);
            e.HasMany(x => x.Shifts).WithOne().HasForeignKey(x => x.GroupId);
            e.HasOne(x => x.DefaultShift).WithMany().OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<AutoShift>().HasKey(x => new { x.GroupId, x.ShiftId });
        m.Entity<RosterDay>().HasKey(x => new { x.EmployeeId, x.Date });
        m.Entity<HolidayGroup>().HasIndex(x => x.Name).IsUnique();
        m.Entity<Punch>(e =>
        {
            // a terminal that sends its memory again must not create a punch twice, nor bring a removed one back
            e.HasIndex(x => new { x.EmployeeId, x.At, x.TerminalId }).IsUnique().AreNullsDistinct(false);
            e.HasIndex(x => new { x.EmployeeId, x.Day });
            e.HasIndex(x => x.At);
            e.HasOne(x => x.Terminal).WithMany().OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<PunchIssue>().HasIndex(x => new { x.State, x.At });
        m.Entity<Correction>().HasIndex(x => new { x.EmployeeId, x.Date });
        m.Entity<Day>(e =>
        {
            e.HasKey(x => new { x.EmployeeId, x.Date });
            e.HasIndex(x => new { x.Date, x.UnitId });
            e.HasOne(x => x.Unit).WithMany().OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<LeaveType>().HasIndex(x => x.Code).IsUnique();
        m.Entity<DayAllowance>().HasKey(x => new { x.EmployeeId, x.Date, x.RequestId });
        m.Entity<Request>().HasIndex(x => new { x.State, x.EmployeeId });
        m.Entity<MonthLock>().HasIndex(x => new { x.UnitId, x.Month }).IsUnique();

        m.Entity<Terminal>(e => { e.HasIndex(x => x.Serial).IsUnique(); e.HasOne(x => x.Unit).WithMany().OnDelete(DeleteBehavior.Restrict); });
        m.Entity<TerminalPerson>().HasKey(x => new { x.TerminalId, x.EmployeeId });
        m.Entity<TerminalJob>().HasIndex(x => new { x.TerminalId, x.State, x.Id });
        m.Entity<UnknownTerminal>().HasKey(x => x.Serial);
        m.Entity<SharingGroup>().HasMany(x => x.Units).WithMany().UsingEntity("sharing_group_units");

        m.Entity<User>(e =>
        {
            e.HasIndex(x => x.Name).IsUnique();
            e.HasIndex(x => x.EmployeeId).IsUnique();
            e.HasOne(x => x.Role).WithMany().OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Units).WithOne().HasForeignKey(x => x.UserId);
        });
        m.Entity<Role>().HasIndex(x => x.Name).IsUnique();
        m.Entity<UserUnit>().HasKey(x => new { x.UserId, x.UnitId });
        m.Entity<AuditEntry>(e => { e.HasIndex(x => x.At); e.HasIndex(x => new { x.Entity, x.EntityId }); e.Property(x => x.Changes).HasColumnType("jsonb"); });
        m.Entity<Setting>().HasKey(x => x.Key);
        m.Entity<Alert>().HasIndex(x => x.Key).IsUnique().HasFilter("resolved_at is null");
        m.Entity<OldLink>().HasKey(x => new { x.Kind, x.OldId });

        // who may see what
        Limit<Unit>(m, x => VisibleUnits == null || VisibleUnits.Contains(x.Id));
        Limit<Employee>(m, x => VisibleUnits == null || VisibleUnits.Contains(x.UnitId));
        Limit<Day>(m, x => VisibleUnits == null || VisibleUnits.Contains(x.UnitId));
        Limit<Punch>(m, x => VisibleUnits == null || VisibleUnits.Contains(x.Employee!.UnitId));
        Limit<Correction>(m, x => VisibleUnits == null || VisibleUnits.Contains(x.Employee!.UnitId));
        Limit<Request>(m, x => VisibleUnits == null || VisibleUnits.Contains(x.Employee!.UnitId));
        Limit<RosterDay>(m, x => VisibleUnits == null || VisibleUnits.Contains(x.Employee!.UnitId));
        Limit<Leaving>(m, x => VisibleUnits == null || VisibleUnits.Contains(x.Employee!.UnitId));
        Limit<EmployeeDocument>(m, x => VisibleUnits == null || VisibleUnits.Contains(x.Employee!.UnitId));
        Limit<Face>(m, x => VisibleUnits == null || VisibleUnits.Contains(x.Employee!.UnitId));
        Limit<DeviceTemplate>(m, x => VisibleUnits == null || VisibleUnits.Contains(x.Employee!.UnitId));
        Limit<LeaveGrant>(m, x => VisibleUnits == null || VisibleUnits.Contains(x.Employee!.UnitId));
        // a terminal of another unit is visible when people of an own unit are meant to punch on it
        Limit<Terminal>(m, x => VisibleUnits == null || VisibleUnits.Contains(x.UnitId) || UnitTerminals.Any(u => u.TerminalId == x.Id && VisibleUnits.Contains(u.UnitId)));
        Limit<TerminalJob>(m, x => VisibleUnits == null || VisibleUnits.Contains(x.Terminal!.UnitId));
        Limit<TerminalPerson>(m, x => VisibleUnits == null || VisibleUnits.Contains(x.Employee!.UnitId));
        Limit<PunchIssue>(m, x => VisibleUnits == null || (x.EmployeeId != null ? VisibleUnits.Contains(x.Employee!.UnitId) : VisibleUnits.Contains(x.Terminal!.UnitId)));
        Limit<Alert>(m, x => VisibleUnits == null || x.UnitId == null || VisibleUnits.Contains(x.UnitId.Value));
        Limit<MonthLock>(m, x => VisibleUnits == null || VisibleUnits.Contains(x.UnitId));

        var text = new ValueConverter<string, string>(v => Vault.Seal(v), v => Vault.Unseal(v));
        var bytes = new ValueConverter<byte[], byte[]>(v => Vault.Seal((ReadOnlySpan<byte>)v), v => Vault.Unseal((ReadOnlySpan<byte>)v));
        foreach (var p in m.Model.GetEntityTypes().SelectMany(t => t.GetProperties()).Where(IsSealed))
            p.SetValueConverter(p.ClrType == typeof(string) ? text : bytes);
    }

    private static void Limit<T>(ModelBuilder m, Expression<Func<T, bool>> rule) where T : class => m.Entity<T>().HasQueryFilter("units", rule);
    private static bool IsSealed(Microsoft.EntityFrameworkCore.Metadata.IReadOnlyProperty p) => p.PropertyInfo?.GetCustomAttribute<SealedAttribute>() is not null;

    /// <summary>Notes something that is not a change of data, such as an export.</summary>
    public void Audit(string action, string entity, string title, object? id = null, object? details = null) => AuditEntries.Add(new AuditEntry
    {
        At = DateTimeOffset.UtcNow, UserId = Actor.UserId, UserName = Actor.Name, Address = Actor.Address, Action = action, Entity = entity,
        EntityId = id?.ToString(), Title = title.Length > 300 ? title[..300] : title, Changes = details is null ? null : JsonSerializer.Serialize(details),
    });

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancel = default)
    {
        ChangeTracker.DetectChanges();
        var changes = ChangeTracker.Entries<IAudited>().Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(e => (Entry: e, State: e.State, Fields: Fields(e))).Where(x => x.State != EntityState.Modified || x.Fields.Count > 0).ToList();
        if (changes.Count == 0) return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancel);

        await using var own = Database.CurrentTransaction is null ? await Database.BeginTransactionAsync(cancel) : null;
        var count = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancel);
        // new records only have their number after they were saved
        foreach (var (entry, state, fields) in changes)
            Audit(state switch { EntityState.Added => "Added", EntityState.Deleted => "Deleted", _ => "Changed" }, entry.Metadata.ClrType.Name, entry.Entity.Title,
                string.Join(',', entry.Metadata.FindPrimaryKey()!.Properties.Select(p => entry.Property(p.Name).CurrentValue)), fields.Count > 0 ? fields : null);
        await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancel);
        if (own is not null) await own.CommitAsync(cancel);
        return count;
    }

    private static Dictionary<string, object?[]> Fields(EntityEntry e)
    {
        Dictionary<string, object?[]> fields = [];
        foreach (var p in e.Properties)
        {
            if (p.Metadata.IsPrimaryKey() || p.Metadata.Name is "PasswordHash" or "PinHash" or "KeyHash" or "AadhaarHash" or "FailedCount" or "LockedUntil" or "LastSignIn" or "LastSeen" or "LastPunchAt" || p.Metadata.Name == "Address" && e.Entity is Terminal) continue;
            var (before, after) = (e.State == EntityState.Added ? null : p.OriginalValue, e.State == EntityState.Deleted ? null : p.CurrentValue);
            if (before is string[] a && after is string[] b ? a.SequenceEqual(b) : Equals(before, after)) continue;
            var hide = IsSealed(p.Metadata);
            fields[p.Metadata.Name] = [hide && before is not null ? "•••" : Plain(before), hide && after is not null ? "•••" : Plain(after)];
        }
        return fields;

        static object? Plain(object? v) => v is Enum ? v.ToString() : v;
    }
}

/// <summary>Lets "dotnet ef" build migrations without a running server.</summary>
public sealed class DbForMigrations : Microsoft.EntityFrameworkCore.Design.IDesignTimeDbContextFactory<Db>
{
    public Db CreateDbContext(string[] args) => new(Setup(new DbContextOptionsBuilder<Db>(), "Host=localhost;Database=none").Options);

    public static DbContextOptionsBuilder<Db> Setup(DbContextOptionsBuilder<Db> b, string connection)
    {
        b.UseNpgsql(connection).UseSnakeCaseNamingConvention();
        return b;
    }
}
