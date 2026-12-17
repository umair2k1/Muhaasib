# Neon + Render Free-Tier Deployment Runbook

This runbook documents the cloud deployment of the **Muhaasib** ASP.NET Core (`.NET 10`) backend (`Muhaasib.Api`) using **Neon** (Serverless PostgreSQL) and **Render** (Docker Web Service) on free tiers, with both services co-located in **Singapore (`ap-southeast-1`)**.

---

## 1. Architecture & Hosting Summary

| Component | Provider / Plan | Region | Details |
|---|---|---|---|
| **Backend API** | Render Web Service (`Free` — 0.1 CPU, 512 MB RAM) | Singapore (Southeast Asia) | Service: `Muhaasib` (`srv-dchvp55bedkc738bdv4g`), URL: `https://muhaasib.onrender.com` |
| **PostgreSQL Database** | Neon (`Free` — 1 GB storage, 0.25–2 CU autoscaling) | AWS Asia Pacific 1 (Singapore) | Project: `muhaasib` (`cold-smoke-96115494`), Branch: `production` (`br-shy-wind-bidughsm`), DB: `neondb` |
| **Container Build** | Docker (`deploy/Dockerfile.api`) | — | Built from `umair2k1/Muhaasib` (`main` branch), listening on port `8080` |

> **Free-tier caveats:**
> - Render's Free Web Service spins down after 15 minutes of inactivity (~50s cold start on the next request), which also pauses Hangfire background jobs while asleep.
> - Object storage (MinIO/S3) is not provisioned in this setup; `ObjectStorageBucketInitializer` logs a startup warning and continues without blocking API startup.
> - Per `requirements.md` §16.1, evaluate paid tiers for connection limits, uptime, and automated backups before live shop operations.

---

## 2. Neon PostgreSQL Setup

1. **Created Neon project** `muhaasib` (`cold-smoke-96115494`) in **AWS Asia Pacific 1 (Singapore)**.
2. **Created non-privileged RLS application role (`storeos_app`)** in Neon SQL Editor:
   ```sql
   DO $$ BEGIN
     IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'storeos_app') THEN
       CREATE ROLE storeos_app LOGIN PASSWORD '<STOREOS_APP_PASSWORD>' NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
     END IF;
   END $$;
   GRANT CONNECT ON DATABASE neondb TO storeos_app;
   GRANT USAGE ON SCHEMA public TO storeos_app;
   ALTER DEFAULT PRIVILEGES FOR ROLE neondb_owner IN SCHEMA public GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO storeos_app;
   ALTER DEFAULT PRIVILEGES FOR ROLE neondb_owner IN SCHEMA public GRANT USAGE, SELECT ON SEQUENCES TO storeos_app;
   ```
   - `RlsRoleGuard` (`backend/src/Muhaasib.Infrastructure/Persistence/RlsRoleGuard.cs`) enforces at startup that the application role has `rolsuper = false` and `rolbypassrls = false`.
3. **Applied all 41 EF Core migrations** (`001_InitTenancyBranches` through `041_PricingTiersMspAndDiscountLimits`) using the direct (non-pooler) `neondb_owner` connection:
   ```bash
   dotnet ef database update \
     --context MuhaasibDbContext \
     --connection "Host=ep-nameless-glitter-birq8ja0.c-5.ap-southeast-1.aws.neon.tech;Port=5432;Database=neondb;Username=neondb_owner;Password=<NEON_OWNER_PASSWORD>;SslMode=Require" \
     --project backend/src/Muhaasib.Infrastructure \
     --startup-project backend/src/Muhaasib.Api \
     --no-build
   ```
4. **Created Hangfire schema and granted table/sequence permissions** in Neon SQL Editor:
   ```sql
   CREATE SCHEMA IF NOT EXISTS hangfire;
   GRANT ALL ON SCHEMA hangfire TO storeos_app;
   GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO storeos_app;
   GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO storeos_app;
   ```

---

## 3. Render Web Service Setup

1. Connected GitHub App (`Render`) to `umair2k1/Muhaasib`.
2. Configured Web Service **`Muhaasib`**:
   - **Language / Runtime:** `Docker`
   - **Branch:** `main`
   - **Region:** `Singapore (Southeast Asia)`
   - **Root Directory:** *(repository root)*
   - **Dockerfile Path:** `deploy/Dockerfile.api`
   - **Compute Plan:** `Free` (`$0 / month`, `0.1 CPU`, `512 MB RAM`)
3. Configured **Environment Variables** (using Neon's direct endpoint for `RlsSessionInterceptor` / Hangfire compatibility):
   - `ConnectionStrings__Default`: `Host=ep-nameless-glitter-birq8ja0.c-5.ap-southeast-1.aws.neon.tech;Port=5432;Database=neondb;Username=storeos_app;Password=<STOREOS_APP_PASSWORD>;SslMode=Require;Maximum Pool Size=20`
   - `ConnectionStrings__Reporting`: `Host=ep-nameless-glitter-birq8ja0.c-5.ap-southeast-1.aws.neon.tech;Port=5432;Database=neondb;Username=storeos_app;Password=<STOREOS_APP_PASSWORD>;SslMode=Require;Maximum Pool Size=10`
   - `Jwt__SigningKey`: `<64-hex-char-JWT-signing-key>`
   - `PORT`: `8080`
4. Verified deployment (`dep-dchvp5lbedkc738be1ng` → `Live`):
   - `GET https://muhaasib.onrender.com/health/live` → `200 OK` (`Healthy`)
   - `GET https://muhaasib.onrender.com/health/ready` → `200 OK` (`Healthy`)

---

## 4. Initial Tenant, Owner Seed & Android Device Approval

1. **Seeded initial production records** in Neon (using `Argon2PasswordHasher` for password hashing):
   - **Tenant:** `Muhaasib Shop` (`f15a0276-0403-40e6-be30-6b6472d231a8`, subdomain `muhaasib`)
   - **Branch:** `B01` — `Main Shop` (`d898f35b-849c-401d-8b6e-0682663c9e85`)
   - **Role:** `Owner` (`isOwner: true`, tenant-wide assignment with `branch_id = NULL` in `user_role_assignments`)
   - **User:** `owner@muhaasib.app` (`4ce96233-63df-4f95-961c-3114d8f0ba0b`)
2. **Verified Android login flow:**
   - Verified `POST https://muhaasib.onrender.com/api/auth/login` with `X-Client-Platform: android` returns a valid JWT `accessToken` with `is_owner=true` and `all_branches=true`.
3. **Connected & approved Android phone:**
   - Set **Server URL** in the Android app Login screen to `https://muhaasib.onrender.com`.
   - First sign-in from the phone (`OnePlus CPH2723`, `08a8f5ed-5b6e-460f-84d2-caa375c6f402`) created a `Pending` device enrollment record.
   - Approved the device via `POST https://muhaasib.onrender.com/api/devices/08a8f5ed-5b6e-460f-84d2-caa375c6f402/approve`.
