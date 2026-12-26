package com.muhaasib.app.ui.theme

import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Shapes
import androidx.compose.ui.unit.dp

val MuhaasibShapes = Shapes(
    extraSmall = RoundedCornerShape(8.dp),
    small = RoundedCornerShape(12.dp),
    medium = RoundedCornerShape(16.dp),
    large = RoundedCornerShape(24.dp),
    extraLarge = RoundedCornerShape(28.dp),
)

/**
 * Google Recorder-inspired contrasting shape tokens: capsule controls, generous hero cards,
 * and M3 Expressive grouped-list rows with rounded outer edges and tight inner corners.
 */
object MuhaasibShapeTokens {
    val Pill = RoundedCornerShape(percent = 50)
    val HeroCard = RoundedCornerShape(24.dp)
    val DockCard = RoundedCornerShape(topStart = 24.dp, topEnd = 24.dp)
    val BottomSheet = RoundedCornerShape(topStart = 28.dp, topEnd = 28.dp)

    private val GroupedOuter = 20.dp
    private val GroupedInner = 6.dp

    fun groupedItemShape(index: Int, count: Int): RoundedCornerShape = when {
        count <= 1 -> RoundedCornerShape(GroupedOuter)
        index == 0 -> RoundedCornerShape(
            topStart = GroupedOuter,
            topEnd = GroupedOuter,
            bottomStart = GroupedInner,
            bottomEnd = GroupedInner,
        )
        index == count - 1 -> RoundedCornerShape(
            topStart = GroupedInner,
            topEnd = GroupedInner,
            bottomStart = GroupedOuter,
            bottomEnd = GroupedOuter,
        )
        else -> RoundedCornerShape(GroupedInner)
    }
}
