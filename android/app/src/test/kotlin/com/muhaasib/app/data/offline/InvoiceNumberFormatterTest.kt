package com.muhaasib.app.data.offline

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.LocalDate

class InvoiceNumberFormatterTest {
    @Test
    fun financialYearLabel_respectsAprilBoundary() {
        assertEquals("26-27", InvoiceNumberFormatter.financialYearLabel(LocalDate.of(2026, 4, 1)))
        assertEquals("26-27", InvoiceNumberFormatter.financialYearLabel(LocalDate.of(2027, 3, 31)))
        assertEquals("25-26", InvoiceNumberFormatter.financialYearLabel(LocalDate.of(2026, 3, 31)))
        assertEquals("27-28", InvoiceNumberFormatter.financialYearLabel(LocalDate.of(2027, 4, 1)))
    }

    @Test
    fun formatFyConsecutive_matchesRule46bLimit() {
        val number = InvoiceNumberFormatter.formatFyConsecutive("B01", "26-27", 42)
        assertEquals("B01/26-27/000042", number)
        assertEquals(16, number.length)
    }

    @Test(expected = IllegalArgumentException::class)
    fun formatFyConsecutive_rejectsOver16Chars() {
        InvoiceNumberFormatter.formatFyConsecutive("BR01", "26-27", 1)
    }

    @Test
    fun preAllocatedRanges_acrossDevicesAndOnlineInterleaving_neverCollide() {
        // Property check: 10 devices with block size 50 + interleaved online increments from shared sequence.
        var sequenceCursor = 0
        fun allocateBlock(size: Int): IntRange {
            val start = sequenceCursor + 1
            sequenceCursor += size
            return start..sequenceCursor
        }

        fun allocateOnline(): Int {
            sequenceCursor += 1
            return sequenceCursor
        }

        val allNumbers = mutableSetOf<String>()
        val deviceRanges = mutableListOf<IntRange>()

        repeat(10) { deviceIdx ->
            deviceRanges += allocateBlock(50)
            if (deviceIdx % 2 == 0) {
                val onlineNum = InvoiceNumberFormatter.formatFyConsecutive("B01", "26-27", allocateOnline())
                assertTrue("Collision on online invoice $onlineNum", allNumbers.add(onlineNum))
            }
        }

        deviceRanges.forEach { range ->
            for (seq in range) {
                val offlineNum = InvoiceNumberFormatter.formatFyConsecutive("B01", "26-27", seq)
                assertTrue(offlineNum.length <= 16)
                assertTrue("Collision on offline invoice $offlineNum", allNumbers.add(offlineNum))
            }
        }

        assertEquals(505, allNumbers.size)
    }
}
