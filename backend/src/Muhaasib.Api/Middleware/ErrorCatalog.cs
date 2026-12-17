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
        ["device_mismatch"] = HttpStatusCode.Unauthorized,
        ["device_not_approved"] = HttpStatusCode.Unauthorized,
        ["device_revoked"] = HttpStatusCode.Unauthorized,
        ["invalid_refresh_token"] = HttpStatusCode.Unauthorized,
        ["refresh_token_expired"] = HttpStatusCode.Unauthorized,
        ["refresh_token_reuse_detected"] = HttpStatusCode.Unauthorized,
        ["tenant_required"] = HttpStatusCode.Unauthorized,
        // 403 - authenticated but not allowed
        ["forbidden"] = HttpStatusCode.Forbidden,
        ["tenant_inactive"] = HttpStatusCode.Forbidden,
        ["device_pending_approval"] = HttpStatusCode.Forbidden,
        ["device_rejected"] = HttpStatusCode.Forbidden,
        // 400 - malformed request context
        ["branch_context_required"] = HttpStatusCode.BadRequest,
        ["device_id_required"] = HttpStatusCode.BadRequest,
        ["idempotency_key_required"] = HttpStatusCode.BadRequest,
        ["idempotency_key_invalid"] = HttpStatusCode.BadRequest,
        ["invalid_permission_code"] = HttpStatusCode.BadRequest,
        // 404 - not found
        ["sale_not_found"] = HttpStatusCode.NotFound,
        ["device_not_found"] = HttpStatusCode.NotFound,
        ["encryption_key_not_found"] = HttpStatusCode.NotFound,
        ["category_not_found"] = HttpStatusCode.NotFound,
        ["product_not_found"] = HttpStatusCode.NotFound,
        ["variant_not_found"] = HttpStatusCode.NotFound,
        // 409 - state conflicts
        ["branch_code_taken"] = HttpStatusCode.Conflict,
        ["location_type_code_taken"] = HttpStatusCode.Conflict,
        ["role_name_taken"] = HttpStatusCode.Conflict,
        ["approval_stale_state"] = HttpStatusCode.Conflict,
        ["device_stale_state"] = HttpStatusCode.Conflict,
        ["imei_already_active"] = HttpStatusCode.Conflict,
        ["idempotency_key_reuse"] = HttpStatusCode.Conflict,
        ["idempotency_in_progress"] = HttpStatusCode.Conflict,
        ["serialization_conflict"] = HttpStatusCode.Conflict,
        ["multiple_active_businesses"] = HttpStatusCode.Conflict,
        ["offline_duplicate_sale_suspected"] = HttpStatusCode.Conflict,
        ["category_name_taken"] = HttpStatusCode.Conflict,
        ["variant_sku_taken"] = HttpStatusCode.Conflict,
        // 422 - business-rule violation
        ["current_password_incorrect"] = HttpStatusCode.UnprocessableEntity,
        ["encryption_master_key_not_configured"] = HttpStatusCode.UnprocessableEntity,
        ["encryption_key_revoked"] = HttpStatusCode.UnprocessableEntity,
        ["encryption_key_already_rotated"] = HttpStatusCode.UnprocessableEntity,
        ["encryption_key_already_revoked"] = HttpStatusCode.UnprocessableEntity,
        ["encryption_key_version_exhausted"] = HttpStatusCode.UnprocessableEntity,
        ["encryption_keys_missing_from_backup"] = HttpStatusCode.UnprocessableEntity,
        ["encryption_key_revocation_rollback_not_allowed"] = HttpStatusCode.Conflict,
        ["invalid_encryption_key_record"] = HttpStatusCode.UnprocessableEntity,
        ["recovery_key_not_configured"] = HttpStatusCode.UnprocessableEntity,
        ["recovery_passphrase_invalid"] = HttpStatusCode.UnprocessableEntity,
        ["encrypted_envelope_invalid"] = HttpStatusCode.UnprocessableEntity,
        ["sale_not_active"] = HttpStatusCode.UnprocessableEntity,
        ["payment_exceeds_balance"] = HttpStatusCode.UnprocessableEntity,
        ["invalid_operation_id"] = HttpStatusCode.UnprocessableEntity,
        ["duplicate_payment_operation"] = HttpStatusCode.UnprocessableEntity,
        ["reconcile_identifier_mismatch"] = HttpStatusCode.UnprocessableEntity,
        ["invalid_refund_amount"] = HttpStatusCode.UnprocessableEntity,
        ["no_lines_to_refund"] = HttpStatusCode.UnprocessableEntity,
        ["insufficient_stock"] = HttpStatusCode.UnprocessableEntity,
        ["invalid_offline_queue_limits"] = HttpStatusCode.UnprocessableEntity,
        ["invalid_offline_queue_usage"] = HttpStatusCode.UnprocessableEntity,
        ["offline_approval_not_allowed"] = HttpStatusCode.UnprocessableEntity,
        ["self_approval_not_allowed"] = HttpStatusCode.UnprocessableEntity,
        ["approval_not_pending"] = HttpStatusCode.UnprocessableEntity,
        ["invalid_approval_record"] = HttpStatusCode.UnprocessableEntity,
        ["device_not_pending"] = HttpStatusCode.UnprocessableEntity,
        ["device_already_revoked"] = HttpStatusCode.UnprocessableEntity,
        ["device_not_revocable"] = HttpStatusCode.UnprocessableEntity,
        ["self_device_approval_not_allowed"] = HttpStatusCode.UnprocessableEntity,
        ["cannot_revoke_current_device"] = HttpStatusCode.UnprocessableEntity,
        ["invalid_device_record"] = HttpStatusCode.UnprocessableEntity,
        ["non_shop_location_not_allowed"] = HttpStatusCode.UnprocessableEntity,
        ["non_inventory_location_not_allowed"] = HttpStatusCode.UnprocessableEntity,
        ["location_holds_inventory_in_use"] = HttpStatusCode.UnprocessableEntity,
        ["owner_role_immutable"] = HttpStatusCode.UnprocessableEntity,
        ["owner_role_tenant_wide_only"] = HttpStatusCode.UnprocessableEntity,
        ["builtin_location_type_immutable"] = HttpStatusCode.UnprocessableEntity,
        ["category_inactive"] = HttpStatusCode.UnprocessableEntity,
        ["missing_required_attribute"] = HttpStatusCode.UnprocessableEntity,
        ["unknown_category_attribute"] = HttpStatusCode.UnprocessableEntity,
        ["invalid_attribute_value"] = HttpStatusCode.UnprocessableEntity,
        ["invalid_attribute_key"] = HttpStatusCode.UnprocessableEntity,
        ["invalid_attribute_name"] = HttpStatusCode.UnprocessableEntity,
        ["invalid_attribute_unit"] = HttpStatusCode.UnprocessableEntity,
        ["invalid_attribute_data_type"] = HttpStatusCode.UnprocessableEntity,
        ["enum_allowed_values_required"] = HttpStatusCode.UnprocessableEntity,
        ["duplicate_category_attribute_key"] = HttpStatusCode.UnprocessableEntity,
        ["duplicate_attribute_key"] = HttpStatusCode.UnprocessableEntity,
        ["invalid_variant_sku"] = HttpStatusCode.UnprocessableEntity,
        ["invalid_variant_name"] = HttpStatusCode.UnprocessableEntity,
        ["invalid_category_description"] = HttpStatusCode.UnprocessableEntity,
    };

    public static HttpStatusCode StatusFor(string code)
    {
        if (Explicit.TryGetValue(code, out var s)) return s;
        if (code.EndsWith("_not_found", StringComparison.Ordinal)) return HttpStatusCode.NotFound;
        return HttpStatusCode.UnprocessableEntity; // every other business-rule violation
    }
}
