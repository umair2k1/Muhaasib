package com.muhaasib.app.ui.inventory

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.Delete
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.DialogProperties
import com.muhaasib.app.R
import com.muhaasib.app.api.generated.models.CategoryDto
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.data.repository.CategoryAttributeDataTypes
import com.muhaasib.app.ui.components.ApiErrorBanner
import com.muhaasib.app.ui.components.StatusPill
import com.muhaasib.app.ui.components.StatusTone
import com.muhaasib.app.ui.theme.MuhaasibShapeTokens
import java.util.UUID

data class CategoryAttributeDraft(
    val localId: String = UUID.randomUUID().toString(),
    val key: String = "",
    val name: String = "",
    val dataType: String = CategoryAttributeDataTypes.TEXT,
    val isRequired: Boolean = false,
    val unit: String = "",
    val allowedValues: List<String> = emptyList(),
    val pendingAllowedValue: String = "",
    val sortOrder: Int = 0,
)

@Composable
internal fun ProductCategoryCard(
    category: CategoryDto,
    canManageInventory: Boolean,
    onEdit: () -> Unit,
    onToggleActive: () -> Unit,
) {
    val active = category.isActive != false
    androidx.compose.material3.Surface(
        shape = MaterialTheme.shapes.large,
        color = MaterialTheme.colorScheme.surfaceContainerLow,
        modifier = Modifier.fillMaxWidth(),
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(14.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Column(modifier = Modifier.weight(1f)) {
                    Text(
                        text = category.name.orEmpty(),
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.SemiBold,
                    )
                    if (!category.description.isNullOrBlank()) {
                        Text(
                            text = category.description,
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                }
                StatusPill(
                    text = stringResource(
                        if (active) R.string.categories_status_active else R.string.categories_status_inactive,
                    ),
                    tone = if (active) StatusTone.SUCCESS else StatusTone.NEUTRAL,
                    showDot = true,
                )
            }
            val attrs = category.attributes.orEmpty()
            if (attrs.isNotEmpty()) {
                LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                    items(attrs, key = { it.id ?: it.key.orEmpty() }) { attr ->
                        val reqSuffix = if (attr.isRequired == true) " *" else ""
                        val unitSuffix = attr.unit?.takeIf { it.isNotBlank() }?.let { " ($it)" }.orEmpty()
                        androidx.compose.material3.Surface(
                            shape = MuhaasibShapeTokens.Pill,
                            color = MaterialTheme.colorScheme.secondaryContainer,
                            contentColor = MaterialTheme.colorScheme.onSecondaryContainer,
                        ) {
                            Text(
                                text = "${attr.name.orEmpty()}$reqSuffix$unitSuffix • ${attr.dataType.orEmpty()}",
                                style = MaterialTheme.typography.labelSmall,
                                modifier = Modifier.padding(horizontal = 10.dp, vertical = 5.dp),
                            )
                        }
                    }
                }
            } else {
                Text(
                    text = stringResource(R.string.categories_no_attributes),
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            if (canManageInventory) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.End,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    TextButton(onClick = onToggleActive) {
                        Text(
                            stringResource(
                                if (active) R.string.categories_action_deactivate else R.string.categories_action_activate,
                            ),
                        )
                    }
                    IconButton(onClick = onEdit) {
                        Icon(
                            Icons.Default.Edit,
                            contentDescription = stringResource(R.string.categories_edit_title),
                        )
                    }
                }
            }
        }
    }
}

