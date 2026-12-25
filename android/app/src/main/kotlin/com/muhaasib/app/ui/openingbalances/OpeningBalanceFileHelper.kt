package com.muhaasib.app.ui.openingbalances

import android.content.ActivityNotFoundException
import android.content.Context
import android.net.Uri
import android.provider.OpenableColumns
import com.muhaasib.app.R
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.data.repository.ExportFilePayload
import com.muhaasib.app.data.repository.OpeningBalanceLimits
import com.muhaasib.app.ui.reports.ExportShareHelper
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.ByteArrayOutputStream
import java.io.File

data class PickedDocumentPayload(
    val fileName: String,
    val contentType: String?,
    val bytes: ByteArray,
)

/**
 * Helper for SAF document picking (bounded byte read) and template sharing via the shared
 * `ExportShareHelper` cache directory so sign-out cleanup purges downloaded templates too.
 */
object OpeningBalanceFileHelper {
    suspend fun readPickedDocument(
        context: Context,
        uri: Uri,
        maxBytes: Int = OpeningBalanceLimits.MAX_FILE_SIZE_BYTES,
        ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
    ): AppResult<PickedDocumentPayload> = withContext(ioDispatcher) {
        try {
            val resolver = context.contentResolver
            val displayName = resolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)
                ?.use { cursor ->
                    val idx = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME)
                    if (idx >= 0 && cursor.moveToFirst()) cursor.getString(idx) else null
                }
                ?.takeIf { it.isNotBlank() }
                ?: uri.lastPathSegment?.substringAfterLast('/')?.takeIf { it.isNotBlank() }
                ?: "import-file.csv"

            val mimeType = resolver.getType(uri)
            val stream = resolver.openInputStream(uri)
                ?: return@withContext AppResult.Failure(
                    ApiError(
                        code = "opening_balance_file_read_failed",
                        message = context.getString(R.string.ob_file_read_failed),
                    ),
                )

            val bytes = stream.use { input ->
                val out = ByteArrayOutputStream()
                val buffer = ByteArray(16 * 1024)
                var total = 0
                while (true) {
                    val read = input.read(buffer)
                    if (read <= 0) break
                    total += read
                    if (total > maxBytes) {
                        return@withContext AppResult.Failure(
                            ApiError(
                                code = "opening_balance_file_too_large",
                                message = context.getString(R.string.ob_file_too_large_error),
                            ),
                        )
                    }
                    out.write(buffer, 0, read)
                }
                out.toByteArray()
            }

            if (bytes.isEmpty()) {
                return@withContext AppResult.Failure(
                    ApiError(
                        code = "opening_balance_file_empty",
                        message = context.getString(R.string.ob_file_empty_error),
                    ),
                )
            }

            AppResult.Success(
                PickedDocumentPayload(
                    fileName = displayName,
                    contentType = mimeType,
                    bytes = bytes,
                ),
            )
        } catch (c: CancellationException) {
            throw c
        } catch (ex: Exception) {
            AppResult.Failure(
                ApiError(
                    code = "opening_balance_file_read_failed",
                    message = ex.message ?: context.getString(R.string.ob_file_read_failed),
                ),
            )
        }
    }

    suspend fun shareTemplate(
        context: Context,
        payload: ExportFilePayload,
        ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
        nowEpochMs: Long = System.currentTimeMillis(),
    ): AppResult<File> {
        val file = withContext(ioDispatcher) {
            ExportShareHelper.writeExportToCache(context, payload, nowEpochMs)
        }.getOrElse { err ->
            return AppResult.Failure(
                ApiError(
                    code = "template_write_failed",
                    message = err.message ?: context.getString(R.string.ob_template_save_failed),
                ),
            )
        }
        return try {
            withContext(Dispatchers.Main.immediate) {
                val chooser = ExportShareHelper.buildShareIntent(
                    context = context,
                    file = file,
                    mimeType = payload.mimeType,
                    chooserTitle = context.getString(R.string.ob_template_share_chooser_format, file.name),
                )
                context.startActivity(chooser)
            }
            AppResult.Success(file)
        } catch (_: ActivityNotFoundException) {
            withContext(ioDispatcher) { file.delete() }
            AppResult.Failure(
                ApiError(
                    code = "no_share_app",
                    message = context.getString(R.string.ob_template_no_app),
                ),
            )
        } catch (c: CancellationException) {
            withContext(ioDispatcher) { file.delete() }
            throw c
        } catch (ex: Exception) {
            withContext(ioDispatcher) { file.delete() }
            AppResult.Failure(
                ApiError(
                    code = "template_share_failed",
                    message = ex.message ?: context.getString(R.string.ob_template_share_failed),
                ),
            )
        }
    }
}
