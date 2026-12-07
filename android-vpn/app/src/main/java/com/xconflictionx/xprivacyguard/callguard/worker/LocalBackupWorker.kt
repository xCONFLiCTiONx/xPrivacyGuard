package com.xconflictionx.xprivacyguard.callguard.worker

import android.content.Context
import androidx.work.CoroutineWorker
import androidx.work.WorkerParameters
import com.xconflictionx.xprivacyguard.callguard.data.repository.CallGuardSettingsRepository
import com.xconflictionx.xprivacyguard.callguard.logic.LocalBackupManager
import kotlinx.coroutines.flow.first

class LocalBackupWorker(
    context: Context,
    params: WorkerParameters
) : CoroutineWorker(context, params) {

    override suspend fun doWork(): Result {
        val settingsRepo = CallGuardSettingsRepository(applicationContext)
        val settings = settingsRepo.settingsFlow.first()

        if (!settings.autoLocalBackupEnabled) {
            return Result.success()
        }

        if (!LocalBackupManager.hasStoragePermission(applicationContext)) {
            return Result.success()
        }

        val backupResult = LocalBackupManager.performLocalBackup(applicationContext)
        return if (backupResult.isSuccess) Result.success() else Result.retry()
    }
}
