using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Application.Cash;
using Muhaasib.Application.Platform;
using Muhaasib.Domain.Cash;
using Muhaasib.Domain.Catalog;
using Muhaasib.Domain.Common;
using Muhaasib.Domain.Customers;
using Muhaasib.Domain.Exceptions;
using Muhaasib.Domain.Identity;
using Muhaasib.Domain.Inventory;
using Muhaasib.Domain.OpeningBalances;
using Muhaasib.Domain.Savings;
using Muhaasib.Domain.Suppliers;
using Muhaasib.Domain.Tenancy;
using Muhaasib.Domain.Wasooli;

namespace Muhaasib.Application.OpeningBalances;

// ─── Configure Session & Entered Control Totals ───────────────────────────────

public record ConfigureOpeningBalanceSessionCommand(
    DateOnly AsOfDate,
    IReadOnlyList<OpeningBalanceCategoryControlTotalInput> ControlTotals)
    : IRequest<OpeningBalanceSessionDto>, IRequiresOwner, IOnlineOnlyOperation, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "opening_balances.session.configure";
    public bool IdempotencyRequired => true;
}

public class ConfigureOpeningBalanceSessionValidator : AbstractValidator<ConfigureOpeningBalanceSessionCommand>
{
    public ConfigureOpeningBalanceSessionValidator()
    {
        RuleFor(x => x.AsOfDate).NotEqual(default(DateOnly));
        RuleFor(x => x.ControlTotals).NotNull();
        RuleForEach(x => x.ControlTotals).ChildRules(item =>
        {
            item.RuleFor(i => i.Category).NotEmpty().Must(OpeningBalanceCategory.IsValid)
                .WithMessage("Invalid opening-balance category.");
            item.RuleFor(i => i.EnteredTotal)
                .GreaterThanOrEqualTo(0m)
                .LessThanOrEqualTo(OpeningBalanceLimits.MaxAmount)
                .Must(v => decimal.Round(v, 2) == v)
                .WithMessage("Entered control total must be non-negative with at most 2 decimal places.");
        });
    }
}

public class ConfigureOpeningBalanceSessionHandler
    : IRequestHandler<ConfigureOpeningBalanceSessionCommand, OpeningBalanceSessionDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;

    public ConfigureOpeningBalanceSessionHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
        _clientContext = clientContext;
    }

    public async Task<OpeningBalanceSessionDto> Handle(ConfigureOpeningBalanceSessionCommand request, CancellationToken ct)
    {
        OpeningBalanceHelper.EnsureOnlineOnly(_clientContext, "Configuring opening balances");
        _ = OpeningBalanceHelper.RequireDeviceId(_scope, _clientContext);

        var now = _clock.UtcNow;
        var session = await OpeningBalanceHelper.GetOrCreateSessionAsync(
            _db, _scope.TenantId, _scope.UserId, request.AsOfDate, now, ct);

        var totals = OpeningBalanceHelper.ParseControlTotals(session.ControlTotalsJson);
        foreach (var item in request.ControlTotals)
        {
            var canonical = OpeningBalanceCategory.NormalizeOrThrow(item.Category);
            totals[canonical] = Money.Round2(item.EnteredTotal);
        }

        session.Configure(request.AsOfDate, OpeningBalanceHelper.SerializeJson(totals), now);

        await _audit.WriteAsync(
            null,
            "opening_balances.session_configured",
            "OpeningBalanceMigrationSession",
            session.Id.ToString(),
            new { session.AsOfDate, ControlTotals = totals },
            ct);

        await _db.SaveChangesAsync(ct);
        return OpeningBalanceHelper.MapSessionDto(session);
    }
}

// ─── Stage Manual or CSV/XLSX Import Batch ────────────────────────────────────

public record StageOpeningBalanceImportCommand(
    string Category,
    string SourceFormat,
    DateOnly? AsOfDate,
    string? FileName,
    byte[]? FileBytes,
    IReadOnlyList<Dictionary<string, string>>? ManualRows)
    : IRequest<OpeningBalanceBatchDetailDto>, IRequiresOwner, IOnlineOnlyOperation, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "opening_balances.batch.stage";
    public bool IdempotencyRequired => true;
}

public class StageOpeningBalanceImportValidator : AbstractValidator<StageOpeningBalanceImportCommand>
{
    public StageOpeningBalanceImportValidator()
    {
        RuleFor(x => x.Category).NotEmpty().Must(OpeningBalanceCategory.IsValid)
            .WithMessage("Invalid opening-balance category.");
        RuleFor(x => x.SourceFormat).NotEmpty().Must(f => OpeningBalanceSourceFormat.All.Contains(f.Trim()))
            .WithMessage("Supported formats: Manual, Csv, Xlsx.");
        RuleFor(x => x.FileName).MaximumLength(OpeningBalanceLimits.MaxFileNameLength).When(x => x.FileName is not null);
    }
}

