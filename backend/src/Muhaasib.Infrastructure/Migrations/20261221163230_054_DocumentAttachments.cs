using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Muhaasib.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class _054_DocumentAttachments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "document_attachments",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: true),
                    owner_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    original_file_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    content_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    plaintext_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    storage_bucket = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    storage_key = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    storage_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    is_encrypted = table.Column<bool>(type: "boolean", nullable: false),
                    encryption_key_version = table.Column<int>(type: "integer", nullable: true),
                    encryption_envelope_version = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    uploaded_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uploaded_by_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    operation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false, defaultValue: "ACTIVE"),
                    removed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    removed_by_device_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    removed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    removal_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    replaced_by_attachment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_document_attachments", x => x.id);
                    table.CheckConstraint("ck_document_attachments_document_kind", "document_kind IN ('PURCHASE_INVOICE','EXPENSE_RECEIPT','GENERATED_INVOICE_PDF','GENERATED_SUPPLIER_RETURN_PDF','REPORT_ARCHIVE')");
                    table.CheckConstraint("ck_document_attachments_encryption_tuple", "(is_encrypted = true AND encryption_key_version >= 1 AND encryption_envelope_version IS NOT NULL) OR (is_encrypted = false AND encryption_key_version IS NULL AND encryption_envelope_version IS NULL)");
                    table.CheckConstraint("ck_document_attachments_no_self_replace", "replaced_by_attachment_id IS NULL OR replaced_by_attachment_id <> id");
                    table.CheckConstraint("ck_document_attachments_owner_kind_pair", "(owner_type = 'PURCHASE' AND document_kind = 'PURCHASE_INVOICE') OR (owner_type = 'EXPENSE' AND document_kind = 'EXPENSE_RECEIPT') OR (owner_type = 'SALE_INVOICE' AND document_kind = 'GENERATED_INVOICE_PDF') OR (owner_type = 'SUPPLIER_RETURN' AND document_kind = 'GENERATED_SUPPLIER_RETURN_PDF') OR (owner_type = 'REPORT' AND document_kind = 'REPORT_ARCHIVE')");
                    table.CheckConstraint("ck_document_attachments_owner_type", "owner_type IN ('PURCHASE','EXPENSE','SALE_INVOICE','SUPPLIER_RETURN','REPORT')");
                    table.CheckConstraint("ck_document_attachments_removal_evidence", "(status = 'ACTIVE' AND removed_by_user_id IS NULL AND removed_at IS NULL AND removal_reason IS NULL AND replaced_by_attachment_id IS NULL) OR (status = 'REMOVED' AND removed_by_user_id IS NOT NULL AND removed_at IS NOT NULL AND removal_reason IS NOT NULL)");
                    table.CheckConstraint("ck_document_attachments_sha256_len", "char_length(plaintext_sha256) = 64 AND char_length(storage_sha256) = 64");
                    table.CheckConstraint("ck_document_attachments_size_bytes", "size_bytes > 0");
                    table.CheckConstraint("ck_document_attachments_status", "status IN ('ACTIVE','REMOVED')");
                    table.ForeignKey(
                        name: "FK_document_attachments_branches_branch_id",
                        column: x => x.branch_id,
                        principalSchema: "public",
                        principalTable: "branches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_document_attachments_document_attachments_replaced_by_attac~",
                        column: x => x.replaced_by_attachment_id,
                        principalSchema: "public",
                        principalTable: "document_attachments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_document_attachments_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "public",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_document_attachments_users_removed_by_user_id",
                        column: x => x.removed_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_document_attachments_users_uploaded_by_user_id",
                        column: x => x.uploaded_by_user_id,
                        principalSchema: "public",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_document_attachments_branch_id",
                schema: "public",
                table: "document_attachments",
                column: "branch_id");

            migrationBuilder.CreateIndex(
                name: "IX_document_attachments_removed_by_user_id",
                schema: "public",
                table: "document_attachments",
                column: "removed_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_document_attachments_replaced_by_attachment_id",
                schema: "public",
                table: "document_attachments",
                column: "replaced_by_attachment_id");

            migrationBuilder.CreateIndex(
                name: "ix_document_attachments_tenant_branch",
                schema: "public",
                table: "document_attachments",
                columns: new[] { "tenant_id", "branch_id" });

            migrationBuilder.CreateIndex(
                name: "ix_document_attachments_tenant_owner",
                schema: "public",
                table: "document_attachments",
                columns: new[] { "tenant_id", "owner_type", "owner_id", "uploaded_at" });

            migrationBuilder.CreateIndex(
                name: "IX_document_attachments_uploaded_by_user_id",
                schema: "public",
                table: "document_attachments",
                column: "uploaded_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ux_document_attachments_storage_key",
                schema: "public",
                table: "document_attachments",
                columns: new[] { "storage_bucket", "storage_key" },
                unique: true);

            migrationBuilder.Sql(@"
                ALTER TABLE public.document_attachments ENABLE ROW LEVEL SECURITY;
                ALTER TABLE public.document_attachments FORCE ROW LEVEL SECURITY;

                CREATE POLICY tenant_branch_isolation_policy ON public.document_attachments
                    USING (
                        tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                        AND (
                            COALESCE(branch_id, '00000000-0000-0000-0000-000000000000'::uuid) = '00000000-0000-0000-0000-000000000000'::uuid
                            OR COALESCE(NULLIF(current_setting('app.all_branches', true), ''), 'false') = 'true'
                            OR branch_id = ANY (string_to_array(NULLIF(current_setting('app.branch_ids', true), ''), ',')::uuid[])
                        )
                    )
                    WITH CHECK (
                        tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid
                        AND (
                            COALESCE(branch_id, '00000000-0000-0000-0000-000000000000'::uuid) = '00000000-0000-0000-0000-000000000000'::uuid
                            OR COALESCE(NULLIF(current_setting('app.all_branches', true), ''), 'false') = 'true'
                            OR branch_id = ANY (string_to_array(NULLIF(current_setting('app.branch_ids', true), ''), ',')::uuid[])
                        )
                    );

                CREATE OR REPLACE FUNCTION public.enforce_document_attachments_immutable()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $$
                BEGIN
                    IF TG_OP = 'UPDATE' THEN
                        IF OLD.status = 'REMOVED' THEN
                            RAISE EXCEPTION 'Removed document attachment % cannot be modified', OLD.id USING ERRCODE = '22023';
                        END IF;

                        IF NEW.id IS DISTINCT FROM OLD.id
                           OR NEW.tenant_id IS DISTINCT FROM OLD.tenant_id
                           OR NEW.branch_id IS DISTINCT FROM OLD.branch_id
                           OR NEW.owner_type IS DISTINCT FROM OLD.owner_type
                           OR NEW.owner_id IS DISTINCT FROM OLD.owner_id
                           OR NEW.document_kind IS DISTINCT FROM OLD.document_kind
                           OR NEW.original_file_name IS DISTINCT FROM OLD.original_file_name
                           OR NEW.content_type IS DISTINCT FROM OLD.content_type
                           OR NEW.size_bytes IS DISTINCT FROM OLD.size_bytes
                           OR NEW.plaintext_sha256 IS DISTINCT FROM OLD.plaintext_sha256
                           OR NEW.storage_bucket IS DISTINCT FROM OLD.storage_bucket
                           OR NEW.storage_key IS DISTINCT FROM OLD.storage_key
                           OR NEW.storage_sha256 IS DISTINCT FROM OLD.storage_sha256
                           OR NEW.is_encrypted IS DISTINCT FROM OLD.is_encrypted
                           OR NEW.encryption_key_version IS DISTINCT FROM OLD.encryption_key_version
                           OR NEW.encryption_envelope_version IS DISTINCT FROM OLD.encryption_envelope_version
                           OR NEW.uploaded_by_user_id IS DISTINCT FROM OLD.uploaded_by_user_id
                           OR NEW.uploaded_by_device_id IS DISTINCT FROM OLD.uploaded_by_device_id
                           OR NEW.operation_id IS DISTINCT FROM OLD.operation_id
                           OR NEW.uploaded_at IS DISTINCT FROM OLD.uploaded_at THEN
                            RAISE EXCEPTION 'Immutable columns on document_attachments cannot be modified' USING ERRCODE = '22023';
                        END IF;

                        IF NEW.status IS DISTINCT FROM 'REMOVED' THEN
                            RAISE EXCEPTION 'document_attachments may only transition from ACTIVE to REMOVED' USING ERRCODE = '22023';
                        END IF;
                    END IF;
                    RETURN NEW;
                END;
                $$;

                CREATE TRIGGER trg_document_attachments_immutable
                    BEFORE UPDATE ON public.document_attachments
                    FOR EACH ROW
                    EXECUTE FUNCTION public.enforce_document_attachments_immutable();

                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'storeos_app') THEN
                        GRANT SELECT, INSERT, UPDATE ON public.document_attachments TO storeos_app;
                        REVOKE DELETE, TRUNCATE ON public.document_attachments FROM storeos_app;
                    END IF;
                END $$;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                DROP TRIGGER IF EXISTS trg_document_attachments_immutable ON public.document_attachments;
                DROP FUNCTION IF EXISTS public.enforce_document_attachments_immutable();
                DROP POLICY IF EXISTS tenant_branch_isolation_policy ON public.document_attachments;
            ");

            migrationBuilder.DropTable(
                name: "document_attachments",
                schema: "public");
        }
    }
}
