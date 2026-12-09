// ---------------------------------------------------------------------------------------------
// SAMPLE: reading the same data from a database with Entity Framework Core.
//
// This file is compiled only when the USE_EF_CORE symbol is defined, so the sample keeps working
// with the JSON files out of the box. To switch to a database:
//
//   1. dotnet add package Microsoft.EntityFrameworkCore.SqlServer      (or .Npgsql / .Sqlite)
//   2. Add <DefineConstants>$(DefineConstants);USE_EF_CORE</DefineConstants> to BackendApi.csproj
//   3. Add a connection string (env var ConnectionStrings__AppDb), e.g.
//        Server=sql;Database=SampleDb;User Id=...;Password=<from secret store>;TrustServerCertificate=True
//   4. In Program.cs replace the JsonRecordRepository registration with:
//        builder.Services.AddDbContext<AppDbContext>(o =>
//            o.UseSqlServer(builder.Configuration.GetConnectionString("AppDb")));
//        builder.Services.AddScoped<IRecordRepository, EfRecordRepository>();
//   5. Create the schema:  dotnet ef migrations add Init && dotnet ef database update
//
// The same pattern applies to users / groups / permissions (RBAC tables) - see the
// commented entities at the bottom of this file.
// ---------------------------------------------------------------------------------------------
#if USE_EF_CORE
using Microsoft.EntityFrameworkCore;

namespace BackendApi.Data;

public class RecordEntity
{
    public string Id { get; set; } = default!;          // "P-100"
    public string Name { get; set; } = default!;
    public string Category { get; set; } = default!;
    public decimal UnitPrice { get; set; }
    public string Currency { get; set; } = "USD";
    public int InStock { get; set; }
}

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<RecordEntity> Records => Set<RecordEntity>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<RecordEntity>(e =>
        {
            e.ToTable("Records");
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.UnitPrice).HasPrecision(18, 2);
            e.HasIndex(x => x.Category);
        });
    }
}

public sealed class EfRecordRepository(AppDbContext db) : IRecordRepository
{
    public async Task<IReadOnlyList<RecordItem>> ListAsync(string? category, string? search, CancellationToken ct = default)
    {
        // AsNoTracking: read-only query, no change tracking overhead.
        var q = db.Records.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(category))
            q = q.Where(r => r.Category == category);

        // EF Core translates this to a parameterized LIKE - never build SQL strings by hand.
        if (!string.IsNullOrWhiteSpace(search))
            q = q.Where(r => EF.Functions.Like(r.Name, $"%{search}%"));

        return await q
            .OrderBy(r => r.Id)
            .Take(100)                                   // always bound result sets
            .Select(r => new RecordItem(r.Id, r.Name, r.Category, r.UnitPrice, r.Currency, r.InStock))
            .ToListAsync(ct);
    }

    public Task<RecordItem?> GetAsync(string id, CancellationToken ct = default) =>
        db.Records.AsNoTracking()
            .Where(r => r.Id == id)
            .Select(r => new RecordItem(r.Id, r.Name, r.Category, r.UnitPrice, r.Currency, r.InStock))
            .FirstOrDefaultAsync(ct);
}

// RBAC tables (optional) - replace users.json / groups.json / permissions.json:
//
// public class UserEntity       { public string Username { get; set; } = default!; public string DisplayName { get; set; } = default!;
//                                 public List<GroupEntity> Groups { get; set; } = []; }
// public class GroupEntity      { public string Name { get; set; } = default!;
//                                 public List<PermissionEntity> Permissions { get; set; } = []; public List<UserEntity> Users { get; set; } = []; }
// public class PermissionEntity { public string Name { get; set; } = default!; public string Description { get; set; } = default!; }
//
// Resolving a user's permissions is then a single query:
//   var perms = await db.Users.Where(u => u.Username == username)
//                 .SelectMany(u => u.Groups).SelectMany(g => g.Permissions)
//                 .Select(p => p.Name).Distinct().ToListAsync(ct);
#endif
