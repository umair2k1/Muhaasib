package com.muhaasib.app.ui.navigation

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.material3.Tab
import androidx.compose.material3.TabRow
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource

@Composable
fun LedgerHubScreen(
    selectedTab: LedgerSubTab,
    onSelectTab: (LedgerSubTab) -> Unit,
    customersContent: @Composable () -> Unit,
    salesContent: @Composable () -> Unit,
    modifier: Modifier = Modifier,
) {
    Column(modifier = modifier.fillMaxSize()) {
        TabRow(selectedTabIndex = selectedTab.ordinal) {
            LedgerSubTab.entries.forEach { tab ->
                Tab(
                    selected = selectedTab == tab,
                    onClick = { onSelectTab(tab) },
                    text = { Text(stringResource(tab.labelRes)) },
                )
            }
        }
        when (selectedTab) {
            LedgerSubTab.CUSTOMERS -> customersContent()
            LedgerSubTab.SALES -> salesContent()
        }
    }
}
