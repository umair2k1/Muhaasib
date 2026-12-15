using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace Muhaasib.Application.Common;

internal static class PersistenceExceptionHelper
{
    public static bool IsUniqueViolation(DbUpdateException ex, params string[] constraintOrIndexNames)
    {
        var current = ex.InnerException;
        while (current != null)
        {
            if (current is DbException dbEx && string.Equals(dbEx.SqlState, "23505", StringComparison.Ordinal))
            {
                if (constraintOrIndexNames.Length == 0)
                    return true;

                if (MatchesConstraint(current.Message, constraintOrIndexNames))
                    return true;

                // Npgsql PostgresException exposes ConstraintName; read via reflection to keep Application free of Npgsql reference.
                var constraintName = current.GetType().GetProperty("ConstraintName")?.GetValue(current) as string;
                if (!string.IsNullOrEmpty(constraintName) && MatchesConstraint(constraintName, constraintOrIndexNames))
                    return true;
            }

            current = current.InnerException;
        }

        return false;
    }

    private static bool MatchesConstraint(string source, string[] names)
    {
        foreach (var name in names)
        {
            if (source.Contains(name, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
