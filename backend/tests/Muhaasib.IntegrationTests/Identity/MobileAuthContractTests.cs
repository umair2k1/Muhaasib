using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Identity;
using Muhaasib.Application.Identity.Login;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Infrastructure.Identity;
using Muhaasib.Infrastructure.Persistence;
using Npgsql;

namespace Muhaasib.IntegrationTests.Identity;

[Collection("postgres")]
public class MobileAuthContractTests : IAsyncLifetime
{
    private readonly PostgresTestFixture _fixture;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;
    private readonly Argon2PasswordHasher _hasher = new();

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _branchId = Guid.NewGuid();
    private readonly Guid _roleId = Guid.NewGuid();
    private const string Password = "StrongPassword123!";
    private const string AndroidDeviceId = "android-mobile-auth-dev-1";

    public MobileAuthContractTests(PostgresTestFixture fixture)
    {
        _fixture = fixture;
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Default", _fixture.AppConnectionString);
            builder.UseSetting("ConnectionStrings:Reporting", _fixture.AppConnectionString);
        });
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false
        });
        _client.DefaultRequestHeaders.Add("X-Device-Id", AndroidDeviceId);
    }

    public async Task InitializeAsync()
    {
        var options = new DbContextOptionsBuilder<MuhaasibDbContext>()
            .UseNpgsql(_fixture.OwnerConnectionString)
            .Options;

        await using var db = new MuhaasibDbContext(options, new NullAccessScope());

        var tenant = Tenant.Create("Mobile Auth Tenant", subdomain: "mob-" + _tenantId.ToString("N")[..8]);
        typeof(Tenant).GetProperty(nameof(Tenant.Id))!.SetValue(tenant, _tenantId);
        db.Tenants.Add(tenant);

        var branch = Branch.Create(_tenantId, "M01", "Mobile Shop");
        typeof(Branch).GetProperty(nameof(Branch.Id))!.SetValue(branch, _branchId);
        db.Branches.Add(branch);

        var role = Role.Create(_tenantId, "Cashier");
        typeof(Role).GetProperty(nameof(Role.Id))!.SetValue(role, _roleId);
        db.Roles.Add(role);
        db.RolePermissions.Add(RolePermission.Create(_roleId, PermissionCatalog.PosCheckout));

        var user = User.Create(_tenantId, "mobile-cashier@test.com", _hasher.Hash(Password), "Mobile Cashier");
        typeof(User).GetProperty(nameof(User.Id))!.SetValue(user, _userId);
        db.Users.Add(user);

        db.UserBranches.Add(UserBranch.Create(_userId, _branchId, isDefault: true));
        db.Devices.Add(Device.CreateApprovedBootstrap(
            _tenantId, AndroidDeviceId, "Pixel POS", DevicePlatform.Android, _userId, DateTimeOffset.UtcNow));

        await db.SaveChangesAsync();

        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "INSERT INTO user_role_assignments (user_id, role_id, branch_id) VALUES (@uId, @rId, @bId);", conn);
        cmd.Parameters.AddWithValue("uId", _userId);
        cmd.Parameters.AddWithValue("rId", _roleId);
        cmd.Parameters.AddWithValue("bId", _branchId);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        await using var conn = new NpgsqlConnection(_fixture.OwnerConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "DELETE FROM audit_log WHERE tenant_id = @tId; " +
            "DELETE FROM devices WHERE tenant_id = @tId; " +
            "DELETE FROM refresh_tokens WHERE user_id = @uId; " +
            "DELETE FROM user_role_assignments WHERE user_id = @uId; " +
            "DELETE FROM user_branches WHERE user_id = @uId; " +
            "DELETE FROM role_permissions WHERE role_id = @rId; " +
            "DELETE FROM roles WHERE tenant_id = @tId; " +
            "DELETE FROM users WHERE tenant_id = @tId; " +
            "DELETE FROM branches WHERE tenant_id = @tId; " +
            "DELETE FROM tenants WHERE id = @tId;", conn);
        cmd.Parameters.AddWithValue("uId", _userId);
        cmd.Parameters.AddWithValue("rId", _roleId);
        cmd.Parameters.AddWithValue("tId", _tenantId);
        await cmd.ExecuteNonQueryAsync();

        _client.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task WebLogin_And_CookieRefresh_NeverExposeRefreshTokenInJsonBody_EvenWithSpoofedMobileHeader()
    {
        var resp = await _client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginCommand("mobile-cashier@test.com", Password, _tenantId));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);

        var json = await resp.Content.ReadFromJsonAsync<JsonElement>();
        json.TryGetProperty("refreshToken", out _).Should().BeFalse();
        json.GetProperty("deviceId").GetString().Should().Be(AndroidDeviceId);

        resp.Headers.TryGetValues("Set-Cookie", out var setCookies).Should().BeTrue();
        var refreshCookie = setCookies!.First(c => c.StartsWith("muhaasib_refresh_token=", StringComparison.Ordinal))
            .Split(';')[0]["muhaasib_refresh_token=".Length..];

        using var spoofedCookieRefresh = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        spoofedCookieRefresh.Headers.Add("X-Client-Platform", "android");
        spoofedCookieRefresh.Headers.Add("Cookie", $"muhaasib_refresh_token={refreshCookie}");

        var refreshResp = await _client.SendAsync(spoofedCookieRefresh);
        refreshResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var refreshJson = await refreshResp.Content.ReadFromJsonAsync<JsonElement>();
        refreshJson.TryGetProperty("refreshToken", out _).Should().BeFalse();
        refreshResp.Headers.TryGetValues("Set-Cookie", out var rotatedCookies).Should().BeTrue();
        rotatedCookies!.Should().Contain(c => c.StartsWith("muhaasib_refresh_token=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AndroidLogin_Refresh_ReuseDetection_And_Logout_WorkWithJsonTokens()
    {
        using var loginReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login");
        loginReq.Headers.Add("X-Client-Platform", "android");
        loginReq.Content = JsonContent.Create(
            new LoginCommand("mobile-cashier@test.com", Password, _tenantId, AndroidDeviceId, "Pixel POS", "Android"));

        var loginResp = await _client.SendAsync(loginReq);
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        loginResp.Headers.TryGetValues("Set-Cookie", out _).Should().BeFalse();

        var loginJson = await loginResp.Content.ReadFromJsonAsync<JsonElement>();
        var accessToken1 = loginJson.GetProperty("accessToken").GetString();
        var refreshToken1 = loginJson.GetProperty("refreshToken").GetString();
        accessToken1.Should().NotBeNullOrWhiteSpace();
        refreshToken1.Should().NotBeNullOrWhiteSpace();
        loginJson.GetProperty("deviceId").GetString().Should().Be(AndroidDeviceId);

        // Rotate via JSON body without any Cookie header
        using var refreshReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        refreshReq.Headers.Add("X-Client-Platform", "android");
        refreshReq.Content = JsonContent.Create(new { refreshToken = refreshToken1 });

        var refreshResp = await _client.SendAsync(refreshReq);
        refreshResp.StatusCode.Should().Be(HttpStatusCode.OK);
        refreshResp.Headers.TryGetValues("Set-Cookie", out _).Should().BeFalse();

        var refreshJson = await refreshResp.Content.ReadFromJsonAsync<JsonElement>();
        var refreshToken2 = refreshJson.GetProperty("refreshToken").GetString();
        refreshToken2.Should().NotBeNullOrWhiteSpace();
        refreshToken2.Should().NotBe(refreshToken1);
        refreshJson.GetProperty("deviceId").GetString().Should().Be(AndroidDeviceId);

        // Logout with JSON body revokes refreshToken2
        using var logoutReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        logoutReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", refreshJson.GetProperty("accessToken").GetString());
        logoutReq.Headers.Add("X-Client-Platform", "android");
        logoutReq.Content = JsonContent.Create(new { refreshToken = refreshToken2 });

        var logoutResp = await _client.SendAsync(logoutReq);
        logoutResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Refreshing with logged-out token is rejected with 401
        using var postLogoutRefresh = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        postLogoutRefresh.Headers.Add("X-Client-Platform", "android");
        postLogoutRefresh.Content = JsonContent.Create(new { refreshToken = refreshToken2 });

        var postLogoutResp = await _client.SendAsync(postLogoutRefresh);
        postLogoutResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Reuse of rotated token1 triggers refresh_token_reuse_detected
        using var reuseReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        reuseReq.Headers.Add("X-Client-Platform", "android");
        reuseReq.Content = JsonContent.Create(new { refreshToken = refreshToken1 });

        var reuseResp = await _client.SendAsync(reuseReq);
        reuseResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var reuseJson = await reuseResp.Content.ReadFromJsonAsync<JsonElement>();
        reuseJson.GetProperty("code").GetString().Should().Be("refresh_token_reuse_detected");
    }

    [Fact]
    public async Task MixedModeLogout_WithBodyTokenAndDifferentCookie_DoesNotDeleteUnrelatedCookie()
    {
        var webResp = await _client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginCommand("mobile-cashier@test.com", Password, _tenantId));
        webResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var cookieHeader = webResp.Headers.GetValues("Set-Cookie")
            .First(c => c.StartsWith("muhaasib_refresh_token=", StringComparison.Ordinal));
        var webCookieToken = cookieHeader.Split(';')[0]["muhaasib_refresh_token=".Length..];

        using var mobileLoginReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login");
        mobileLoginReq.Headers.Add("X-Client-Platform", "android");
        mobileLoginReq.Content = JsonContent.Create(
            new LoginCommand("mobile-cashier@test.com", Password, _tenantId, AndroidDeviceId, "Pixel POS", "Android"));
        var mobileResp = await _client.SendAsync(mobileLoginReq);
        mobileResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var mobileRefresh = (await mobileResp.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("refreshToken").GetString()!;

        using var mixedLogout = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        mixedLogout.Headers.Add("Cookie", $"muhaasib_refresh_token={webCookieToken}");
        mixedLogout.Content = JsonContent.Create(new { refreshToken = mobileRefresh });
        var logoutResp = await _client.SendAsync(mixedLogout);
        logoutResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var deletedCookie = logoutResp.Headers.TryGetValues("Set-Cookie", out var setCookies)
            && setCookies.Any(c => c.StartsWith("muhaasib_refresh_token=;", StringComparison.Ordinal)
                || c.Contains("muhaasib_refresh_token=;", StringComparison.Ordinal)
                || c.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase));
        deletedCookie.Should().BeFalse();

        // Mobile token was revoked, while the browser cookie session remains valid
        using var mobileRefreshAttempt = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        mobileRefreshAttempt.Headers.Add("X-Client-Platform", "android");
        mobileRefreshAttempt.Content = JsonContent.Create(new { refreshToken = mobileRefresh });
        (await _client.SendAsync(mobileRefreshAttempt)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var webRefreshAttempt = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        webRefreshAttempt.Headers.Add("Cookie", $"muhaasib_refresh_token={webCookieToken}");
        var webRefreshResp = await _client.SendAsync(webRefreshAttempt);
        webRefreshResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var webAccessAfterRefresh = (await webRefreshResp.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("accessToken").GetString()!;
        var webCookie2 = webRefreshResp.Headers.GetValues("Set-Cookie")
            .First(c => c.StartsWith("muhaasib_refresh_token=", StringComparison.Ordinal))
            .Split(';')[0]["muhaasib_refresh_token=".Length..];

        // Presenting an explicitly logged-out (non-rotated) body token must fail as invalid_refresh_token
        // WITHOUT bumping TokenVersion across unrelated sessions or deleting an unrelated browser cookie.
        using var mixedReuseRefresh = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        mixedReuseRefresh.Headers.Add("X-Client-Platform", "android");
        mixedReuseRefresh.Headers.Add("Cookie", $"muhaasib_refresh_token={webCookie2}");
        mixedReuseRefresh.Content = JsonContent.Create(new { refreshToken = mobileRefresh });
        var mixedReuseResp = await _client.SendAsync(mixedReuseRefresh);
        mixedReuseResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var mixedReuseJson = await mixedReuseResp.Content.ReadFromJsonAsync<JsonElement>();
        mixedReuseJson.GetProperty("code").GetString().Should().Be("invalid_refresh_token");
        var deletedOnReuse = mixedReuseResp.Headers.TryGetValues("Set-Cookie", out var reuseCookies)
            && reuseCookies.Any(c => c.StartsWith("muhaasib_refresh_token=;", StringComparison.Ordinal)
                || c.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase));
        deletedOnReuse.Should().BeFalse();

        // Unrelated web access token AND browser refresh cookie both remain valid (TokenVersion not bumped)
        using var webBranchesCheck = new HttpRequestMessage(HttpMethod.Get, "/api/branches");
        webBranchesCheck.Headers.Authorization = new AuthenticationHeaderValue("Bearer", webAccessAfterRefresh);
        (await _client.SendAsync(webBranchesCheck)).StatusCode.Should().Be(HttpStatusCode.OK);

        using var webRefreshAfterBodyReuse = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        webRefreshAfterBodyReuse.Headers.Add("Cookie", $"muhaasib_refresh_token={webCookie2}");
        (await _client.SendAsync(webRefreshAfterBodyReuse)).StatusCode.Should().Be(HttpStatusCode.OK);
    }
}