package com.muhaasib.app.data.local

import android.content.Context
import androidx.room.Database
import androidx.room.Room
import androidx.room.RoomDatabase
import androidx.room.TypeConverters
import androidx.room.migration.Migration
import androidx.room.withTransaction
import androidx.sqlite.db.SupportSQLiteDatabase
import com.muhaasib.app.core.security.DatabaseKeyManager
import net.zetetic.database.sqlcipher.SupportOpenHelperFactory
import java.util.Arrays

@Database(
    entities = [
        BranchEntity::class,
        ProductCacheEntity::class,
        InventoryCacheEntity::class,
        CustomerCacheEntity::class,
        SaleCacheEntity::class,
        SyncMetadataEntity::class,
        OutboxOperationEntity::class,
        ProvisionalInventoryMovementEntity::class,
        QueueLimitCacheEntity::class,
        BarcodeCacheEntity::class,
        CachedInvoiceRangeEntity::class,
    ],
    version = 6,
    exportSchema = true,
)
@TypeConverters(Converters::class)
abstract class MuhaasibDatabase : RoomDatabase() {
    abstract fun branchDao(): BranchDao
    abstract fun productDao(): ProductDao
    abstract fun inventoryDao(): InventoryDao
    abstract fun customerDao(): CustomerDao
    abstract fun saleDao(): SaleDao
    abstract fun syncMetadataDao(): SyncMetadataDao
    abstract fun outboxDao(): OutboxDao
    abstract fun provisionalInventoryDao(): ProvisionalInventoryDao
    abstract fun queueLimitCacheDao(): QueueLimitCacheDao
    abstract fun barcodeCacheDao(): BarcodeCacheDao
    abstract fun invoiceRangeDao(): InvoiceRangeDao

    open suspend fun clearAllCachedData() {
        withTransaction {
            branchDao().deleteAll()
            productDao().deleteAll()
            inventoryDao().deleteAll()
            customerDao().deleteAll()
            saleDao().deleteAll()
            syncMetadataDao().clearAll()
            outboxDao().clearAll()
            provisionalInventoryDao().clearAll()
            queueLimitCacheDao().clearAll()
            barcodeCacheDao().deleteAll()
            invoiceRangeDao().clearAll()
        }
    }

