package com.muhaasib.app.ui.navigation

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.PrimaryTabRow
import androidx.compose.material3.Tab
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import com.muhaasib.app.ui.theme.MuhaasibMotion

@Composable
fun LedgerHubScreen(
    selectedTab: LedgerSubTab,
    onSelectTab: (LedgerSubTab) -> Unit,
    customersContent: @Composable () -> Unit,
    salesContent: @Composable () -> Unit,
    modifier: Modifier = Modifier,
) {
    Column(modifier = modifier.fillMaxSize()) {
        PrimaryTabRow(
            selectedTabIndex = selectedTab.ordinal,
            containerColor = MaterialTheme.colorScheme.surface,
        ) {
            LedgerSubTab.entries.forEach { tab ->
                val isSelected = selectedTab == tab
                Tab(
                    selected = isSelected,
                    onClick = { onSelectTab(tab) },
                    text = {
                        Text(
                            text = stringResource(tab.labelRes),
                            fontWeight = if (isSelected) FontWeight.SemiBold else FontWeight.Medium,
                            maxLines = 1,
                            softWrap = false,
                            overflow = TextOverflow.Ellipsis,
                        )
                    },
                )
            }
        }
        AnimatedContent(
            targetState = selectedTab,
            transitionSpec = {
                fadeIn(MuhaasibMotion.calmEffects()) togetherWith fadeOut(MuhaasibMotion.calmEffects())
            },
            label = "ledger_hub_tab",
            modifier = Modifier.weight(1f),
        ) { tab ->
            when (tab) {
                LedgerSubTab.CUSTOMERS -> customersContent()
                LedgerSubTab.SALES -> salesContent()
            }
        }
    }
}
