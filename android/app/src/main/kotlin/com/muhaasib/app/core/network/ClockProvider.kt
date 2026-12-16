package com.muhaasib.app.core.network

import android.os.SystemClock
import javax.inject.Inject
import javax.inject.Singleton

interface ClockProvider {
    fun nowEpochMs(): Long
    fun elapsedRealtimeMs(): Long = nowEpochMs()
}

@Singleton
class SystemClockProvider @Inject constructor() : ClockProvider {
    override fun nowEpochMs(): Long = System.currentTimeMillis()
    override fun elapsedRealtimeMs(): Long = SystemClock.elapsedRealtime()
}
