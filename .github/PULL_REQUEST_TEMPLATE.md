Closes #<issue-number>

## Summary
- Implements #<issue-number> per `requirements.md` and `CODING_STANDARDS.md`.

## Verification Proof
<!-- Paste or auto-populate via: python3 tools/muhaasib_dev.py prove-and-pr <N> -->

## Coding Standards & Invariants Checklist
- [ ] CQRS vertical slices follow existing MediatR pipeline behavior order (`Validation` -> `SerializationRetry` -> `Authorization` -> `Transaction` -> `TokenVersion` -> `LiveDbPermission` -> `Idempotency`)
- [ ] `Muhaasib.Application` has zero references to `Muhaasib.Infrastructure` or `Muhaasib.Api`
- [ ] Money/cost/tax uses `decimal` / `Money` (`numeric(18,2)`); time uses `TimeProvider` / `IBusinessClock`
- [ ] No existing applied EF Core migrations were modified; RLS coverage (`RlsCoverageTests`) passes
- [ ] OpenAPI spec (`openapi.json`) exported cleanly (`backend/src/Muhaasib.Api/generate-client.sh`) if API contracts changed (TypeScript client & `frontend/` deferred to post-pilot)
- [ ] For Android parity PRs: `python3 tools/check_android_parity.py` and `./gradlew testDebugUnitTest assembleDebug` pass cleanly
- [ ] Verification proof posted as a comment on the linked GitHub issue bound to the current `HEAD` commit SHA