@Composable
internal fun CategoryEditorDialog(
    editingCategory: CategoryDto?,
    isSubmitting: Boolean,
    error: ApiError?,
    onDismissError: () -> Unit,
    onDismiss: () -> Unit,
    onSave: (
        editingId: String?,
        name: String,
        description: String,
        isActive: Boolean,
        attributes: List<CategoryAttributeDraft>,
    ) -> Unit,
) {
    var name by remember(editingCategory) { mutableStateOf(editingCategory?.name.orEmpty()) }
    var description by remember(editingCategory) { mutableStateOf(editingCategory?.description.orEmpty()) }
    var isActive by remember(editingCategory) { mutableStateOf(editingCategory?.isActive ?: true) }
    val attributes = remember(editingCategory) {
        mutableStateListOf<CategoryAttributeDraft>().apply {
            editingCategory?.attributes.orEmpty().forEachIndexed { idx, attr ->
                add(
                    CategoryAttributeDraft(
                        localId = attr.id ?: UUID.randomUUID().toString(),
                        key = attr.key.orEmpty(),
                        name = attr.name.orEmpty(),
                        dataType = attr.dataType ?: CategoryAttributeDataTypes.TEXT,
                        isRequired = attr.isRequired == true,
                        unit = attr.unit.orEmpty(),
                        allowedValues = attr.allowedValues.orEmpty().map { it.trim() }.filter { it.isNotEmpty() },
                        sortOrder = attr.sortOrder ?: idx,
                    ),
                )
            }
        }
    }

    AlertDialog(
        onDismissRequest = { if (!isSubmitting) onDismiss() },
        properties = DialogProperties(usePlatformDefaultWidth = false),
        modifier = Modifier
            .fillMaxWidth(0.95f)
            .widthIn(max = 560.dp)
            .imePadding(),
        title = {
            Text(
                stringResource(
                    if (editingCategory == null) R.string.categories_create_title else R.string.categories_edit_title,
                ),
            )
        },
        text = {
            Column(
                modifier = Modifier.verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                if (error != null) {
                    ApiErrorBanner(
                        error = error,
                        onDismiss = onDismissError,
                        screenContext = "Product Category",
                    )
                }
                OutlinedTextField(
                    value = name,
                    onValueChange = { name = it },
                    label = { Text(stringResource(R.string.categories_field_name)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                OutlinedTextField(
                    value = description,
                    onValueChange = { description = it },
                    label = { Text(stringResource(R.string.categories_field_description)) },
                    modifier = Modifier.fillMaxWidth(),
                )
                if (editingCategory != null) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Text(stringResource(R.string.categories_status_active))
                        Switch(checked = isActive, onCheckedChange = { isActive = it })
                    }
                }
                HorizontalDivider(modifier = Modifier.padding(vertical = 4.dp))
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        stringResource(R.string.categories_attributes_header),
                        style = MaterialTheme.typography.titleSmall,
                        fontWeight = FontWeight.SemiBold,
                    )
                    OutlinedButton(
                        onClick = {
                            attributes.add(CategoryAttributeDraft(sortOrder = attributes.size))
                        },
                        enabled = !isSubmitting,
                    ) {
                        Icon(Icons.Default.Add, contentDescription = null)
                        Spacer(Modifier.width(4.dp))
                        Text(stringResource(R.string.categories_add_attribute))
                    }
                }

                attributes.forEachIndexed { index, attr ->
                    Card(
                        modifier = Modifier.fillMaxWidth(),
                        colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceVariant),
                    ) {
                        Column(
                            modifier = Modifier
                                .fillMaxWidth()
                                .padding(10.dp),
                            verticalArrangement = Arrangement.spacedBy(6.dp),
                        ) {
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Text(
                                    stringResource(R.string.categories_attribute_index, index + 1),
                                    style = MaterialTheme.typography.labelMedium,
                                    fontWeight = FontWeight.SemiBold,
                                )
                                IconButton(
                                    onClick = { attributes.removeAt(index) },
                                    enabled = !isSubmitting,
                                ) {
                                    Icon(
                                        Icons.Default.Delete,
                                        contentDescription = stringResource(R.string.categories_remove_attribute),
                                    )
                                }
                            }
                            OutlinedTextField(
                                value = attr.name,
                                onValueChange = { attributes[index] = attr.copy(name = it) },
                                label = { Text(stringResource(R.string.categories_attr_name)) },
                                singleLine = true,
                                modifier = Modifier.fillMaxWidth(),
                            )
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.spacedBy(6.dp),
                            ) {
                                OutlinedTextField(
                                    value = attr.key,
                                    onValueChange = { attributes[index] = attr.copy(key = it) },
                                    label = { Text(stringResource(R.string.categories_attr_key)) },
                                    singleLine = true,
                                    modifier = Modifier.weight(1f),
                                )
                                OutlinedTextField(
                                    value = attr.unit,
                                    onValueChange = { attributes[index] = attr.copy(unit = it) },
                                    label = { Text(stringResource(R.string.categories_attr_unit)) },
                                    singleLine = true,
                                    modifier = Modifier.weight(1f),
                                )
                            }
                            LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                items(CategoryAttributeDataTypes.all) { type ->
                                    FilterChip(
                                        selected = attr.dataType == type,
                                        onClick = { attributes[index] = attr.copy(dataType = type) },
                                        label = { Text(type) },
                                    )
                                }
                            }
                            if (attr.dataType == CategoryAttributeDataTypes.ENUM) {
                                if (attr.allowedValues.isNotEmpty()) {
                                    LazyRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                                        items(attr.allowedValues, key = { it }) { option ->
                                            FilterChip(
                                                selected = true,
                                                onClick = {
                                                    attributes[index] = attr.copy(
                                                        allowedValues = attr.allowedValues.filterNot { it == option },
                                                    )
                                                },
                                                label = { Text(option) },
                                                trailingIcon = {
                                                    Icon(
                                                        Icons.Default.Close,
                                                        contentDescription = stringResource(R.string.action_close),
                                                    )
                                                },
                                            )
                                        }
                                    }
                                }
                                Row(
                                    modifier = Modifier.fillMaxWidth(),
                                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                                    verticalAlignment = Alignment.CenterVertically,
                                ) {
                                    OutlinedTextField(
                                        value = attr.pendingAllowedValue,
                                        onValueChange = { attributes[index] = attr.copy(pendingAllowedValue = it) },
                                        label = { Text(stringResource(R.string.categories_attr_allowed_values)) },
                                        singleLine = true,
                                        modifier = Modifier.weight(1f),
                                    )
                                    OutlinedButton(
                                        onClick = {
                                            val candidate = attr.pendingAllowedValue.trim()
                                            if (candidate.isNotEmpty() &&
                                                attr.allowedValues.none { it.equals(candidate, ignoreCase = true) }
                                            ) {
                                                attributes[index] = attr.copy(
                                                    allowedValues = attr.allowedValues + candidate,
                                                    pendingAllowedValue = "",
                                                )
                                            }
                                        },
                                        enabled = !isSubmitting && attr.pendingAllowedValue.isNotBlank(),
                                    ) {
                                        Text(stringResource(R.string.categories_add_option))
                                    }
                                }
                            }
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.SpaceBetween,
                                verticalAlignment = Alignment.CenterVertically,
                            ) {
                                Text(stringResource(R.string.categories_attr_required))
                                Switch(
                                    checked = attr.isRequired,
                                    onCheckedChange = { attributes[index] = attr.copy(isRequired = it) },
                                )
                            }
                        }
                    }
                }
            }
        },
        confirmButton = {
            Button(
                onClick = {
                    onSave(
                        editingCategory?.id,
                        name,
                        description,
                        isActive,
                        attributes.toList(),
                    )
                },
                enabled = !isSubmitting,
            ) {
                Text(stringResource(if (isSubmitting) R.string.action_saving else R.string.action_save))
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss, enabled = !isSubmitting) {
                Text(stringResource(R.string.action_cancel))
            }
        },
    )
}
