using NJsonSchema;
using NSwag;
using NSwag.Generation.Processors;
using NSwag.Generation.Processors.Contexts;

namespace Muhaasib.Api.OpenApi;

/// <summary>
/// Marks an action whose <c>Idempotency-Key</c> header is mandatory (UUID format) in OpenAPI
/// without altering ASP.NET Core model binding so <c>IdempotencyBehavior</c> continues returning
/// RFC 7807 <c>idempotency_key_required</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class RequiredIdempotencyKeyHeaderAttribute : Attribute
{
}

public sealed class RequiredIdempotencyKeyOperationProcessor : IOperationProcessor
{
    public bool Process(OperationProcessorContext context)
    {
        var hasAttr = context.MethodInfo.GetCustomAttributes(typeof(RequiredIdempotencyKeyHeaderAttribute), inherit: true).Length > 0;
        if (!hasAttr)
        {
            return true;
        }

        foreach (var param in context.OperationDescription.Operation.Parameters)
        {
            if (param.Kind == OpenApiParameterKind.Header
                && string.Equals(param.Name, "Idempotency-Key", StringComparison.OrdinalIgnoreCase))
            {
                param.IsRequired = true;
                param.Description = "Required UUID idempotency key for safe retries.";
                param.Schema ??= new JsonSchema { Type = JsonObjectType.String };
                param.Schema.Type = JsonObjectType.String;
                param.Schema.Format = "uuid";
                param.Schema.IsNullableRaw = false;
                break;
            }
        }

        return true;
    }
}
