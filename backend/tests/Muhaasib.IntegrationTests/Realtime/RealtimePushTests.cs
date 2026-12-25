using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Approvals;
using Muhaasib.Application.Realtime;
using Muhaasib.Domain.Approvals;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.Sales;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;
using Muhaasib.Infrastructure.Realtime;
using Npgsql;

namespace Muhaasib.IntegrationTests.Realtime;

public class RealtimeEventHubUnitTests
{
    private sealed class FixedClock : IBusinessClock
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 23, 15, 0, 0, TimeSpan.Zero);
        public DateTimeOffset LocalNow => UtcNow;
        public DateOnly BusinessDate => DateOnly.FromDateTime(UtcNow.UtcDateTime);
        public TimeZoneInfo BusinessTimeZone => TimeZoneInfo.Utc;
        public (DateTimeOffset StartUtc, DateTimeOffset EndUtc) GetUtcDayWindow(DateOnly businessDate)
        {
            var start = new DateTimeOffset(businessDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            return (start, start.AddDays(1));
        }
    }

    private static RealtimeSubscriptionContext MakeContext(
        Guid tenantId,
        Guid userId,
        string deviceId,
        bool allBranches = true,
        IEnumerable<Guid>? allowedBranches = null,
        Guid? filterBranchId = null)
        => new(
            TenantId: tenantId,
            UserId: userId,
            DeviceId: deviceId,
            AllBranches: allBranches,
            AllowedBranchIds: new HashSet<Guid>(allowedBranches ?? Array.Empty<Guid>()),
            FilterBranchId: filterBranchId,
            TokenExpiresAt: null);

    [Fact]
    public void Publish_StrictlyIsolatesTenants_AndFiltersBranches()
    {
        var clock = new FixedClock();
        var hub = new RealtimeEventHub(clock);
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var branch1 = Guid.NewGuid();
        var branch2 = Guid.NewGuid();

        using var subA1 = hub.Subscribe(MakeContext(tenantA, Guid.NewGuid(), "dev-a1", allBranches: false, [branch1]), null, CancellationToken.None);
        using var subA2 = hub.Subscribe(MakeContext(tenantA, Guid.NewGuid(), "dev-a2", allBranches: false, [branch2]), null, CancellationToken.None);
        using var subB = hub.Subscribe(MakeContext(tenantB, Guid.NewGuid(), "dev-b", allBranches: true), null, CancellationToken.None);

        subA1.InitialEvent.Type.Should().Be(RealtimeEventTypes.Connected);
        subA1.InitialEvent.ResyncRequired.Should().BeTrue();

        hub.Publish(tenantA, [RealtimeEventScopes.Inventory, RealtimeEventScopes.Sales], branch1, "dev-a1", clock.UtcNow);
        hub.Publish(tenantA, [RealtimeEventScopes.Customers], branchId: null, "dev-a1", clock.UtcNow);

        subA1.Reader.TryRead(out var a1BranchEvt).Should().BeTrue();
        a1BranchEvt!.Scopes.Should().BeEquivalentTo([RealtimeEventScopes.Inventory, RealtimeEventScopes.Sales]);
        a1BranchEvt.BranchId.Should().Be(branch1);

        subA1.Reader.TryRead(out var a1TenantEvt).Should().BeTrue();
        a1TenantEvt!.Scopes.Should().BeEquivalentTo([RealtimeEventScopes.Customers]);

        // Restricted branch-2 worker must NOT receive branch-1 sale/inventory event, only tenant-wide customers hint.
        subA2.Reader.TryRead(out var a2Evt).Should().BeTrue();
        a2Evt!.Scopes.Should().BeEquivalentTo([RealtimeEventScopes.Customers]);
        subA2.Reader.TryRead(out _).Should().BeFalse();

        // Tenant B must receive ZERO events from Tenant A.
        subB.Reader.TryRead(out _).Should().BeFalse();
    }

    [Fact]
    public void Subscribe_WithLastEventId_ReplaysRecentEvents_AndFlagsResyncWhenMissingOrStaleOrFuture()
    {
        var clock = new FixedClock();
        var hub = new RealtimeEventHub(clock, bufferSize: 16, hubGeneration: "hub1");
        var tenantId = Guid.NewGuid();
        var ctx = MakeContext(tenantId, Guid.NewGuid(), "dev-1");

        using var initial = hub.Subscribe(ctx, null, CancellationToken.None);
        initial.InitialEvent.ResyncRequired.Should().BeTrue();
        initial.InitialEvent.EventId.Should().Be("hub1:0");

        hub.Publish(tenantId, [RealtimeEventScopes.Sales], null, "dev-a", clock.UtcNow);
        hub.Publish(tenantId, [RealtimeEventScopes.Inventory], null, "dev-a", clock.UtcNow);

        // Connected cursor MUST stay at client's accepted cursor ("hub1:1") while replay of "hub1:2" is pending.
        using var caughtUp = hub.Subscribe(ctx, "hub1:1", CancellationToken.None);
        caughtUp.InitialEvent.ResyncRequired.Should().BeFalse();
        caughtUp.InitialEvent.EventId.Should().Be("hub1:1");
        caughtUp.MissedEvents.Should().HaveCount(1);
        caughtUp.MissedEvents[0].EventId.Should().Be("hub1:2");
        caughtUp.MissedEvents[0].Scopes.Should().BeEquivalentTo([RealtimeEventScopes.Inventory]);

        // Mismatched hub generation (e.g., server restarted with same sequence number) must request full resync.
        using var wrongGen = hub.Subscribe(ctx, "oldhub:1", CancellationToken.None);
        wrongGen.InitialEvent.ResyncRequired.Should().BeTrue();
        wrongGen.MissedEvents.Should().BeEmpty();

        // Bare legacy numeric cursor without hub generation must request resync.
        using var bareCursor = hub.Subscribe(ctx, "1", CancellationToken.None);
        bareCursor.InitialEvent.ResyncRequired.Should().BeTrue();
        bareCursor.MissedEvents.Should().BeEmpty();

        // Future cursor must request full resync.
        using var future = hub.Subscribe(ctx, "hub1:999", CancellationToken.None);
        future.InitialEvent.ResyncRequired.Should().BeTrue();
        future.MissedEvents.Should().BeEmpty();

        // Overflow ring buffer (>16 events) so cursor "hub1:1" is evicted -> must request resync.
        for (int i = 0; i < 20; i++)
        {
            hub.Publish(tenantId, [RealtimeEventScopes.Customers], null, "dev-a", clock.UtcNow);
        }

        using var evicted = hub.Subscribe(ctx, "hub1:1", CancellationToken.None);
        evicted.InitialEvent.ResyncRequired.Should().BeTrue();
        evicted.MissedEvents.Should().BeEmpty();
    }

    [Fact]
    public void Publish_WhenSubscriberChannelOverflows_EmitsResyncWithoutBlocking()
    {
        var clock = new FixedClock();
        var hub = new RealtimeEventHub(clock, bufferSize: 32, subscriberCapacity: 8);
        var tenantId = Guid.NewGuid();
        using var sub = hub.Subscribe(MakeContext(tenantId, Guid.NewGuid(), "dev-slow"), null, CancellationToken.None);

        for (int i = 0; i < 30; i++)
        {
            hub.Publish(tenantId, [RealtimeEventScopes.Inventory], null, "dev-a", clock.UtcNow);
        }

        var received = new List<RealtimeRefreshEvent>();
        while (sub.Reader.TryRead(out var evt))
        {
            received.Add(evt);
        }

        received.Should().NotBeEmpty();
        received.Should().Contain(e => e.Type == RealtimeEventTypes.Resync && e.ResyncRequired);
    }

    [Fact]
    public void DisconnectUser_And_DisconnectDevice_CancelOnlyTargetedStreams()
    {
        var clock = new FixedClock();
        var hub = new RealtimeEventHub(clock);
        var tenantId = Guid.NewGuid();
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();

        using var subUserADev1 = hub.Subscribe(MakeContext(tenantId, userA, "dev-1"), null, CancellationToken.None);
        using var subUserBDev2 = hub.Subscribe(MakeContext(tenantId, userB, "dev-2"), null, CancellationToken.None);
        using var subUserBDev3 = hub.Subscribe(MakeContext(tenantId, userB, "dev-3"), null, CancellationToken.None);

        hub.DisconnectUser(userA);
        subUserADev1.DisconnectToken.IsCancellationRequested.Should().BeTrue();
        subUserBDev2.DisconnectToken.IsCancellationRequested.Should().BeFalse();
        subUserBDev3.DisconnectToken.IsCancellationRequested.Should().BeFalse();

        hub.DisconnectDevice(tenantId, "dev-2");
        subUserBDev2.DisconnectToken.IsCancellationRequested.Should().BeTrue();
        subUserBDev3.DisconnectToken.IsCancellationRequested.Should().BeFalse();
    }
}

