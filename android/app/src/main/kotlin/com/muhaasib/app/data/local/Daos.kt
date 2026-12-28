package com.muhaasib.app.data.local

import androidx.room.Dao
import androidx.room.Insert
import androidx.room.OnConflictStrategy
import androidx.room.Query
import androidx.room.Transaction
import kotlinx.coroutines.flow.Flow

@Dao
interface SyncMetadataDao {
    @Query("SELECT * FROM sync_metadata WHERE scopeKey = :scopeKey")
    fun observeScope(scopeKey: String): Flow<SyncMetadataEntity?>

    @Query("SELECT * FROM sync_metadata WHERE scopeKey = :scopeKey")
    suspend fun getScope(scopeKey: String): SyncMetadataEntity?

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun upsert(metadata: SyncMetadataEntity)

    @Query("DELETE FROM sync_metadata")
    suspend fun clearAll()
}

@Dao
interface BranchDao {
    @Query("SELECT * FROM branches WHERE isActive = 1 ORDER BY code ASC")
    fun observeActiveBranches(): Flow<List<BranchEntity>>

    @Query("SELECT * FROM branches WHERE isActive = 1 ORDER BY code ASC")
    suspend fun getActiveBranches(): List<BranchEntity>

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun insertAll(items: List<BranchEntity>)

    @Query("DELETE FROM branches")
    suspend fun deleteAll()

    @Transaction
    suspend fun replaceAllWithSync(
        items: List<BranchEntity>,
        syncedAtEpochMs: Long,
        syncDao: SyncMetadataDao,
    ) {
        deleteAll()
        if (items.isNotEmpty()) insertAll(items)
        syncDao.upsert(
            SyncMetadataEntity(
                scopeKey = SCOPE_BRANCHES,
                lastSyncedAtEpochMs = syncedAtEpochMs,
                recordCount = items.size,
                status = STATUS_SYNCED,
            ),
        )
    }

    companion object {
        const val SCOPE_BRANCHES = "branches"
        const val STATUS_SYNCED = "SYNCED"
    }
}

@Dao
interface ProductDao {
    @Query(
        """
        SELECT * FROM cached_products
        WHERE isActive = 1
          AND (:query = '' OR name LIKE '%' || :query || '%' OR category LIKE '%' || :query || '%' OR COALESCE(hsnCode, '') LIKE '%' || :query || '%')
        ORDER BY name ASC
        """,
    )
    fun observeProducts(query: String): Flow<List<ProductCacheEntity>>

    @Query("SELECT * FROM cached_products WHERE id = :id LIMIT 1")
    suspend fun getById(id: String): ProductCacheEntity?

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun insertAll(items: List<ProductCacheEntity>)

    @Query("DELETE FROM cached_products")
    suspend fun deleteAll()

    @Transaction
    suspend fun replaceAllWithSync(
        items: List<ProductCacheEntity>,
        syncedAtEpochMs: Long,
        syncDao: SyncMetadataDao,
    ) {
        deleteAll()
        if (items.isNotEmpty()) insertAll(items)
        syncDao.upsert(
            SyncMetadataEntity(
                scopeKey = SCOPE_PRODUCTS,
                lastSyncedAtEpochMs = syncedAtEpochMs,
                recordCount = items.size,
                status = BranchDao.STATUS_SYNCED,
            ),
        )
    }

    companion object {
        const val SCOPE_PRODUCTS = "products"
    }
}

@Dao
interface InventoryDao {
    @Query(
        """
        SELECT * FROM cached_inventory
        WHERE branchId = :branchId
          AND (:category IS NULL OR category = :category)
          AND (:query = '' OR productName LIKE '%' || :query || '%' OR category LIKE '%' || :query || '%' OR COALESCE(hsnCode, '') LIKE '%' || :query || '%')
        ORDER BY productName ASC
        """,
    )
    fun observeForBranch(branchId: String, category: String?, query: String): Flow<List<InventoryCacheEntity>>

    @Query(
        """
        SELECT * FROM cached_inventory
        WHERE branchId = :branchId
          AND (:query = '' OR productName LIKE '%' || :query || '%' OR category LIKE '%' || :query || '%' OR COALESCE(hsnCode, '') LIKE '%' || :query || '%')
        ORDER BY productName ASC
        """,
    )
    suspend fun searchForBranch(branchId: String, query: String): List<InventoryCacheEntity>

    @Query("SELECT DISTINCT category FROM cached_inventory WHERE branchId = :branchId AND category <> '' ORDER BY category ASC")
    fun observeCategoriesForBranch(branchId: String): Flow<List<String>>

    @Query("SELECT * FROM cached_inventory WHERE branchId = :branchId AND productId = :productId LIMIT 1")
    suspend fun getByProductAndBranch(branchId: String, productId: String): InventoryCacheEntity?

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun insertAll(items: List<InventoryCacheEntity>)

    @Query("DELETE FROM cached_inventory WHERE branchId = :branchId")
    suspend fun deleteForBranch(branchId: String)

