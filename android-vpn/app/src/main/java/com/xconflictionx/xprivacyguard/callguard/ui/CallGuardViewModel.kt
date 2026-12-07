package com.xconflictionx.xprivacyguard.callguard.ui

import android.Manifest
import android.app.Application
import android.app.role.RoleManager
import android.content.Context
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import androidx.core.content.ContextCompat
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.workDataOf
import com.google.gson.Gson
import com.xconflictionx.xprivacyguard.callguard.data.CallGuardDatabase
import com.xconflictionx.xprivacyguard.callguard.data.entity.BackupContainer
import com.xconflictionx.xprivacyguard.callguard.data.entity.BlacklistEntry
import com.xconflictionx.xprivacyguard.callguard.data.entity.CallLogEntry
import com.xconflictionx.xprivacyguard.callguard.data.entity.GlobalSpamEntry
import com.xconflictionx.xprivacyguard.callguard.data.entity.GroupedEnrichedCallLog
import com.xconflictionx.xprivacyguard.callguard.data.entity.PhoneLookupResult
import com.xconflictionx.xprivacyguard.callguard.data.entity.RawGroupedLog
import com.xconflictionx.xprivacyguard.callguard.data.entity.WhitelistEntry
import com.xconflictionx.xprivacyguard.callguard.data.repository.CallGuardSettings
import com.xconflictionx.xprivacyguard.callguard.data.repository.CallGuardSettingsRepository
import com.xconflictionx.xprivacyguard.callguard.logic.CallGuardConsoleEntry
import com.xconflictionx.xprivacyguard.callguard.logic.CallGuardConsoleLogger
import com.xconflictionx.xprivacyguard.callguard.logic.CallGuardLogLevel
import com.xconflictionx.xprivacyguard.callguard.logic.LocalBackupManager
import com.xconflictionx.xprivacyguard.callguard.logic.PhoneHelper
import com.xconflictionx.xprivacyguard.callguard.worker.LocalBackupWorker
import com.xconflictionx.xprivacyguard.callguard.worker.SpamSyncWorker
import kotlinx.coroutines.FlowPreview
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.debounce
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.launchIn
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.onEach
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import java.util.Scanner
import java.util.concurrent.TimeUnit
import kotlin.time.Duration.Companion.milliseconds

data class CallGuardPermissionState(
    val contactsGranted: Boolean = false,
    val phoneStateGranted: Boolean = false,
    val notificationsGranted: Boolean = true,
    val storageGranted: Boolean = false,
    val callScreeningRoleGranted: Boolean = false,
    val callScreeningRoleAvailable: Boolean = true
) {
    val coreGranted: Boolean
        get() = contactsGranted && phoneStateGranted && notificationsGranted

    val isScreeningReady: Boolean
        get() = coreGranted && (callScreeningRoleGranted || !callScreeningRoleAvailable)
}

sealed class CallGuardUiEvent {
    data class ShowMessage(val message: String) : CallGuardUiEvent()
}

private data class CallGuardProtectionContext(
    val blacklist: List<BlacklistEntry>,
    val whitelist: List<WhitelistEntry>,
    val cache: List<PhoneLookupResult>,
    val globalSpam: List<GlobalSpamEntry>,
    val query: String
)

class CallGuardViewModel(application: Application) : AndroidViewModel(application) {
    private val db = CallGuardDatabase.getDatabase(application)
    private val dao = db.callGuardDao()
    private val settingsRepo = CallGuardSettingsRepository(application)

    companion object {
        private const val DAILY_LOCAL_BACKUP_WORK = "CallGuardDailyLocalBackup"
        private const val MONTHLY_SPAM_SYNC_WORK = "CallGuardMonthlySpamSync"
    }

    val settings: StateFlow<CallGuardSettings> = settingsRepo.settingsFlow.stateIn(
        viewModelScope,
        SharingStarted.Eagerly,
        CallGuardSettings()
    )

    val blacklist = dao.getBlacklist().stateIn(viewModelScope, SharingStarted.Eagerly, emptyList())
    val whitelist = dao.getWhitelist().stateIn(viewModelScope, SharingStarted.Eagerly, emptyList())
    private val lookupCache = dao.getAllLookupResultsFlow()
    val rawGroupedLogs = dao.getRawGroupedLogs().stateIn(viewModelScope, SharingStarted.Eagerly, emptyList())
    private val globalSpamEntries = dao.getAllGlobalSpamEntries().stateIn(viewModelScope, SharingStarted.Eagerly, emptyList())

