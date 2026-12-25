package com.muhaasib.app.ui.reports

import android.content.ActivityNotFoundException
import android.content.ClipData
import android.content.Context
import android.content.Intent
import android.net.Uri
import androidx.core.content.FileProvider
import com.muhaasib.app.R
import com.muhaasib.app.core.network.ApiError
import com.muhaasib.app.core.network.AppResult
import com.muhaasib.app.data.repository.ExportFilePayload
import com.muhaasib.app.data.repository.ExportFileSanitizer
import com.muhaasib.app.data.repository.ReportExportFormats
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.File
import java.util.UUID

/**
 * Purges locally cached report/export artifacts (under `cacheDir/exports`) during sign-out
 * and Retry Cleanup without affecting files already delivered to external apps.
 */
fun interface ExportCacheCleaner {
    fun clearCachedExports(): Boolean
}

object ExportShareHelper {
    internal const val EXPORTS_DIR = "exports"
    private const val STALE_FILE_AGE_MS = 24L * 60L * 60L * 1000L

    fun writeExportToCache(
        context: Context,
        payload: ExportFilePayload,
        nowEpochMs: Long = System.currentTimeMillis(),
    ): Result<File> = runCatching {
        val dir = File(context.cacheDir, EXPORTS_DIR).apply { mkdirs() }
        pruneStaleFiles(dir, nowEpochMs)
        val fallbackExt = when (payload.mimeType.substringBefore(';').trim().lowercase()) {
            ReportExportFormats.MIME_PDF -> "pdf"
            ReportExportFormats.MIME_XLSX -> "xlsx"
            "application/json" -> "json"
            "image/jpeg" -> "jpg"
            "image/png" -> "png"
            "image/webp" -> "webp"
            else -> "csv"
        }
        val safeName = ExportFileSanitizer.sanitizeFileName(payload.fileName, "report-export.$fallbackExt")
        val ext = safeName.substringAfterLast('.', fallbackExt).ifBlank { fallbackExt }
        val baseStem = safeName.substringBeforeLast('.', safeName).take(96).ifBlank { "report-export" }
        // Give every shared export a unique filename so later exports never overwrite an active FileProvider grant.
        val uniqueName = "$baseStem-${UUID.randomUUID().toString().take(8)}.$ext"
        val target = File(dir, uniqueName)
        val canonicalDir = dir.canonicalFile
        val canonicalTarget = target.canonicalFile
        if (canonicalTarget.parentFile != canonicalDir) {
            throw SecurityException("Resolved export path escapes cache directory.")
        }
        canonicalTarget.outputStream().use { it.write(payload.bytes) }
        canonicalTarget
    }

    fun clearAllCachedExports(context: Context): Boolean {
        val dir = File(context.cacheDir, EXPORTS_DIR)
        if (!dir.exists()) return true
        var allDeleted = true
        dir.listFiles()?.forEach { child ->
            if (!child.deleteRecursively()) {
                allDeleted = false
            }
        }
        return allDeleted
    }

    fun buildShareIntent(
        context: Context,
        file: File,
        mimeType: String,
        chooserTitle: String,
    ): Intent {
        val uri: Uri = FileProvider.getUriForFile(
            context,
            "${context.packageName}.fileprovider",
            file,
        )
        val sendIntent = Intent(Intent.ACTION_SEND).apply {
            type = mimeType
            putExtra(Intent.EXTRA_STREAM, uri)
            putExtra(Intent.EXTRA_TITLE, file.name)
            clipData = ClipData.newUri(context.contentResolver, file.name, uri)
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        }
        return Intent.createChooser(sendIntent, chooserTitle).apply {
            addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        }
    }

    suspend fun shareExport(
        context: Context,
        payload: ExportFilePayload,
        ioDispatcher: CoroutineDispatcher = Dispatchers.IO,
        nowEpochMs: Long = System.currentTimeMillis(),
    ): AppResult<File> {
        val file = withContext(ioDispatcher) {
            writeExportToCache(context, payload, nowEpochMs)
        }.getOrElse { err ->
            return AppResult.Failure(
                ApiError(
                    code = "export_write_failed",
                    message = err.message ?: context.getString(R.string.reports_export_save_failed),
                ),
            )
        }
        return try {
            withContext(Dispatchers.Main.immediate) {
                val chooser = buildShareIntent(
                    context = context,
                    file = file,
                    mimeType = payload.mimeType,
                    chooserTitle = context.getString(R.string.reports_share_chooser_title, file.name),
                )
                context.startActivity(chooser)
            }
            AppResult.Success(file)
        } catch (ex: ActivityNotFoundException) {
            withContext(ioDispatcher) { file.delete() }
            AppResult.Failure(
                ApiError(
                    code = "no_share_app",
                    message = context.getString(R.string.reports_export_no_app),
                ),
            )
        } catch (ex: Exception) {
            withContext(ioDispatcher) { file.delete() }
            AppResult.Failure(
                ApiError(
                    code = "export_share_failed",
                    message = ex.message ?: context.getString(R.string.reports_export_share_failed),
                ),
            )
        }
    }

    private fun pruneStaleFiles(dir: File, nowEpochMs: Long) {
        dir.listFiles()?.forEach { existing ->
            if (existing.isFile && nowEpochMs - existing.lastModified() > STALE_FILE_AGE_MS) {
                existing.delete()
            }
        }
    }
}
