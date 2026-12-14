using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Persistence;
using Muhaasib.Infrastructure.Tenancy;

namespace Muhaasib.IntegrationTests.Tenancy;

[Collection("postgres")]
public class TenantResolverTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly MuhaasibDbContext _dbContext;
    private readonly TenantResolver _resolver;
    private Guid _apexTenantId;
    private readonly List<Guid> _createdTenantIds = new();

    public TenantResolverTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(fixture.OwnerConnectionString)
            .Options;

        _dbContext = new MuhaasibDbContext(options, new NullAccessScope());

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Tenancy:BaseDomains:0"] = "pos.muhaasib.io",
                ["Tenancy:BaseDomains:1"] = "localhost"
            })
            .Build();

        _resolver = new TenantResolver(_dbContext, config);
    }

    public async Task InitializeAsync()
    {
        var existing = await _dbContext.Tenants.FirstOrDefaultAsync(t => t.Subdomain == "apex");
        if (existing is null)
        {
            var tenant = Tenant.Create("Apex Retail", subdomain: "apex");
            _dbContext.Tenants.Add(tenant);
            await _dbContext.SaveChangesAsync();
            _apexTenantId = tenant.Id;
            _createdTenantIds.Add(tenant.Id);
        }
        else
        {
            _apexTenantId = existing.Id;
        }
    }

    public async Task DisposeAsync()
    {
        _dbContext.ChangeTracker.Clear();

        if (_createdTenantIds.Count > 0)
        {
            await using var conn = new Npgsql.NpgsqlConnection(_fixture.OwnerConnectionString);
            await conn.OpenAsync();
            await using var cmd = new Npgsql.NpgsqlCommand(
                "DELETE FROM tenants WHERE id = ANY(@ids);", conn);
            cmd.Parameters.AddWithValue("ids", _createdTenantIds.ToArray());
            await cmd.ExecuteNonQueryAsync();
        }

        await _dbContext.DisposeAsync();
    }

    [Theory]
    [InlineData("apex.pos.muhaasib.io")]
    [InlineData("apex.localhost:4200")]
    public async Task ResolveFromHostAsync_ValidHost_ReturnsTenantProfile(string host)
    {
        var profile = await _resolver.ResolveFromHostAsync(host);

        profile.Should().NotBeNull();
        profile!.TenantId.Should().Be(_apexTenantId);
        profile.Subdomain.Should().Be("apex");
        profile.Name.Should().Be("Apex Retail");
        profile.IsActive.Should().BeTrue();
    }

    [Theory]
    [InlineData("unknown.pos.muhaasib.io")]
    [InlineData("pos.muhaasib.io")]
    [InlineData("localhost")]
    [InlineData("evil.com")]
    [InlineData("")]
    [InlineData(null)]
    public async Task ResolveFromHostAsync_InvalidOrUnknownHost_ReturnsNull(string? host)
    {
        var profile = await _resolver.ResolveFromHostAsync(host!);
        profile.Should().BeNull();
    }

    [Fact]
    public async Task ResolveByIdAsync_ExistingId_ReturnsProfile()
    {
        var profile = await _resolver.ResolveByIdAsync(_apexTenantId);

        profile.Should().NotBeNull();
        profile!.Subdomain.Should().Be("apex");
        profile.TenantId.Should().Be(_apexTenantId);
    }

    [Fact]
    public async Task ResolveByIdAsync_NonExistentId_ReturnsNull()
    {
        var profile = await _resolver.ResolveByIdAsync(Guid.NewGuid());
        profile.Should().BeNull();
    }

    [Fact]
    public async Task ResolveActiveBusinessAsync_WithActiveAndDeactivatedTenants_ReturnsActiveBusiness()
    {
        var archived = Tenant.Create("Archived Shop", subdomain: "arch-" + Guid.NewGuid().ToString("N")[..8]);
        archived.Deactivate();
        _dbContext.Tenants.Add(archived);
        await _dbContext.SaveChangesAsync();
        _createdTenantIds.Add(archived.Id);

        var profile = await _resolver.ResolveActiveBusinessAsync();

        profile.Should().NotBeNull();
        profile!.TenantId.Should().Be(_apexTenantId);
        profile.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task SingleBusinessPartialUniqueIndex_RejectsSecondActiveTenant()
    {
        var secondActive = Tenant.Create("Second Active Shop", subdomain: "sec-" + Guid.NewGuid().ToString("N")[..8]);
        _dbContext.Tenants.Add(secondActive);

        var act = async () => await _dbContext.SaveChangesAsync();

        var ex = await act.Should().ThrowAsync<DbUpdateException>();
        ex.Which.InnerException.Should().BeOfType<Npgsql.PostgresException>()
            .Which.SqlState.Should().Be("23505");

        _dbContext.Entry(secondActive).State = EntityState.Detached;
    }
}
