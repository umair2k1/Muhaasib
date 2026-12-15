namespace Muhaasib.Application.Abstractions;

/// <summary>
/// Marks a request that may only be executed by an active Owner (verified against claims and live DB role state).
/// </summary>
public interface IRequiresOwner { }
