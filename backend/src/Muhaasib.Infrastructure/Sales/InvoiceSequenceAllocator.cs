using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore;
using Muhaasib.Application.Abstractions;
using Muhaasib.Infrastructure.Persistence;

namespace Muhaasib.Infrastructure.Sales;

public class InvoiceSequenceAllocator : IInvoiceSequenceAllocator
{
    private readonly MuhaasibDbContext _db;
    public InvoiceSequenceAllocator(MuhaasibDbContext db) => _db = db;

    public async Task<int> AllocateNextAsync(Guid tenantId, Guid branchId, string seriesKey, CancellationToken ct)
    {
        var connection = _db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open) await connection.OpenAsync(ct);
        var transaction = _db.Database.CurrentTransaction?.GetDbTransaction();

        await using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        // Reuse the ambient transaction so rolled-back checkouts do not burn gaps in the
        // CGST Rule 46(b) consecutive series (P-501). Under ReadCommitted, concurrent callers
        // for the same (tenant_id, branch_id, series_key) serialize cleanly on the single
        // sequence row lock without full-table sales scans or SSI 40001 aborts.
        cmd.CommandText = @"
            INSERT INTO invoice_sequences (tenant_id, branch_id, series_key, last_seq)
            VALUES (@t, @b, @s, 1)
            ON CONFLICT (tenant_id, branch_id, series_key)
            DO UPDATE SET last_seq = invoice_sequences.last_seq + 1
            RETURNING last_seq;";
        AddParam(cmd, "t", tenantId);
        AddParam(cmd, "b", branchId);
        AddParam(cmd, "s", seriesKey);
        var result = await cmd.ExecuteScalarAsync(ct);
        return (int)result!;
    }

    private static void AddParam(System.Data.Common.DbCommand cmd, string name, object value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value;
        cmd.Parameters.Add(p);
    }
}