    @Query("DELETE FROM cached_inventory")
    suspend fun deleteAll()

    @Transaction
    suspend fun replaceForBranchWithSync(
        branchId: String,
        items: List<InventoryCacheEntity>,
        syncedAtEpochMs: Long,
        syncDao: SyncMetadataDao,
    ) {
        deleteForBranch(branchId)
        if (items.isNotEmpty()) insertAll(items)
        syncDao.upsert(
            SyncMetadataEntity(
                scopeKey = scopeKey(branchId),
                lastSyncedAtEpochMs = syncedAtEpochMs,
                recordCount = items.size,
                status = BranchDao.STATUS_SYNCED,
            ),
        )
    }

    companion object {
        fun scopeKey(branchId: String): String = "inventory:$branchId"
    }
}

@Dao
interface CustomerDao {
    @Query(
        """
        SELECT * FROM cached_customers
        WHERE (:query = '' OR name LIKE '%' || :query || '%' OR COALESCE(phone, '') LIKE '%' || :query || '%')
        ORDER BY name ASC
        """,
    )
    fun observeCustomers(query: String): Flow<List<CustomerCacheEntity>>

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun insertAll(items: List<CustomerCacheEntity>)

    @Query("DELETE FROM cached_customers WHERE id = :id")
    suspend fun deleteById(id: String)

    @Query("SELECT * FROM cached_customers WHERE id = :id")
    suspend fun getById(id: String): CustomerCacheEntity?

    @Query("DELETE FROM cached_customers")
    suspend fun deleteAll()

    @Transaction
    suspend fun replaceAllWithSync(
        items: List<CustomerCacheEntity>,
        syncedAtEpochMs: Long,
        syncDao: SyncMetadataDao,
    ) {
        deleteAll()
        if (items.isNotEmpty()) insertAll(items)
        syncDao.upsert(
            SyncMetadataEntity(
                scopeKey = SCOPE_CUSTOMERS,
                lastSyncedAtEpochMs = syncedAtEpochMs,
                recordCount = items.size,
                status = BranchDao.STATUS_SYNCED,
            ),
        )
    }

    companion object {
        const val SCOPE_CUSTOMERS = "customers"
    }
}

@Dao
interface SaleDao {
    @Query(
        """
        SELECT * FROM cached_sales
        WHERE branchId = :branchId
          AND (:dueOnly = 0 OR hasDue = 1)
          AND (:query = '' OR invoiceNumber LIKE '%' || :query || '%' OR customerName LIKE '%' || :query || '%')
        ORDER BY saleDateIso DESC
        """,
    )
    fun observeSalesForBranch(branchId: String, dueOnly: Boolean, query: String): Flow<List<SaleCacheEntity>>

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun insertAll(items: List<SaleCacheEntity>)

    @Query("SELECT * FROM cached_sales WHERE id = :id")
    suspend fun getById(id: String): SaleCacheEntity?

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun upsert(sale: SaleCacheEntity)

    @Query("DELETE FROM cached_sales WHERE id = :id")
    suspend fun deleteById(id: String)

    @Query("DELETE FROM cached_sales WHERE branchId = :branchId")
    suspend fun deleteForBranch(branchId: String)

    @Query("DELETE FROM cached_sales")
    suspend fun deleteAll()

    @Transaction
    suspend fun replaceForBranchWithSync(
        branchId: String,
        items: List<SaleCacheEntity>,
        syncedAtEpochMs: Long,
        syncDao: SyncMetadataDao,
    ) {
        deleteForBranch(branchId)
        if (items.isNotEmpty()) insertAll(items)
        syncDao.upsert(
            SyncMetadataEntity(
                scopeKey = scopeKey(branchId),
                lastSyncedAtEpochMs = syncedAtEpochMs,
                recordCount = items.size,
                status = BranchDao.STATUS_SYNCED,
            ),
        )
    }

    companion object {
        fun scopeKey(branchId: String): String = "sales:$branchId"
    }
}

@Dao
interface OutboxDao {
    @Query("SELECT * FROM outbox_operations ORDER BY createdAtEpochMs DESC, operationId DESC")
    fun observeAll(): Flow<List<OutboxOperationEntity>>

    @Query("SELECT * FROM outbox_operations ORDER BY createdAtEpochMs ASC, operationId ASC")
    suspend fun getAll(): List<OutboxOperationEntity>

    @Query("SELECT * FROM outbox_operations WHERE operationId = :operationId")
    suspend fun getById(operationId: String): OutboxOperationEntity?

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun upsert(operation: OutboxOperationEntity)

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun upsertAll(operations: List<OutboxOperationEntity>)

    @Query(
        """
        UPDATE outbox_operations
        SET status = 'SYNCING', updatedAtEpochMs = :now, lastAttemptAtEpochMs = :now
        WHERE operationId = :operationId AND status IN (:allowedStatuses)
        """,
    )
    suspend fun claimForSync(operationId: String, allowedStatuses: List<String>, now: Long): Int

