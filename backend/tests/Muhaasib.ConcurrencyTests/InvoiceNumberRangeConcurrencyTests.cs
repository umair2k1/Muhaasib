using System.Collections.Concurrent;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Muhaasib.Application.Abstractions;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Persistence;
using Muhaasib.Infrastructure.Sales;
using Muhaasib.IntegrationTests;

namespace Muhaasib.ConcurrencyTests;

[Collection("postgres")]
public class InvoiceNumberRangeConcurrencyTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();

    public InvoiceNumberRangeConcurrencyTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync()
    {
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        var tenant = Tenant.Create("Range Seq Tenant", subdomain: "rng-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branch = Branch.Create(_tenantId, "R01", "Range Branch");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branch, _branchId);
        db.Branches.Add(branch);

        await db.SaveChangesAsync();
        await _fixture.ApplyPostMigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            DELETE FROM invoice_number_ranges WHERE tenant_id = @t;
            DELETE FROM invoice_sequences WHERE tenant_id = @t;
            DELETE FROM branches WHERE tenant_id = @t;
            DELETE FROM tenants WHERE id = @t;";
        cmd.Parameters.AddWithValue("t", _tenantId);
        await cmd.ExecuteNonQueryAsync();
    }

    private sealed class TestAccessScope : IAccessScope
    {
        public Guid TenantId { get; init; }
        public bool HasTenantContext => TenantId != Guid.Empty;
        public Guid UserId { get; init; } = Guid.NewGuid();
        public IReadOnlySet<Guid> BranchIds { get; init; } = new HashSet<Guid>();
        public bool AllBranches => true;
        public IReadOnlySet<string> Permissions => new HashSet<string>();
        public int TokenVersion => 1;
        public bool IsAuthenticated => true;

        public bool HasBranchAccess(Guid branchId) => true;
        public bool HasPermission(string permissionCode) => true;
        public void UseAnonymousTenant(Guid tenantId) { }
        public void UseSystemContext(Guid tenantId) { }
    }

    private MuhaasibDbContext CreateAppDbContext()
    {
        var scope = new TestAccessScope
        {
            TenantId = _tenantId,
            BranchIds = new HashSet<Guid> { _branchId }
        };
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.AppConnectionString)
            .AddInterceptors(new RlsSessionInterceptor(scope))
            .Options;
        return new MuhaasibDbContext(options, scope);
    }

    [Fact]
    public async Task ConcurrentBlockAllocationsAndOnlineIncrements_ShouldProduceDisjointRule46bNumbers()
    {
        const int devices = 10;
        const int blockSize = 50;
        const int onlineBills = 25;
        var seriesKey = "FY26-27";
        var allocatedNumbers = new ConcurrentBag<string>();

        var deviceTasks = Enumerable.Range(0, devices).Select(async _ =>
        {
            await using var db = CreateAppDbContext();
            await using var tx = await db.Database.BeginTransactionAsync();
            var allocator = new InvoiceSequenceAllocator(db);
            var block = await allocator.AllocateBlockAsync(_tenantId, _branchId, seriesKey, blockSize, CancellationToken.None);
            await tx.CommitAsync();

            for (var seq = block.RangeStart; seq <= block.RangeEnd; seq++)
            {
                allocatedNumbers.Add(InvoiceNumberFormatter.FormatFyConsecutive("R01", "26-27", seq));
            }
        });

        var onlineTasks = Enumerable.Range(0, onlineBills).Select(async _ =>
        {
            await using var db = CreateAppDbContext();
            await using var tx = await db.Database.BeginTransactionAsync();
            var allocator = new InvoiceSequenceAllocator(db);
            var seq = await allocator.AllocateNextAsync(_tenantId, _branchId, seriesKey, CancellationToken.None);
            await tx.CommitAsync();

            allocatedNumbers.Add(InvoiceNumberFormatter.FormatFyConsecutive("R01", "26-27", seq));
        });

        await Task.WhenAll(deviceTasks.Concat(onlineTasks));

        var expectedCount = devices * blockSize + onlineBills;
        allocatedNumbers.Should().HaveCount(expectedCount);
        allocatedNumbers.Distinct(StringComparer.Ordinal).Should().HaveCount(expectedCount);
        allocatedNumbers.Should().OnlyContain(n => n.Length <= 16);
    }
}
