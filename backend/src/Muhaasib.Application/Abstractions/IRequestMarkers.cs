namespace Muhaasib.Application.Abstractions;

/// <summary>
/// Query that only reads tenant data: ReadCommitted, READ ONLY.
/// </summary>
public interface IReadOnlyRequest { }

/// <summary>
/// Heavy analytics/exports: runs on ReportingDbContext (P-119): RepeatableRead, READ ONLY (one consistent snapshot).
/// </summary>
public interface IReportingRequest { }

/// <summary>
/// Query that reads tenant data within a single consistent RepeatableRead snapshot.
/// </summary>
public interface IRepeatableReadRequest { }

/// <summary>
/// Write command requiring ReadCommitted isolation so PostgreSQL unique-key lock waits do not raise 40001 serialization failures.
/// </summary>
public interface IReadCommittedWriteRequest { }

/// <summary>
/// Command that needs SERIALIZABLE isolation (e.g., estimate conversion, exchanges, cash close).
/// </summary>
public interface ISerializableRequest { }

/// <summary>
/// Request that manages its own short DB transactions (e.g., performs outbound HTTP calls without holding a DB transaction open).
/// </summary>
public interface INonTransactionalRequest { }
