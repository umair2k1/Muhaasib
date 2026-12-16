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
import com.muhaasib.app.data.repository.CustomerRepository
import com.muhaasib.app.data.repository.PaymentInput
import com.muhaasib.app.data.repository.PosAndSalesRepository
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.async
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.test.runTest
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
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

    @Before
    fun setUp() {
        server = MockWebServer()
        server.start()
        val vault = InMemoryKeyValueVault()
        sessionVault = SessionVault(vault)
        sessionVault.setServerBaseUrl(server.url("/").toString())
        val deviceProvider = DeviceIdentityProvider(sessionVault)
        sessionEventBus = SessionEventBus()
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

        val salesRepo = PosAndSalesRepository(apiProvider, db.saleDao(), db.syncMetadataDao(), clock)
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

        val customerRepo = CustomerRepository(apiProvider, db.customerDao(), db.syncMetadataDao(), clock)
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
}
