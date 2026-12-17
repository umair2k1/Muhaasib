using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Muhaasib.Infrastructure.Persistence.Configurations;

internal static class JsonbPropertyExtensions
{
    public static PropertyBuilder<Dictionary<string, string>> HasJsonbStringDictionary(
        this PropertyBuilder<Dictionary<string, string>> builder,
        string columnName)
    {
        var converter = new ValueConverter<Dictionary<string, string>, string>(
            v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
            v => string.IsNullOrWhiteSpace(v)
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : JsonSerializer.Deserialize<Dictionary<string, string>>(v, (JsonSerializerOptions?)null)
                  ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        var comparer = new ValueComparer<Dictionary<string, string>>(
            (a, b) => ReferenceEquals(a, b) || (a != null && b != null && a.Count == b.Count && !a.Except(b).Any()),
            c => c.Aggregate(0, (h, kv) => HashCode.Combine(h, kv.Key, kv.Value)),
            c => new Dictionary<string, string>(c, StringComparer.OrdinalIgnoreCase));

        return builder
            .HasColumnName(columnName)
            .HasColumnType("jsonb")
            .HasDefaultValueSql("'{}'::jsonb")
            .HasConversion(converter, comparer)
            .IsRequired();
    }

    public static PropertyBuilder<List<string>> HasJsonbStringList(
        this PropertyBuilder<List<string>> builder,
        string columnName)
    {
        var converter = new ValueConverter<List<string>, string>(
            v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
            v => string.IsNullOrWhiteSpace(v)
                ? new List<string>()
                : JsonSerializer.Deserialize<List<string>>(v, (JsonSerializerOptions?)null) ?? new List<string>());

        var comparer = new ValueComparer<List<string>>(
            (a, b) => ReferenceEquals(a, b) || (a != null && b != null && a.SequenceEqual(b)),
            c => c.Aggregate(0, (h, v) => HashCode.Combine(h, v)),
            c => c.ToList());

        return builder
            .HasColumnName(columnName)
            .HasColumnType("jsonb")
            .HasDefaultValueSql("'[]'::jsonb")
            .HasConversion(converter, comparer)
            .IsRequired();
    }
}