public class StageOpeningBalanceImportHandler
    : IRequestHandler<StageOpeningBalanceImportCommand, OpeningBalanceBatchDetailDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;

    public StageOpeningBalanceImportHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
        _clientContext = clientContext;
    }

    public async Task<OpeningBalanceBatchDetailDto> Handle(StageOpeningBalanceImportCommand request, CancellationToken ct)
    {
        OpeningBalanceHelper.EnsureOnlineOnly(_clientContext, "Staging opening-balance imports");
        var deviceId = OpeningBalanceHelper.RequireDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(null, _clientContext);

        var category = OpeningBalanceCategory.NormalizeOrThrow(request.Category);
        var format = OpeningBalanceSourceFormat.NormalizeOrThrow(request.SourceFormat);
        var now = _clock.UtcNow;
        var defaultDate = request.AsOfDate ?? _clock.BusinessDate;

        var session = await OpeningBalanceHelper.GetOrCreateSessionAsync(
            _db, _scope.TenantId, _scope.UserId, defaultDate, now, ct);
        session.EnsureOpen();
        var asOfDate = request.AsOfDate ?? session.AsOfDate;

        List<OpeningBalanceCsvCodec.ParsedRow> parsedRows;
        string payloadHash;

        if (format == OpeningBalanceSourceFormat.Manual)
        {
            if (request.ManualRows is null || request.ManualRows.Count == 0)
                throw new DomainValidationException("opening_balance_file_empty", "At least one row is required.");
            if (request.ManualRows.Count > OpeningBalanceLimits.MaxRowsPerBatch)
                throw new DomainValidationException("opening_balance_too_many_rows", $"Import exceeds maximum of {OpeningBalanceLimits.MaxRowsPerBatch} rows.");

            var normalizedManualRows = request.ManualRows.Select(r =>
            {
                var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (k, v) in r)
                {
                    if (OpeningBalanceText.ContainsInvalidCharacters(k) || (v is not null && OpeningBalanceText.ContainsInvalidCharacters(v)))
                        throw new DomainValidationException("invalid_opening_balance_file", "Row contains invalid NUL or surrogate characters.");
                    dict[OpeningBalanceCsvCodec.NormalizeHeader(k)] = (v ?? string.Empty).Trim();
                }
                return dict;
            }).ToList();

            parsedRows = normalizedManualRows.Select((dict, idx) => new OpeningBalanceCsvCodec.ParsedRow(idx + 1, dict)).ToList();
            payloadHash = OpeningBalanceHelper.ComputePayloadHash(category, format, asOfDate, normalizedManualRows);
        }
        else
        {
            if (request.FileBytes is null || request.FileBytes.Length == 0)
                throw new DomainValidationException("opening_balance_file_empty", "Uploaded file is empty.");

            var table = format == OpeningBalanceSourceFormat.Csv
                ? OpeningBalanceCsvCodec.ReadUtf8(request.FileBytes)
                : OpeningBalanceXlsxCodec.ReadSheet(request.FileBytes, category);

            if (table.Rows.Count == 0)
                throw new DomainValidationException("opening_balance_file_empty", "Uploaded file contains headers but no data rows.");

            parsedRows = table.Rows.ToList();
            payloadHash = OpeningBalanceHelper.ComputeBytesHash(category, format, asOfDate, request.FileBytes);
        }

        // Idempotent retry by payload hash (if already staged or posted with identical content for this category)
        var existingBatch = await _db.Set<OpeningBalanceBatch>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.TenantId == _scope.TenantId
                && b.SessionId == session.Id
                && b.Category == category
                && b.PayloadHash == payloadHash
                && b.Status != OpeningBalanceBatchStatus.Discarded, ct);

        if (existingBatch is not null)
        {
            var existingLines = await _db.Set<OpeningBalanceStagedLine>()
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(l => l.TenantId == _scope.TenantId && l.BatchId == existingBatch.Id)
                .OrderBy(l => l.LineNumber)
                .ToListAsync(ct);

            return new OpeningBalanceBatchDetailDto(
                OpeningBalanceHelper.MapBatchSummary(existingBatch, idempotentReplay: true),
                existingLines.Select(OpeningBalanceHelper.MapLineDto).ToList());
        }

        // Load cross-batch keys (active Staged or Posted batches for same category)
        var existingEntityKeys = await _db.Set<OpeningBalanceStagedLine>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Join(_db.Set<OpeningBalanceBatch>().IgnoreQueryFilters().AsNoTracking(),
                l => l.BatchId, b => b.Id,
                (l, b) => new { l.TenantId, b.Category, b.Status, l.EntityKey, l.ExternalRef })
            .Where(x => x.TenantId == _scope.TenantId
                && x.Category == category
                && x.Status != OpeningBalanceBatchStatus.Discarded)
            .Select(x => new { x.EntityKey, x.ExternalRef })
            .ToListAsync(ct);

        var priorKeys = existingEntityKeys
            .Where(x => !string.IsNullOrWhiteSpace(x.EntityKey))
            .Select(x => x.EntityKey!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var priorRefs = existingEntityKeys
            .Where(x => !string.IsNullOrWhiteSpace(x.ExternalRef))
            .Select(x => x.ExternalRef!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Preload reference lookups for validation
        var ctx = await LoadValidationContextAsync(_scope.TenantId, category, ct);

        var batchId = Guid.NewGuid();
        var seenInBatchKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenInBatchRefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenResolvedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stagedLines = new List<OpeningBalanceStagedLine>(parsedRows.Count);
        int validCount = 0, invalidCount = 0, dupCount = 0;
        decimal totalAmount = 0m;

        foreach (var row in parsedRows)
        {
            var (normalized, externalRef, entityKey, amount, qty, unitCost, issues, isDup) =
                ValidateRow(category, row.Cells, ctx, seenInBatchKeys, seenInBatchRefs, seenResolvedIds, priorKeys, priorRefs);

            var isValid = issues.Count == 0 && !isDup;
            if (isDup) dupCount++;
            if (isValid)
            {
                validCount++;
                totalAmount = Money.Round2(totalAmount + amount);
            }
            else if (!isDup)
            {
                invalidCount++;
            }

            // Keep raw oversized values in NormalizedDataJson while bounding column values so staging returns diagnostics instead of throwing.
            var safeExternalRef = externalRef is not null && externalRef.Length <= OpeningBalanceLimits.MaxRefLength ? externalRef : null;
            var safeEntityKey = entityKey is not null && entityKey.Length <= OpeningBalanceLimits.MaxEntityKeyLength ? entityKey : null;
            var safeAmount = amount is >= 0m and <= OpeningBalanceLimits.MaxAmount ? amount : 0m;

            stagedLines.Add(OpeningBalanceStagedLine.Create(
                _scope.TenantId,
                batchId,
                row.LineNumber,
                safeExternalRef,
                safeEntityKey,
                safeAmount,
                qty,
                unitCost,
                OpeningBalanceHelper.SerializeJson(normalized),
                isValid,
                isDup,
                OpeningBalanceHelper.SerializeJson(issues),
                now));
        }

        // Re-create batch with exact generated Id aligned to lines
        var batch = OpeningBalanceBatch.Rehydrate(
            batchId,
            _scope.TenantId,
            session.Id,
            OpeningBalanceHelper.GenerateBatchNumber(asOfDate, batchId),
            category,
            format,
            request.FileName,
            OpeningBalanceBatchStatus.Staged,
            asOfDate,
            payloadHash,
            parsedRows.Count,
            validCount,
            invalidCount,
            dupCount,
            totalAmount,
            _scope.UserId,
            deviceId,
            operationId,
            postedByUserId: null,
            postedByDeviceId: null,
            postedAt: null,
            now,
            now);

        await _db.Set<OpeningBalanceBatch>().AddAsync(batch, ct);
        await _db.Set<OpeningBalanceStagedLine>().AddRangeAsync(stagedLines, ct);

        await _audit.WriteAsync(
            null,
            "opening_balances.batch_staged",
            "OpeningBalanceBatch",
            batch.Id.ToString(),
            new { batch.BatchNumber, batch.Category, batch.SourceFormat, batch.TotalRows, batch.ValidRows, batch.InvalidRows, batch.DuplicateRows, batch.TotalAmount },
            ct);

        await _db.SaveChangesAsync(ct);

        return new OpeningBalanceBatchDetailDto(
            OpeningBalanceHelper.MapBatchSummary(batch),
            stagedLines.Select(OpeningBalanceHelper.MapLineDto).ToList());
    }

    private sealed class ValidationContext
    {
        public Dictionary<string, Branch> BranchesByCode { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public List<Customer> Customers { get; init; } = new();
        public List<Supplier> Suppliers { get; init; } = new();
        public Dictionary<string, ProductVariant> VariantsBySku { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public List<Product> Products { get; init; } = new();
        public Dictionary<string, User> UsersByEmail { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, FinancialAccount> AccountsByCode { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<Guid> CustomersWithOpeningBalance { get; init; } = new();
        public HashSet<Guid> SuppliersWithOpeningBalance { get; init; } = new();
        public HashSet<Guid> SavingsWithOpeningBalance { get; init; } = new();
        public HashSet<Guid> WorkersWithOpeningBalance { get; init; } = new();
        public HashSet<Guid> AccountsWithOpeningBalance { get; init; } = new();
        public HashSet<(Guid BranchId, Guid ProductId, Guid? VariantId)> InventoryWithOpeningBalance { get; init; } = new();
        public Dictionary<(Guid ProductId, Guid? VariantId), decimal> CostPoolQtyByKey { get; init; } = new();
    }

    private async Task<ValidationContext> LoadValidationContextAsync(Guid tenantId, string category, CancellationToken ct)
    {
        var branches = await _db.Set<Branch>().IgnoreQueryFilters().AsNoTracking()
            .Where(b => b.TenantId == tenantId)
            .ToListAsync(ct);

        var customers = category is OpeningBalanceCategory.Customers or OpeningBalanceCategory.Savings
            ? await _db.Set<Customer>().IgnoreQueryFilters().AsNoTracking().Where(c => c.TenantId == tenantId).ToListAsync(ct)
            : new List<Customer>();

        var suppliers = category == OpeningBalanceCategory.Suppliers
            ? await _db.Set<Supplier>().IgnoreQueryFilters().AsNoTracking().Where(s => s.TenantId == tenantId).ToListAsync(ct)
            : new List<Supplier>();

        var variants = category == OpeningBalanceCategory.Inventory
            ? await _db.Set<ProductVariant>().IgnoreQueryFilters().AsNoTracking().Where(v => v.TenantId == tenantId).ToListAsync(ct)
            : new List<ProductVariant>();

        var products = category == OpeningBalanceCategory.Inventory
            ? await _db.Set<Product>().IgnoreQueryFilters().AsNoTracking().Where(p => p.TenantId == tenantId).ToListAsync(ct)
            : new List<Product>();

        var users = category == OpeningBalanceCategory.WorkerCash
            ? await _db.Set<User>().IgnoreQueryFilters().AsNoTracking().Where(u => u.TenantId == tenantId).ToListAsync(ct)
            : new List<User>();

        var accounts = OpeningBalanceCategory.FinancialAccountCategories.Contains(category)
            ? await _db.Set<FinancialAccount>().IgnoreQueryFilters().AsNoTracking().Where(a => a.TenantId == tenantId).ToListAsync(ct)
            : new List<FinancialAccount>();

        var custObs = category == OpeningBalanceCategory.Customers
            ? (await _db.Set<CustomerLedgerEntry>().IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.TenantId == tenantId && e.EntryType == CustomerLedgerEntryType.OpeningBalance)
                .Select(e => e.CustomerId).Distinct().ToListAsync(ct)).ToHashSet()
            : new HashSet<Guid>();

        var suppObs = category == OpeningBalanceCategory.Suppliers
            ? (await _db.Set<SupplierLedgerEntry>().IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.TenantId == tenantId && e.EntryType == SupplierLedgerEntryType.OpeningBalance)
                .Select(e => e.SupplierId).Distinct().ToListAsync(ct)).ToHashSet()
            : new HashSet<Guid>();

        var savObs = category == OpeningBalanceCategory.Savings
            ? (await _db.Set<CustomerSavingsLedgerEntry>().IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.TenantId == tenantId && e.EntryType == SavingsLedgerEntryType.OpeningBalance)
                .Select(e => e.CustomerId).Distinct().ToListAsync(ct)).ToHashSet()
            : new HashSet<Guid>();

        var workerObs = category == OpeningBalanceCategory.WorkerCash
            ? (await _db.Set<WorkerCashLedgerEntry>().IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.TenantId == tenantId && e.EntryType == WorkerCashLedgerEntryType.OpeningBalance)
                .Select(e => e.WorkerUserId).Distinct().ToListAsync(ct)).ToHashSet()
            : new HashSet<Guid>();

        var acctObs = OpeningBalanceCategory.FinancialAccountCategories.Contains(category)
            ? (await _db.Set<FinancialAccountLedgerEntry>().IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.TenantId == tenantId && e.EntryType == FinancialAccountLedgerEntryType.OpeningBalance)
                .Select(e => e.AccountId).Distinct().ToListAsync(ct)).ToHashSet()
            : new HashSet<Guid>();

        var invObs = category == OpeningBalanceCategory.Inventory
            ? (await _db.Set<InventoryMovement>().IgnoreQueryFilters().AsNoTracking()
                .Where(m => m.TenantId == tenantId && m.MovementType == MovementType.OpeningBalance)
                .Select(m => new { m.BranchId, m.ProductId, m.ProductVariantId })
                .ToListAsync(ct))
                .Select(x => (x.BranchId, x.ProductId, x.ProductVariantId))
                .ToHashSet()
            : new HashSet<(Guid, Guid, Guid?)>();

        var poolQtys = category == OpeningBalanceCategory.Inventory
            ? (await _db.Set<InventoryCostPool>().IgnoreQueryFilters().AsNoTracking()
                .Where(p => p.TenantId == tenantId)
                .Select(p => new { p.ProductId, p.ProductVariantId, p.TotalQty })
                .ToListAsync(ct))
                .ToDictionary(x => (x.ProductId, x.ProductVariantId), x => x.TotalQty)
            : new Dictionary<(Guid, Guid?), decimal>();

        return new ValidationContext
        {
            BranchesByCode = branches.ToDictionary(b => b.Code, StringComparer.OrdinalIgnoreCase),
            Customers = customers,
            Suppliers = suppliers,
            VariantsBySku = variants.ToDictionary(v => v.Sku, StringComparer.OrdinalIgnoreCase),
            Products = products,
            UsersByEmail = users.ToDictionary(u => u.Email, StringComparer.OrdinalIgnoreCase),
            AccountsByCode = accounts.ToDictionary(a => a.Code, StringComparer.OrdinalIgnoreCase),
            CustomersWithOpeningBalance = custObs,
            SuppliersWithOpeningBalance = suppObs,
            SavingsWithOpeningBalance = savObs,
            WorkersWithOpeningBalance = workerObs,
            AccountsWithOpeningBalance = acctObs,
            InventoryWithOpeningBalance = invObs,
            CostPoolQtyByKey = poolQtys
        };
    }

    private static (
        Dictionary<string, string> Normalized,
        string? ExternalRef,
        string? EntityKey,
        decimal Amount,
        decimal? Qty,
        decimal? UnitCost,
        List<OpeningBalanceLineIssueDto> Issues,
        bool IsDuplicate)
        ValidateRow(
            string category,
            IReadOnlyDictionary<string, string> row,
            ValidationContext ctx,
            HashSet<string> seenKeys,
            HashSet<string> seenRefs,
            HashSet<string> seenResolvedIds,
            HashSet<string> priorKeys,
            HashSet<string> priorRefs)
    {
        var issues = new List<OpeningBalanceLineIssueDto>();
        var norm = new Dictionary<string, string>(row, StringComparer.OrdinalIgnoreCase);
        var extRef = OpeningBalanceHelper.GetCell(row, "external_ref", "ref", "reference");
        if (extRef.Length > OpeningBalanceLimits.MaxRefLength)
            issues.Add(new("external_ref", "invalid_opening_balance_ref", $"External reference exceeds {OpeningBalanceLimits.MaxRefLength} characters.", false));

        var notes = OpeningBalanceHelper.GetCell(row, "notes");
        if (notes.Length > OpeningBalanceLimits.MaxNotesLength)
            issues.Add(new("notes", "invalid_opening_balance_notes", $"Notes exceed {OpeningBalanceLimits.MaxNotesLength} characters.", false));

        decimal amount = 0m;
        decimal? qty = null;
        decimal? unitCost = null;
        var isDuplicate = false;

        switch (category)
        {
            case OpeningBalanceCategory.Customers:
            {
                var name = OpeningBalanceHelper.GetCell(row, "name", "customer_name");
                var phone = OpeningBalanceHelper.GetCell(row, "phone", "customer_phone");
                var balanceRaw = OpeningBalanceHelper.GetCell(row, "opening_balance", "balance", "amount");
                var creditLimitRaw = OpeningBalanceHelper.GetCell(row, "credit_limit");
                if (string.IsNullOrWhiteSpace(name))
                    issues.Add(new("name", "customer_name_required", "Customer name is required.", false));
                if (!OpeningBalanceHelper.TryParseNonNegativeMoney(balanceRaw, out amount, out var amtErr))
                    issues.Add(new("opening_balance", "invalid_opening_balance_amount", amtErr!, false));
                if (!string.IsNullOrWhiteSpace(creditLimitRaw) && !OpeningBalanceHelper.TryParseNonNegativeMoney(creditLimitRaw, out _, out var clErr))
                    issues.Add(new("credit_limit", "invalid_credit_limit", clErr!, false));

                var matched = MatchCustomers(ctx.Customers, phone, name);
                if (matched.Count > 1)
                    issues.Add(new("customer", "ambiguous_customer_match", "Multiple existing customers match this phone/name.", true));
                else if (matched.Count == 1)
                {
                    if (ctx.CustomersWithOpeningBalance.Contains(matched[0].Id))
                    {
                        isDuplicate = true;
                        issues.Add(new("customer", "duplicate_opening_balance", $"Customer '{matched[0].Name}' already has a posted opening balance.", true));
                    }
                    else if (!seenResolvedIds.Add($"cust:{matched[0].Id}"))
                    {
                        isDuplicate = true;
                        issues.Add(new("customer", "duplicate_in_batch", $"Customer '{matched[0].Name}' appears multiple times in this import.", true));
                    }
                }

                var address = OpeningBalanceHelper.GetCell(row, "address");
                if (!string.IsNullOrEmpty(address))
                {
                    try { Customer.NormalizeAddress(address); }
                    catch (DomainValidationException ex) { issues.Add(new("address", ex.Code, ex.Message, false)); }
                }

                var labelsRaw = OpeningBalanceHelper.GetCell(row, "labels");
                if (!string.IsNullOrEmpty(labelsRaw))
                {
                    try
                    {
                        var labelList = labelsRaw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                        Customer.NormalizeLabels(labelList);
                    }
                    catch (DomainValidationException ex) { issues.Add(new("labels", ex.Code, ex.Message, false)); }
                }

                norm["name"] = name;
                norm["phone"] = phone;
                break;
            }
            case OpeningBalanceCategory.Suppliers:
            {
                var name = OpeningBalanceHelper.GetCell(row, "name", "supplier_name");
                var phone = OpeningBalanceHelper.GetCell(row, "phone", "supplier_phone");
                var balanceRaw = OpeningBalanceHelper.GetCell(row, "opening_balance", "balance", "amount");
                if (string.IsNullOrWhiteSpace(name))
                    issues.Add(new("name", "supplier_name_required", "Supplier name is required.", false));
                if (!OpeningBalanceHelper.TryParseNonNegativeMoney(balanceRaw, out amount, out var amtErr))
                    issues.Add(new("opening_balance", "invalid_opening_balance_amount", amtErr!, false));

                var matched = MatchSuppliers(ctx.Suppliers, phone, name);
                if (matched.Count > 1)
                    issues.Add(new("supplier", "ambiguous_supplier_match", "Multiple existing suppliers match this phone/name.", true));
                else if (matched.Count == 1)
                {
                    if (ctx.SuppliersWithOpeningBalance.Contains(matched[0].Id))
                    {
                        isDuplicate = true;
                        issues.Add(new("supplier", "duplicate_opening_balance", $"Supplier '{matched[0].Name}' already has a posted opening balance.", true));
                    }
                    else if (!seenResolvedIds.Add($"supp:{matched[0].Id}"))
                    {
                        isDuplicate = true;
                        issues.Add(new("supplier", "duplicate_in_batch", $"Supplier '{matched[0].Name}' appears multiple times in this import.", true));
                    }
                }

                norm["name"] = name;
                norm["phone"] = phone;
                break;
            }
            case OpeningBalanceCategory.Savings:
            {
                var phone = OpeningBalanceHelper.GetCell(row, "customer_phone", "phone");
                var name = OpeningBalanceHelper.GetCell(row, "customer_name", "name");
                var balanceRaw = OpeningBalanceHelper.GetCell(row, "opening_balance", "balance", "amount");
                if (string.IsNullOrWhiteSpace(phone) && string.IsNullOrWhiteSpace(name))
                    issues.Add(new("customer", "customer_required", "Customer phone or name is required.", false));
                if (!OpeningBalanceHelper.TryParseNonNegativeMoney(balanceRaw, out amount, out var amtErr))
                    issues.Add(new("opening_balance", "invalid_opening_balance_amount", amtErr!, false));
                else if (amount <= 0m)
                    issues.Add(new("opening_balance", "invalid_opening_balance_amount", "Savings opening balance must be greater than zero.", false));

                var matched = MatchCustomers(ctx.Customers, phone, name);
                if (matched.Count == 0 && (!string.IsNullOrWhiteSpace(phone) || !string.IsNullOrWhiteSpace(name)))
                    issues.Add(new("customer", "customer_not_found", "Customer not found. Import/create the customer before posting savings opening balance.", false));
                else if (matched.Count > 1)
                    issues.Add(new("customer", "ambiguous_customer_match", "Multiple customers match this phone/name.", true));
                else if (matched.Count == 1)
                {
                    if (ctx.SavingsWithOpeningBalance.Contains(matched[0].Id))
                    {
                        isDuplicate = true;
                        issues.Add(new("customer", "duplicate_opening_balance", $"Customer '{matched[0].Name}' already has a posted savings opening balance.", true));
                    }
                    else if (!seenResolvedIds.Add($"sav:{matched[0].Id}"))
                    {
                        isDuplicate = true;
                        issues.Add(new("customer", "duplicate_in_batch", $"Customer '{matched[0].Name}' savings opening balance appears multiple times in this import.", true));
                    }
                }

                norm["customer_phone"] = phone;
                norm["customer_name"] = name;
                break;
            }
            case OpeningBalanceCategory.Inventory:
            {
                var branchCode = OpeningBalanceHelper.GetCell(row, "branch_code", "location_code").ToUpperInvariant();
                var sku = OpeningBalanceHelper.GetCell(row, "sku", "variant_sku");
                var productName = OpeningBalanceHelper.GetCell(row, "product_name", "name");
                var prodCategory = OpeningBalanceHelper.GetCell(row, "category");
                var sellPriceRaw = OpeningBalanceHelper.GetCell(row, "sell_price");
                var gstRaw = OpeningBalanceHelper.GetCell(row, "gst_rate");
                var qtyRaw = OpeningBalanceHelper.GetCell(row, "qty", "quantity");
                var costRaw = OpeningBalanceHelper.GetCell(row, "unit_cost", "cost", "wac");

                if (!ctx.BranchesByCode.TryGetValue(branchCode, out var branch))
                    issues.Add(new("branch_code", "branch_not_found", $"Branch code '{branchCode}' was not found.", false));
                else if (!branch.IsActive)
                    issues.Add(new("branch_code", "branch_inactive", $"Branch '{branch.Name}' is inactive.", false));
                else if (!branch.HoldsInventory)
                    issues.Add(new("branch_code", "non_inventory_location_not_allowed", $"Location '{branch.Name}' does not hold inventory.", false));

                if (!OpeningBalanceHelper.TryParsePositiveQty(qtyRaw, out var parsedQty, out var qtyErr))
                    issues.Add(new("qty", "invalid_quantity", qtyErr!, false));
                else
                    qty = parsedQty;

                if (string.IsNullOrWhiteSpace(costRaw))
                    issues.Add(new("unit_cost", "invalid_cost", "Opening unit cost is required.", false));
                else if (!OpeningBalanceHelper.TryParseNonNegativeMoney(costRaw, out var parsedCost, out var costErr))
                    issues.Add(new("unit_cost", "invalid_cost", costErr!, false));
                else
                    unitCost = parsedCost;

                if (qty.HasValue && unitCost.HasValue)
                {
                    try
                    {
                        var derived = Money.Round2(checked(qty.Value * unitCost.Value));
                        if (derived > OpeningBalanceLimits.MaxAmount)
                        {
                            issues.Add(new("opening_balance", "invalid_opening_balance_amount", "Computed inventory value (qty * unit_cost) exceeds numeric(18,2) limit.", false));
                            amount = 0m;
                        }
                        else
                        {
                            amount = derived;
                        }
                    }
                    catch (OverflowException)
                    {
                        issues.Add(new("opening_balance", "invalid_opening_balance_amount", "Computed inventory value (qty * unit_cost) overflows supported decimal range.", false));
                        amount = 0m;
                    }
                }

                Product? existingProduct = null;
                ProductVariant? existingVariant = null;
                var skuProvided = !string.IsNullOrWhiteSpace(sku);
                if (skuProvided && ctx.VariantsBySku.TryGetValue(sku, out var v))
                {
                    existingVariant = v;
                    existingProduct = ctx.Products.FirstOrDefault(p => p.Id == v.ProductId);
                }
                else if (!string.IsNullOrWhiteSpace(productName))
                {
                    var matchingProds = ctx.Products.Where(p => string.Equals(p.Name, productName, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (skuProvided && matchingProds.Count > 0)
                    {
                        // Never discard an explicit unknown SKU by falling back to the base product.
                        issues.Add(new("sku", "variant_not_found", $"SKU '{sku}' does not exist for product '{productName}'. Leave SKU blank for base-product stock or create the variant first.", false));
                    }
                    else if (matchingProds.Count > 1)
                        issues.Add(new("product_name", "ambiguous_product_match", $"Multiple products named '{productName}' exist; specify SKU.", true));
                    else if (matchingProds.Count == 1)
                        existingProduct = matchingProds[0];
                }

                if (existingProduct is null && !issues.Any(i => i.Field == "sku"))
                {
                    if (string.IsNullOrWhiteSpace(productName) || string.IsNullOrWhiteSpace(prodCategory) || string.IsNullOrWhiteSpace(sellPriceRaw))
                    {
                        issues.Add(new("product_name", "product_not_found",
                            "Existing product/SKU not found. Provide product_name, category, and sell_price to create it during import.", false));
                    }
                    else
                    {
                        if (!OpeningBalanceHelper.TryParseNonNegativeMoney(sellPriceRaw, out _, out var spErr))
                            issues.Add(new("sell_price", "invalid_sell_price", spErr!, false));
                        if (!string.IsNullOrWhiteSpace(gstRaw) && !OpeningBalanceHelper.TryParseNonNegativeMoney(gstRaw, out var gst, out var gstErr))
                            issues.Add(new("gst_rate", "invalid_gst_rate", gstErr!, false));
                        else if (!string.IsNullOrWhiteSpace(gstRaw) && OpeningBalanceHelper.TryParseNonNegativeMoney(gstRaw, out var validGst, out _) && validGst > 100m)
                            issues.Add(new("gst_rate", "invalid_gst_rate", "GST rate cannot exceed 100%.", false));
                    }
                }
                else if (existingProduct is not null)
                {
                    if (branch is not null && ctx.InventoryWithOpeningBalance.Contains((branch.Id, existingProduct.Id, existingVariant?.Id)))
                    {
                        isDuplicate = true;
                        issues.Add(new("inventory", "duplicate_opening_balance",
                            $"Opening stock already posted for '{existingProduct.Name}' at '{branch.Code}'.", true));
                    }
                    else if (branch is not null && !seenResolvedIds.Add($"inv:{branch.Id}:{existingProduct.Id}:{existingVariant?.Id}"))
                    {
                        isDuplicate = true;
                        issues.Add(new("inventory", "duplicate_in_batch",
                            $"Opening stock for '{existingProduct.Name}' at '{branch.Code}' appears multiple times in this import.", true));
                    }

                    if (qty.HasValue)
                    {
                        var poolKey = (existingProduct.Id, existingVariant?.Id);
                        var existingPoolQty = ctx.CostPoolQtyByKey.GetValueOrDefault(poolKey, 0);
                        if ((long)existingPoolQty + qty.Value > int.MaxValue)
                        {
                            issues.Add(new("qty", "invalid_quantity", "Combined inventory pool quantity exceeds maximum supported limit.", false));
                        }
                    }
                }

                norm["branch_code"] = branchCode;
                norm["sku"] = sku;
                norm["product_name"] = productName;
                break;
            }
            case OpeningBalanceCategory.ShopCash:
            {
                var branchCode = OpeningBalanceHelper.GetCell(row, "branch_code", "location_code").ToUpperInvariant();
                var balanceRaw = OpeningBalanceHelper.GetCell(row, "opening_balance", "balance", "amount");
                if (!ctx.BranchesByCode.TryGetValue(branchCode, out var branch))
                    issues.Add(new("branch_code", "branch_not_found", $"Branch code '{branchCode}' was not found.", false));
                else if (!branch.IsActive)
                    issues.Add(new("branch_code", "branch_inactive", $"Branch '{branch.Name}' is inactive.", false));
                else if (!branch.MaintainsCashBalance)
                    issues.Add(new("branch_code", "non_shop_location_not_allowed", $"Location '{branch.Name}' does not maintain a cash balance.", false));
                else
                {
                    var acct = ctx.AccountsByCode.Values.FirstOrDefault(a =>
                        a.AccountType == FinancialAccountType.ShopCash && a.BranchId == branch.Id);
                    if (acct is not null && ctx.AccountsWithOpeningBalance.Contains(acct.Id))
                    {
                        isDuplicate = true;
                        issues.Add(new("branch_code", "duplicate_opening_balance", $"ShopCash account for '{branch.Code}' already has a posted opening balance.", true));
                    }
                }

                if (!OpeningBalanceHelper.TryParseNonNegativeMoney(balanceRaw, out amount, out var amtErr))
                    issues.Add(new("opening_balance", "invalid_opening_balance_amount", amtErr!, false));

                norm["branch_code"] = branchCode;
                break;
            }
            case OpeningBalanceCategory.WorkerCash:
            {
                var workerEmail = OpeningBalanceHelper.GetCell(row, "worker_email", "email").ToLowerInvariant();
                var branchCode = OpeningBalanceHelper.GetCell(row, "branch_code", "location_code").ToUpperInvariant();
                var balanceRaw = OpeningBalanceHelper.GetCell(row, "opening_balance", "balance", "amount");

                if (!ctx.UsersByEmail.TryGetValue(workerEmail, out var worker))
                    issues.Add(new("worker_email", "user_not_found", $"Worker user '{workerEmail}' was not found.", false));
                else if (ctx.WorkersWithOpeningBalance.Contains(worker.Id))
                {
                    isDuplicate = true;
                    issues.Add(new("worker_email", "duplicate_opening_balance", $"Worker '{worker.DisplayName}' already has a posted opening cash balance.", true));
                }

                if (!ctx.BranchesByCode.TryGetValue(branchCode, out var branch))
                    issues.Add(new("branch_code", "branch_not_found", $"Branch code '{branchCode}' was not found.", false));
                else if (!branch.IsActive)
                    issues.Add(new("branch_code", "branch_inactive", $"Branch '{branch.Name}' is inactive.", false));

                if (!OpeningBalanceHelper.TryParseNonNegativeMoney(balanceRaw, out amount, out var amtErr))
                    issues.Add(new("opening_balance", "invalid_opening_balance_amount", amtErr!, false));
                else if (amount <= 0m)
                    issues.Add(new("opening_balance", "invalid_opening_balance_amount", "Worker opening cash must be greater than zero.", false));

                norm["worker_email"] = workerEmail;
                norm["branch_code"] = branchCode;
                break;
            }
            default:
            {
                // Bank, Upi, CardClearing, PendingVerificationClearing
                var accountCode = OpeningBalanceHelper.GetCell(row, "account_code", "code").ToUpperInvariant();
                var accountName = OpeningBalanceHelper.GetCell(row, "account_name", "name");
                var last4 = OpeningBalanceHelper.GetCell(row, "account_last4", "last4");
                var balanceRaw = OpeningBalanceHelper.GetCell(row, "opening_balance", "balance", "amount");

                if (string.IsNullOrWhiteSpace(accountCode))
                    issues.Add(new("account_code", "invalid_financial_account_code", "Account code is required.", false));
                else
                {
                    try
                    {
                        accountCode = FinancialAccount.NormalizeCode(accountCode);
                    }
                    catch (DomainValidationException ex)
                    {
                        issues.Add(new("account_code", ex.Code, ex.Message, false));
                    }

                    if (ctx.AccountsByCode.TryGetValue(accountCode, out var existingAcct))
                    {
                        if (!string.Equals(existingAcct.AccountType, category, StringComparison.OrdinalIgnoreCase))
                        {
                            issues.Add(new("account_code", "financial_account_type_mismatch",
                                $"Account '{accountCode}' is of type '{existingAcct.AccountType}', expected '{category}'.", false));
                        }
                        else if (ctx.AccountsWithOpeningBalance.Contains(existingAcct.Id))
                        {
                            isDuplicate = true;
                            issues.Add(new("account_code", "duplicate_opening_balance",
                                $"Account '{accountCode}' already has a posted opening balance.", true));
                        }
                    }
                    else if (string.IsNullOrWhiteSpace(accountName))
                    {
                        issues.Add(new("account_name", "invalid_financial_account",
                            $"Account '{accountCode}' does not exist; provide account_name to create it.", false));
                    }
                }

                if (!string.IsNullOrWhiteSpace(last4) && (last4.Length != 4 || !last4.All(char.IsDigit)))
                    issues.Add(new("account_last4", "invalid_financial_account", "Only the last 4 digits of the account number may be stored.", false));

                if (!OpeningBalanceHelper.TryParseNonNegativeMoney(balanceRaw, out amount, out var amtErr))
                    issues.Add(new("opening_balance", "invalid_opening_balance_amount", amtErr!, false));

                norm["account_code"] = accountCode;
                norm["account_name"] = accountName;
                break;
            }
        }

        var entityKey = OpeningBalanceHelper.BuildEntityKey(category, norm);
        if (!string.IsNullOrWhiteSpace(entityKey))
        {
            if (!seenKeys.Add(entityKey))
            {
                isDuplicate = true;
                issues.Add(new("duplicate", "duplicate_in_batch", $"Duplicate entry '{entityKey}' within this import.", true));
            }
            else if (priorKeys.Contains(entityKey))
            {
                isDuplicate = true;
                issues.Add(new("duplicate", "duplicate_across_batches", $"Entry '{entityKey}' already exists in another staged or posted batch.", true));
            }
        }

        if (!string.IsNullOrWhiteSpace(extRef))
        {
            if (!seenRefs.Add(extRef))
            {
                isDuplicate = true;
                issues.Add(new("external_ref", "duplicate_in_batch", $"Duplicate external_ref '{extRef}' within this import.", true));
            }
            else if (priorRefs.Contains(extRef))
            {
                isDuplicate = true;
                issues.Add(new("external_ref", "duplicate_across_batches", $"external_ref '{extRef}' already exists in another staged or posted batch.", true));
            }
        }

        return (norm, string.IsNullOrWhiteSpace(extRef) ? null : extRef, entityKey, amount, qty, unitCost, issues, isDuplicate);
    }

    private static List<Customer> MatchCustomers(List<Customer> customers, string phone, string name)
    {
        var normPhone = OpeningBalanceHelper.NormalizePhone(phone);
        if (!string.IsNullOrEmpty(normPhone))
        {
            var byPhone = customers.Where(c => OpeningBalanceHelper.NormalizePhone(c.Phone) == normPhone).ToList();
            if (byPhone.Count > 0) return byPhone;
        }
        if (!string.IsNullOrWhiteSpace(name))
        {
            return customers.Where(c => string.Equals(c.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        }
        return new List<Customer>();
    }

    private static List<Supplier> MatchSuppliers(List<Supplier> suppliers, string phone, string name)
    {
        var normPhone = OpeningBalanceHelper.NormalizePhone(phone);
        if (!string.IsNullOrEmpty(normPhone))
        {
            var byPhone = suppliers.Where(s => OpeningBalanceHelper.NormalizePhone(s.Phone) == normPhone).ToList();
            if (byPhone.Count > 0) return byPhone;
        }
        if (!string.IsNullOrWhiteSpace(name))
        {
            return suppliers.Where(s => string.Equals(s.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        }
        return new List<Supplier>();
    }
}

// ─── Commit Validated Batch Atomically ────────────────────────────────────────

public record CommitOpeningBalanceBatchCommand(Guid BatchId)
    : IRequest<OpeningBalanceBatchDetailDto>, IRequiresOwner, IOnlineOnlyOperation, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "opening_balances.batch.commit";
    public bool IdempotencyRequired => true;
}

public class CommitOpeningBalanceBatchValidator : AbstractValidator<CommitOpeningBalanceBatchCommand>
{
    public CommitOpeningBalanceBatchValidator() => RuleFor(x => x.BatchId).NotEmpty();
}

public class CommitOpeningBalanceBatchHandler
    : IRequestHandler<CommitOpeningBalanceBatchCommand, OpeningBalanceBatchDetailDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;

    public CommitOpeningBalanceBatchHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
        _clientContext = clientContext;
    }

    public async Task<OpeningBalanceBatchDetailDto> Handle(CommitOpeningBalanceBatchCommand request, CancellationToken ct)
    {
        OpeningBalanceHelper.EnsureOnlineOnly(_clientContext, "Committing opening-balance batch");
        var deviceId = OpeningBalanceHelper.RequireDeviceId(_scope, _clientContext);
        var operationId = RequestAttribution.ResolveOperationId(null, _clientContext);

        var batch = await _db.Set<OpeningBalanceBatch>()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(b => b.TenantId == _scope.TenantId && b.Id == request.BatchId, ct)
            ?? throw new DomainValidationException("opening_balance_batch_not_found", $"Opening-balance batch '{request.BatchId}' was not found.");

        var lines = await _db.Set<OpeningBalanceStagedLine>()
            .IgnoreQueryFilters()
            .Where(l => l.TenantId == _scope.TenantId && l.BatchId == batch.Id)
            .OrderBy(l => l.LineNumber)
            .ToListAsync(ct);

        // Idempotent retry if already posted
        if (batch.Status == OpeningBalanceBatchStatus.Posted)
        {
            return new OpeningBalanceBatchDetailDto(
                OpeningBalanceHelper.MapBatchSummary(batch, idempotentReplay: true),
                lines.Select(OpeningBalanceHelper.MapLineDto).ToList());
        }

        var session = await _db.Set<OpeningBalanceMigrationSession>()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.TenantId == _scope.TenantId && s.Id == batch.SessionId, ct)
            ?? throw new DomainValidationException("opening_balance_session_not_found", "Opening-balance session was not found.");

        session.EnsureOpen();

        if (!batch.CanCommit)
        {
            throw new DomainValidationException(
                batch.Status != OpeningBalanceBatchStatus.Staged ? "opening_balance_batch_not_staged" : "opening_balance_batch_has_errors",
                batch.Status != OpeningBalanceBatchStatus.Staged
                    ? $"Batch cannot be committed from status '{batch.Status}'."
                    : "Batch contains validation or duplicate errors and cannot be committed.");
        }

        var now = _clock.UtcNow;
        var commitCtx = await LoadCommitContextAsync(batch.Category, ct);
        decimal postedTotal = 0m;

        foreach (var line in lines)
        {
            var data = OpeningBalanceHelper.ParseNormalizedData(line.NormalizedDataJson);
            var posted = await PostLineAsync(session, batch, line, data, commitCtx, deviceId, operationId, now, ct);
            line.MarkPosted(posted.RefType, posted.RefId);
            postedTotal = Money.Round2(postedTotal + posted.PostedAmount);
        }

        batch.MarkPosted(_scope.UserId, deviceId, postedTotal, now);

        await _audit.WriteAsync(
            null,
            "opening_balances.batch_committed",
            "OpeningBalanceBatch",
            batch.Id.ToString(),
            new { batch.BatchNumber, batch.Category, batch.TotalRows, PostedTotal = postedTotal, batch.AsOfDate },
            ct);

        await _db.SaveChangesAsync(ct);

        return new OpeningBalanceBatchDetailDto(
            OpeningBalanceHelper.MapBatchSummary(batch),
            lines.Select(OpeningBalanceHelper.MapLineDto).ToList());
    }

    private sealed class CommitContext
    {
        public Dictionary<string, List<Customer>> CustomersByPhone { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<Customer>> CustomersByName { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<Supplier>> SuppliersByPhone { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<Supplier>> SuppliersByName { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<Guid> CustomersWithOpeningBalance { get; } = new();
        public HashSet<Guid> SuppliersWithOpeningBalance { get; } = new();
        public HashSet<Guid> SavingsWithOpeningBalance { get; } = new();
        public HashSet<Guid> WorkersWithOpeningBalance { get; } = new();

        public void IndexCustomer(Customer c)
        {
            var phone = OpeningBalanceHelper.NormalizePhone(c.Phone);
            if (!string.IsNullOrEmpty(phone))
            {
                if (!CustomersByPhone.TryGetValue(phone, out var list)) CustomersByPhone[phone] = list = new();
                if (!list.Any(x => x.Id == c.Id)) list.Add(c);
            }
            var name = c.Name.Trim().ToLowerInvariant();
            if (!CustomersByName.TryGetValue(name, out var nameList)) CustomersByName[name] = nameList = new();
            if (!nameList.Any(x => x.Id == c.Id)) nameList.Add(c);
        }

        public void IndexSupplier(Supplier s)
        {
            var phone = OpeningBalanceHelper.NormalizePhone(s.Phone);
            if (!string.IsNullOrEmpty(phone))
            {
                if (!SuppliersByPhone.TryGetValue(phone, out var list)) SuppliersByPhone[phone] = list = new();
                if (!list.Any(x => x.Id == s.Id)) list.Add(s);
            }
            var name = s.Name.Trim().ToLowerInvariant();
            if (!SuppliersByName.TryGetValue(name, out var nameList)) SuppliersByName[name] = nameList = new();
            if (!nameList.Any(x => x.Id == s.Id)) nameList.Add(s);
        }

        public Customer? FindCustomer(string? phone, string? name)
        {
            var normPhone = OpeningBalanceHelper.NormalizePhone(phone);
            if (!string.IsNullOrEmpty(normPhone) && CustomersByPhone.TryGetValue(normPhone, out var byPhone))
                return byPhone.Count == 1 ? byPhone[0] : null;
            if (!string.IsNullOrWhiteSpace(name) && CustomersByName.TryGetValue(name.Trim().ToLowerInvariant(), out var byName))
                return byName.Count == 1 ? byName[0] : null;
            return null;
        }

        public Supplier? FindSupplier(string? phone, string? name)
        {
            var normPhone = OpeningBalanceHelper.NormalizePhone(phone);
            if (!string.IsNullOrEmpty(normPhone) && SuppliersByPhone.TryGetValue(normPhone, out var byPhone))
                return byPhone.Count == 1 ? byPhone[0] : null;
            if (!string.IsNullOrWhiteSpace(name) && SuppliersByName.TryGetValue(name.Trim().ToLowerInvariant(), out var byName))
                return byName.Count == 1 ? byName[0] : null;
            return null;
        }
    }

    private async Task<CommitContext> LoadCommitContextAsync(string category, CancellationToken ct)
    {
        var ctx = new CommitContext();
        if (category is OpeningBalanceCategory.Customers or OpeningBalanceCategory.Savings)
        {
            var customers = await _db.Set<Customer>().IgnoreQueryFilters()
                .Where(c => c.TenantId == _scope.TenantId).ToListAsync(ct);
            foreach (var c in customers) ctx.IndexCustomer(c);
        }
        if (category == OpeningBalanceCategory.Customers)
        {
            var existing = await _db.Set<CustomerLedgerEntry>().IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.TenantId == _scope.TenantId && e.EntryType == CustomerLedgerEntryType.OpeningBalance)
                .Select(e => e.CustomerId).Distinct().ToListAsync(ct);
            foreach (var id in existing) ctx.CustomersWithOpeningBalance.Add(id);
        }
        if (category == OpeningBalanceCategory.Suppliers)
        {
            var suppliers = await _db.Set<Supplier>().IgnoreQueryFilters()
                .Where(s => s.TenantId == _scope.TenantId).ToListAsync(ct);
            foreach (var s in suppliers) ctx.IndexSupplier(s);

            var existing = await _db.Set<SupplierLedgerEntry>().IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.TenantId == _scope.TenantId && e.EntryType == SupplierLedgerEntryType.OpeningBalance)
                .Select(e => e.SupplierId).Distinct().ToListAsync(ct);
            foreach (var id in existing) ctx.SuppliersWithOpeningBalance.Add(id);
        }
        if (category == OpeningBalanceCategory.Savings)
        {
            var existing = await _db.Set<CustomerSavingsLedgerEntry>().IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.TenantId == _scope.TenantId && e.EntryType == SavingsLedgerEntryType.OpeningBalance)
                .Select(e => e.CustomerId).Distinct().ToListAsync(ct);
            foreach (var id in existing) ctx.SavingsWithOpeningBalance.Add(id);
        }
        if (category == OpeningBalanceCategory.WorkerCash)
        {
            var existing = await _db.Set<WorkerCashLedgerEntry>().IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.TenantId == _scope.TenantId && e.EntryType == WorkerCashLedgerEntryType.OpeningBalance)
                .Select(e => e.WorkerUserId).Distinct().ToListAsync(ct);
            foreach (var id in existing) ctx.WorkersWithOpeningBalance.Add(id);
        }
        return ctx;
    }

    private async Task<(string RefType, string RefId, decimal PostedAmount)> PostLineAsync(
        OpeningBalanceMigrationSession session,
        OpeningBalanceBatch batch,
        OpeningBalanceStagedLine line,
        IReadOnlyDictionary<string, string> data,
        CommitContext commitCtx,
        string deviceId,
        string? operationId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var notes = OpeningBalanceHelper.GetCell(data, "notes");
        var refToken = $"{batch.BatchNumber}:{line.LineNumber}";

        switch (batch.Category)
        {
            case OpeningBalanceCategory.Customers:
            {
                var name = OpeningBalanceHelper.GetCell(data, "name", "customer_name");
                var phone = OpeningBalanceHelper.GetCell(data, "phone", "customer_phone");
                var gstin = OpeningBalanceHelper.GetCell(data, "gstin");
                var address = OpeningBalanceHelper.GetCell(data, "address");
                var labelsRaw = OpeningBalanceHelper.GetCell(data, "labels");
                var labels = string.IsNullOrWhiteSpace(labelsRaw)
                    ? null
                    : labelsRaw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

                var customer = await FindOrCreateCustomerAsync(commitCtx, name, phone, gstin, address, labels, data, now, ct);
                if (line.Amount <= 0m)
                    return ("Customer", customer.Id.ToString(), 0m);

                if (!commitCtx.CustomersWithOpeningBalance.Add(customer.Id))
                    throw new DomainValidationException("duplicate_opening_balance", $"Customer '{customer.Name}' already has a posted opening balance.");

                var entry = CustomerLedgerEntry.CreateDebit(
                    _scope.TenantId, customer.Id, null, CustomerLedgerEntryType.OpeningBalance,
                    line.Amount, branchId: null, batch.AsOfDate, refToken, now);
                await _db.Set<CustomerLedgerEntry>().AddAsync(entry, ct);

                await AddJournalPairAsync(session, batch, line.Amount, "CustomerLedger", refToken, customer.Id, null, notes, deviceId, operationId, now, ct);
                return ("CustomerLedger", refToken, line.Amount);
            }
            case OpeningBalanceCategory.Suppliers:
            {
                var name = OpeningBalanceHelper.GetCell(data, "name", "supplier_name");
                var phone = OpeningBalanceHelper.GetCell(data, "phone", "supplier_phone");
                var address = OpeningBalanceHelper.GetCell(data, "address");
                var brand = OpeningBalanceHelper.GetCell(data, "brand_or_category");

                var supplier = await FindOrCreateSupplierAsync(commitCtx, name, phone, address, brand, notes, now, ct);
                if (line.Amount <= 0m)
                    return ("Supplier", supplier.Id.ToString(), 0m);

                if (!commitCtx.SuppliersWithOpeningBalance.Add(supplier.Id))
                    throw new DomainValidationException("duplicate_opening_balance", $"Supplier '{supplier.Name}' already has a posted opening balance.");

                var entry = SupplierLedgerEntry.CreateCredit(
                    _scope.TenantId, supplier.Id, null, SupplierLedgerEntryType.OpeningBalance,
                    line.Amount, batch.AsOfDate, refToken, now);
                await _db.Set<SupplierLedgerEntry>().AddAsync(entry, ct);

                await AddJournalPairAsync(session, batch, line.Amount, "SupplierLedger", refToken, supplier.Id, null, notes, deviceId, operationId, now, ct);
                return ("SupplierLedger", refToken, line.Amount);
            }
            case OpeningBalanceCategory.Savings:
            {
                var phone = OpeningBalanceHelper.GetCell(data, "customer_phone", "phone");
                var name = OpeningBalanceHelper.GetCell(data, "customer_name", "name");
                var customer = commitCtx.FindCustomer(phone, name)
                    ?? throw new DomainValidationException("customer_not_found", $"Customer '{name}' ({phone}) was not found.");

                if (!commitCtx.SavingsWithOpeningBalance.Add(customer.Id))
                    throw new DomainValidationException("duplicate_opening_balance", $"Customer '{customer.Name}' already has a posted savings opening balance.");

                var savingsAccount = await GetOrCreateSavingsAccountAsync(customer.Id, deviceId, now, ct);
                var entry = CustomerSavingsLedgerEntry.CreateOpeningBalance(
                    _scope.TenantId, savingsAccount.Id, customer.Id, line.Amount, batch.AsOfDate,
                    refToken, string.IsNullOrWhiteSpace(notes) ? "Opening savings balance migration" : notes,
                    _scope.UserId, deviceId, operationId, now);
                await _db.Set<CustomerSavingsLedgerEntry>().AddAsync(entry, ct);

                await AddJournalPairAsync(session, batch, line.Amount, "CustomerSavingsLedger", entry.Id.ToString(), customer.Id, null, notes, deviceId, operationId, now, ct);
                return ("CustomerSavingsLedger", entry.Id.ToString(), line.Amount);
            }
            case OpeningBalanceCategory.Inventory:
            {
                var branchCode = OpeningBalanceHelper.GetCell(data, "branch_code", "location_code").ToUpperInvariant();
                var branch = await OpeningBalanceHelper.FindBranchByCodeAsync(_db, _scope.TenantId, branchCode, ct)
                    ?? throw new DomainValidationException("branch_not_found", $"Branch '{branchCode}' was not found.");
                if (!branch.HoldsInventory)
                    throw new DomainValidationException("non_inventory_location_not_allowed", $"Location '{branch.Name}' does not hold inventory.");

                var qty = line.Quantity ?? throw new DomainValidationException("invalid_quantity", "Opening stock quantity is required.");
                var unitCost = line.UnitCost ?? 0m;
                var totalValue = Money.Round2(qty * unitCost);

                var (product, variant) = await FindOrCreateProductAsync(data, unitCost, now, ct);

                var variantId = variant?.Id;
                var trackedOb = _db.ChangeTracker.Entries<InventoryMovement>()
                    .Any(e => e.Entity.TenantId == _scope.TenantId
                        && e.Entity.BranchId == branch.Id
                        && e.Entity.ProductId == product.Id
                        && e.Entity.ProductVariantId == variantId
                        && e.Entity.MovementType == MovementType.OpeningBalance);

                var alreadyHasOb = trackedOb || (variantId.HasValue
                    ? await _db.Set<InventoryMovement>().IgnoreQueryFilters().AsNoTracking()
                        .AnyAsync(m => m.TenantId == _scope.TenantId
                            && m.BranchId == branch.Id
                            && m.ProductId == product.Id
                            && m.ProductVariantId == variantId.Value
                            && m.MovementType == MovementType.OpeningBalance, ct)
                    : await _db.Set<InventoryMovement>().IgnoreQueryFilters().AsNoTracking()
                        .AnyAsync(m => m.TenantId == _scope.TenantId
                            && m.BranchId == branch.Id
                            && m.ProductId == product.Id
                            && m.ProductVariantId == null
                            && m.MovementType == MovementType.OpeningBalance, ct));
                if (alreadyHasOb)
                    throw new DomainValidationException("duplicate_opening_balance", $"Opening stock already posted for '{product.Name}' at '{branch.Code}'.");
                var pool = await GetOrCreateCostPoolAsync(product.Id, variantId, now, ct);
                var recalc = pool.ApplyOpeningBalance(qty, unitCost, now);

                var invRow = await GetOrCreateBranchInventoryAsync(branch.Id, product.Id, variantId, ct);
                invRow.IncreaseStock(qty, recalc.NewAvgCost > 0m ? recalc.NewAvgCost : null);

                var movement = InventoryMovement.Create(
                    _scope.TenantId, branch.Id, product.Id, imeiId: null,
                    MovementType.OpeningBalance, qty, unitCost,
                    "OpeningBalanceBatch", refToken, _scope.UserId, now, deviceId, operationId, variantId);
                await _db.Set<InventoryMovement>().AddAsync(movement, ct);

                var allocation = LandedCostBreakdown.Zero.Allocate(qty, unitCost);
                var costHistory = InventoryCostHistory.Create(
                    _scope.TenantId, branch.Id, product.Id, variantId, purchaseId: null,
                    recalc, unitCost, allocation, _scope.UserId, now, deviceId, operationId);
                await _db.Set<InventoryCostHistory>().AddAsync(costHistory, ct);

                if (totalValue > 0m)
                {
                    await AddJournalPairAsync(session, batch, totalValue, "InventoryMovement", refToken, product.Id, branch.Id, notes, deviceId, operationId, now, ct);
                }
                return ("InventoryMovement", refToken, totalValue);
            }
            case OpeningBalanceCategory.ShopCash:
            {
                var branchCode = OpeningBalanceHelper.GetCell(data, "branch_code", "location_code").ToUpperInvariant();
                var branch = await OpeningBalanceHelper.FindBranchByCodeAsync(_db, _scope.TenantId, branchCode, ct)
                    ?? throw new DomainValidationException("branch_not_found", $"Branch '{branchCode}' was not found.");
                if (!branch.MaintainsCashBalance)
                    throw new DomainValidationException("non_shop_location_not_allowed", $"Location '{branch.Name}' does not maintain a cash balance.");

                var account = await CashHelper.EnsureShopCashAccountAsync(_db, _scope.TenantId, branch, _scope.UserId, now, deviceId, ct);
                if (line.Amount <= 0m)
                    return ("FinancialAccount", account.Id.ToString(), 0m);

                await EnsureNoExistingAccountOpeningAsync(account.Id, account.Code, ct);
                var ledgerEntry = FinancialAccountLedgerEntry.CreateSingle(
                    _scope.TenantId, account.Id, branch.Id, FinancialAccountLedgerEntryType.OpeningBalance,
                    line.Amount, batch.AsOfDate, "OpeningBalanceBatch", refToken, notes,
                    _scope.UserId, deviceId, operationId, now);
                await _db.Set<FinancialAccountLedgerEntry>().AddAsync(ledgerEntry, ct);

                await AddJournalPairAsync(session, batch, line.Amount, "FinancialAccountLedger", refToken, account.Id, branch.Id, notes, deviceId, operationId, now, ct);
                return ("FinancialAccountLedger", refToken, line.Amount);
            }
            case OpeningBalanceCategory.WorkerCash:
            {
                var workerEmail = OpeningBalanceHelper.GetCell(data, "worker_email", "email").ToLowerInvariant();
                var branchCode = OpeningBalanceHelper.GetCell(data, "branch_code", "location_code").ToUpperInvariant();
                var worker = await _db.Set<User>().IgnoreQueryFilters().AsNoTracking()
                    .FirstOrDefaultAsync(u => u.TenantId == _scope.TenantId && u.Email.ToLower() == workerEmail, ct)
                    ?? throw new DomainValidationException("user_not_found", $"Worker '{workerEmail}' was not found.");
                var branch = await OpeningBalanceHelper.FindBranchByCodeAsync(_db, _scope.TenantId, branchCode, ct)
                    ?? throw new DomainValidationException("branch_not_found", $"Branch '{branchCode}' was not found.");

                if (!commitCtx.WorkersWithOpeningBalance.Add(worker.Id))
                    throw new DomainValidationException("duplicate_opening_balance", $"Worker '{worker.DisplayName}' already has a posted opening cash balance.");

                var entry = WorkerCashLedgerEntry.CreateOpeningBalance(
                    _scope.TenantId, worker.Id, branch.Id, line.Amount, batch.AsOfDate,
                    refToken, _scope.UserId, now, deviceId, operationId);
                await _db.Set<WorkerCashLedgerEntry>().AddAsync(entry, ct);

                await AddJournalPairAsync(session, batch, line.Amount, "WorkerCashLedger", refToken, worker.Id, branch.Id, notes, deviceId, operationId, now, ct);
                return ("WorkerCashLedger", refToken, line.Amount);
            }
            default:
            {
                var accountCode = FinancialAccount.NormalizeCode(OpeningBalanceHelper.GetCell(data, "account_code", "code"));
                var accountName = OpeningBalanceHelper.GetCell(data, "account_name", "name");
                var bankName = OpeningBalanceHelper.GetCell(data, "bank_name");
                var last4 = OpeningBalanceHelper.GetCell(data, "account_last4", "last4");
                var upiVpa = OpeningBalanceHelper.GetCell(data, "upi_vpa");

                var account = await FindOrCreateFinancialAccountAsync(
                    batch.Category, accountCode, accountName, bankName, last4, upiVpa, deviceId, now, ct);
                if (line.Amount <= 0m)
                    return ("FinancialAccount", account.Id.ToString(), 0m);

                await EnsureNoExistingAccountOpeningAsync(account.Id, account.Code, ct);
                var ledgerEntry = FinancialAccountLedgerEntry.CreateSingle(
                    _scope.TenantId, account.Id, account.BranchId, FinancialAccountLedgerEntryType.OpeningBalance,
                    line.Amount, batch.AsOfDate, "OpeningBalanceBatch", refToken, notes,
                    _scope.UserId, deviceId, operationId, now);
                await _db.Set<FinancialAccountLedgerEntry>().AddAsync(ledgerEntry, ct);

                await AddJournalPairAsync(session, batch, line.Amount, "FinancialAccountLedger", refToken, account.Id, account.BranchId, notes, deviceId, operationId, now, ct);
                return ("FinancialAccountLedger", refToken, line.Amount);
            }
        }
    }

    private async Task AddJournalPairAsync(
        OpeningBalanceMigrationSession session,
        OpeningBalanceBatch batch,
        decimal amount,
        string subLedgerType,
        string subLedgerRefId,
        Guid? entityId,
        Guid? branchId,
        string? notes,
        string deviceId,
        string? operationId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var (subEntry, equityEntry) = OpeningBalanceJournalEntry.CreateBalancedPair(
            _scope.TenantId, session.Id, batch.Id, batch.Category, amount, batch.AsOfDate,
            subLedgerType, subLedgerRefId, entityId, branchId, notes,
            _scope.UserId, deviceId, operationId, now);

        await _db.Set<OpeningBalanceJournalEntry>().AddRangeAsync(new[] { subEntry, equityEntry }, ct);
    }

    private async Task EnsureNoExistingAccountOpeningAsync(Guid accountId, string code, CancellationToken ct)
    {
        var tracked = _db.ChangeTracker.Entries<FinancialAccountLedgerEntry>()
            .Any(e => e.Entity.TenantId == _scope.TenantId
                && e.Entity.AccountId == accountId
                && e.Entity.EntryType == FinancialAccountLedgerEntryType.OpeningBalance);
        if (tracked)
            throw new DomainValidationException("duplicate_opening_balance", $"Account '{code}' already has a posted opening balance.");

        var exists = await _db.Set<FinancialAccountLedgerEntry>().IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(e => e.TenantId == _scope.TenantId
                && e.AccountId == accountId
                && e.EntryType == FinancialAccountLedgerEntryType.OpeningBalance, ct);
        if (exists)
            throw new DomainValidationException("duplicate_opening_balance", $"Account '{code}' already has a posted opening balance.");
    }

    private async Task<Customer> FindOrCreateCustomerAsync(
        CommitContext commitCtx,
        string name, string phone, string gstin, string address, IEnumerable<string>? labels,
        IReadOnlyDictionary<string, string> data, DateTimeOffset now, CancellationToken ct)
    {
        var existing = commitCtx.FindCustomer(phone, name);
        if (existing is not null) return existing;

        var customer = Customer.Create(
            _scope.TenantId, name,
            string.IsNullOrWhiteSpace(phone) ? null : phone,
            string.IsNullOrWhiteSpace(gstin) ? null : gstin,
            now,
            string.IsNullOrWhiteSpace(address) ? null : address,
            labels);

        var clRaw = OpeningBalanceHelper.GetCell(data, "credit_limit");
        if (!string.IsNullOrWhiteSpace(clRaw) && OpeningBalanceHelper.TryParseNonNegativeMoney(clRaw, out var cl, out _) && cl >= 0m)
            customer.SetCreditLimit(cl);

        await _db.Set<Customer>().AddAsync(customer, ct);
        commitCtx.IndexCustomer(customer);
        return customer;
    }

    private async Task<Supplier> FindOrCreateSupplierAsync(
        CommitContext commitCtx,
        string name, string phone, string address, string brand, string notes, DateTimeOffset now, CancellationToken ct)
    {
        var existing = commitCtx.FindSupplier(phone, name);
        if (existing is not null) return existing;

        var supplier = Supplier.Create(
            _scope.TenantId, name,
            string.IsNullOrWhiteSpace(phone) ? null : phone,
            string.IsNullOrWhiteSpace(address) ? null : address,
            string.IsNullOrWhiteSpace(brand) ? null : brand,
            string.IsNullOrWhiteSpace(notes) ? null : notes,
            now);
        await _db.Set<Supplier>().AddAsync(supplier, ct);
        commitCtx.IndexSupplier(supplier);
        return supplier;
    }

    private async Task<CustomerSavingsAccount> GetOrCreateSavingsAccountAsync(
        Guid customerId, string deviceId, DateTimeOffset now, CancellationToken ct)
    {
        var tracked = _db.ChangeTracker.Entries<CustomerSavingsAccount>()
            .FirstOrDefault(e => e.Entity.TenantId == _scope.TenantId && e.Entity.CustomerId == customerId);
        if (tracked is not null) return tracked.Entity;

        var existing = await _db.Set<CustomerSavingsAccount>().IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId && a.CustomerId == customerId, ct);
        if (existing is not null) return existing;

        var account = CustomerSavingsAccount.Create(_scope.TenantId, customerId, _scope.UserId, deviceId, now);
        await _db.Set<CustomerSavingsAccount>().AddAsync(account, ct);
        return account;
    }

    private async Task<(Product Product, ProductVariant? Variant)> FindOrCreateProductAsync(
        IReadOnlyDictionary<string, string> data, decimal unitCost, DateTimeOffset now, CancellationToken ct)
    {
        var sku = OpeningBalanceHelper.GetCell(data, "sku", "variant_sku");
        var productName = OpeningBalanceHelper.GetCell(data, "product_name", "name");

        if (!string.IsNullOrWhiteSpace(sku))
        {
            var trackedVar = _db.ChangeTracker.Entries<ProductVariant>()
                .FirstOrDefault(e => e.Entity.TenantId == _scope.TenantId && string.Equals(e.Entity.Sku, sku, StringComparison.OrdinalIgnoreCase));
            if (trackedVar is not null)
            {
                var trackedProd = _db.ChangeTracker.Entries<Product>()
                    .FirstOrDefault(e => e.Entity.Id == trackedVar.Entity.ProductId)?.Entity
                    ?? await _db.Set<Product>().IgnoreQueryFilters().FirstAsync(p => p.Id == trackedVar.Entity.ProductId, ct);
                return (trackedProd, trackedVar.Entity);
            }

            var existingVar = await _db.Set<ProductVariant>().IgnoreQueryFilters()
                .FirstOrDefaultAsync(v => v.TenantId == _scope.TenantId && v.Sku.ToLower() == sku.ToLowerInvariant(), ct);
            if (existingVar is not null)
            {
                var prod = await _db.Set<Product>().IgnoreQueryFilters().FirstAsync(p => p.Id == existingVar.ProductId, ct);
                return (prod, existingVar);
            }
        }

        if (!string.IsNullOrWhiteSpace(productName))
        {
            var lower = productName.ToLowerInvariant();
            var trackedProd = _db.ChangeTracker.Entries<Product>()
                .FirstOrDefault(e => e.Entity.TenantId == _scope.TenantId && e.Entity.Name.ToLowerInvariant() == lower);
            if (trackedProd is not null)
            {
                if (!string.IsNullOrWhiteSpace(sku))
                    throw new DomainValidationException("variant_not_found", $"SKU '{sku}' does not exist for product '{productName}'.");
                return (trackedProd.Entity, null);
            }

            var existingProd = await _db.Set<Product>().IgnoreQueryFilters()
                .FirstOrDefaultAsync(p => p.TenantId == _scope.TenantId && p.Name.ToLower() == lower, ct);
            if (existingProd is not null)
            {
                if (!string.IsNullOrWhiteSpace(sku))
                    throw new DomainValidationException("variant_not_found", $"SKU '{sku}' does not exist for product '{productName}'.");
                return (existingProd, null);
            }
        }

        var categoryName = OpeningBalanceHelper.GetCell(data, "category");
        var sellPriceRaw = OpeningBalanceHelper.GetCell(data, "sell_price");
        var gstRaw = OpeningBalanceHelper.GetCell(data, "gst_rate");
        OpeningBalanceHelper.TryParseNonNegativeMoney(sellPriceRaw, out var sellPrice, out _);
        decimal gstRate = 0m;
        if (!string.IsNullOrWhiteSpace(gstRaw))
            OpeningBalanceHelper.TryParseNonNegativeMoney(gstRaw, out gstRate, out _);

        var created = Product.Create(
            _scope.TenantId, productName, categoryName, sellPrice, unitCost, gstRate, hsnCode: null, createdAt: now);
        await _db.Set<Product>().AddAsync(created, ct);

        ProductVariant? createdVariant = null;
        if (!string.IsNullOrWhiteSpace(sku))
        {
            createdVariant = ProductVariant.Create(
                _scope.TenantId, created.Id, sku, productName, sellPrice, unitCost, isDefault: true, createdAt: now);
            await _db.Set<ProductVariant>().AddAsync(createdVariant, ct);
        }

        return (created, createdVariant);
    }

    private async Task<InventoryCostPool> GetOrCreateCostPoolAsync(
        Guid productId, Guid? variantId, DateTimeOffset now, CancellationToken ct)
    {
        var tracked = _db.ChangeTracker.Entries<InventoryCostPool>()
            .FirstOrDefault(e => e.Entity.TenantId == _scope.TenantId
                && e.Entity.ProductId == productId
                && e.Entity.ProductVariantId == variantId);
        if (tracked is not null) return tracked.Entity;

        var existing = variantId.HasValue
            ? await _db.Set<InventoryCostPool>().IgnoreQueryFilters()
                .FirstOrDefaultAsync(p => p.TenantId == _scope.TenantId && p.ProductId == productId && p.ProductVariantId == variantId.Value, ct)
            : await _db.Set<InventoryCostPool>().IgnoreQueryFilters()
                .FirstOrDefaultAsync(p => p.TenantId == _scope.TenantId && p.ProductId == productId && p.ProductVariantId == null, ct);

        if (existing is not null) return existing;

        var pool = InventoryCostPool.Create(_scope.TenantId, productId, variantId, initialAverageUnitCost: 0m, initialTotalQty: 0, updatedAt: now);
        await _db.Set<InventoryCostPool>().AddAsync(pool, ct);
        return pool;
    }

    private async Task<BranchInventory> GetOrCreateBranchInventoryAsync(
        Guid branchId, Guid productId, Guid? variantId, CancellationToken ct)
    {
        var tracked = _db.ChangeTracker.Entries<BranchInventory>()
            .FirstOrDefault(e => e.Entity.TenantId == _scope.TenantId
                && e.Entity.BranchId == branchId
                && e.Entity.ProductId == productId
                && e.Entity.ProductVariantId == variantId);
        if (tracked is not null) return tracked.Entity;

        var existing = variantId.HasValue
            ? await _db.Set<BranchInventory>().IgnoreQueryFilters()
                .FirstOrDefaultAsync(b => b.TenantId == _scope.TenantId && b.BranchId == branchId && b.ProductId == productId && b.ProductVariantId == variantId.Value, ct)
            : await _db.Set<BranchInventory>().IgnoreQueryFilters()
                .FirstOrDefaultAsync(b => b.TenantId == _scope.TenantId && b.BranchId == branchId && b.ProductId == productId && b.ProductVariantId == null, ct);

        if (existing is not null) return existing;

        var created = BranchInventory.Create(_scope.TenantId, branchId, productId, variantId);
        await _db.Set<BranchInventory>().AddAsync(created, ct);
        return created;
    }

    private async Task<FinancialAccount> FindOrCreateFinancialAccountAsync(
        string accountType, string code, string name, string bankName, string last4, string upiVpa,
        string deviceId, DateTimeOffset now, CancellationToken ct)
    {
        var tracked = _db.ChangeTracker.Entries<FinancialAccount>()
            .FirstOrDefault(e => e.Entity.TenantId == _scope.TenantId && e.Entity.Code == code);
        if (tracked is not null) return tracked.Entity;

        var existing = await _db.Set<FinancialAccount>().IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.TenantId == _scope.TenantId && a.Code == code, ct);
        if (existing is not null)
        {
            if (!string.Equals(existing.AccountType, accountType, StringComparison.OrdinalIgnoreCase))
            {
                throw new DomainValidationException(
                    "financial_account_type_mismatch",
                    $"Account '{code}' is of type '{existing.AccountType}', expected '{accountType}'.");
            }
            return existing;
        }

        var account = FinancialAccount.Create(
            _scope.TenantId, code, name, accountType, _scope.UserId, now,
            bankName: string.IsNullOrWhiteSpace(bankName) ? null : bankName,
            accountNumberLast4: string.IsNullOrWhiteSpace(last4) ? null : last4,
            upiVpa: string.IsNullOrWhiteSpace(upiVpa) ? null : upiVpa,
            isSystem: false,
            deviceId: deviceId);

        await _db.Set<FinancialAccount>().AddAsync(account, ct);
        return account;
    }
}

