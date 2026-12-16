package com.muhaasib.app.data.local

import android.content.Context
import androidx.room.Database
import androidx.room.Room
import androidx.room.RoomDatabase
import androidx.room.TypeConverters
import androidx.room.withTransaction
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
    ],
    version = 1,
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

    open suspend fun clearAllCachedData() {
        withTransaction {
            branchDao().deleteAll()
            productDao().deleteAll()
            inventoryDao().deleteAll()
            customerDao().deleteAll()
            saleDao().deleteAll()
            syncMetadataDao().clearAll()
        }
    }

    companion object {
        private const val DB_NAME = "muhaasib_cache_v1.db"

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
                    .fallbackToDestructiveMigration()
                    .build()
            } finally {
                Arrays.fill(dek, 0.toByte())
            }
        }

        internal fun createSqlCipherFactory(dek: ByteArray): SupportOpenHelperFactory =
            SupportOpenHelperFactory(dek.copyOf())
    }
}
