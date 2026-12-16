package com.muhaasib.app

import android.content.Context
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.core.network.DeviceIdentityProvider
import com.muhaasib.app.core.network.MuhaasibApiProvider
import com.muhaasib.app.core.network.MuhaasibHeadersInterceptor
import com.muhaasib.app.core.network.SessionEventBus
import com.muhaasib.app.core.network.TokenAuthenticator
import com.muhaasib.app.core.security.SessionVault
import com.muhaasib.app.core.security.StoredSession
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.repository.AuthRepository
import com.muhaasib.app.data.repository.CartItemInput
import com.muhaasib.app.data.repository.CatalogueAndInventoryRepository
import com.muhaasib.app.data.repository.CustomerRepository
import com.muhaasib.app.data.repository.PaymentInput
import com.muhaasib.app.data.repository.PosAndSalesRepository
import com.muhaasib.app.data.repository.SessionCacheCoordinator
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.async
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.runTest
import okhttp3.mockwebserver.Dispatcher
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import okhttp3.mockwebserver.RecordedRequest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import java.math.BigDecimal

@RunWith(AndroidJUnit4::class)
@Config(sdk = [34])
class NetworkAuthAndApiClientTests {

    private lateinit var server: MockWebServer
    private lateinit var sessionVault: SessionVault
    private lateinit var apiProvider: MuhaasibApiProvider
    private lateinit var sessionEventBus: SessionEventBus
    private lateinit var db: MuhaasibDatabase
    private lateinit var clock: FakeClockProvider
    private lateinit var cacheCoordinator: SessionCacheCoordinator

    @Before
    fun setUp() {
        server = MockWebServer()
        server.start()
        val vault = InMemoryKeyValueVault()
        sessionVault = SessionVault(vault)
        sessionVault.setServerBaseUrl(server.url("/").toString())
        val deviceProvider = DeviceIdentityProvider(sessionVault)
        sessionEventBus = SessionEventBus()
        cacheCoordinator = SessionCacheCoordinator()
        apiProvider = MuhaasibApiProvider(
            sessionVault = sessionVault,
            headersInterceptor = MuhaasibHeadersInterceptor(sessionVault, deviceProvider),
            tokenAuthenticator = TokenAuthenticator(sessionVault, deviceProvider, sessionEventBus),
        )
        val context = ApplicationProvider.getApplicationContext<Context>()
        db = Room.inMemoryDatabaseBuilder(context, MuhaasibDatabase::class.java)
            .allowMainThreadQueries()
            .build()
        clock = FakeClockProvider()
    }

    @After
    fun tearDown() {
        db.close()
        server.shutdown()
    }

