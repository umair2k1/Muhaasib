package com.muhaasib.app

import android.app.Application
import android.os.Build
import com.muhaasib.app.data.offline.OfflineSyncScheduler
import dagger.Lazy
import dagger.hilt.android.HiltAndroidApp
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import javax.inject.Inject

@HiltAndroidApp
class MuhaasibApp : Application() {
    @Inject
    lateinit var offlineSyncScheduler: Lazy<OfflineSyncScheduler>

    private val appScope = CoroutineScope(SupervisorJob() + Dispatchers.Default)

    override fun onCreate() {
        super.onCreate()
        if (!Build.FINGERPRINT.equals("robolectric", ignoreCase = true)) {
            offlineSyncScheduler.get().startObservingConnectivity(appScope)
        }
    }
}
