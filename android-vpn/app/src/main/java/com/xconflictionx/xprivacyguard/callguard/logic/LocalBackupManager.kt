package com.xconflictionx.xprivacyguard.callguard.logic

import android.Manifest
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.Settings
import androidx.core.content.ContextCompat
import com.google.gson.Gson
import com.xconflictionx.xprivacyguard.callguard.data.CallGuardDatabase
import com.xconflictionx.xprivacyguard.callguard.data.entity.BackupContainer
import com.xconflictionx.xprivacyguard.callguard.data.repository.CallGuardSettingsRepository
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.withContext
import java.io.File

object LocalBackupManager {
    private const val BACKUP_ROOT_FOLDER = "Backups"
    const val BACKUP_FILE_NAME = "Call_Guard_Shield.bak"
    private const val BACKUP_TEMP_FILE_NAME = "Call_Guard_Shield.bak.tmp"

    fun hasStoragePermission(context: Context): Boolean {
        return if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            Environment.isExternalStorageManager()
        } else {
            ContextCompat.checkSelfPermission(
                context,
                Manifest.permission.WRITE_EXTERNAL_STORAGE
            ) == PackageManager.PERMISSION_GRANTED
        }
    }

    fun createStoragePermissionIntent(context: Context): Intent {
        return if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            val appIntent = Intent(
                Settings.ACTION_MANAGE_APP_ALL_FILES_ACCESS_PERMISSION,
                Uri.parse("package:${context.packageName}")
            )
            if (appIntent.resolveActivity(context.packageManager) != null) {
                appIntent
            } else {
                Intent(Settings.ACTION_MANAGE_ALL_FILES_ACCESS_PERMISSION)
            }
        } else {
            Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS).apply {
                data = Uri.parse("package:${context.packageName}")
            }
        }
    }

    fun getBackupDirectory(): File {
        return File(Environment.getExternalStorageDirectory(), BACKUP_ROOT_FOLDER)
    }

    fun getDisplayBackupPath(): String = BACKUP_ROOT_FOLDER

    suspend fun performLocalBackup(context: Context): Result<File> = withContext(Dispatchers.IO) {
        try {
            if (!hasStoragePermission(context)) {
                val msg = "Storage permission not granted; skipping local backup."
                CallGuardConsoleLogger.log("BACKUP", msg, CallGuardLogLevel.WARN)
                return@withContext Result.failure(SecurityException(msg))
            }

            val db = CallGuardDatabase.getDatabase(context.applicationContext)
            val dao = db.callGuardDao()
            val settingsRepo = CallGuardSettingsRepository(context.applicationContext)
            val currentSettings = settingsRepo.settingsFlow.first()

            val container = BackupContainer(
                blacklist = dao.getBlacklistSync(),
                whitelist = dao.getWhitelistSync(),
                callLogs = dao.getAllCallLogsSync(),
                blockedCalls = dao.getAllBlockedCallsSync(),
                prefixBlocks = dao.getPrefixBlocksSync(),
                lookupCache = dao.getAllLookupResultsSync(),
                settings = currentSettings
            )

            val json = Gson().toJson(container)
            val dir = getBackupDirectory()
            if (!dir.exists() && !dir.mkdirs()) {
                throw IllegalStateException("Unable to create backup directory: ${dir.absolutePath}")
            }

            val targetFile = File(dir, BACKUP_FILE_NAME)
            val tempFile = File(dir, BACKUP_TEMP_FILE_NAME)

            tempFile.writeText(json, Charsets.UTF_8)
            if (targetFile.exists()) {
                targetFile.delete()
            }
            if (!tempFile.renameTo(targetFile)) {
                targetFile.writeText(json, Charsets.UTF_8)
                tempFile.delete()
            }

            settingsRepo.updateLastLocalBackupTime(System.currentTimeMillis())

            CallGuardConsoleLogger.log("BACKUP", "Saved local backup: ${targetFile.absolutePath}", CallGuardLogLevel.INFO)
            Result.success(targetFile)
        } catch (e: Exception) {
            CallGuardConsoleLogger.log("BACKUP", "Local backup failed: ${e.message}", CallGuardLogLevel.ERROR)
            Result.failure(e)
        }
    }
}
