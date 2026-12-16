package com.muhaasib.app.data.local

import androidx.room.Entity
import androidx.room.Index
import androidx.room.PrimaryKey
import java.math.BigDecimal

@Entity(tableName = "branches")
data class BranchEntity(
    @PrimaryKey val id: String,
    val code: String,
    val name: String,
    val address: String?,
    val phone: String?,
    val locationType: String,
    val maintainsCashBalance: Boolean,
    val holdsInventory: Boolean,
    val isActive: Boolean,
    val lastSyncedAtEpochMs: Long,
)

@Entity(
    tableName = "cached_products",
    indices = [Index(value = ["category"]), Index(value = ["name"])],
)
data class ProductCacheEntity(
    @PrimaryKey val id: String,
    val name: String,
    val category: String,
    val sellPrice: BigDecimal,
    val purchasePrice: BigDecimal,
    val gstRate: BigDecimal,
    val isTaxable: Boolean,
    val hsnCode: String?,
    val description: String?,
    val isActive: Boolean,
    val lastSyncedAtEpochMs: Long,
)

@Entity(
    tableName = "cached_inventory",
    primaryKeys = ["productId", "branchId"],
    indices = [Index(value = ["branchId", "category"]), Index(value = ["branchId", "productName"])],
)
data class InventoryCacheEntity(
    val productId: String,
    val branchId: String,
    val productName: String,
    val category: String,
    val stockQty: Int,
    val costPrice: BigDecimal,
    val effectiveSellPrice: BigDecimal,
    val gstRate: BigDecimal,
    val hsnCode: String?,
    val stockStatus: String,
    val lastSyncedAtEpochMs: Long,
)

@Entity(
    tableName = "cached_customers",
    indices = [Index(value = ["name"]), Index(value = ["phone"])],
)
data class CustomerCacheEntity(
    @PrimaryKey val id: String,
    val name: String,
    val phone: String?,
    val totalPurchases: BigDecimal,
    val currentCreditBalance: BigDecimal,
    val lastSyncedAtEpochMs: Long,
)

@Entity(
    tableName = "cached_sales",
    indices = [Index(value = ["branchId", "saleDateIso"])],
)
data class SaleCacheEntity(
    @PrimaryKey val id: String,
    val branchId: String,
    val invoiceNumber: String,
    val saleDateIso: String,
    val customerName: String,
    val grandTotal: BigDecimal,
    val amountPaid: BigDecimal,
    val balance: BigDecimal,
    val hasDue: Boolean,
    val status: String,
    val invoiceType: String,
    val paymentMode: String?,
    val lastSyncedAtEpochMs: Long,
)

@Entity(tableName = "sync_metadata")
data class SyncMetadataEntity(
    @PrimaryKey val scopeKey: String,
    val lastSyncedAtEpochMs: Long,
    val recordCount: Int,
    val status: String,
    val lastError: String? = null,
)