    companion object {
        private const val DB_NAME = "muhaasib_cache_v1.db"

        val MIGRATION_1_2: Migration = object : Migration(1, 2) {
            override fun migrate(db: SupportSQLiteDatabase) {
                db.execSQL(
                    """
                    CREATE TABLE IF NOT EXISTS `outbox_operations` (
                        `operationId` TEXT NOT NULL,
                        `operationType` TEXT NOT NULL,
                        `status` TEXT NOT NULL,
                        `branchId` TEXT,
                        `customerId` TEXT,
                        `userId` TEXT,
                        `deviceId` TEXT,
                        `title` TEXT NOT NULL,
                        `summary` TEXT,
                        `amount` TEXT,
                        `paymentMode` TEXT,
                        `paymentVerificationStatus` TEXT,
                        `payloadJson` TEXT NOT NULL,
                        `dependencyOperationId` TEXT,
                        `createdAtEpochMs` INTEGER NOT NULL,
                        `updatedAtEpochMs` INTEGER NOT NULL,
                        `lastAttemptAtEpochMs` INTEGER,
                        `nextAttemptAtEpochMs` INTEGER,
                        `retryCount` INTEGER NOT NULL,
                        `lastErrorCode` TEXT,
                        `lastErrorMessage` TEXT,
                        `conflictReasonCode` TEXT,
                        `needsOwnerReview` INTEGER NOT NULL,
                        `approvalRequestId` TEXT,
                        `approvalRequestedAtEpochMs` INTEGER,
                        `approvalStatus` TEXT,
                        `serverEntityId` TEXT,
                        `serverReference` TEXT,
                        `syncedAtEpochMs` INTEGER,
                        `offlineSinceEpochMs` INTEGER NOT NULL,
                        PRIMARY KEY(`operationId`)
                    )
                    """.trimIndent(),
                )
                db.execSQL("CREATE INDEX IF NOT EXISTS `index_outbox_operations_status` ON `outbox_operations` (`status`)")
                db.execSQL(
                    "CREATE INDEX IF NOT EXISTS `index_outbox_operations_createdAtEpochMs` ON `outbox_operations` (`createdAtEpochMs`)",
                )
                db.execSQL(
                    "CREATE INDEX IF NOT EXISTS `index_outbox_operations_branchId_status` ON `outbox_operations` (`branchId`, `status`)",
                )

                db.execSQL(
                    """
                    CREATE TABLE IF NOT EXISTS `provisional_inventory_movements` (
                        `operationId` TEXT NOT NULL,
                        `branchId` TEXT NOT NULL,
                        `productId` TEXT NOT NULL,
                        `productName` TEXT NOT NULL,
                        `qtyDelta` INTEGER NOT NULL,
                        `createdAtEpochMs` INTEGER NOT NULL,
                        PRIMARY KEY(`operationId`, `productId`)
                    )
                    """.trimIndent(),
                )
                db.execSQL(
                    "CREATE INDEX IF NOT EXISTS `index_provisional_inventory_movements_branchId_productId` ON `provisional_inventory_movements` (`branchId`, `productId`)",
                )

                db.execSQL(
                    """
                    CREATE TABLE IF NOT EXISTS `cached_offline_queue_limits` (
                        `scopeKey` TEXT NOT NULL,
                        `effectiveScope` TEXT,
                        `maxPendingValue` TEXT,
                        `maxPendingCount` INTEGER,
                        `maxOfflineDurationMinutes` INTEGER,
                        `warningPercent` INTEGER,
                        `syncedAtEpochMs` INTEGER NOT NULL,
                        PRIMARY KEY(`scopeKey`)
                    )
                    """.trimIndent(),
                )
            }
        }

        val MIGRATION_2_3: Migration = object : Migration(2, 3) {
            override fun migrate(db: SupportSQLiteDatabase) {
                db.execSQL(
                    """
                    CREATE TABLE IF NOT EXISTS `cached_barcodes` (
                        `id` TEXT NOT NULL,
                        `productId` TEXT NOT NULL,
                        `productVariantId` TEXT NOT NULL,
                        `barcode` TEXT NOT NULL,
                        `normalizedBarcode` TEXT NOT NULL,
                        `barcodeType` TEXT NOT NULL,
                        `format` TEXT NOT NULL,
                        `isPrimary` INTEGER NOT NULL,
                        `lastSyncedAtEpochMs` INTEGER NOT NULL,
                        `productName` TEXT,
                        `variantName` TEXT,
                        `sku` TEXT,
                        `category` TEXT,
                        `sellPrice` TEXT,
                        `gstRate` TEXT,
                        `hsnCode` TEXT,
                        `syncedBranchId` TEXT,
                        PRIMARY KEY(`id`)
                    )
                    """.trimIndent(),
                )
                db.execSQL("CREATE INDEX IF NOT EXISTS `index_cached_barcodes_normalizedBarcode` ON `cached_barcodes` (`normalizedBarcode`)")
                db.execSQL("CREATE INDEX IF NOT EXISTS `index_cached_barcodes_productVariantId` ON `cached_barcodes` (`productVariantId`)")
            }
        }

        val MIGRATION_3_4: Migration = object : Migration(3, 4) {
            override fun migrate(db: SupportSQLiteDatabase) {
                db.execSQL("ALTER TABLE `cached_products` ADD COLUMN `unitOfMeasure` TEXT NOT NULL DEFAULT 'pcs'")
                db.execSQL("ALTER TABLE `cached_products` ADD COLUMN `allowDecimalQty` INTEGER NOT NULL DEFAULT 0")
                db.execSQL("ALTER TABLE `cached_products` ADD COLUMN `secondaryUnitOfMeasure` TEXT")
                db.execSQL("ALTER TABLE `cached_products` ADD COLUMN `secondaryToBaseFactor` TEXT")

                db.execSQL(
                    """
                    CREATE TABLE IF NOT EXISTS `cached_inventory_new` (
                        `productId` TEXT NOT NULL,
                        `branchId` TEXT NOT NULL,
                        `productName` TEXT NOT NULL,
                        `category` TEXT NOT NULL,
                        `stockQty` TEXT NOT NULL,
                        `costPrice` TEXT NOT NULL,
                        `effectiveSellPrice` TEXT NOT NULL,
                        `gstRate` TEXT NOT NULL,
                        `hsnCode` TEXT,
                        `stockStatus` TEXT NOT NULL,
                        `lastSyncedAtEpochMs` INTEGER NOT NULL,
                        `unitOfMeasure` TEXT NOT NULL DEFAULT 'pcs',
                        `allowDecimalQty` INTEGER NOT NULL DEFAULT 0,
                        `secondaryUnitOfMeasure` TEXT,
                        `secondaryToBaseFactor` TEXT,
                        PRIMARY KEY(`productId`, `branchId`)
                    )
                    """.trimIndent(),
                )
                db.execSQL(
                    """
                    INSERT INTO `cached_inventory_new` (
                        `productId`, `branchId`, `productName`, `category`, `stockQty`,
                        `costPrice`, `effectiveSellPrice`, `gstRate`, `hsnCode`, `stockStatus`,
                        `lastSyncedAtEpochMs`, `unitOfMeasure`, `allowDecimalQty`,
                        `secondaryUnitOfMeasure`, `secondaryToBaseFactor`
                    )
                    SELECT `productId`, `branchId`, `productName`, `category`, CAST(`stockQty` AS TEXT),
                           `costPrice`, `effectiveSellPrice`, `gstRate`, `hsnCode`, `stockStatus`,
                           `lastSyncedAtEpochMs`, 'pcs', 0, NULL, NULL
                    FROM `cached_inventory`
                    """.trimIndent(),
                )
                db.execSQL("DROP TABLE `cached_inventory`")
                db.execSQL("ALTER TABLE `cached_inventory_new` RENAME TO `cached_inventory`")
                db.execSQL(
                    "CREATE INDEX IF NOT EXISTS `index_cached_inventory_branchId_category` ON `cached_inventory` (`branchId`, `category`)",
                )
                db.execSQL(
                    "CREATE INDEX IF NOT EXISTS `index_cached_inventory_branchId_productName` ON `cached_inventory` (`branchId`, `productName`)",
                )

                db.execSQL(
                    """
                    CREATE TABLE IF NOT EXISTS `provisional_inventory_movements_new` (
                        `operationId` TEXT NOT NULL,
                        `branchId` TEXT NOT NULL,
                        `productId` TEXT NOT NULL,
                        `productName` TEXT NOT NULL,
                        `qtyDelta` TEXT NOT NULL,
                        `createdAtEpochMs` INTEGER NOT NULL,
                        PRIMARY KEY(`operationId`, `productId`)
                    )
                    """.trimIndent(),
                )
                db.execSQL(
                    """
                    INSERT INTO `provisional_inventory_movements_new` (
                        `operationId`, `branchId`, `productId`, `productName`, `qtyDelta`, `createdAtEpochMs`
                    )
                    SELECT `operationId`, `branchId`, `productId`, `productName`, CAST(`qtyDelta` AS TEXT), `createdAtEpochMs`
                    FROM `provisional_inventory_movements`
                    """.trimIndent(),
                )
                db.execSQL("DROP TABLE `provisional_inventory_movements`")
                db.execSQL("ALTER TABLE `provisional_inventory_movements_new` RENAME TO `provisional_inventory_movements`")
                db.execSQL(
                    "CREATE INDEX IF NOT EXISTS `index_provisional_inventory_movements_branchId_productId` ON `provisional_inventory_movements` (`branchId`, `productId`)",
                )

                db.execSQL("ALTER TABLE `cached_barcodes` ADD COLUMN `unitOfMeasure` TEXT NOT NULL DEFAULT 'pcs'")
                db.execSQL("ALTER TABLE `cached_barcodes` ADD COLUMN `allowDecimalQty` INTEGER NOT NULL DEFAULT 0")
                db.execSQL("ALTER TABLE `cached_barcodes` ADD COLUMN `secondaryUnitOfMeasure` TEXT")
                db.execSQL("ALTER TABLE `cached_barcodes` ADD COLUMN `secondaryToBaseFactor` TEXT")
            }
        }

        val MIGRATION_4_5: Migration = object : Migration(4, 5) {
            override fun migrate(db: SupportSQLiteDatabase) {
                db.execSQL(
                    """
                    CREATE TABLE IF NOT EXISTS `cached_invoice_ranges` (
                        `id` TEXT NOT NULL,
                        `branchId` TEXT NOT NULL,
                        `deviceId` TEXT NOT NULL,
                        `seriesKey` TEXT NOT NULL,
                        `branchCode` TEXT NOT NULL,
                        `financialYearLabel` TEXT NOT NULL,
                        `rangeStart` INTEGER NOT NULL,
                        `rangeEnd` INTEGER NOT NULL,
                        `nextSeq` INTEGER NOT NULL,
                        `status` TEXT NOT NULL,
                        `allocatedAtEpochMs` INTEGER NOT NULL,
                        `syncedAtEpochMs` INTEGER NOT NULL,
                        PRIMARY KEY(`id`)
                    )
                    """.trimIndent(),
                )
                db.execSQL(
                    "CREATE INDEX IF NOT EXISTS `index_cached_invoice_ranges_lookup` ON `cached_invoice_ranges` (`branchId`, `deviceId`, `seriesKey`, `status`)",
                )
            }
        }

        val MIGRATION_5_6: Migration = object : Migration(5, 6) {
            override fun migrate(db: SupportSQLiteDatabase) {
                db.execSQL("ALTER TABLE `cached_products` ADD COLUMN `mrp` TEXT")
                db.execSQL("ALTER TABLE `cached_products` ADD COLUMN `exchangePrice` TEXT")
                db.execSQL("ALTER TABLE `cached_inventory` ADD COLUMN `mrp` TEXT")
                db.execSQL("ALTER TABLE `cached_inventory` ADD COLUMN `exchangePrice` TEXT")
                db.execSQL("ALTER TABLE `cached_barcodes` ADD COLUMN `mrp` TEXT")
                db.execSQL("ALTER TABLE `cached_barcodes` ADD COLUMN `exchangePrice` TEXT")
            }
        }

        fun createEncrypted(
            context: Context,
            databaseKeyManager: DatabaseKeyManager,
        ): MuhaasibDatabase = createEncrypted(
            context = context,
            databaseKeyManager = databaseKeyManager,
            dbName = DB_NAME,
            loadNativeLibrary = { System.loadLibrary("sqlcipher") },
        )

        internal fun createEncrypted(
            context: Context,
            databaseKeyManager: DatabaseKeyManager,
            dbName: String,
            loadNativeLibrary: () -> Unit,
        ): MuhaasibDatabase {
            loadNativeLibrary()
            val dek = databaseKeyManager.getOrCreateDatabaseDek()
            try {
                val factory = createSqlCipherFactory(dek)
                return Room.databaseBuilder(context, MuhaasibDatabase::class.java, dbName)
                    .openHelperFactory(factory)
                    .addMigrations(MIGRATION_1_2, MIGRATION_2_3, MIGRATION_3_4, MIGRATION_4_5, MIGRATION_5_6)
                    .build()
            } finally {
                Arrays.fill(dek, 0.toByte())
            }
        }

        internal fun createSqlCipherFactory(dek: ByteArray): SupportOpenHelperFactory =
            SupportOpenHelperFactory(dek.copyOf())
    }
}