// ─── Discard Staged Batch ─────────────────────────────────────────────────────

public record DiscardOpeningBalanceBatchCommand(Guid BatchId)
    : IRequest<OpeningBalanceBatchSummaryDto>, IRequiresOwner, IOnlineOnlyOperation, IHighImpactOperation, ISerializableRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
}

public class DiscardOpeningBalanceBatchHandler
    : IRequestHandler<DiscardOpeningBalanceBatchCommand, OpeningBalanceBatchSummaryDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;

    public DiscardOpeningBalanceBatchHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
        _clientContext = clientContext;
    }

    public async Task<OpeningBalanceBatchSummaryDto> Handle(DiscardOpeningBalanceBatchCommand request, CancellationToken ct)
    {
        OpeningBalanceHelper.EnsureOnlineOnly(_clientContext, "Discarding opening-balance batch");
        _ = OpeningBalanceHelper.RequireDeviceId(_scope, _clientContext);

        var batch = await _db.Set<OpeningBalanceBatch>()
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(b => b.TenantId == _scope.TenantId && b.Id == request.BatchId, ct)
            ?? throw new DomainValidationException("opening_balance_batch_not_found", $"Opening-balance batch '{request.BatchId}' was not found.");

        batch.Discard(_clock.UtcNow);

        await _audit.WriteAsync(
            null,
            "opening_balances.batch_discarded",
            "OpeningBalanceBatch",
            batch.Id.ToString(),
            new { batch.BatchNumber, batch.Category },
            ct);

        await _db.SaveChangesAsync(ct);
        return OpeningBalanceHelper.MapBatchSummary(batch);
    }
}

