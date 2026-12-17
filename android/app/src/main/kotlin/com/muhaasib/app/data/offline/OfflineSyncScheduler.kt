package com.muhaasib.app.data.offline

import android.content.Context
import androidx.work.BackoffPolicy
import androidx.work.Constraints
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.ExistingWorkPolicy
import androidx.work.NetworkType
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.WorkManager
import com.muhaasib.app.core.network.NetworkMonitor
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import java.util.concurrent.TimeUnit
import javax.inject.Inject
import javax.inject.Singleton

@Singleton
class OfflineSyncScheduler @Inject constructor(
    @ApplicationContext private val context: Context,
    private val networkMonitor: NetworkMonitor,
    private val syncEngine: OfflineSyncEngine,
) {
    private var connectivityJob: Job? = null

    fun scheduleImmediateSync() {
        runCatching {
            val constraints = Constraints.Builder()
                .setRequiredNetworkType(NetworkType.CONNECTED)
                .build()
            val request = OneTimeWorkRequestBuilder<OfflineSyncWorker>()
                .setConstraints(constraints)
                .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, 15, TimeUnit.SECONDS)
                .build()
            WorkManager.getInstance(context).enqueueUniqueWork(
                UNIQUE_IMMEDIATE_WORK,
                ExistingWorkPolicy.REPLACE,
                request,
            )
        }
    }

    fun schedulePeriodicSync() {
        runCatching {
            val constraints = Constraints.Builder()
                .setRequiredNetworkType(NetworkType.CONNECTED)
                .build()
            val request = PeriodicWorkRequestBuilder<OfflineSyncWorker>(15, TimeUnit.MINUTES)
                .setConstraints(constraints)
                .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, 30, TimeUnit.SECONDS)
                .build()
            WorkManager.getInstance(context).enqueueUniquePeriodicWork(
                UNIQUE_PERIODIC_WORK,
                ExistingPeriodicWorkPolicy.KEEP,
                request,
            )
        }
    }

    fun startObservingConnectivity(scope: CoroutineScope) {
        if (connectivityJob?.isActive == true) return
        schedulePeriodicSync()
        connectivityJob = scope.launch {
            syncEngine.syncPendingOperations(forceManual = false)
            networkMonitor.isOnline
                .collect { online ->
                    if (online) {
                        syncEngine.syncPendingOperations(forceManual = false)
                        scheduleImmediateSync()
                    }
                }
        }
    }

    suspend fun syncNow(): SyncBatchResult {
        if (!networkMonitor.isOnline.value) {
            return SyncBatchResult(skippedOffline = true)
        }
        return syncEngine.syncPendingOperations(forceManual = true)
    }

    companion object {
        const val UNIQUE_IMMEDIATE_WORK = "muhaasib_offline_sync_immediate"
        const val UNIQUE_PERIODIC_WORK = "muhaasib_offline_sync_periodic"
    }
}
