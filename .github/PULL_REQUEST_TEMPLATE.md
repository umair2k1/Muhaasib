<!-- Optional: Closes #<issue-number> -->

## Summary
- Briefly describe the fix or feature and why it is needed.

## Verification
<!-- Paste exact commands and observed test results for the layers changed -->

## Coding Standards & Invariants Checklist
- [ ] CQRS vertical slices follow existing MediatR pipeline behavior order (`Validation` -> `SerializationRetry` -> `Authorization` -> `Transaction` -> `TokenVersion` -> `LiveDbPermission` -> `Idempotency`)
- [ ] `Muhaasib.Application` has zero references to `Muhaasib.Infrastructure` or `Muhaasib.Api`
- [ ] Money/cost/tax uses `decimal` / `Money` (`numeric(18,2)`); time uses `TimeProvider` / `IBusinessClock`
- [ ] No existing applied EF Core migrations were modified; RLS coverage (`RlsCoverageTests`) passes
- [ ] OpenAPI spec (`openapi.json`) exported cleanly (`backend/src/Muhaasib.Api/generate-client.sh`) if API contracts changed (TypeScript client & `frontend/` deferred to post-pilot)
- [ ] For Android changes: `cd android && ./gradlew testDebugUnitTest lint` passes cleanly (plus `python3 tools/check_android_parity.py` if backend controllers changed)
