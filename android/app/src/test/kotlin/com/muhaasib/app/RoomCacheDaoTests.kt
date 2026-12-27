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
                    stockQty = BigDecimal("12"),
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

    @Test
    fun migration1To2_preservesExistingDataAndCreatesOutboxTables() = runTest {
        val context = ApplicationProvider.getApplicationContext<Context>()
        val dbName = "migration_1_2_test.db"
        context.deleteDatabase(dbName)
        try {
            val v1Helper = androidx.sqlite.db.framework.FrameworkSQLiteOpenHelperFactory().create(
                androidx.sqlite.db.SupportSQLiteOpenHelper.Configuration.builder(context)
                    .name(dbName)
                    .callback(object : androidx.sqlite.db.SupportSQLiteOpenHelper.Callback(1) {
                        override fun onCreate(db: androidx.sqlite.db.SupportSQLiteDatabase) {
                            db.execSQL("CREATE TABLE IF NOT EXISTS `branches` (`id` TEXT NOT NULL, `code` TEXT NOT NULL, `name` TEXT NOT NULL, `address` TEXT, `phone` TEXT, `locationType` TEXT NOT NULL, `maintainsCashBalance` INTEGER NOT NULL, `holdsInventory` INTEGER NOT NULL, `isActive` INTEGER NOT NULL, `lastSyncedAtEpochMs` INTEGER NOT NULL, PRIMARY KEY(`id`))")
                            db.execSQL("CREATE TABLE IF NOT EXISTS `cached_products` (`id` TEXT NOT NULL, `name` TEXT NOT NULL, `category` TEXT NOT NULL, `sellPrice` TEXT NOT NULL, `purchasePrice` TEXT NOT NULL, `gstRate` TEXT NOT NULL, `isTaxable` INTEGER NOT NULL, `hsnCode` TEXT, `description` TEXT, `isActive` INTEGER NOT NULL, `lastSyncedAtEpochMs` INTEGER NOT NULL, PRIMARY KEY(`id`))")
                            db.execSQL("CREATE INDEX IF NOT EXISTS `index_cached_products_category` ON `cached_products` (`category`)")
                            db.execSQL("CREATE INDEX IF NOT EXISTS `index_cached_products_name` ON `cached_products` (`name`)")
                            db.execSQL("CREATE TABLE IF NOT EXISTS `cached_inventory` (`productId` TEXT NOT NULL, `branchId` TEXT NOT NULL, `productName` TEXT NOT NULL, `category` TEXT NOT NULL, `stockQty` INTEGER NOT NULL, `costPrice` TEXT NOT NULL, `effectiveSellPrice` TEXT NOT NULL, `gstRate` TEXT NOT NULL, `hsnCode` TEXT, `stockStatus` TEXT NOT NULL, `lastSyncedAtEpochMs` INTEGER NOT NULL, PRIMARY KEY(`productId`, `branchId`))")
                            db.execSQL("CREATE INDEX IF NOT EXISTS `index_cached_inventory_branchId_category` ON `cached_inventory` (`branchId`, `category`)")
                            db.execSQL("CREATE INDEX IF NOT EXISTS `index_cached_inventory_branchId_productName` ON `cached_inventory` (`branchId`, `productName`)")
                            db.execSQL("CREATE TABLE IF NOT EXISTS `cached_customers` (`id` TEXT NOT NULL, `name` TEXT NOT NULL, `phone` TEXT, `totalPurchases` TEXT NOT NULL, `currentCreditBalance` TEXT NOT NULL, `lastSyncedAtEpochMs` INTEGER NOT NULL, PRIMARY KEY(`id`))")
                            db.execSQL("CREATE INDEX IF NOT EXISTS `index_cached_customers_name` ON `cached_customers` (`name`)")
                            db.execSQL("CREATE INDEX IF NOT EXISTS `index_cached_customers_phone` ON `cached_customers` (`phone`)")
                            db.execSQL("CREATE TABLE IF NOT EXISTS `cached_sales` (`id` TEXT NOT NULL, `branchId` TEXT NOT NULL, `invoiceNumber` TEXT NOT NULL, `saleDateIso` TEXT NOT NULL, `customerName` TEXT NOT NULL, `grandTotal` TEXT NOT NULL, `amountPaid` TEXT NOT NULL, `balance` TEXT NOT NULL, `hasDue` INTEGER NOT NULL, `status` TEXT NOT NULL, `invoiceType` TEXT NOT NULL, `paymentMode` TEXT, `lastSyncedAtEpochMs` INTEGER NOT NULL, PRIMARY KEY(`id`))")
                            db.execSQL("CREATE INDEX IF NOT EXISTS `index_cached_sales_branchId_saleDateIso` ON `cached_sales` (`branchId`, `saleDateIso`)")
                            db.execSQL("CREATE TABLE IF NOT EXISTS `sync_metadata` (`scopeKey` TEXT NOT NULL, `lastSyncedAtEpochMs` INTEGER NOT NULL, `recordCount` INTEGER NOT NULL, `status` TEXT NOT NULL, `lastError` TEXT, PRIMARY KEY(`scopeKey`))")
                            db.execSQL("INSERT INTO `branches` VALUES ('b1', 'B01', 'Legacy Shop', NULL, NULL, 'Shop', 1, 1, 1, 1000)")
                        }

                        override fun onUpgrade(db: androidx.sqlite.db.SupportSQLiteDatabase, oldVersion: Int, newVersion: Int) {}
                    })
                    .build(),
            )
            v1Helper.writableDatabase.close()
            v1Helper.close()

            val migratedDb = Room.databaseBuilder(context, MuhaasibDatabase::class.java, dbName)
                .addMigrations(
                    MuhaasibDatabase.MIGRATION_1_2,
                    MuhaasibDatabase.MIGRATION_2_3,
                    MuhaasibDatabase.MIGRATION_3_4,
                    MuhaasibDatabase.MIGRATION_4_5,
                    MuhaasibDatabase.MIGRATION_5_6,
                )
                .allowMainThreadQueries()
                .build()
            try {
                assertEquals("Legacy Shop", migratedDb.branchDao().getActiveBranches().single().name)
                assertEquals(0, migratedDb.outboxDao().getAll().size)
                assertEquals(0, migratedDb.provisionalInventoryDao().getForBranch("b1").size)
                assertEquals(null, migratedDb.queueLimitCacheDao().get("default"))
                assertEquals(0, migratedDb.barcodeCacheDao().findByNormalizedBarcode("X").size)
                assertEquals(0, migratedDb.invoiceRangeDao().getForBranchAndDevice("b1", "d1").size)
            } finally {
                migratedDb.close()
            }
        } finally {
            context.deleteDatabase(dbName)
        }
    }
}
