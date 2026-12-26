package com.muhaasib.app.ui.components

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.ExtendedFloatingActionButton
import androidx.compose.material3.FloatingActionButton
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.Stable
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.unit.dp

/**
 * Declarative FAB definition rendered by the single root [androidx.compose.material3.Scaffold]
 * so feature screens never nest Scaffolds or collide with snackbars/bottom bars.
 */
data class RootFabSpec(
    val icon: ImageVector,
    val contentDescription: String,
    val label: String? = null,
    val onClick: () -> Unit,
)

@Stable
class RootFabController {
    private var activeOwner: Any? = null
    private var activeOwnerRoute: String? = null
    private var currentRoute: String? = null
    var fabSpec by mutableStateOf<RootFabSpec?>(null)
        private set

    fun syncRoute(route: String?) {
        currentRoute = route
        if (activeOwnerRoute != null && activeOwnerRoute != route) {
            activeOwner = null
            activeOwnerRoute = null
            fabSpec = null
        }
    }

    fun set(owner: Any, route: String?, spec: RootFabSpec?) {
        if (route != null && currentRoute != null && route != currentRoute) {
            return
        }
        if (spec == null) {
            clear(owner)
        } else {
            activeOwner = owner
            activeOwnerRoute = route
            fabSpec = spec
        }
    }

    fun clear(owner: Any) {
        if (activeOwner === owner) {
            activeOwner = null
            activeOwnerRoute = null
            fabSpec = null
        }
    }
}

val LocalRootFabController = compositionLocalOf<RootFabController?> { null }
val LocalShellRoute = compositionLocalOf<String?> { null }

@Composable
fun RenderRootFab(spec: RootFabSpec) {
    if (!spec.label.isNullOrBlank()) {
        ExtendedFloatingActionButton(
            onClick = spec.onClick,
            icon = { Icon(spec.icon, contentDescription = null) },
            text = { Text(spec.label) },
        )
    } else {
        FloatingActionButton(onClick = spec.onClick) {
            Icon(spec.icon, contentDescription = spec.contentDescription)
        }
    }
}

/**
 * Registers [fabSpec] with the single root shell when hosted inside [com.muhaasib.app.MuhaasibRoot],
 * or falls back cleanly to a bottom-end overlay inside a plain [Box] for standalone tests/previews.
 */
@Composable
fun ScreenFabContainer(
    fabSpec: RootFabSpec?,
    modifier: Modifier = Modifier,
    content: @Composable () -> Unit,
) {
    val controller = LocalRootFabController.current
    if (controller != null) {
        val ownerToken = remember { Any() }
        val route = LocalShellRoute.current
        DisposableEffect(controller, ownerToken, route, fabSpec) {
            controller.set(ownerToken, route, fabSpec)
            onDispose {
                controller.clear(ownerToken)
            }
        }
        Box(modifier = modifier.fillMaxSize()) {
            content()
        }
    } else {
        Box(modifier = modifier.fillMaxSize()) {
            content()
            if (fabSpec != null) {
                Box(
                    modifier = Modifier
                        .align(Alignment.BottomEnd)
                        .padding(16.dp),
                ) {
                    RenderRootFab(fabSpec)
                }
            }
        }
    }
}
