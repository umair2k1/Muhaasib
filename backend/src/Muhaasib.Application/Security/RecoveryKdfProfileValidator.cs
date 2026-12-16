using System.Text.Json;

namespace Muhaasib.Application.Security;

/// <summary>
/// Single source of truth for bounded Argon2id recovery KDF profiles shared between
/// runtime key unwrapping and backup import validation (§18.3).
/// </summary>
public static class RecoveryKdfProfileValidator
{
    public const int MinSaltBytes = 16;
    public const int MaxSaltBytes = 64;
    public const int MinMemoryKb = 1024;
    public const int MaxMemoryKb = 262144; // 256 MiB ceiling to prevent shared-host DoS
    public const int MinIterations = 1;
    public const int MaxIterations = 10;
    public const int MinParallelism = 1;
    public const int MaxParallelism = 8;

    public sealed record Argon2Profile(string Alg, int MemoryKb, int Iterations, int Parallelism);

    public static bool TryParse(
        string? saltBase64,
        string? kdfParamsJson,
        out byte[] salt,
        out Argon2Profile profile)
    {
        salt = Array.Empty<byte>();
        profile = default!;

        if (string.IsNullOrWhiteSpace(saltBase64) || string.IsNullOrWhiteSpace(kdfParamsJson))
            return false;

        try
        {
            salt = Convert.FromBase64String(saltBase64);
            if (salt.Length < MinSaltBytes || salt.Length > MaxSaltBytes)
                return false;

            var parsed = JsonSerializer.Deserialize<Argon2Profile>(kdfParamsJson);
            if (parsed is null
                || !string.Equals(parsed.Alg, "argon2id", StringComparison.OrdinalIgnoreCase)
                || parsed.MemoryKb < MinMemoryKb || parsed.MemoryKb > MaxMemoryKb
                || parsed.Iterations < MinIterations || parsed.Iterations > MaxIterations
                || parsed.Parallelism < MinParallelism || parsed.Parallelism > MaxParallelism)
            {
                return false;
            }

            profile = parsed;
            return true;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentException)
        {
            return false;
        }
    }
}
