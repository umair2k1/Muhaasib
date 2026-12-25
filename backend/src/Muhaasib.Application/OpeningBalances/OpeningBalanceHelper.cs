using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Cash;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Devices;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.OpeningBalances;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Application.OpeningBalances;

internal static class OpeningBalanceHelper
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static string RequireDeviceId(IAccessScope scope, IClientRequestContext? clientContext)
    {
        if (clientContext?.HasOversizedOperationId == true)
        {
            throw new DomainValidationException(
                "invalid_operation_id",
                $"X-Operation-Id must not exceed {RequestAttribution.MaxAttributionLength} characters.");
        }

        var deviceId = RequestAttribution.ResolveDeviceId(scope, clientContext);
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            throw new DomainValidationException(
                "device_id_required",
                "A non-empty X-Device-Id header is required for opening-balance migration operations.");
        }

        return deviceId;
    }

    public static void EnsureOnlineOnly(IClientRequestContext? clientContext, string actionLabel)
    {
        if (clientContext?.IsOfflineSync == true)
        {
            throw new DomainValidationException(
                "offline_approval_not_allowed",
                $"{actionLabel} is online-only and cannot be executed from offline sync.");
        }
    }

    public static string GenerateBatchNumber(DateOnly asOfDate, Guid id)
        => $"OBM-{asOfDate:yyyyMMdd}-{id.ToString("N")[..8].ToUpperInvariant()}";

    public static string ComputePayloadHash(string category, string sourceFormat, DateOnly asOfDate, IReadOnlyList<Dictionary<string, string>> rows)
    {
        var canonical = JsonSerializer.Serialize(new { category, sourceFormat, asOfDate = asOfDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), rows }, JsonOptions);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string ComputeBytesHash(string category, string sourceFormat, DateOnly asOfDate, byte[] bytes)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(Encoding.UTF8.GetBytes($"{category}|{sourceFormat}|{asOfDate:yyyy-MM-dd}|"));
        sha.AppendData(bytes);
        return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
    }

    public static string SerializeJson<T>(T value) => JsonSerializer.Serialize(value, JsonOptions);

    public static Dictionary<string, decimal> ParseControlTotals(string? json)
    {
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var cat in OpeningBalanceCategory.Ordered)
            result[cat] = 0m;

        if (string.IsNullOrWhiteSpace(json))
            return result;

        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, decimal>>(json, JsonOptions);
            if (parsed is null) return result;
            foreach (var (key, value) in parsed)
            {
                if (OpeningBalanceCategory.TryNormalize(key, out var canonical))
                    result[canonical] = Money.Round2(value);
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return result;
        }

        return result;
    }

    public static IReadOnlyList<OpeningBalanceLineIssueDto> ParseIssues(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return Array.Empty<OpeningBalanceLineIssueDto>();

        try
        {
            return JsonSerializer.Deserialize<List<OpeningBalanceLineIssueDto>>(json, JsonOptions)
                ?? new List<OpeningBalanceLineIssueDto>();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return Array.Empty<OpeningBalanceLineIssueDto>();
        }
    }

    public static Dictionary<string, string> ParseNormalizedData(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonOptions);
            return parsed is null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(parsed, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public static OpeningBalanceSessionDto MapSessionDto(OpeningBalanceMigrationSession s)
    {
        var totals = ParseControlTotals(s.ControlTotalsJson);
        var list = OpeningBalanceCategory.Ordered
            .Select(cat => new OpeningBalanceCategoryControlTotalDto(cat, totals.GetValueOrDefault(cat, 0m)))
            .ToList();

        return new(
            s.Id,
            s.AsOfDate,
            s.Status,
            list,
            s.SignedOffByUserId,
            s.SignedOffByDeviceId,
            s.SignedOffAt,
            s.SignOffNotes,
            s.CreatedAt,
            s.UpdatedAt,
            s.RowVersion);
    }

    public static OpeningBalanceBatchSummaryDto MapBatchSummary(OpeningBalanceBatch b, bool idempotentReplay = false)
        => new(
            b.Id,
            b.BatchNumber,
            b.Category,
            b.SourceFormat,
            b.FileName,
            b.Status,
            b.AsOfDate,
            b.TotalRows,
            b.ValidRows,
            b.InvalidRows,
            b.DuplicateRows,
            b.TotalAmount,
            b.CanCommit,
            b.SubmittedByUserId,
            b.PostedAt,
            b.CreatedAt,
            idempotentReplay);

    public static OpeningBalanceStagedLineDto MapLineDto(OpeningBalanceStagedLine l)
        => new(
            l.Id,
            l.LineNumber,
            l.ExternalRef,
            l.EntityKey,
            l.Amount,
            l.Quantity,
            l.UnitCost,
            l.IsValid,
            l.IsDuplicate,
            ParseIssues(l.ValidationErrorsJson),
            l.PostedRefType,
            l.PostedRefId,
            l.NormalizedDataJson);

    public static async Task<OpeningBalanceMigrationSession> GetOrCreateSessionAsync(
        IAppDbContext db,
        Guid tenantId,
        Guid actorUserId,
        DateOnly defaultAsOfDate,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var tracked = db.ChangeTracker.Entries<OpeningBalanceMigrationSession>()
            .FirstOrDefault(e => e.Entity.TenantId == tenantId);
        if (tracked is not null)
            return tracked.Entity;

        var existing = await db.Set<OpeningBalanceMigrationSession>()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId, ct);
        if (existing is not null)
            return existing;

        var session = OpeningBalanceMigrationSession.Create(tenantId, defaultAsOfDate, actorUserId, now);
        await db.Set<OpeningBalanceMigrationSession>().AddAsync(session, ct);
        return session;
    }

    public static async Task<OpeningBalanceReadinessDto> LoadReadinessAsync(
        IReportingDbContext db,
        Guid tenantId,
        CancellationToken ct)
    {
        var branches = await db.Set<Branch>().IgnoreQueryFilters().AsNoTracking()
            .Where(b => b.TenantId == tenantId && b.IsActive)
            .Select(b => new { b.MaintainsCashBalance, b.LocationType })
            .ToListAsync(ct);

        var userCount = await db.Set<User>().IgnoreQueryFilters().AsNoTracking()
            .CountAsync(u => u.TenantId == tenantId && u.IsActive, ct);

        var ownerCount = await db.Set<UserRoleAssignment>().IgnoreQueryFilters().AsNoTracking()
            .Join(db.Set<Role>().IgnoreQueryFilters().AsNoTracking(),
                ura => ura.RoleId, r => r.Id,
                (ura, r) => new { ura.UserId, r.TenantId, r.IsOwner })
            .Where(x => x.TenantId == tenantId && x.IsOwner)
            .Select(x => x.UserId)
            .Distinct()
            .CountAsync(ct);

        var approvedDevices = await db.Set<Device>().IgnoreQueryFilters().AsNoTracking()
            .CountAsync(d => d.TenantId == tenantId && d.Status == DeviceStatus.Approved, ct);

        var customers = await db.Set<Customer>().IgnoreQueryFilters().AsNoTracking()
            .CountAsync(c => c.TenantId == tenantId, ct);
        var suppliers = await db.Set<Supplier>().IgnoreQueryFilters().AsNoTracking()
            .CountAsync(s => s.TenantId == tenantId, ct);
        var products = await db.Set<Product>().IgnoreQueryFilters().AsNoTracking()
            .CountAsync(p => p.TenantId == tenantId && p.IsActive, ct);
        var accounts = await db.Set<FinancialAccount>().IgnoreQueryFilters().AsNoTracking()
            .CountAsync(a => a.TenantId == tenantId && a.IsActive, ct);

        return new OpeningBalanceReadinessDto(
            branches.Count,
            branches.Count(b => b.MaintainsCashBalance),
            branches.Count(b => string.Equals(b.LocationType, LocationTypeCodes.Godown, StringComparison.OrdinalIgnoreCase)),
            userCount,
            ownerCount,
            approvedDevices,
            customers,
            suppliers,
            products,
            accounts);
    }

    public static string GetCell(IReadOnlyDictionary<string, string> row, params string[] keys)
    {
        foreach (var k in keys)
        {
            if (row.TryGetValue(k, out var val) && !string.IsNullOrWhiteSpace(val))
                return val.Trim();
        }
        return string.Empty;
    }

    public static string NormalizePhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return string.Empty;
        var digits = new string(phone.Where(char.IsDigit).ToArray());
        return digits.Length > 0 ? digits : phone.Trim().ToLowerInvariant();
    }

    public static bool TryParseNonNegativeMoney(string raw, out decimal value, out string? error)
    {
        value = 0m;
        error = null;
        if (string.IsNullOrWhiteSpace(raw))
            return true;

        var cleaned = raw.Replace(",", string.Empty, StringComparison.Ordinal).Trim();
        if (!decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
        {
            error = $"Invalid decimal value '{raw}'.";
            return false;
        }

        if (parsed < 0m)
        {
            error = "Amount cannot be negative.";
            return false;
        }

        if (parsed > OpeningBalanceLimits.MaxAmount)
        {
            error = "Amount exceeds numeric(18,2) limit.";
            return false;
        }

        if (decimal.Round(parsed, 2) != parsed)
        {
            error = "Amount cannot have more than 2 decimal places.";
            return false;
        }

        value = Money.Round2(parsed);
        return true;
    }

    public static bool TryParsePositiveInt(string raw, out int value, out string? error)
    {
        value = 0;
        error = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "Quantity is required.";
            return false;
        }

        var cleaned = raw.Replace(",", string.Empty, StringComparison.Ordinal).Trim();
        if (!int.TryParse(cleaned, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || parsed <= 0)
        {
            error = $"Quantity '{raw}' must be a positive whole number.";
            return false;
        }

        value = parsed;
        return true;
    }

    public static bool TryParsePositiveQty(string raw, out decimal value, out string? error)
    {
        value = 0m;
        error = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "Quantity is required.";
            return false;
        }

        var cleaned = raw.Replace(",", string.Empty, StringComparison.Ordinal).Trim();
        if (!decimal.TryParse(cleaned, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed)
            || parsed <= 0m)
        {
            error = $"Quantity '{raw}' must be a positive number.";
            return false;
        }

        if (!Muhaasib.Domain.Common.QuantityRules.HasValidScale(parsed))
        {
            error = $"Quantity '{raw}' cannot have more than {Muhaasib.Domain.Common.QuantityRules.MaxScale} decimal places.";
            return false;
        }

        value = Muhaasib.Domain.Common.QuantityRules.NormalizeScale(parsed);
        return true;
    }

    public static async Task<OpeningBalanceReconciliationReportDto> BuildReconciliationReportAsync(
        IReportingDbContext db,
        Guid tenantId,
        CancellationToken ct)
    {
        var session = await db.Set<OpeningBalanceMigrationSession>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId, ct);

        var controlTotals = ParseControlTotals(session?.ControlTotalsJson);

        var batches = await db.Set<OpeningBalanceBatch>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(b => b.TenantId == tenantId && b.Status != OpeningBalanceBatchStatus.Discarded)
            .Select(b => new { b.Category, b.Status, b.TotalAmount, b.InvalidRows, b.DuplicateRows })
            .ToListAsync(ct);

        var journalRows = await db.Set<OpeningBalanceJournalEntry>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId)
            .Select(e => new { e.Category, e.AccountCode, e.AccountName, e.AccountSide, e.Debit, e.Credit })
            .ToListAsync(ct);

        var categories = new List<OpeningBalanceCategoryReconciliationDto>(OpeningBalanceCategory.Ordered.Count);
        var blockingReasons = new List<string>();
        var hasBlockingStaged = false;

        foreach (var cat in OpeningBalanceCategory.Ordered)
        {
            var (accountCode, _, side) = OpeningBalanceCategory.GetControlAccount(cat);
            var isAsset = side == OpeningBalanceAccountSide.Asset;
            var entered = controlTotals.GetValueOrDefault(cat, 0m);

            var catBatches = batches.Where(b => string.Equals(b.Category, cat, StringComparison.OrdinalIgnoreCase)).ToList();
            var stagedValid = Money.Round2(catBatches
                .Where(b => b.Status == OpeningBalanceBatchStatus.Staged && b.InvalidRows == 0 && b.DuplicateRows == 0)
                .Sum(b => b.TotalAmount));
            var pendingStagedCount = catBatches.Count(b => b.Status == OpeningBalanceBatchStatus.Staged);
            var blockingCount = catBatches.Count(b => b.Status == OpeningBalanceBatchStatus.Staged && (b.InvalidRows > 0 || b.DuplicateRows > 0));
            if (pendingStagedCount > 0)
            {
                hasBlockingStaged = true;
                blockingReasons.Add($"{cat}: {pendingStagedCount} staged batch(es) have not been committed or discarded.");
            }

            var subEntries = journalRows
                .Where(j => string.Equals(j.Category, cat, StringComparison.OrdinalIgnoreCase)
                    && j.AccountSide != OpeningBalanceAccountSide.Equity)
                .ToList();

            var posted = Money.Round2(isAsset
                ? subEntries.Sum(j => j.Debit - j.Credit)
                : subEntries.Sum(j => j.Credit - j.Debit));

            var diff = Money.Round2(posted - entered);
            var matches = diff == 0m;
            if (!matches)
            {
                blockingReasons.Add($"{cat}: posted total ({posted:0.00}) differs from entered control total ({entered:0.00}) by {diff:0.00}.");
            }

            categories.Add(new OpeningBalanceCategoryReconciliationDto(
                cat,
                accountCode,
                side,
                entered,
                stagedValid,
                posted,
                diff,
                matches,
                subEntries.Count,
                pendingStagedCount,
                blockingCount));
        }

        var tbLines = new List<OpeningBalanceTrialBalanceLineDto>();
        decimal totalAssets = 0m;
        decimal totalLiabilities = 0m;

        foreach (var cat in OpeningBalanceCategory.Ordered)
        {
            var (code, name, side) = OpeningBalanceCategory.GetControlAccount(cat);
            var matching = journalRows.Where(j => j.AccountCode == code).ToList();
            var debit = Money.Round2(matching.Sum(j => j.Debit));
            var credit = Money.Round2(matching.Sum(j => j.Credit));
            if (debit == 0m && credit == 0m) continue;

            if (side == OpeningBalanceAccountSide.Asset)
                totalAssets += debit - credit;
            else if (side == OpeningBalanceAccountSide.Liability)
                totalLiabilities += credit - debit;

            tbLines.Add(new OpeningBalanceTrialBalanceLineDto(code, name, side, debit, credit));
        }

        var equityRows = journalRows.Where(j => j.AccountCode == OpeningBalanceEquityAccount.Code).ToList();
        var eqDebitSum = Money.Round2(equityRows.Sum(j => j.Debit));
        var eqCreditSum = Money.Round2(equityRows.Sum(j => j.Credit));
        var netEquity = Money.Round2(eqCreditSum - eqDebitSum);

        var equityLineDebit = netEquity < 0m ? Math.Abs(netEquity) : 0m;
        var equityLineCredit = netEquity > 0m ? netEquity : 0m;
        if (equityLineDebit > 0m || equityLineCredit > 0m || journalRows.Count > 0)
        {
            tbLines.Add(new OpeningBalanceTrialBalanceLineDto(
                OpeningBalanceEquityAccount.Code,
                OpeningBalanceEquityAccount.Name,
                OpeningBalanceAccountSide.Equity,
                equityLineDebit,
                equityLineCredit));
        }

        var totalDebits = Money.Round2(tbLines.Sum(l => l.Debit));
        var totalCredits = Money.Round2(tbLines.Sum(l => l.Credit));
        var tbDiff = Money.Round2(totalDebits - totalCredits);
        var isBalanced = tbDiff == 0m && Money.Round2(totalAssets - totalLiabilities) == netEquity;

        if (!isBalanced)
        {
            blockingReasons.Add($"Trial balance is out of balance by {tbDiff:0.00}.");
        }

        var trialBalance = new OpeningBalanceTrialBalanceDto(
            tbLines,
            Money.Round2(totalAssets),
            Money.Round2(totalLiabilities),
            netEquity,
            totalDebits,
            totalCredits,
            tbDiff,
            isBalanced);

        var isCompleted = session?.IsCompleted == true;
        var canSignOff = !isCompleted && !hasBlockingStaged && isBalanced && categories.All(c => c.Matches);

        return new OpeningBalanceReconciliationReportDto(
            session?.Id,
            session?.AsOfDate,
            session?.Status ?? OpeningBalanceSessionStatus.Draft,
            categories,
            trialBalance,
            hasBlockingStaged,
            canSignOff,
            blockingReasons);
    }

    public static async Task<Branch?> FindBranchByCodeAsync(
        IAppDbContext db,
        Guid tenantId,
        string branchCode,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(branchCode)) return null;
        var upper = branchCode.Trim().ToUpperInvariant();
        return await db.Set<Branch>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.TenantId == tenantId && b.Code == upper, ct);
    }

    public static async Task<Customer?> FindCustomerAsync(
        IAppDbContext db,
        Guid tenantId,
        string? phone,
        string? name,
        CancellationToken ct)
    {
        var normPhone = NormalizePhone(phone);
        if (!string.IsNullOrEmpty(normPhone))
        {
            var candidates = await db.Set<Customer>()
                .IgnoreQueryFilters()
                .Where(c => c.TenantId == tenantId && c.Phone != null)
                .ToListAsync(ct);

            var byPhone = candidates.Where(c => NormalizePhone(c.Phone) == normPhone).ToList();
            if (byPhone.Count == 1) return byPhone[0];
            if (byPhone.Count > 1) return null; // caller checks ambiguity separately
        }

        if (!string.IsNullOrWhiteSpace(name))
        {
            var lowerName = name.Trim().ToLowerInvariant();
            var tracked = db.ChangeTracker.Entries<Customer>()
                .FirstOrDefault(e => e.Entity.TenantId == tenantId && e.Entity.Name.ToLowerInvariant() == lowerName);
            if (tracked is not null) return tracked.Entity;

            var byName = await db.Set<Customer>()
                .IgnoreQueryFilters()
                .Where(c => c.TenantId == tenantId && c.Name.ToLower() == lowerName)
                .ToListAsync(ct);
            if (byName.Count == 1) return byName[0];
        }

        return null;
    }

    public static string BuildEntityKey(string category, IReadOnlyDictionary<string, string> norm)
    {
        return category switch
        {
            OpeningBalanceCategory.Customers =>
                !string.IsNullOrWhiteSpace(GetCell(norm, "phone"))
                    ? $"cust:phone:{NormalizePhone(GetCell(norm, "phone"))}"
                    : $"cust:name:{GetCell(norm, "name").ToLowerInvariant()}",
            OpeningBalanceCategory.Suppliers =>
                !string.IsNullOrWhiteSpace(GetCell(norm, "phone"))
                    ? $"supp:phone:{NormalizePhone(GetCell(norm, "phone"))}"
                    : $"supp:name:{GetCell(norm, "name").ToLowerInvariant()}",
            OpeningBalanceCategory.Savings =>
                !string.IsNullOrWhiteSpace(GetCell(norm, "customer_phone"))
                    ? $"sav:phone:{NormalizePhone(GetCell(norm, "customer_phone"))}"
                    : $"sav:name:{GetCell(norm, "customer_name").ToLowerInvariant()}",
            OpeningBalanceCategory.Inventory =>
                $"inv:{GetCell(norm, "branch_code").ToUpperInvariant()}:{(string.IsNullOrWhiteSpace(GetCell(norm, "sku")) ? GetCell(norm, "product_name").ToLowerInvariant() : GetCell(norm, "sku").ToLowerInvariant())}",
            OpeningBalanceCategory.ShopCash =>
                $"shopcash:{GetCell(norm, "branch_code").ToUpperInvariant()}",
            OpeningBalanceCategory.WorkerCash =>
                $"workercash:{GetCell(norm, "worker_email").ToLowerInvariant()}",
            _ =>
                $"acct:{category.ToLowerInvariant()}:{GetCell(norm, "account_code").ToUpperInvariant()}"
        };
    }

    public static bool IsUniqueViolation(DbUpdateException ex)
        => CashHelper.IsUniqueViolation(ex);
}
