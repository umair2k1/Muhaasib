package com.muhaasib.app.data.offline

import android.content.Context
import androidx.work.CoroutineWorker
import androidx.work.WorkerParameters
import dagger.hilt.EntryPoint
import dagger.hilt.InstallIn
import dagger.hilt.android.EntryPointAccessors
import dagger.hilt.components.SingletonComponent

@EntryPoint
@InstallIn(SingletonComponent::class)
interface OfflineSyncWorkerEntryPoint {
    fun offlineSyncEngine(): OfflineSyncEngine
}

class OfflineSyncWorker(
    appContext: Context,
    workerParams: WorkerParameters,
) : CoroutineWorker(appContext, workerParams) {

    override suspend fun doWork(): Result {
        val entryPoint = EntryPointAccessors.fromApplication(
            applicationContext,
            OfflineSyncWorkerEntryPoint::class.java,
        )
        val result = entryPoint.offlineSyncEngine().syncPendingOperations(forceManual = false)
        return if (result.transientRetryCount > 0 || result.earliestNextAttemptEpochMs != null) {
            Result.retry()
        } else {
            Result.success()
        }
    }
}
