using System.Net;

namespace Muhaasib.Api.Middleware;

public static class ErrorCatalog
{
    private static readonly Dictionary<string, HttpStatusCode> Explicit = new()
    {
        // 401 - the client must (re)authenticate; the Angular interceptor refreshes on 401 only
        ["unauthenticated"] = HttpStatusCode.Unauthorized,
        ["invalid_credentials"] = HttpStatusCode.Unauthorized,
        ["token_version_stale"] = HttpStatusCode.Unauthorized,
        ["invalid_refresh_token"] = HttpStatusCode.Unauthorized,
        ["refresh_token_expired"] = HttpStatusCode.Unauthorized,
        ["refresh_token_reuse_detected"] = HttpStatusCode.Unauthorized,
        ["tenant_required"] = HttpStatusCode.Unauthorized,
        // 403 - authenticated but not allowed
        ["forbidden"] = HttpStatusCode.Forbidden,
        ["tenant_inactive"] = HttpStatusCode.Forbidden,
        // 400 - malformed request context
        ["branch_context_required"] = HttpStatusCode.BadRequest,
        ["device_id_required"] = HttpStatusCode.BadRequest,
        ["idempotency_key_required"] = HttpStatusCode.BadRequest,
        ["idempotency_key_invalid"] = HttpStatusCode.BadRequest,
        ["invalid_permission_code"] = HttpStatusCode.BadRequest,
        // 404 - not found
        ["sale_not_found"] = HttpStatusCode.NotFound,
        // 409 - state conflicts
        ["branch_code_taken"] = HttpStatusCode.Conflict,
        ["location_type_code_taken"] = HttpStatusCode.Conflict,
        ["role_name_taken"] = HttpStatusCode.Conflict,
        ["approval_stale_state"] = HttpStatusCode.Conflict,
        ["imei_already_active"] = HttpStatusCode.Conflict,
        ["idempotency_key_reuse"] = HttpStatusCode.Conflict,
        ["idempotency_in_progress"] = HttpStatusCode.Conflict,
        ["serialization_conflict"] = HttpStatusCode.Conflict,
        ["multiple_active_businesses"] = HttpStatusCode.Conflict,
        // 422 - business-rule violation
        ["current_password_incorrect"] = HttpStatusCode.UnprocessableEntity,
        ["sale_not_active"] = HttpStatusCode.UnprocessableEntity,
        ["payment_exceeds_balance"] = HttpStatusCode.UnprocessableEntity,
        ["invalid_refund_amount"] = HttpStatusCode.UnprocessableEntity,
        ["no_lines_to_refund"] = HttpStatusCode.UnprocessableEntity,
        ["offline_approval_not_allowed"] = HttpStatusCode.UnprocessableEntity,
        ["self_approval_not_allowed"] = HttpStatusCode.UnprocessableEntity,
        ["approval_not_pending"] = HttpStatusCode.UnprocessableEntity,
        ["invalid_approval_record"] = HttpStatusCode.UnprocessableEntity,
        ["non_shop_location_not_allowed"] = HttpStatusCode.UnprocessableEntity,
        ["non_inventory_location_not_allowed"] = HttpStatusCode.UnprocessableEntity,
        ["location_holds_inventory_in_use"] = HttpStatusCode.UnprocessableEntity,
        ["owner_role_immutable"] = HttpStatusCode.UnprocessableEntity,
        ["owner_role_tenant_wide_only"] = HttpStatusCode.UnprocessableEntity,
        ["builtin_location_type_immutable"] = HttpStatusCode.UnprocessableEntity,
    };

    public static HttpStatusCode StatusFor(string code)
    {
        if (Explicit.TryGetValue(code, out var s)) return s;
        if (code.EndsWith("_not_found", StringComparison.Ordinal)) return HttpStatusCode.NotFound;
        return HttpStatusCode.UnprocessableEntity; // every other business-rule violation
    }
}