    private val _searchQuery = MutableStateFlow("")
    val searchQuery: StateFlow<String> = _searchQuery.asStateFlow()

    @OptIn(FlowPreview::class)
    private val debouncedSearchQuery = _searchQuery
        .debounce(300.milliseconds)
        .stateIn(viewModelScope, SharingStarted.Eagerly, "")

    fun updateSearchQuery(query: String) {
        _searchQuery.value = query
    }

    private val protectionContext = combine(
        blacklist,
        whitelist,
        lookupCache,
        globalSpamEntries,
        debouncedSearchQuery
    ) { bl, wl, cache, gs, query ->
        CallGuardProtectionContext(bl, wl, cache, gs, query)
    }.stateIn(
        viewModelScope,
        SharingStarted.Eagerly,
        CallGuardProtectionContext(emptyList(), emptyList(), emptyList(), emptyList(), "")
    )

    private fun enrichList(
        numbers: List<String>,
        labels: Map<String, String?>,
        stats: List<RawGroupedLog>,
        bl: List<BlacklistEntry>,
        wl: List<WhitelistEntry>,
        cache: List<PhoneLookupResult>,
        globalSpam: List<GlobalSpamEntry>,
        query: String
    ): List<GroupedEnrichedCallLog> {
        val cleanQuery = query.lowercase().trim()

        return numbers.mapNotNull { num ->
            val intel = cache.find { it.phoneNumber == num }

            val matchingStats = stats.filter { PhoneHelper.isMatch(it.number, num) }
            val totalCount = matchingStats.sumOf { it.count }
            val lastTs = matchingStats.maxOfOrNull { it.lastTimestamp } ?: 0L
            val allTs = matchingStats
                .flatMap { it.csvTimestamps.split(",").mapNotNull { t -> t.toLongOrNull() } }
                .sortedDescending()
            val wasActuallyBlocked = matchingStats.any { it.isBlocked }

            val matchBl = bl.find { PhoneHelper.isMatch(num, it.pattern) }
            val inBl = matchBl != null
            val inWl = wl.any { PhoneHelper.isExactMatch(num, it.number) }
            val inGs = globalSpam.any { PhoneHelper.isMatch(num, it.pattern) }

            val isExactBl = matchBl != null && PhoneHelper.isExactMatch(num, matchBl.pattern)
            val isPrefixBl = matchBl != null && !isExactBl

            val rawLabel = labels[num]

            val headline = intel?.manualLabel
                ?: rawLabel
                ?: intel?.companyName
                ?: intel?.ownerName
                ?: when {
                    intel?.scam == true -> "Confirmed Scam"
                    intel?.spam == true -> "Potential Spam"
                    intel?.debtCollector == true -> "Debt Collector"
                    intel?.telemarketer == true -> "Telemarketer"
                    else -> num
                }

            if (cleanQuery.isNotEmpty()) {
                val matchHeadline = headline.lowercase().contains(cleanQuery)
                val matchNumber = num.lowercase().contains(cleanQuery)
                val matchOwner = intel?.ownerName?.lowercase()?.contains(cleanQuery) ?: false
                val matchCompany = intel?.companyName?.lowercase()?.contains(cleanQuery) ?: false
                val matchManual = intel?.manualLabel?.lowercase()?.contains(cleanQuery) ?: false

                if (!matchHeadline && !matchNumber && !matchOwner && !matchCompany && !matchManual) {
                    return@mapNotNull null
                }
            }

            val formattedInfo = intel?.let { res ->
                buildString {
                    append("Risk: ${if (res.scam) "HIGH" else if (res.spam) "MEDIUM" else "LOW"}")
                    if (!res.summary.isNullOrBlank()) {
                        append(" • ")
                        append(res.summary.take(60))
                    }
                }
            }

            val isSpamOrScam = intel?.scam == true || intel?.spam == true

            GroupedEnrichedCallLog(
                number = num,
                label = rawLabel,
                count = totalCount,
                lastTimestamp = lastTs,
                allTimestamps = allTs,
                headline = headline,
                formattedInfo = formattedInfo,
                isBlocked = (wasActuallyBlocked || isSpamOrScam || inBl || inGs) && !inWl,
                isContact = false,
                isInBlacklist = isExactBl,
                isPrefixMatch = isPrefixBl,
                isGlobalSpamMatch = inGs,
                isInWhitelist = inWl,
                intel = intel
            )
        }
    }

