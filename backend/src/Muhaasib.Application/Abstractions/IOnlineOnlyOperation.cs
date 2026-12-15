namespace Muhaasib.Application.Abstractions;

/// <summary>
/// Marks a request that MUST execute online against the central backend and never via offline sync queues (req §4.4, §17.7).
/// </summary>
public interface IOnlineOnlyOperation { }
