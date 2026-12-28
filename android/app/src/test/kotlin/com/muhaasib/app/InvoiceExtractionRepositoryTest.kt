package com.muhaasib.app

import com.muhaasib.app.api.generated.models.ReviewedInvoicePayload
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.DeviceIdentityProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibHeadersInterceptor
import com.muhaasib.app.core.network.SessionEventBus
import com.muhaasib.app.core.network.TokenAuthenticator
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.repository.InvoiceExtractionRepository
import com.muhaasib.app.data.repository.buildReviewedInvoiceLineInput
import com.muhaasib.app.ocr.OcrExtractedLine
import com.muhaasib.app.ocr.OcrExtractionResult
import kotlinx.coroutines.test.runTest
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import java.math.BigDecimal

@RunWith(RobolectricTestRunner::class)
class InvoiceExtractionRepositoryTest {

    private lateinit var server: MockWebServer
    private lateinit var repo: InvoiceExtractionRepository

    @Before
    fun setUp() {
        server = MockWebServer()
        server.start()
        val vault = InMemoryKeyValueVault()
        val sessionVault = SessionVault(vault)
        sessionVault.setServerBaseUrl(server.url("/").toString().trimEnd('/'))
        val deviceProvider = DeviceIdentityProvider(sessionVault)
        sessionVault.saveSession(
            StoredSession(
                accessToken = "test-access",
                refreshToken = "test-refresh",
                expiresAt = "2027-12-26T12:00:00Z",
                userId = "00000000-0000-0000-0000-000000000001",
                displayName = "Owner",
                tenantId = "00000000-0000-0000-0000-000000000099",
                allBranches = true,
                branchIds = listOf("00000000-0000-0000-0000-000000000010"),
                permissions = listOf("purchases:manage"),
                isOwner = true,
                deviceId = sessionVault.getOrCreateDeviceId(),
                activeBranchId = "00000000-0000-0000-0000-000000000010",
            ),
        )
        val apiProvider = MuhaasibApiProvider(
            sessionVault = sessionVault,
            headersInterceptor = MuhaasibHeadersInterceptor(sessionVault, deviceProvider),
            tokenAuthenticator = TokenAuthenticator(sessionVault, deviceProvider, SessionEventBus()),
        )
        repo = InvoiceExtractionRepository(apiProvider)
    }

    @After
    fun tearDown() {
        server.shutdown()
    }

    @Test
    fun getStatus_returns_false_when_backend_module_disabled_or_removed() = runTest {
        server.enqueue(MockResponse().setResponseCode(404).setBody("""{"code":"module_disabled"}"""))
        assertFalse(repo.getStatus())

        server.enqueue(
            MockResponse()
                .setResponseCode(200)
                .setHeader("Content-Type", "application/json")
                .setBody("""{"enabled":true,"onDeviceOnly":true,"mode":"ON_DEVICE_HUMAN_CONFIRMED"}"""),
        )
        assertTrue(repo.getStatus())
    }

    @Test
    fun confirmAndPost_refuses_false_humanConfirmed_without_calling_server() = runTest {
        val result = repo.confirmAndPost(
            draftId = "00000000-0000-0000-0000-000000000050",
            humanConfirmed = false,
            expectedRowVersion = 1,
            confirmedLineCount = 1,
            confirmedTotalAmount = BigDecimal("118.00"),
        )
        assertTrue(result is AppResult.Failure)
        assertEquals("extraction_human_confirmation_required", (result as AppResult.Failure).error.code)
        assertEquals(0, server.requestCount)
    }

    @Test
    fun createDraftFromOcr_uploads_multipart_with_source_document_and_on_device_flag() = runTest {
        val validPng = byteArrayOf(0x89.toByte(), 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 1)
        server.enqueue(
            MockResponse()
                .setResponseCode(200)
                .setHeader("Content-Type", "application/json")
                .setBody(
                    """
                    {
                      "id": "00000000-0000-0000-0000-000000000051",
                      "branchId": "00000000-0000-0000-0000-000000000010",
                      "sourceAttachmentId": "00000000-0000-0000-0000-000000000061",
                      "sourceAttachment": {
                        "id": "00000000-0000-0000-0000-000000000061",
                        "ownerType": "PURCHASE_EXTRACTION_DRAFT",
                        "ownerId": "00000000-0000-0000-0000-000000000051",
                        "documentKind": "PURCHASE_EXTRACTION_SOURCE",
                        "originalFileName": "bill.png",
                        "contentType": "image/png",
                        "sizeBytes": 12,
                        "plaintextSha256": "${"a".repeat(64)}",
                        "storageBucket": "docs",
                        "storageKey": "k",
                        "storageSha256": "${"b".repeat(64)}",
                        "isEncrypted": true,
                        "uploadedByUserId": "00000000-0000-0000-0000-000000000001",
                        "uploadedAt": "2026-12-26T10:00:00Z",
                        "status": "ACTIVE"
                      },
                      "extractionSource": "ON_DEVICE_OCR",
                      "extractionEngine": "mlkit-text-recognition-latin",
                      "onDeviceProcessed": true,
                      "status": "DRAFT_PENDING_REVIEW",
                      "extractedPayloadJson": "{}",
                      "lineCount": 1,
                      "uncertainLineCount": 1,
                      "unmatchedLineCount": 1,
                      "hasUncertainMatches": true,
                      "allUncertainLinesResolved": false,
                      "createdByUserId": "00000000-0000-0000-0000-000000000001",
                      "createdAt": "2026-12-26T10:00:00Z",
                      "rowVersion": 1
                    }
                    """.trimIndent(),
                ),
        )

        val ocr = OcrExtractionResult(
            engineName = "mlkit-text-recognition-latin",
            engineVersion = "16.0.1",
            onDeviceProcessed = true,
            rawOcrText = "Sample bill",
            pageCount = 1,
            supplierInvoiceNo = "INV-77",
            lines = listOf(OcrExtractedLine(lineNumber = 1, rawDescription = "Cable", qty = BigDecimal("2"), purchaseRate = BigDecimal("100.00"))),
        )
        val res = repo.createDraftFromOcr(
            branchId = "00000000-0000-0000-0000-000000000010",
            fileName = "bill.png",
            contentType = "image/png",
            fileBytes = validPng,
            extraction = ocr,
        )
        assertTrue("Expected Success, got $res", res is AppResult.Success)
        val req = server.takeRequest()
        assertEquals("/api/purchases/extraction-drafts", req.path)
        assertTrue(req.getHeader("Content-Type")!!.contains("multipart/form-data"))
        val body = req.body.readUtf8()
        assertTrue(body.contains("\"onDeviceProcessed\":true"))
        assertTrue(body.contains("\"extractionSource\":\"ON_DEVICE_OCR\""))
        assertTrue(body.contains("bill.png"))
    }