    val blacklistFull: StateFlow<List<GroupedEnrichedCallLog>> =
        combine(protectionContext, rawGroupedLogs) { ctx, stats ->
            enrichList(
                ctx.blacklist.map { it.pattern },
                ctx.blacklist.associate { it.pattern to it.label },
                stats,
                ctx.blacklist,
                ctx.whitelist,
                ctx.cache,
                ctx.globalSpam,
                ctx.query
            )
        }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())

    val whitelistFull: StateFlow<List<GroupedEnrichedCallLog>> =
        combine(protectionContext, rawGroupedLogs) { ctx, stats ->
            enrichList(
                ctx.whitelist.map { it.number },
                ctx.whitelist.associate { it.number to it.label },
                stats,
                ctx.blacklist,
                ctx.whitelist,
                ctx.cache,
                ctx.globalSpam,
                ctx.query
            )
        }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())

    val groupedCallLogs: StateFlow<List<GroupedEnrichedCallLog>> =
        combine(rawGroupedLogs, protectionContext) { logs, ctx ->
            enrichList(
                logs.map { it.number },
                emptyMap(),
                logs,
                ctx.blacklist,
                ctx.whitelist,
                ctx.cache,
                ctx.globalSpam,
                ctx.query
            )
        }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())

    val globalSpamCount: StateFlow<Int> = dao.getGlobalSpamCount()
        .stateIn(viewModelScope, SharingStarted.Eagerly, 0)

    val totalBlockedCallsCount: StateFlow<Int> = rawGroupedLogs
        .map { logs -> logs.filter { it.isBlocked }.sumOf { it.count } }
        .stateIn(viewModelScope, SharingStarted.Eagerly, 0)

    private val _isSyncing = MutableStateFlow(false)
    val isSyncing: StateFlow<Boolean> = _isSyncing.asStateFlow()

    private val _isBackupActive = MutableStateFlow(false)
    val isBackupActive: StateFlow<Boolean> = _isBackupActive.asStateFlow()

    private val _uiEvent = MutableSharedFlow<CallGuardUiEvent>()
    val uiEvent = _uiEvent.asSharedFlow()

    private val _consoleLogs = MutableStateFlow<List<CallGuardConsoleEntry>>(emptyList())
    val consoleLogs: StateFlow<List<CallGuardConsoleEntry>> = _consoleLogs.asStateFlow()

    private val _selectedNumberIntel = MutableStateFlow<PhoneLookupResult?>(null)
    val selectedNumberIntel: StateFlow<PhoneLookupResult?> = _selectedNumberIntel.asStateFlow()

    private val _permissions = MutableStateFlow(readPermissions(application))
    val permissions: StateFlow<CallGuardPermissionState> = _permissions.asStateFlow()

    val securitySuggestions: StateFlow<List<GroupedEnrichedCallLog>> = groupedCallLogs.map { logs ->
        logs.asSequence()
            .filter { !it.isBlocked && !it.isContact }
            .filter { entry ->
                val info = entry.formattedInfo?.lowercase() ?: ""
                info.contains("risk: high") || info.contains("risk: medium") ||
                    info.contains("scam") || info.contains("spam") ||
                    info.contains("debt collector") || info.contains("telemarketer")
            }
            .distinctBy { it.number }
            .take(5)
            .toList()
    }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5000), emptyList())

    init {
        viewModelScope.launch {
            try {
                CallGuardConsoleLogger.logs.onEach { _consoleLogs.value = it }.launchIn(this)
                refreshPermissions()
                scheduleMonthlySpamSync()

                val currentSettings = settingsRepo.settingsFlow.first()
                if (currentSettings.autoLocalBackupEnabled) {
                    scheduleDailyLocalBackup()
                }
            } catch (e: Exception) {
                CallGuardConsoleLogger.log("SYSTEM", "Initialization error: ${e.message}", CallGuardLogLevel.ERROR)
            }
        }
    }

    fun refreshPermissions() {
        val ctx = getApplication<Application>()
        val state = readPermissions(ctx)
        _permissions.value = state
        if (state.storageGranted && settings.value.autoLocalBackupEnabled) {
            scheduleDailyLocalBackup()
        }
    }

    private fun readPermissions(context: Context): CallGuardPermissionState {
        val contacts = ContextCompat.checkSelfPermission(context, Manifest.permission.READ_CONTACTS) ==
            PackageManager.PERMISSION_GRANTED
        val phoneState = ContextCompat.checkSelfPermission(context, Manifest.permission.READ_PHONE_STATE) ==
            PackageManager.PERMISSION_GRANTED
        val notifications = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) ==
                PackageManager.PERMISSION_GRANTED
        } else true
        val storage = LocalBackupManager.hasStoragePermission(context)

        var roleAvailable = false
        var roleHeld = true
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            val rm = context.getSystemService(RoleManager::class.java)
            roleAvailable = rm?.isRoleAvailable(RoleManager.ROLE_CALL_SCREENING) == true
            roleHeld = rm?.isRoleHeld(RoleManager.ROLE_CALL_SCREENING) == true
        }

        return CallGuardPermissionState(
            contactsGranted = contacts,
            phoneStateGranted = phoneState,
            notificationsGranted = notifications,
            storageGranted = storage,
            callScreeningRoleGranted = roleHeld,
            callScreeningRoleAvailable = roleAvailable
        )
    }

    fun updateAutoLocalBackupEnabled(enabled: Boolean) {
        viewModelScope.launch {
            settingsRepo.updateAutoLocalBackupEnabled(enabled)
            if (enabled) {
                scheduleDailyLocalBackup()
                if (LocalBackupManager.hasStoragePermission(getApplication())) {
                    triggerLocalBackupNow(silent = true)
                }
            } else {
                cancelDailyLocalBackup()
            }
        }
    }

    fun triggerLocalBackupNow(silent: Boolean = false) {
        viewModelScope.launch {
            _isBackupActive.value = true
            try {
                val result = LocalBackupManager.performLocalBackup(getApplication())
                if (!silent) {
                    result.onSuccess { file ->
                        _uiEvent.emit(CallGuardUiEvent.ShowMessage("Backup saved: ${file.name}"))
                    }.onFailure { err ->
                        _uiEvent.emit(CallGuardUiEvent.ShowMessage("Backup failed: ${err.message}"))
                    }
                }
            } finally {
                _isBackupActive.value = false
            }
        }
    }

    private fun scheduleDailyLocalBackup() {
        val workRequest = PeriodicWorkRequestBuilder<LocalBackupWorker>(
            24, TimeUnit.HOURS
        ).addTag("CALL_GUARD_DAILY_LOCAL_BACKUP").build()
        WorkManager.getInstance(getApplication()).enqueueUniquePeriodicWork(
            DAILY_LOCAL_BACKUP_WORK,
            ExistingPeriodicWorkPolicy.KEEP,
            workRequest
        )
    }

    private fun cancelDailyLocalBackup() {
        WorkManager.getInstance(getApplication()).cancelUniqueWork(DAILY_LOCAL_BACKUP_WORK)
    }

    fun forceSync() {
        viewModelScope.launch {
            _isSyncing.value = true
            try {
                val request = OneTimeWorkRequestBuilder<SpamSyncWorker>()
                    .setInputData(workDataOf("force" to true))
                    .build()
                WorkManager.getInstance(getApplication()).enqueue(request)
                delay(1500)
            } finally {
                _isSyncing.value = false
            }
        }
    }

    fun toggleNumberBlockedStatus(number: String, currentStatus: Boolean) {
        viewModelScope.launch {
            dao.updateCallLogBlockedStatus(number, !currentStatus)
        }
    }

    fun togglePause() {
        viewModelScope.launch { settingsRepo.updateIsPaused(!settings.value.isPaused) }
    }

    fun updateSetting(
        blockInternational: Boolean? = null,
        showContactsInHistory: Boolean? = null,
        allowOnlyContacts: Boolean? = null,
        blockUnknown: Boolean? = null
    ) {
        viewModelScope.launch {
            blockInternational?.let { settingsRepo.updateBlockInternational(it) }
            showContactsInHistory?.let { settingsRepo.updateShowContactsInHistory(it) }
            allowOnlyContacts?.let { settingsRepo.updateAllowOnlyContacts(it) }
            blockUnknown?.let { settingsRepo.updateBlockUnknown(it) }
        }
    }

    fun updateDictionaryEnabled(id: String, enabled: Boolean) {
        viewModelScope.launch {
            val c = settings.value.enabledDictionaries.toMutableSet()
            if (enabled) {
                c.add(id)
                settingsRepo.updateEnabledDictionaries(c)
                forceSync()
            } else {
                c.remove(id)
                settingsRepo.updateEnabledDictionaries(c)
            }
        }
    }

    fun updateWhitelistEnabled(e: Boolean) { viewModelScope.launch { settingsRepo.updateWhitelistEnabled(e) } }
    fun updateBlacklistEnabled(e: Boolean) { viewModelScope.launch { settingsRepo.updateBlacklistEnabled(e) } }
    fun updateDebugEnabled(e: Boolean) { viewModelScope.launch { settingsRepo.updateDebugEnabled(e) } }
    fun clearLookupCache() {
        viewModelScope.launch {
            dao.clearLookupCache()
            _uiEvent.emit(CallGuardUiEvent.ShowMessage("Caller lookup cache cleared"))
        }
    }

    fun fetchIntelForNumber(number: String) {
        viewModelScope.launch {
            _selectedNumberIntel.value = dao.getLookupResult(number)
        }
    }

    fun addToWhitelist(number: String, label: String?) {
        viewModelScope.launch {
            val n = PhoneHelper.normalizeToE164(number)
            if (n.isNotBlank()) {
                val inheritedLabel = label ?: dao.getLookupResult(n)?.let { it.manualLabel ?: it.companyName ?: it.ownerName }
                dao.deleteBlacklistByPattern(n)
                dao.insertWhitelistEntry(WhitelistEntry(number = n, label = inheritedLabel))
                _uiEvent.emit(CallGuardUiEvent.ShowMessage("Added $n to Whitelist"))
            }
        }
    }

    fun addToBlacklist(number: String, label: String?) {
        viewModelScope.launch {
            val n = PhoneHelper.normalizeToE164(number)
            if (n.isNotBlank()) {
                val inheritedLabel = label ?: dao.getLookupResult(n)?.let { it.manualLabel ?: it.companyName ?: it.ownerName }
                dao.deleteWhitelistByNumber(n)
                dao.insertBlacklistEntry(BlacklistEntry(pattern = n, label = inheritedLabel))
                _uiEvent.emit(CallGuardUiEvent.ShowMessage("Added $n to Blacklist"))
            }
        }
    }

    fun updateFullNumberDetails(old: String, updated: PhoneLookupResult) {
        viewModelScope.launch {
            val normalized = PhoneHelper.normalizeToE164(updated.phoneNumber)
            dao.insertLookupResult(updated)

            val bestName = updated.manualLabel ?: updated.companyName ?: updated.ownerName
            if (bestName != null) {
                dao.updateBlacklistLabelByNumber(normalized, bestName)
                dao.updateWhitelistLabelByNumber(normalized, bestName)
            }

            if (updated.scam || updated.spam) {
                dao.deleteWhitelistByNumber(normalized)
                if (bestName != null) {
                    dao.insertBlacklistEntry(BlacklistEntry(pattern = normalized, label = bestName))
                }
            }
            _selectedNumberIntel.value = updated
            _uiEvent.emit(CallGuardUiEvent.ShowMessage("Saved details for $normalized"))
        }
    }

    fun clearConsole() { CallGuardConsoleLogger.clear() }
    fun removeFromBlacklist(e: BlacklistEntry) { viewModelScope.launch { dao.deleteBlacklistEntry(e) } }
    fun removeFromWhitelist(e: WhitelistEntry) { viewModelScope.launch { dao.deleteWhitelistEntry(e) } }
    fun clearHistory() { viewModelScope.launch { dao.deleteAllCallLogs() } }
    fun deleteCallLogEntry(e: CallLogEntry) { viewModelScope.launch { dao.deleteCallLogEntry(e) } }
    fun deleteNumberFromHistory(number: String) { viewModelScope.launch { dao.deleteCallLogByNumber(number) } }

    fun getFullBackupData(onComplete: (String) -> Unit) {
        viewModelScope.launch {
            val container = BackupContainer(
                blacklist = dao.getBlacklistSync(),
                whitelist = dao.getWhitelistSync(),
                callLogs = dao.getAllCallLogsSync(),
                blockedCalls = dao.getAllBlockedCallsSync(),
                prefixBlocks = dao.getPrefixBlocksSync(),
                lookupCache = dao.getAllLookupResultsSync(),
                settings = settings.value
            )
            onComplete(Gson().toJson(container))
        }
    }

    fun importNumbers(uri: Uri, onComplete: () -> Unit = {}) {
        viewModelScope.launch {
            try {
                getApplication<Application>().contentResolver.openInputStream(uri)?.use { stream ->
                    val text = Scanner(stream).useDelimiter("\\A").let { if (it.hasNext()) it.next() else "" }
                    if (text.trim().startsWith("{") && text.contains("lookupCache")) {
                        handleFullBackupRestore(text)
                        _uiEvent.emit(CallGuardUiEvent.ShowMessage("Call Guard backup restored"))
                    } else if (text.isNotBlank()) {
                        handleBulkProcessing(text, true)
                        _uiEvent.emit(CallGuardUiEvent.ShowMessage("Numbers imported to Blacklist"))
                    }
                }
            } catch (e: Exception) {
                _uiEvent.emit(CallGuardUiEvent.ShowMessage("Import failed: ${e.message}"))
            }
            onComplete()
        }
    }

    fun pasteNumbers(text: String, toBlacklist: Boolean, onComplete: () -> Unit = {}) {
        viewModelScope.launch {
            handleBulkProcessing(text, toBlacklist)
            _uiEvent.emit(
                CallGuardUiEvent.ShowMessage(
                    if (toBlacklist) "Imported list to Blacklist" else "Imported list to Whitelist"
                )
            )
            onComplete()
        }
    }

    private suspend fun handleFullBackupRestore(json: String) {
        val container = Gson().fromJson(json, BackupContainer::class.java)

        container.blacklist.forEach { dao.insertBlacklistEntry(it) }
        container.whitelist.forEach { dao.insertWhitelistEntry(it) }
        container.callLogs.forEach { dao.insertCallLogEntry(it) }
        container.blockedCalls.forEach { dao.insertBlockedCall(it) }
        container.prefixBlocks.forEach { dao.insertPrefixBlock(it) }
        container.lookupCache.forEach { dao.insertLookupResult(it) }

        container.settings?.let { s ->
            settingsRepo.restoreAllSettings(s)
            if (s.autoLocalBackupEnabled) {
                scheduleDailyLocalBackup()
            } else {
                cancelDailyLocalBackup()
            }
        }
    }

    private suspend fun handleBulkProcessing(text: String, toBlacklist: Boolean) {
        text.split("\n").filter { it.isNotBlank() }.forEach { line ->
            val parts = if (line.contains(":")) line.split(":", limit = 2) else listOf(line)
            val label = if (parts.size == 2) parts[0].trim() else null
            val numberPart = if (parts.size == 2) parts[1].trim() else parts[0].trim()
            val normalized = PhoneHelper.normalizeToE164(numberPart)
            if (normalized.isNotBlank()) {
                if (toBlacklist) dao.insertBlacklistEntry(BlacklistEntry(pattern = normalized, label = label ?: "Imported"))
                else dao.insertWhitelistEntry(WhitelistEntry(number = normalized, label = label ?: "Imported"))
            }
        }
    }

    private fun scheduleMonthlySpamSync() {
        val workRequest = PeriodicWorkRequestBuilder<SpamSyncWorker>(
            30, TimeUnit.DAYS
        ).addTag("CALL_GUARD_MONTHLY_SPAM_SYNC").build()
        WorkManager.getInstance(getApplication()).enqueueUniquePeriodicWork(
            MONTHLY_SPAM_SYNC_WORK,
            ExistingPeriodicWorkPolicy.KEEP,
            workRequest
        )
    }
}