[Collection("postgres")]
public class RealtimePushIntegrationTests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantAId = Guid.NewGuid();
    private readonly Guid _otherTenantId = Guid.NewGuid();
    private readonly Guid _branchA1Id = Guid.NewGuid();
    private readonly Guid _branchA2Id = Guid.NewGuid();
    private readonly Guid _ownerAId = Guid.NewGuid();
    private readonly Guid _workerAId = Guid.NewGuid();
    private readonly Guid _ownerRoleAId = Guid.NewGuid();
    private readonly Guid _workerRoleAId = Guid.NewGuid();

    private Guid _productId;
    private Guid _customerId;
    private Guid _deviceBEntityId;

    private const string DeviceA = "rt-android-a";
    private const string DeviceB = "rt-android-b";
    private const string DeviceWorker = "rt-android-w";
    private const string Password = "StrongPassword123!";

    public RealtimePushIntegrationTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
        });
        _client = _factory.CreateClient();
    }

    public async Task InitializeAsync()
    {
        var passwordHash = _hasher.Hash(Password);
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;
        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        // Tenant A
        var tenantA = Tenant.Create("Realtime Tenant A", subdomain: "rta-" + _tenantAId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenantA, _tenantAId);
        db.Tenants.Add(tenantA);

        var branchA1 = Branch.Create(_tenantAId, "S01", "Realtime Shop A1");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchA1, _branchA1Id);
        var branchA2 = Branch.Create(_tenantAId, "S02", "Realtime Shop A2");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branchA2, _branchA2Id);
        db.Branches.AddRange(branchA1, branchA2);

        var product = Product.Create(_tenantAId, "Steel Kadhai", "Cookware", 1500m, 900m, 18m, "73239390");
        db.Products.Add(product);
        _productId = product.Id;

        var inv = BranchInventory.Create(_tenantAId, _branchA1Id, _productId);
        inv.IncreaseStock(20, 900m);
        db.BranchInventories.Add(inv);

        var customer = Customer.Create(_tenantAId, "Asha Kitchen", "9876511111", null);
        db.Customers.Add(customer);
        _customerId = customer.Id;

        var ownerRoleA = Role.Create(_tenantAId, StandardRoles.Owner, isOwner: true);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(ownerRoleA, _ownerRoleAId);
        var workerRoleA = Role.Create(_tenantAId, "Cashier", isOwner: false);
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(workerRoleA, _workerRoleAId);
        db.Roles.AddRange(ownerRoleA, workerRoleA);

        var ownerA = User.Create(_tenantAId, "owner-a@rt.test", passwordHash, "Owner A");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(ownerA, _ownerAId);
        var workerA = User.Create(_tenantAId, "worker-a@rt.test", passwordHash, "Worker A");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(workerA, _workerAId);
        db.Users.AddRange(ownerA, workerA);

        db.UserBranches.Add(UserBranch.Create(_ownerAId, _branchA1Id, isDefault: true));
        db.UserBranches.Add(UserBranch.Create(_workerAId, _branchA2Id, isDefault: true));

        var deviceB = Device.CreateApprovedBootstrap(_tenantAId, DeviceB, "POS B", DevicePlatform.Android, _ownerAId, DateTimeOffset.UtcNow);
        _deviceBEntityId = deviceB.Id;
        db.Devices.AddRange(
            Device.CreateApprovedBootstrap(_tenantAId, DeviceA, "POS A", DevicePlatform.Android, _ownerAId, DateTimeOffset.UtcNow),
            deviceB,
            Device.CreateApprovedBootstrap(_tenantAId, DeviceWorker, "POS W", DevicePlatform.Android, _workerAId, DateTimeOffset.UtcNow));

        await db.SaveChangesAsync();

        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(@"
            INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES
                (@ownerA, @ownerRoleA, NULL),
                (@workerA, @workerRoleA, @branchA2);", conn);
        cmd.Parameters.AddWithValue("ownerA", _ownerAId);
        cmd.Parameters.AddWithValue("ownerRoleA", _ownerRoleAId);
        cmd.Parameters.AddWithValue("workerA", _workerAId);
        cmd.Parameters.AddWithValue("workerRoleA", _workerRoleAId);
        cmd.Parameters.AddWithValue("branchA2", _branchA2Id);
        await cmd.ExecuteNonQueryAsync();

        await _fixture.ApplyPostMigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(@"
            DELETE FROM audit_log WHERE tenant_id = @t;
            DELETE FROM idempotency_keys WHERE tenant_id = @t;
            DELETE FROM invoice_sequences WHERE tenant_id = @t;
            SELECT public.delete_tenant_data_for_restore(@t);
            DELETE FROM tenants WHERE id = @t;", conn);
        cmd.Parameters.AddWithValue("t", _tenantAId);
        await cmd.ExecuteNonQueryAsync();

        _client.Dispose();
        _factory.Dispose();
    }

    private string IssueToken(
        Guid tenantId,
        Guid userId,
        Guid branchId,
        string deviceId,
        bool isOwner = true,
        bool allBranches = true)
    {
        using var scope = _factory.Services.CreateScope();
        var jwt = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
        var (token, _) = jwt.IssueAccessToken(
            userId,
            tenantId,
            allBranches,
            new[] { branchId },
            isOwner ? ["pos:checkout", "inventory:manage", "approvals:decide", "devices:manage", "settings:manage"] : ["pos:checkout"],
            tokenVersion: 1,
            isOwner,
            deviceId);
        return token;
    }

    private async Task<HttpResponseMessage> OpenSseAsync(
        string token,
        string deviceId,
        string? lastEventId = null,
        Guid? filterBranchId = null,
        CancellationToken ct = default)
    {
        var url = filterBranchId.HasValue
            ? $"/api/realtime/events?branchId={filterBranchId.Value}"
            : "/api/realtime/events";
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Device-Id", deviceId);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (!string.IsNullOrWhiteSpace(lastEventId))
        {
            req.Headers.Add("Last-Event-ID", lastEventId);
        }

        return await _client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
    }

    private static async Task<(string EventName, string RawData, RealtimeRefreshEvent Payload)> ReadNextSseEventAsync(
        StreamReader reader,
        CancellationToken ct)
    {
        string? eventName = null;
        string? data = null;

        while (true)
        {
            var line = await reader.ReadLineAsync(ct);
            if (line is null)
            {
                throw new EndOfStreamException("SSE stream ended before next event arrived.");
            }

            if (line.Length == 0)
            {
                if (data is not null)
                {
                    var payload = JsonSerializer.Deserialize<RealtimeRefreshEvent>(data, JsonOptions)!;
                    return (eventName ?? string.Empty, data, payload);
                }
                eventName = null;
                continue;
            }

            if (line.StartsWith(':')) continue;
            if (line.StartsWith("event: ", StringComparison.Ordinal)) eventName = line["event: ".Length..];
            else if (line.StartsWith("data: ", StringComparison.Ordinal)) data = line["data: ".Length..];
        }
    }

    [Fact]
    public async Task StreamEvents_RejectsUnauthenticated_DeviceMismatch_AndUnauthorizedBranch()
    {
        // 1. Unauthenticated
        var unauth = await _client.GetAsync("/api/realtime/events");
        unauth.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Mismatched X-Device-Id
        var ownerToken = IssueToken(_tenantAId, _ownerAId, _branchA1Id, DeviceA);
        var mismatch = await OpenSseAsync(ownerToken, deviceId: "wrong-device");
        mismatch.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 3. Branch-A2 worker requesting Branch-A1 filter
        var workerToken = IssueToken(_tenantAId, _workerAId, _branchA2Id, DeviceWorker, isOwner: false, allBranches: false);
        var forbiddenBranch = await OpenSseAsync(workerToken, DeviceWorker, filterBranchId: _branchA1Id);
        forbiddenBranch.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CommittedSaleOnDeviceA_PushesDisplayTriggerOnlyToDeviceB_NotOtherTenant_AndDeviceBRefetchesCommittedState()
    {
        var tokenA = IssueToken(_tenantAId, _ownerAId, _branchA1Id, DeviceA);
        var tokenB = IssueToken(_tenantAId, _ownerAId, _branchA1Id, DeviceB);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var streamB = await OpenSseAsync(tokenB, DeviceB, ct: cts.Token);
        streamB.StatusCode.Should().Be(HttpStatusCode.OK);
        streamB.Content.Headers.ContentType!.MediaType.Should().Be("text/event-stream");

        var hubStream = _factory.Services.GetRequiredService<IRealtimeEventStream>();
        using var otherTenantSub = hubStream.Subscribe(
            new RealtimeSubscriptionContext(
                TenantId: _otherTenantId,
                UserId: Guid.NewGuid(),
                DeviceId: "other-tenant-dev",
                AllBranches: true,
                AllowedBranchIds: new HashSet<Guid>(),
                FilterBranchId: null,
                TokenExpiresAt: null),
            lastEventId: null,
            cts.Token);

        using var readerB = new StreamReader(await streamB.Content.ReadAsStreamAsync(cts.Token));

        var connectedB = await ReadNextSseEventAsync(readerB, cts.Token);
        connectedB.EventName.Should().Be(RealtimeEventTypes.Connected);
        connectedB.Payload.ResyncRequired.Should().BeTrue();

        // Verify a failed/rolled-back checkout emits NO refresh event.
        var badCheckout = new HttpRequestMessage(HttpMethod.Post, "/api/pos/checkout")
        {
            Content = JsonContent.Create(new
            {
                lines = new[] { new { productId = _productId, qty = 0 } },
                customerId = _customerId,
                invoiceDiscount = 0m,
                invoiceType = InvoiceType.TaxInvoice,
                payments = Array.Empty<object>()
            })
        };
        badCheckout.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        badCheckout.Headers.Add("X-Branch-Id", _branchA1Id.ToString());
        badCheckout.Headers.Add("X-Device-Id", DeviceA);
        badCheckout.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var badRes = await _client.SendAsync(badCheckout, cts.Token);
        badRes.IsSuccessStatusCode.Should().BeFalse();

        // Commit a real credit sale on Device A (qty 2, Rs 1500 each -> udhaar balance increases, stock drops from 20 to 18).
        var idempotencyKey = Guid.NewGuid().ToString();
        var checkoutBody = new
        {
            lines = new[] { new { productId = _productId, qty = 2 } },
            customerId = _customerId,
            invoiceDiscount = 0m,
            invoiceType = InvoiceType.TaxInvoice,
            payments = new[] { new { paymentMode = "Cash", amount = 500m } }
        };

        var saleReq = new HttpRequestMessage(HttpMethod.Post, "/api/pos/checkout")
        {
            Content = JsonContent.Create(checkoutBody)
        };
        saleReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        saleReq.Headers.Add("X-Branch-Id", _branchA1Id.ToString());
        saleReq.Headers.Add("X-Device-Id", DeviceA);
        saleReq.Headers.Add("Idempotency-Key", idempotencyKey);
        saleReq.Headers.Add("X-Offline-Sync", "true");
        saleReq.Headers.Add("X-Sync-Mode", "offline");

        var saleRes = await _client.SendAsync(saleReq, cts.Token);
        saleRes.StatusCode.Should().Be(HttpStatusCode.Created);

        // Device B receives display-trigger refresh events covering inventory, sales, customers, and sync.
        var observedScopes = new HashSet<string>(StringComparer.Ordinal);
        var rawPayloads = new List<string>();
        while (!observedScopes.Contains(RealtimeEventScopes.Inventory)
               || !observedScopes.Contains(RealtimeEventScopes.Sales)
               || !observedScopes.Contains(RealtimeEventScopes.Customers))
        {
            var evt = await ReadNextSseEventAsync(readerB, cts.Token);
            evt.EventName.Should().Be(RealtimeEventTypes.Refresh);
            evt.Payload.SourceDeviceId.Should().Be(DeviceA);
            rawPayloads.Add(evt.RawData);
            foreach (var s in evt.Payload.Scopes) observedScopes.Add(s);
        }

        observedScopes.Should().Contain(RealtimeEventScopes.Sync);

        // AC 4: Payload is display-trigger only — zero amounts, quantities, balances, or PII.
        foreach (var raw in rawPayloads)
        {
            raw.Should().NotContain("Asha Kitchen");
            raw.Should().NotContain("9876511111");
            raw.Should().NotContain("Steel Kadhai");
            raw.Should().NotContain("grandTotal");
            raw.Should().NotContain("availableQty");
            raw.Should().NotContain("balance");
        }

        // AC 1: Device B immediately re-fetches committed stock and customer balance.
        var invReq = new HttpRequestMessage(HttpMethod.Get, "/api/inventory?pageSize=50");
        invReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);
        invReq.Headers.Add("X-Branch-Id", _branchA1Id.ToString());
        invReq.Headers.Add("X-Device-Id", DeviceB);
        var invRes = await _client.SendAsync(invReq, cts.Token);
        invRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var invJson = JsonDocument.Parse(await invRes.Content.ReadAsStringAsync(cts.Token));
        var qty = invJson.RootElement.GetProperty("items")[0].GetProperty("stockQty").GetDecimal();
        qty.Should().Be(18m);

        var custReq = new HttpRequestMessage(HttpMethod.Get, $"/api/customers/{_customerId}");
        custReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenB);
        custReq.Headers.Add("X-Branch-Id", _branchA1Id.ToString());
        custReq.Headers.Add("X-Device-Id", DeviceB);
        var custRes = await _client.SendAsync(custReq, cts.Token);
        custRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var custJson = JsonDocument.Parse(await custRes.Content.ReadAsStringAsync(cts.Token));
        custJson.RootElement.GetProperty("currentCreditBalance").GetDecimal().Should().BeGreaterThan(0m);

        // AC 3: Reconnect with stale/future cursor flags resyncRequired=true; valid cursor catches up.
        using var staleStream = await OpenSseAsync(tokenB, DeviceB, lastEventId: "999999", ct: cts.Token);
        staleStream.StatusCode.Should().Be(HttpStatusCode.OK);
        using var staleReader = new StreamReader(await staleStream.Content.ReadAsStreamAsync(cts.Token));
        var staleConnected = await ReadNextSseEventAsync(staleReader, cts.Token);
        staleConnected.EventName.Should().Be(RealtimeEventTypes.Connected);
        staleConnected.Payload.ResyncRequired.Should().BeTrue();

        // Idempotent replay must NOT emit any duplicate refresh event.
        var replayReq = new HttpRequestMessage(HttpMethod.Post, "/api/pos/checkout")
        {
            Content = JsonContent.Create(checkoutBody)
        };
        replayReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        replayReq.Headers.Add("X-Branch-Id", _branchA1Id.ToString());
        replayReq.Headers.Add("X-Device-Id", DeviceA);
        replayReq.Headers.Add("Idempotency-Key", idempotencyKey);
        var replayRes = await _client.SendAsync(replayReq, cts.Token);
        replayRes.StatusCode.Should().Be(HttpStatusCode.Created);
        replayRes.Headers.Contains("Idempotent-Replayed").Should().BeTrue();

        // Confirm neither Device B (replay) nor another tenant subscription received any event.
        using var quietCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
        var gotExtraB = false;
        try { await readerB.ReadLineAsync(quietCts.Token); gotExtraB = true; }
        catch (OperationCanceledException) { }
        gotExtraB.Should().BeFalse("idempotent replay must not emit duplicate refresh events");

        otherTenantSub.Reader.TryRead(out _).Should().BeFalse("other tenants must never receive tenant A refresh events");
    }

    [Fact]
    public async Task DeviceRevocation_DisconnectsActiveStream_AndRejectsReconnect()
    {
        var tokenA = IssueToken(_tenantAId, _ownerAId, _branchA1Id, DeviceA);
        var tokenB = IssueToken(_tenantAId, _ownerAId, _branchA1Id, DeviceB);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var streamB = await OpenSseAsync(tokenB, DeviceB, ct: cts.Token);
        streamB.StatusCode.Should().Be(HttpStatusCode.OK);
        using var readerB = new StreamReader(await streamB.Content.ReadAsStreamAsync(cts.Token));
        var connected = await ReadNextSseEventAsync(readerB, cts.Token);
        connected.EventName.Should().Be(RealtimeEventTypes.Connected);

        // Revoke Device B from Device A.
        var revokeReq = new HttpRequestMessage(HttpMethod.Post, $"/api/devices/{_deviceBEntityId}/revoke")
        {
            Content = JsonContent.Create(new { reason = "Lost device" })
        };
        revokeReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        revokeReq.Headers.Add("X-Branch-Id", _branchA1Id.ToString());
        revokeReq.Headers.Add("X-Device-Id", DeviceA);
        var revokeRes = await _client.SendAsync(revokeReq, cts.Token);
        revokeRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // Active stream on Device B must terminate cleanly shortly after revocation commits.
        var eof = false;
        while (true)
        {
            var line = await readerB.ReadLineAsync(cts.Token);
            if (line is null)
            {
                eof = true;
                break;
            }
        }
        eof.Should().BeTrue();

        // Subsequent reconnect attempt by revoked Device B must be rejected.
        var reconnect = await OpenSseAsync(tokenB, DeviceB, lastEventId: connected.Payload.EventId, ct: cts.Token);
        reconnect.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ApprovalDecision_EmitsApprovalsRefreshEventAfterCommit()
    {
        var tokenA = IssueToken(_tenantAId, _ownerAId, _branchA1Id, DeviceA);
        var tokenWorker = IssueToken(_tenantAId, _workerAId, _branchA2Id, DeviceWorker, isOwner: false, allBranches: false);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var streamA = await OpenSseAsync(tokenA, DeviceA, ct: cts.Token);
        using var readerA = new StreamReader(await streamA.Content.ReadAsStreamAsync(cts.Token));
        await ReadNextSseEventAsync(readerA, cts.Token);

        // Worker creates approval request.
        var createReq = new HttpRequestMessage(HttpMethod.Post, "/api/approvals")
        {
            Content = JsonContent.Create(new
            {
                operationType = ApprovalOperationTypes.ExcessDiscount,
                entityType = "Sale",
                entityId = Guid.NewGuid().ToString(),
                branchId = _branchA2Id,
                requestedValue = 500m,
                requestReason = "Festival discount"
            })
        };
        createReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenWorker);
        createReq.Headers.Add("X-Branch-Id", _branchA2Id.ToString());
        createReq.Headers.Add("X-Device-Id", DeviceWorker);
        var createRes = await _client.SendAsync(createReq, cts.Token);
        createRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdApproval = await createRes.Content.ReadFromJsonAsync<ApprovalRequestDto>(cancellationToken: cts.Token);

        var createdEvt = await ReadNextSseEventAsync(readerA, cts.Token);
        createdEvt.EventName.Should().Be(RealtimeEventTypes.Refresh);
        createdEvt.Payload.Scopes.Should().Contain(RealtimeEventScopes.Approvals);

        // Owner approves request.
        var approveReq = new HttpRequestMessage(HttpMethod.Post, $"/api/approvals/{createdApproval!.Id}/approve")
        {
            Content = JsonContent.Create(new { comment = "Approved" })
        };
        approveReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        approveReq.Headers.Add("X-Branch-Id", _branchA2Id.ToString());
        approveReq.Headers.Add("X-Device-Id", DeviceA);
        var approveRes = await _client.SendAsync(approveReq, cts.Token);
        approveRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var approvedEvt = await ReadNextSseEventAsync(readerA, cts.Token);
        approvedEvt.EventName.Should().Be(RealtimeEventTypes.Refresh);
        approvedEvt.Payload.Scopes.Should().Contain(RealtimeEventScopes.Approvals);
    }

    [Fact]
    public async Task RawSqlSettingPatch_EmitsSettingsRefreshEventAfterCommit()
    {
        var tokenA = IssueToken(_tenantAId, _ownerAId, _branchA1Id, DeviceA);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var streamA = await OpenSseAsync(tokenA, DeviceA, ct: cts.Token);
        using var readerA = new StreamReader(await streamA.Content.ReadAsStreamAsync(cts.Token));
        await ReadNextSseEventAsync(readerA, cts.Token);

        var patchReq = new HttpRequestMessage(HttpMethod.Patch, "/api/settings/shop_profile")
        {
            Content = JsonContent.Create(new { shopName = "Updated Kitchenware" })
        };
        patchReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);
        patchReq.Headers.Add("X-Branch-Id", _branchA1Id.ToString());
        patchReq.Headers.Add("X-Device-Id", DeviceA);
        var patchRes = await _client.SendAsync(patchReq, cts.Token);
        patchRes.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var settingsEvt = await ReadNextSseEventAsync(readerA, cts.Token);
        settingsEvt.EventName.Should().Be(RealtimeEventTypes.Refresh);
        settingsEvt.Payload.Scopes.Should().Contain(RealtimeEventScopes.Settings);
    }
}