    @Test
    fun loginAndCheckout_sendExpectedAttributionHeaders_andParseOpenApiModels() = runTest {
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """
                {
                  "accessToken": "access-owner-1",
                  "refreshToken": "t1.refresh-owner-1",
                  "expiresAt": "2026-12-16T12:00:00+00:00",
                  "userId": "u-1",
                  "displayName": "Owner User",
                  "tenantId": "t-1",
                  "allBranches": true,
                  "branchIds": ["b-shop-1"],
                  "permissions": ["pos:checkout", "settings:manage"],
                  "isOwner": true,
                  "deviceId": "dev-android-1"
                }
                """.trimIndent(),
            ),
        )
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """
                [
                  {
                    "id": "b-shop-1",
                    "code": "S01",
                    "name": "Main Shop",
                    "isActive": true,
                    "locationType": "Shop",
                    "maintainsCashBalance": true,
                    "holdsInventory": true
                  }
                ]
                """.trimIndent(),
            ),
        )
        server.enqueue(
            MockResponse().setResponseCode(201).setBody(
                """
                {
                  "saleId": "sale-100",
                  "invoiceNumber": "S01/26-27/000001",
                  "grandTotal": 250.50,
                  "amountPaid": 250.50,
                  "balance": 0.00,
                  "saleDate": "2026-12-16T09:30:00+00:00"
                }
                """.trimIndent(),
            ),
        )

        val authRepo = AuthRepository(
            apiProvider,
            sessionVault,
            DeviceIdentityProvider(sessionVault),
            db.branchDao(),
            db.syncMetadataDao(),
            db,
            clock,
            cacheCoordinator,
        )
        val loginRes = authRepo.login("owner@apex.com", "Pass123!")
        assertTrue(loginRes is AppResult.Success)
        val loginReq = server.takeRequest()
        assertEquals("/api/auth/login", loginReq.path)
        assertEquals("android", loginReq.getHeader("X-Client-Platform"))
        assertNotNull(loginReq.getHeader("X-Device-Id"))

        val branchesReq = server.takeRequest()
        assertEquals("/api/branches", branchesReq.path)
        assertEquals("Bearer access-owner-1", branchesReq.getHeader("Authorization"))

        val salesRepo = PosAndSalesRepository(apiProvider, db.saleDao(), db.syncMetadataDao(), clock, cacheCoordinator)
        val checkoutRes = salesRepo.checkoutOnline(
            idempotencyKey = "op-checkout-1",
            lines = listOf(CartItemInput("prod-1", 1)),
            customerId = null,
            walkInCustomerName = "Walk-in Customer",
            invoiceDiscount = BigDecimal.ZERO,
            payments = listOf(PaymentInput("Cash", BigDecimal("250.50"))),
            description = null,
        )
        assertTrue(checkoutRes is AppResult.Success)
        val checkoutValue = (checkoutRes as AppResult.Success).value
        assertEquals("S01/26-27/000001", checkoutValue.invoiceNumber)
        assertEquals(BigDecimal("250.50"), checkoutValue.grandTotal)

        val checkoutReq = server.takeRequest()
        assertEquals("/api/pos/checkout", checkoutReq.path)
        assertEquals("b-shop-1", checkoutReq.getHeader("X-Branch-Id"))
        assertEquals("op-checkout-1", checkoutReq.getHeader("Idempotency-Key"))
        assertEquals("op-checkout-1", checkoutReq.getHeader("X-Operation-Id"))
    }

    @Test
    fun tokenAuthenticator_rotatesOn401_andClearsSessionWhenRevoked() = runTest {
        sessionVault.saveSession(
            StoredSession(
                accessToken = "expired-access",
                refreshToken = "t1.refresh-old",
                expiresAt = "2026-12-16T08:00:00Z",
                userId = "u-1",
                displayName = "Worker",
                tenantId = "t-1",
                allBranches = true,
                branchIds = listOf("b-1"),
                permissions = listOf("pos:checkout"),
                isOwner = false,
                deviceId = sessionVault.getOrCreateDeviceId(),
                activeBranchId = "b-1",
            ),
        )

        // 1st call returns 401 -> Authenticator refreshes -> retries 200
        server.enqueue(MockResponse().setResponseCode(401))
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """
                {
                  "accessToken": "fresh-access-2",
                  "refreshToken": "t1.refresh-new-2",
                  "expiresAt": "2026-12-16T12:00:00+00:00",
                  "userId": "u-1",
                  "displayName": "Worker",
                  "tenantId": "t-1",
                  "allBranches": true,
                  "branchIds": ["b-1"],
                  "permissions": ["pos:checkout"],
                  "isOwner": false,
                  "deviceId": "${sessionVault.getOrCreateDeviceId()}"
                }
                """.trimIndent(),
            ),
        )
        server.enqueue(
            MockResponse().setResponseCode(201).setBody("""{"id":"cust-created-1"}"""),
        )
        server.enqueue(
            MockResponse().setResponseCode(200).setBody("""{"items":[],"totalCount":0,"page":1,"pageSize":100}"""),
        )

        val customerRepo = CustomerRepository(apiProvider, db.customerDao(), db.syncMetadataDao(), clock, cacheCoordinator)
        val createRes = customerRepo.createCustomer("Meera", "9999988888", null)
        assertTrue(createRes is AppResult.Success)
        assertEquals("cust-created-1", (createRes as AppResult.Success).value.id)
        assertEquals("fresh-access-2", sessionVault.getSession()?.accessToken)
        assertEquals("t1.refresh-new-2", sessionVault.getSession()?.refreshToken)

        server.takeRequest() // initial 401
        val refreshReq = server.takeRequest()
        assertEquals("/api/auth/refresh", refreshReq.path)
        assertTrue(refreshReq.body.readUtf8().contains("t1.refresh-old"))
        val retriedReq = server.takeRequest()
        assertEquals("Bearer fresh-access-2", retriedReq.getHeader("Authorization"))
        server.takeRequest() // syncCustomers

        // Now simulate revoked device on refresh -> clears session & emits sessionExpired
        val expiredDeferred = async(start = CoroutineStart.UNDISPATCHED) { sessionEventBus.sessionExpired.first() }
        server.enqueue(MockResponse().setResponseCode(401))
        server.enqueue(
            MockResponse().setResponseCode(401).setBody(
                """{"code":"device_revoked","title":"This device has been revoked."}""",
            ),
        )

        val failedRes = customerRepo.syncCustomers()
        assertTrue(failedRes is AppResult.Failure)
        assertNull(sessionVault.getSession())
        assertTrue(expiredDeferred.await().contains("revoked", ignoreCase = true))
    }

    @Test
    fun logout_coordinatesPostRefreshRotation_andDelayedCustomerSyncCannotRepopulateAfterLogout() = runTest {
        val deviceProvider = DeviceIdentityProvider(sessionVault)
        val authRepo = AuthRepository(
            apiProvider,
            sessionVault,
            deviceProvider,
            db.branchDao(),
            db.syncMetadataDao(),
            db,
            clock,
            cacheCoordinator,
        )
        val customerRepo = CustomerRepository(apiProvider, db.customerDao(), db.syncMetadataDao(), clock, cacheCoordinator)

        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "expired-access",
                refreshToken = "t1.r1",
                expiresAt = "2026-12-16T08:00:00Z",
                userId = "u-1",
                displayName = "Cashier",
                tenantId = "t-1",
                allBranches = true,
                branchIds = listOf("b-1"),
                permissions = listOf("pos:checkout"),
                isOwner = false,
                deviceId = deviceProvider.deviceId(),
                activeBranchId = "b-1",
            ),
        )

        // First logout hits 401 -> refresh rotates r1->r2 -> retry logout sends r1 -> follow-up logout sends r2!
        server.enqueue(MockResponse().setResponseCode(401))
        server.enqueue(
            MockResponse().setResponseCode(200).setBody(
                """{"accessToken":"fresh-a2","refreshToken":"t1.r2","expiresAt":"2026-12-16T12:00:00+00:00","userId":"u-1","displayName":"Cashier","tenantId":"t-1","allBranches":true,"branchIds":["b-1"],"permissions":["pos:checkout"],"isOwner":false,"deviceId":"dev"}""",
            ),
        )
        server.enqueue(MockResponse().setResponseCode(204))
        server.enqueue(MockResponse().setResponseCode(204))

        authRepo.logout()
        assertNull(sessionVault.getSession())
        val reqs = (1..4).map { server.takeRequest() }
        assertEquals("/api/auth/logout", reqs[0].path)
        assertEquals("/api/auth/refresh", reqs[1].path)
        assertTrue(reqs[2].body.readUtf8().contains("t1.r1"))
        val followUpLogoutBody = reqs[3].body.readUtf8()
        assertTrue("Expected follow-up logout to revoke rotated r2, got $followUpLogoutBody", followUpLogoutBody.contains("t1.r2"))

        // Start session gen2 -> start syncCustomers -> clearLocalState mid-flight -> late response must not populate Room!
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "a-user-a",
                refreshToken = "t1.ra",
                expiresAt = "2026-12-16T12:00:00Z",
                userId = "u-a",
                displayName = "User A",
                tenantId = "t-1",
                allBranches = true,
                branchIds = listOf("b-1"),
                permissions = listOf(),
                isOwner = false,
                deviceId = deviceProvider.deviceId(),
                activeBranchId = "b-1",
            ),
        )
        val releaseCustomersResponse = kotlinx.coroutines.CompletableDeferred<Unit>()
        server.dispatcher = object : Dispatcher() {
            override fun dispatch(request: RecordedRequest): MockResponse {
                if (request.path?.startsWith("/api/customers") == true) {
                    kotlinx.coroutines.runBlocking { releaseCustomersResponse.await() }
                    return MockResponse().setResponseCode(200).setBody(
                        """{"items":[{"id":"c-secret","name":"Private A Customer","phone":"9999000001","totalPurchases":100,"currentCreditBalance":50}],"totalCount":1,"page":1,"pageSize":100}""",
                    )
                }
                return MockResponse().setResponseCode(404)
            }
        }
        val syncJob = launch { customerRepo.syncCustomers() }
        delay(50)
        authRepo.clearLocalState()
        releaseCustomersResponse.complete(Unit)
        syncJob.join()

        val cachedAfterLogout = db.customerDao().observeCustomers("").first()
        assertTrue("Stale sync must not repopulate customer cache after logout", cachedAfterLogout.isEmpty())

        // Delayed 401 from prior generation A must not retry under new session B
        val authenticator = apiProvider.tokenAuthenticator
        val genA = sessionVault.saveNewSession(
            StoredSession("a-tok", "t1.ra", "2026-12-16T12:00:00Z", "u-a", "A", "t-1", true, listOf("b-1"), listOf(), false, deviceProvider.deviceId(), "b-1"),
        )!!
        val genB = sessionVault.saveNewSession(
            StoredSession("b-tok", "t1.rb", "2026-12-16T12:00:00Z", "u-b", "B", "t-1", true, listOf("b-1"), listOf(), false, deviceProvider.deviceId(), "b-1"),
        )!!
        assertTrue(genB > genA)
        val delayedReqFromA = okhttp3.Request.Builder()
            .url(server.url("/api/branches"))
            .header("Authorization", "Bearer a-tok")
            .tag(com.muhaasib.app.core.network.SessionGenerationTag::class.java, com.muhaasib.app.core.network.SessionGenerationTag(genA))
            .build()
        val fake401 = okhttp3.Response.Builder()
            .request(delayedReqFromA)
            .protocol(okhttp3.Protocol.HTTP_1_1)
            .code(401)
            .message("Unauthorized")
            .build()
        assertNull("Delayed 401 from retired generation must not retry under replacement session", authenticator.authenticate(null, fake401))
    }

    @Test
    fun syncPagination_collectsMultiPageSales_andRetriesShiftedPagesBeforeReplacement() = runTest {
        sessionVault.saveNewSession(
            StoredSession(
                accessToken = "a-1",
                refreshToken = "t1.r1",
                expiresAt = "2026-12-16T12:00:00Z",
                userId = "u-1",
                displayName = "Owner",
                tenantId = "t-1",
                allBranches = true,
                branchIds = listOf("b-shop-1", "b-shop-2"),
                permissions = listOf("pos:checkout"),
                isOwner = true,
                deviceId = "dev-1",
                activeBranchId = "b-shop-1",
            ),
        )
        val salesRepo = PosAndSalesRepository(apiProvider, db.saleDao(), db.syncMetadataDao(), clock, cacheCoordinator)
        val catRepo = CatalogueAndInventoryRepository(apiProvider, db.productDao(), db.inventoryDao(), db.syncMetadataDao(), clock, cacheCoordinator)

        // Multi-page sales (101 sales) with explicit branchId filter and actual branchId preserved
        val page1Items = (1..100).joinToString(",") { i ->
            """{"id":"s-$i","invoiceNumber":"INV-$i","saleDate":"2026-12-16T09:00:00+00:00","customerName":"Cust $i","grandTotal":100.00,"amountPaid":100.00,"balance":0.00,"status":"Completed","invoiceType":"TaxInvoice","paymentMode":"Cash","branchId":"b-shop-1"}"""
        }
        val page2Item = """{"id":"s-101","invoiceNumber":"INV-101","saleDate":"2026-12-16T08:00:00+00:00","customerName":"Older Bill","grandTotal":250.00,"amountPaid":0.00,"balance":250.00,"status":"Completed","invoiceType":"TaxInvoice","paymentMode":"Credit","branchId":"b-shop-1"}"""
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[$page1Items],"totalCount":101,"page":1,"pageSize":100}"""))
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[$page2Item],"totalCount":101,"page":2,"pageSize":100}"""))

        val salesRes = salesRepo.syncSalesForBranch("b-shop-1")
        assertTrue(salesRes is AppResult.Success)
        assertEquals(101, (salesRes as AppResult.Success).value)
        val cachedSales = db.saleDao().observeSalesForBranch("b-shop-1", dueOnly = true, query = "Older").first()
        assertEquals(1, cachedSales.size)
        assertEquals("s-101", cachedSales.single().id)
        val firstSalesReq = server.takeRequest()
        assertTrue(firstSalesReq.path!!.contains("BranchId=b-shop-1"))
        server.takeRequest()

        // Shifted page overlap on products retries cleanly from page 1 and succeeds with complete disjoint set
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[{"id":"p-1","name":"A","category":"Cat","sellPrice":10,"purchasePrice":5,"gstRate":0,"isTaxable":false,"isActive":true}],"totalCount":2,"page":1,"pageSize":100}"""))
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[{"id":"p-1","name":"A-renamed","category":"Cat","sellPrice":10,"purchasePrice":5,"gstRate":0,"isTaxable":false,"isActive":true}],"totalCount":2,"page":2,"pageSize":100}"""))
        // Retry attempt 2: consistent pages 1 & 2
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[{"id":"p-1","name":"A-renamed","category":"Cat","sellPrice":10,"purchasePrice":5,"gstRate":0,"isTaxable":false,"isActive":true}],"totalCount":2,"page":1,"pageSize":100}"""))
        server.enqueue(MockResponse().setResponseCode(200).setBody("""{"items":[{"id":"p-2","name":"B","category":"Cat","sellPrice":20,"purchasePrice":10,"gstRate":0,"isTaxable":false,"isActive":true}],"totalCount":2,"page":2,"pageSize":100}"""))

        val prodRes = catRepo.syncProducts()
        assertTrue(prodRes is AppResult.Success)
        assertEquals(2, db.productDao().observeProducts("").first().size)
        repeat(4) { server.takeRequest() }

        // Checkout pinned branchId wins even if active session branch changes before dispatch
        server.enqueue(
            MockResponse().setResponseCode(201).setBody(
                """{"saleId":"sale-pinned","invoiceNumber":"S01/1","grandTotal":100.00,"amountPaid":100.00,"balance":0.00,"saleDate":"2026-12-16T09:30:00+00:00"}""",
            ),
        )
        sessionVault.updateActiveBranch("b-shop-2")
        val pinnedRes = salesRepo.checkoutOnline(
            idempotencyKey = "op-pinned",
            lines = listOf(CartItemInput("p-1", 1)),
            customerId = null,
            walkInCustomerName = "Walk-in",
            invoiceDiscount = BigDecimal.ZERO,
            payments = listOf(PaymentInput("Cash", BigDecimal("100.00"))),
            description = null,
            branchId = "b-shop-1",
        )
        assertTrue(pinnedRes is AppResult.Success)
        val checkoutReq = server.takeRequest()
        assertEquals("b-shop-1", checkoutReq.getHeader("X-Branch-Id"))
    }
}
