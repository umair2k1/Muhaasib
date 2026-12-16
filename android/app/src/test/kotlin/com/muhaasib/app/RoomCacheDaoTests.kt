package com.muhaasib.app

import android.content.Context
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.muhaasib.app.data.local.BranchDao
import com.muhaasib.app.data.local.BranchEntity
import com.muhaasib.app.data.local.CustomerCacheEntity
import com.muhaasib.app.data.local.CustomerDao
import com.muhaasib.app.data.local.InventoryCacheEntity
import com.muhaasib.app.data.local.InventoryDao
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.local.SaleCacheEntity
import com.muhaasib.app.data.local.SaleDao
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.test.runTest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import java.math.BigDecimal

@RunWith(AndroidJUnit4::class)
@Config(sdk = [34])
class RoomCacheDaoTests {

    private lateinit var db: MuhaasibDatabase

    @Before
    fun setUp() {
        val context = ApplicationProvider.getApplicationContext<Context>()
        db = Room.inMemoryDatabaseBuilder(context, MuhaasibDatabase::class.java)
            .allowMainThreadQueries()
            .build()
    }

    @After
    fun tearDown() {
        db.close()
    }

    @Test
    fun branchInventoryAndSyncMetadata_storeExactDecimalsAndFreshnessTimestamps() = runTest {
        val syncTime = 1_765_872_123_000L
        db.branchDao().replaceAllWithSync(
            listOf(
                BranchEntity("b1", "B01", "Main Shop", null, null, "Shop", true, true, true, syncTime),
                BranchEntity("b2", "G01", "Central Godown", null, null, "Godown", false, true, true, syncTime),
            ),
            syncTime,
            db.syncMetadataDao(),
        )

        val branches = db.branchDao().getActiveBranches()
        assertEquals(2, branches.size)
        assertEquals(syncTime, db.syncMetadataDao().getScope(BranchDao.SCOPE_BRANCHES)?.lastSyncedAtEpochMs)

        db.inventoryDao().replaceForBranchWithSync(
            "b1",
            listOf(
                InventoryCacheEntity(
                    productId = "p1",
                    branchId = "b1",
                    productName = "Prestige Cooker 5L",
                    category = "Cookware",
                    stockQty = 12,
                    costPrice = BigDecimal("1425.50"),
                    effectiveSellPrice = BigDecimal("1899.95"),
                    gstRate = BigDecimal("12.00"),
                    hsnCode = "7615",
                    stockStatus = "InStock",
                    lastSyncedAtEpochMs = syncTime,
                ),
            ),
            syncTime,
            db.syncMetadataDao(),
        )

        val items = db.inventoryDao().observeForBranch("b1", null, "Cooker").first()
        assertEquals(1, items.size)
        assertEquals(BigDecimal("1899.95"), items.first().effectiveSellPrice)
        val invSync = db.syncMetadataDao().getScope(InventoryDao.scopeKey("b1"))
        assertNotNull(invSync)
        assertEquals(syncTime, invSync?.lastSyncedAtEpochMs)
    }

    @Test
    fun saleDao_dueOnlyFilter_distinguishesZeroBalanceFromPositiveBalance() = runTest {
        val syncTime = 1_765_872_999_000L
        db.saleDao().replaceForBranchWithSync(
            "b1",
            listOf(
                SaleCacheEntity(
                    id = "s-paid",
                    branchId = "b1",
                    invoiceNumber = "B01/26-27/000001",
                    saleDateIso = "2026-12-16T08:00:00Z",
                    customerName = "Paid Customer",
                    grandTotal = BigDecimal("500.00"),
                    amountPaid = BigDecimal("500.00"),
                    balance = BigDecimal("0.00"),
                    hasDue = false,
                    status = "Completed",
                    invoiceType = "TaxInvoice",
                    paymentMode = "Cash",
                    lastSyncedAtEpochMs = syncTime,
                ),
                SaleCacheEntity(
                    id = "s-due",
                    branchId = "b1",
                    invoiceNumber = "B01/26-27/000002",
                    saleDateIso = "2026-12-16T09:00:00Z",
                    customerName = "Credit Customer",
                    grandTotal = BigDecimal("750.00"),
                    amountPaid = BigDecimal("250.00"),
                    balance = BigDecimal("500.00"),
                    hasDue = true,
                    status = "Completed",
                    invoiceType = "TaxInvoice",
                    paymentMode = "Credit",
                    lastSyncedAtEpochMs = syncTime,
                ),
            ),
            syncTime,
            db.syncMetadataDao(),
        )

        val allSales = db.saleDao().observeSalesForBranch("b1", dueOnly = false, query = "").first()
        assertEquals(2, allSales.size)

        val dueSales = db.saleDao().observeSalesForBranch("b1", dueOnly = true, query = "").first()
        assertEquals(1, dueSales.size)
        assertEquals("s-due", dueSales.single().id)

        db.customerDao().replaceAllWithSync(
            listOf(CustomerCacheEntity("c1", "Aarav Sharma", "9876543210", BigDecimal("750.00"), BigDecimal("500.00"), syncTime)),
            syncTime,
            db.syncMetadataDao(),
        )
        assertEquals(1, db.customerDao().observeCustomers("9876").first().size)
        assertEquals(syncTime, db.syncMetadataDao().getScope(CustomerDao.SCOPE_CUSTOMERS)?.lastSyncedAtEpochMs)
    }
}