    @Query(
        """
        UPDATE outbox_operations
        SET status = 'PENDING_SYNC', updatedAtEpochMs = :now, nextAttemptAtEpochMs = NULL
        WHERE status = 'SYNCING'
        """,
    )
    suspend fun recoverInterruptedSyncing(now: Long): Int

    @Query(
        """
        UPDATE outbox_operations
        SET status = 'PENDING_SYNC', updatedAtEpochMs = :now, nextAttemptAtEpochMs = NULL
        WHERE operationId = :operationId AND status = 'SYNCING'
        """,
    )
    suspend fun releaseClaimToPending(operationId: String, now: Long): Int

    @Query("DELETE FROM outbox_operations")
    suspend fun clearAll()

    @Query("SELECT COUNT(*) FROM outbox_operations WHERE status = 'SYNCING'")
    suspend fun countSyncing(): Int
}

@Dao
interface ProvisionalInventoryDao {
    @Query("SELECT * FROM provisional_inventory_movements WHERE branchId = :branchId ORDER BY createdAtEpochMs ASC")
    fun observeForBranch(branchId: String): Flow<List<ProvisionalInventoryMovementEntity>>

    @Query("SELECT * FROM provisional_inventory_movements WHERE branchId = :branchId")
    suspend fun getForBranch(branchId: String): List<ProvisionalInventoryMovementEntity>

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun insertAll(movements: List<ProvisionalInventoryMovementEntity>)

    @Query("DELETE FROM provisional_inventory_movements WHERE operationId = :operationId")
    suspend fun deleteForOperation(operationId: String)

    @Query("DELETE FROM provisional_inventory_movements")
    suspend fun clearAll()
}

@Dao
interface QueueLimitCacheDao {
    @Query("SELECT * FROM cached_offline_queue_limits WHERE scopeKey = :scopeKey")
    fun observe(scopeKey: String): Flow<QueueLimitCacheEntity?>

    @Query("SELECT * FROM cached_offline_queue_limits WHERE scopeKey = :scopeKey")
    suspend fun get(scopeKey: String): QueueLimitCacheEntity?

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun upsert(limits: QueueLimitCacheEntity)

    @Query("DELETE FROM cached_offline_queue_limits")
    suspend fun clearAll()
}

@Dao
interface BarcodeCacheDao {
    @Query("SELECT * FROM cached_barcodes WHERE normalizedBarcode = :normalizedBarcode ORDER BY isPrimary DESC")
    suspend fun findByNormalizedBarcode(normalizedBarcode: String): List<BarcodeCacheEntity>

    @Query("SELECT * FROM cached_barcodes WHERE productVariantId = :variantId ORDER BY isPrimary DESC, barcode ASC")
    suspend fun getForVariant(variantId: String): List<BarcodeCacheEntity>

    @Query("SELECT * FROM cached_barcodes WHERE productVariantId = :variantId ORDER BY isPrimary DESC, barcode ASC")
    fun observeForVariant(variantId: String): Flow<List<BarcodeCacheEntity>>

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun insertAll(items: List<BarcodeCacheEntity>)

    @Query("DELETE FROM cached_barcodes")
    suspend fun deleteAll()

    @Transaction
    suspend fun replaceAllWithSync(
        items: List<BarcodeCacheEntity>,
        syncedAtEpochMs: Long,
        syncDao: SyncMetadataDao,
    ) {
        deleteAll()
        if (items.isNotEmpty()) insertAll(items)
        syncDao.upsert(
            SyncMetadataEntity(
                scopeKey = SCOPE_BARCODES,
                lastSyncedAtEpochMs = syncedAtEpochMs,
                recordCount = items.size,
                status = BranchDao.STATUS_SYNCED,
            ),
        )
    }

    companion object {
        const val SCOPE_BARCODES = "barcodes"
    }
}

@Dao
interface InvoiceRangeDao {
    @Query(
        """
        SELECT * FROM cached_invoice_ranges
        WHERE branchId = :branchId
          AND deviceId = :deviceId
          AND seriesKey = :seriesKey
          AND status = 'Active'
          AND nextSeq <= rangeEnd
        ORDER BY rangeStart ASC
        LIMIT 1
        """,
    )
    suspend fun getNextActiveRange(branchId: String, deviceId: String, seriesKey: String): CachedInvoiceRangeEntity?

    @Query("SELECT * FROM cached_invoice_ranges ORDER BY allocatedAtEpochMs DESC, rangeStart ASC")
    fun observeAll(): Flow<List<CachedInvoiceRangeEntity>>

    @Query("SELECT * FROM cached_invoice_ranges WHERE branchId = :branchId AND deviceId = :deviceId ORDER BY allocatedAtEpochMs DESC")
    suspend fun getForBranchAndDevice(branchId: String, deviceId: String): List<CachedInvoiceRangeEntity>

    @Query("SELECT * FROM cached_invoice_ranges WHERE id = :id")
    suspend fun getById(id: String): CachedInvoiceRangeEntity?

    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun upsert(range: CachedInvoiceRangeEntity)

    @Query("DELETE FROM cached_invoice_ranges")
    suspend fun clearAll()
}

