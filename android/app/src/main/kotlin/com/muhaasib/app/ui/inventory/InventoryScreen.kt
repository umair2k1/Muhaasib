package com.muhaasib.app.ui.inventory

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import com.muhaasib.app.R
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.Formatters
import com.muhaasib.app.ui.components.StatusChip
import com.muhaasib.app.ui.components.SyncFreshnessBar

@Composable
fun InventoryScreen(
    state: InventoryUiState,
    onSearchQueryChanged: (String) -> Unit,
    onCategorySelected: (String?) -> Unit,
    onSync: () -> Unit,
    onDismissError: () -> Unit,
    modifier: Modifier = Modifier,
) {
    Column(
        modifier = modifier
            .fillMaxSize()
            .padding(12.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        SyncFreshnessBar(
            isOnline = state.isOnline,
            isSyncing = state.isSyncing,
            lastSyncedEpochMs = state.lastSyncedMs,
            onRefresh = onSync,
        )

        Card(
            colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.secondaryContainer),
            modifier = Modifier.fillMaxWidth(),
        ) {
            Text(
                text = stringResource(R.string.inventory_provisional_warning),
                modifier = Modifier.padding(10.dp),
                style = MaterialTheme.typography.bodySmall,
            )
        }

        if (state.error != null) {
            ApiErrorBanner(error = state.error, onDismiss = onDismissError)
        }

        OutlinedTextField(
            value = state.searchQuery,
            onValueChange = onSearchQueryChanged,
            placeholder = { Text(stringResource(R.string.inventory_search_hint)) },
            leadingIcon = { Icon(Icons.Default.Search, contentDescription = null) },
            singleLine = true,
            modifier = Modifier.fillMaxWidth(),
        )

        LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            item {
                FilterChip(
                    selected = state.selectedCategory == null,
                    onClick = { onCategorySelected(null) },
                    label = { Text(stringResource(R.string.inventory_all_categories)) },
                )
            }
            items(state.categories) { category ->
                FilterChip(
                    selected = state.selectedCategory == category,
                    onClick = { onCategorySelected(category) },
                    label = { Text(category) },
                )
            }
        }

        LazyColumn(
            modifier = Modifier.weight(1f),
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            if (state.items.isEmpty()) {
                item {
                    Text(stringResource(R.string.inventory_none_found), style = MaterialTheme.typography.bodyMedium)
                }
            } else {
                items(state.items, key = { "${it.branchId}_${it.productId}" }) { item ->
                    Card(modifier = Modifier.fillMaxWidth()) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(12.dp),
                            horizontalArrangement = Arrangement.SpaceBetween,
                        ) {
                            Column(modifier = Modifier.weight(1f)) {
                                Text(item.productName, fontWeight = FontWeight.SemiBold)
                                Text(item.category, style = MaterialTheme.typography.bodySmall)
                                Text(
                                    text = stringResource(
                                        R.string.inventory_qty_price,
                                        item.stockQty,
                                        Formatters.currency(item.effectiveSellPrice),
                                        item.gstRate.toPlainString(),
                                    ),
                                    style = MaterialTheme.typography.bodySmall,
                                )
                                val pendingDelta = state.provisionalDeltaByBranchProduct[item.branchId to item.productId] ?: 0
                                if (pendingDelta != 0) {
                                    val estStock = (item.stockQty + pendingDelta).coerceAtLeast(0)
                                    val deltaText = if (pendingDelta > 0) "+$pendingDelta" else "$pendingDelta"
                                    Text(
                                        text = "Pending offline movement: $deltaText • Provisional est: $estStock (not yet server-confirmed)",
                                        style = MaterialTheme.typography.labelSmall,
                                        color = MaterialTheme.colorScheme.tertiary,
                                    )
                                }
                            }
                            StatusChip(text = item.stockStatus)
                        }
                    }
                }
            }
        }
    }
}
