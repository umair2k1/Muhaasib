using System.Globalization;
using Muhaasib.Domain.Exceptions;

namespace Muhaasib.Domain.Common;

/// <summary>
/// Immutable INR monetary value rounded half-up (away from zero) to 2 decimal places.
/// Persisted EF entity columns remain <c>decimal</c> (<c>numeric(18,2)</c>) so PostgreSQL
/// aggregations (<c>SUM</c>, <c>GROUP BY</c>, <c>ORDER BY</c>) translate directly to SQL.
/// </summary>
public readonly record struct Money : IComparable<Money>
{
    public decimal Amount { get; }

    public Money(decimal amount)
    {
        Amount = Round2(amount);
    }

    public static Money Zero => new(0m);

    public static Money Of(decimal amount) => new(amount);

    public static Money NonNegative(
        decimal amount,
        string code = "invalid_amount",
        string message = "Amount cannot be negative.")
    {
        var rounded = Round2(amount);
        if (rounded < 0m)
        {
            throw new DomainValidationException(code, message);
        }

        return new Money(rounded);
    }

    public static Money Positive(
        decimal amount,
        string code = "invalid_amount",
        string message = "Amount must be positive.")
    {
        var rounded = Round2(amount);
        if (rounded <= 0m)
        {
            throw new DomainValidationException(code, message);
        }

        return new Money(rounded);
    }

    public static Money FromPaise(long paise) => new(paise / 100m);

    public long ToPaise() => (long)decimal.Round(Amount * 100m, 0, MidpointRounding.AwayFromZero);

    public static decimal Round2(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    public static decimal Round4(decimal value) => Math.Round(value, 4, MidpointRounding.AwayFromZero);

    public Money Abs() => new(Math.Abs(Amount));

    public int CompareTo(Money other) => Amount.CompareTo(other.Amount);

    public static Money operator +(Money left, Money right) => new(left.Amount + right.Amount);
    public static Money operator -(Money left, Money right) => new(left.Amount - right.Amount);
    public static Money operator -(Money value) => new(-value.Amount);
    public static Money operator *(Money left, decimal factor) => new(left.Amount * factor);
    public static Money operator *(decimal factor, Money right) => new(factor * right.Amount);
    public static Money operator *(Money left, int qty) => new(left.Amount * qty);
    public static Money operator *(int qty, Money right) => new(qty * right.Amount);

    public static bool operator <(Money left, Money right) => left.Amount < right.Amount;
    public static bool operator >(Money left, Money right) => left.Amount > right.Amount;
    public static bool operator <=(Money left, Money right) => left.Amount <= right.Amount;
    public static bool operator >=(Money left, Money right) => left.Amount >= right.Amount;

    public static implicit operator decimal(Money money) => money.Amount;

    public override string ToString() => Amount.ToString("0.00", CultureInfo.InvariantCulture);
}
