package com.muhaasib.app.di

import android.content.Context
import com.muhaasib.app.core.network.ClockProvider
import com.muhaasib.app.core.network.SystemClockProvider
import com.muhaasib.app.core.security.AndroidKeyStoreWrappingManager
import com.muhaasib.app.core.security.DatabaseKeyManager
import com.muhaasib.app.core.security.EncryptedPrefsKeyValueVault
import com.muhaasib.app.core.security.KeyValueVault
import com.muhaasib.app.core.security.KeyWrappingCipher
import com.muhaasib.app.core.update.AndroidAppUpdateInstaller
import com.muhaasib.app.core.update.AppUpdateInstaller
import com.muhaasib.app.data.local.BarcodeCacheDao
import com.muhaasib.app.data.local.BranchDao
import com.muhaasib.app.data.local.CustomerDao
import com.muhaasib.app.data.local.InventoryDao
import com.muhaasib.app.data.local.InvoiceRangeDao
import com.muhaasib.app.data.local.MuhaasibDatabase
import com.muhaasib.app.data.local.OutboxDao
import com.muhaasib.app.data.local.ProductDao
import com.muhaasib.app.data.local.ProvisionalInventoryDao
import com.muhaasib.app.data.local.QueueLimitCacheDao
import com.muhaasib.app.data.local.SaleDao
import com.muhaasib.app.data.local.SyncMetadataDao
import com.muhaasib.app.ui.reports.ExportCacheCleaner
import com.muhaasib.app.ui.reports.ExportShareHelper
import dagger.Binds
import dagger.Module
import dagger.Provides
import dagger.hilt.InstallIn
import dagger.hilt.android.qualifiers.ApplicationContext
import dagger.hilt.components.SingletonComponent
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import javax.inject.Qualifier
import javax.inject.Singleton

@Qualifier
@Retention(AnnotationRetention.BINARY)
annotation class IoDispatcher

@Module
@InstallIn(SingletonComponent::class)
abstract class AppBindingsModule {

    @Binds
    @Singleton
    abstract fun bindClockProvider(impl: SystemClockProvider): ClockProvider

    @Binds
    @Singleton
    abstract fun bindKeyValueVault(impl: EncryptedPrefsKeyValueVault): KeyValueVault

    @Binds
    @Singleton
    abstract fun bindAppUpdateInstaller(impl: AndroidAppUpdateInstaller): AppUpdateInstaller
}

@Module
@InstallIn(SingletonComponent::class)
object AppProvidesModule {

    @Provides
    @Singleton
    @IoDispatcher
    fun provideIoDispatcher(): CoroutineDispatcher = Dispatchers.IO

    @Provides
    @Singleton
    fun provideKeyWrappingCipher(): KeyWrappingCipher = AndroidKeyStoreWrappingManager()

    @Provides
    @Singleton
    fun provideExportCacheCleaner(
        @ApplicationContext context: Context,
    ): ExportCacheCleaner = ExportCacheCleaner { ExportShareHelper.clearAllCachedExports(context) }

    @Provides
    @Singleton
    fun provideMuhaasibDatabase(
        @ApplicationContext context: Context,
        databaseKeyManager: DatabaseKeyManager,
    ): MuhaasibDatabase = MuhaasibDatabase.createEncrypted(context, databaseKeyManager)

    @Provides
    fun provideBranchDao(db: MuhaasibDatabase): BranchDao = db.branchDao()

    @Provides
    fun provideProductDao(db: MuhaasibDatabase): ProductDao = db.productDao()

    @Provides
    fun provideInventoryDao(db: MuhaasibDatabase): InventoryDao = db.inventoryDao()

    @Provides
    fun provideCustomerDao(db: MuhaasibDatabase): CustomerDao = db.customerDao()

    @Provides
    fun provideSaleDao(db: MuhaasibDatabase): SaleDao = db.saleDao()

    @Provides
    fun provideSyncMetadataDao(db: MuhaasibDatabase): SyncMetadataDao = db.syncMetadataDao()

    @Provides
    fun provideOutboxDao(db: MuhaasibDatabase): OutboxDao = db.outboxDao()

    @Provides
    fun provideProvisionalInventoryDao(db: MuhaasibDatabase): ProvisionalInventoryDao = db.provisionalInventoryDao()

    @Provides
    fun provideQueueLimitCacheDao(db: MuhaasibDatabase): QueueLimitCacheDao = db.queueLimitCacheDao()

    @Provides
    fun provideBarcodeCacheDao(db: MuhaasibDatabase): BarcodeCacheDao = db.barcodeCacheDao()

    @Provides
    fun provideInvoiceRangeDao(db: MuhaasibDatabase): InvoiceRangeDao = db.invoiceRangeDao()
}
