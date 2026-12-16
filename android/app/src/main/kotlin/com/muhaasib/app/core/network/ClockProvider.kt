package com.muhaasib.app.core.network

import javax.inject.Inject
import javax.inject.Singleton

interface ClockProvider {
    fun nowEpochMs(): Long
}

@Singleton
class SystemClockProvider @Inject constructor() : ClockProvider {
    override fun nowEpochMs(): Long = System.currentTimeMillis()
}