// ─── Zero-Difference Sign-Off (Closes Onboarding) ─────────────────────────────

public record SignOffOpeningBalanceCommand(string? Notes = null)
    : IRequest<OpeningBalanceReconciliationReportDto>, IRequiresOwner, IOnlineOnlyOperation, IHighImpactOperation, ISerializableRequest, IIdempotentRequest
{
    public string RequiredPermission => PermissionCatalog.SettingsManage;
    public string? IdempotencyKey { get; init; }
    public string IdempotencyScope => "opening_balances.sign_off";
    public bool IdempotencyRequired => true;
}

public class SignOffOpeningBalanceValidator : AbstractValidator<SignOffOpeningBalanceCommand>
{
    public SignOffOpeningBalanceValidator()
    {
        RuleFor(x => x.Notes).MaximumLength(OpeningBalanceLimits.MaxNotesLength).When(x => x.Notes is not null);
    }
}

public class SignOffOpeningBalanceHandler
    : IRequestHandler<SignOffOpeningBalanceCommand, OpeningBalanceReconciliationReportDto>
{
    private readonly IAppDbContext _db;
    private readonly IAccessScope _scope;
    private readonly IBusinessClock _clock;
    private readonly IAuditWriter _audit;
    private readonly IClientRequestContext? _clientContext;

    public SignOffOpeningBalanceHandler(
        IAppDbContext db,
        IAccessScope scope,
        IBusinessClock clock,
        IAuditWriter audit,
        IClientRequestContext? clientContext = null)
    {
        _db = db;
        _scope = scope;
        _clock = clock;
        _audit = audit;
        _clientContext = clientContext;
    }

    public async Task<OpeningBalanceReconciliationReportDto> Handle(SignOffOpeningBalanceCommand request, CancellationToken ct)
    {
        OpeningBalanceHelper.EnsureOnlineOnly(_clientContext, "Signing off opening balances");
        var deviceId = OpeningBalanceHelper.RequireDeviceId(_scope, _clientContext);
        var now = _clock.UtcNow;

        var session = await OpeningBalanceHelper.GetOrCreateSessionAsync(
            _db, _scope.TenantId, _scope.UserId, _clock.BusinessDate, now, ct);
        session.EnsureOpen();

        var report = await OpeningBalanceHelper.BuildReconciliationReportAsync(_db, _scope.TenantId, ct);
        if (!report.CanSignOff)
        {
            var reason = report.BlockingReasons.Count > 0
                ? string.Join(" ", report.BlockingReasons)
                : "Opening balances cannot be signed off yet.";
            throw new DomainValidationException("opening_balance_reconciliation_mismatch", reason);
        }

        session.SignOff(_scope.UserId, deviceId, request.Notes, now);

        await _audit.WriteAsync(
            null,
            "opening_balances.signed_off",
            "OpeningBalanceMigrationSession",
            session.Id.ToString(),
            new
            {
                session.AsOfDate,
                report.TrialBalance.TotalAssets,
                report.TrialBalance.TotalLiabilities,
                report.TrialBalance.NetOpeningEquity,
                request.Notes
            },
            ct);

        await _db.SaveChangesAsync(ct);

        return await OpeningBalanceHelper.BuildReconciliationReportAsync(_db, _scope.TenantId, ct);
    }
}
