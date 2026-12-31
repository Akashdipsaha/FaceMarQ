using FaceMarq.Data;
using FaceMarq.Setup;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace FaceMarq.Tests;

public sealed class MigrationTests
{
    /// <summary>An update that does not start goes back to the version before, which then runs on the new database.</summary>
    [Fact]
    public void Later_migrations_only_add()
    {
        using var db = new Db(new DbContextOptionsBuilder<Db>().UseNpgsql("Host=nowhere").Options);
        var all = db.GetService<IMigrationsAssembly>();
        foreach (var (id, type) in all.Migrations.OrderBy(m => m.Key).Skip(1))
            foreach (var step in all.CreateMigration(type, "Npgsql.EntityFrameworkCore.PostgreSQL").UpOperations)
                Assert.False(step is DropColumnOperation or DropTableOperation or RenameColumnOperation or RenameTableOperation or AlterColumnOperation { IsNullable: false }
                    or AddColumnOperation { IsNullable: false, DefaultValue: null, DefaultValueSql: null, ComputedColumnSql: null }, $"{id}: {step.GetType().Name} breaks the version before");
    }

    [Theory]
    [InlineData("1.0.10", "1.0.9", true)]
    [InlineData("1.0.9", "1.0.10", false)]
    [InlineData("1.0.9", "1.0.9", false)]
    [InlineData("1.0.9", "", true)]
    [InlineData("../../x", "1.0.9", false)]
    [InlineData("1.0.9\n", "1.0.8", false)]
    [InlineData(null, "1.0.8", false)]
    public void Only_a_higher_number_is_newer(string? a, string b, bool newer) => Assert.Equal(newer, Updates.Newer(a, b));
}
