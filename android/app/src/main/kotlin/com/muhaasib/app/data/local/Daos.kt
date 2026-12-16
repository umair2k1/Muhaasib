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

    @Query("SELECT DISTINCT category FROM cached_inventory WHERE branchId = :branchId ORDER BY category ASC")
    fun observeCategoriesForBranch(branchId: String): Flow<List<String>>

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