    @Test
    fun reviewDraft_rejects_empty_lines_locally() = runTest {
        val res = repo.reviewDraft(
            draftId = "00000000-0000-0000-0000-000000000051",
            expectedRowVersion = 1,
            reviewed = ReviewedInvoicePayload(purchaseDate = "2026-12-26", lines = emptyList()),
        )
        assertTrue(res is AppResult.Failure)
        assertEquals("purchase_lines_required", (res as AppResult.Failure).error.code)
        assertEquals(0, server.requestCount)
    }

    @Test
    fun buildReviewedInvoiceLineInput_preserves_uncertainty_acknowledgement() {
        val input = buildReviewedInvoiceLineInput(
            productId = "p1",
            qty = BigDecimal("2"),
            purchaseRate = BigDecimal("500.00"),
            sourceLineNumber = 1,
            uncertainMatchAcknowledged = true,
        )
        assertEquals(1, input.sourceLineNumber)
        assertEquals(true, input.uncertainMatchAcknowledged)
    }

    @Test
    fun buildReviewedInvoiceLineInput_clears_productId_when_inline_new_product_provided() {
        val input = buildReviewedInvoiceLineInput(
            productId = "should-be-cleared",
            qty = BigDecimal("3"),
            purchaseRate = BigDecimal("317.80"),
            lineDiscount = BigDecimal("438.56"),
            hsnCode = "70134900",
            gstRate = BigDecimal("18.00"),
            unit = "pcs",
            sourceLineNumber = 1,
            uncertainMatchAcknowledged = true,
            newProduct = com.muhaasib.app.api.generated.models.ReviewedInvoiceLineInputNewProduct(
                name = "LAOPALA NOVO CUP REGULAR",
                sellPrice = BigDecimal("350.00"),
                mrp = BigDecimal("375.00"),
                exchangePrice = BigDecimal("300.00"),
                gstRate = BigDecimal("18.00"),
                isTaxable = true,
                hsnCode = "70134900",
                barcode = "8901234567890",
                unitOfMeasure = "pcs",
            ),
        )
        assertEquals(null, input.productId)
        assertEquals("LAOPALA NOVO CUP REGULAR", input.newProduct?.name)
        assertEquals(BigDecimal("375.00"), input.newProduct?.mrp)
    }

    @Test
    fun repository_forwards_caller_idempotency_key_across_retries() = runTest {
        val draftId = "00000000-0000-0000-0000-000000000051"
        val draftBody = """
            {
              "id": "$draftId",
              "branchId": "00000000-0000-0000-0000-000000000010",
              "sourceAttachmentId": "00000000-0000-0000-0000-000000000061",
              "extractionSource": "ON_DEVICE_OCR",
              "extractionEngine": "mlkit-text-recognition-latin",
              "onDeviceProcessed": true,
              "status": "REVIEWED_AWAITING_CONFIRMATION",
              "extractedPayloadJson": "{}",
              "lineCount": 1,
              "uncertainLineCount": 0,
              "unmatchedLineCount": 0,
              "hasUncertainMatches": false,
              "allUncertainLinesResolved": true,
              "computedTotalAmount": 118.00,
              "createdByUserId": "00000000-0000-0000-0000-000000000001",
              "createdAt": "2026-12-26T10:00:00Z",
              "rowVersion": 2
            }
        """.trimIndent()
        val reviewKey = "retry-review-key-123"
        val reviewed = ReviewedInvoicePayload(
            purchaseDate = "2026-12-26",
            lines = listOf(buildReviewedInvoiceLineInput(productId = "p1", qty = BigDecimal("1"), purchaseRate = BigDecimal("100.00"))),
        )

        server.enqueue(MockResponse().setResponseCode(503).setBody("""{"code":"transient_error"}"""))
        server.enqueue(MockResponse().setResponseCode(200).setHeader("Content-Type", "application/json").setBody(draftBody))

        val first = repo.reviewDraft(draftId = draftId, expectedRowVersion = 1, reviewed = reviewed, idempotencyKey = reviewKey)
        val second = repo.reviewDraft(draftId = draftId, expectedRowVersion = 1, reviewed = reviewed, idempotencyKey = reviewKey)
        assertTrue(first is AppResult.Failure)
        assertTrue(second is AppResult.Success)
        assertEquals(reviewKey, server.takeRequest().getHeader("Idempotency-Key"))
        assertEquals(reviewKey, server.takeRequest().getHeader("Idempotency-Key"))
    }
}
