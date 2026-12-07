package com.xconflictionx.xprivacyguard.callguard.data.repository

import android.content.Context
import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.booleanPreferencesKey
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.intPreferencesKey
import androidx.datastore.preferences.core.longPreferencesKey
import androidx.datastore.preferences.core.stringSetPreferencesKey
import androidx.datastore.preferences.preferencesDataStore
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.map

private val Context.callGuardDataStore: DataStore<Preferences> by preferencesDataStore(name = "call_guard_settings")

data class CallGuardSettings(
    val isPaused: Boolean = false,
    val allowOnlyContacts: Boolean = false,
    val blockUnknown: Boolean = false,
    val blockInternational: Boolean = false,
    val firstRunSyncComplete: Boolean = false,
    val enabledDictionaries: Set<String> = emptySet(),
    val showContactsInHistory: Boolean = false,
    val lastSyncTime: Long = 0L,
    val lastMaintenanceTime: Long = 0L,
    val autoMaintenanceEnabled: Boolean = false,
    val cacheAgeDays: Int = 30,
    val autoLocalBackupEnabled: Boolean = true,
    val lastLocalBackupTime: Long = 0L,
    val whitelistEnabled: Boolean = false,
    val blacklistEnabled: Boolean = false,
    val debugEnabled: Boolean = false
)

class CallGuardSettingsRepository(private val context: Context) {

    private object PreferencesKeys {
        val IS_PAUSED = booleanPreferencesKey("is_paused")
        val ALLOW_ONLY_CONTACTS = booleanPreferencesKey("allow_only_contacts")
        val BLOCK_UNKNOWN = booleanPreferencesKey("block_unknown")
        val BLOCK_INTERNATIONAL = booleanPreferencesKey("block_international")
        val FIRST_RUN_SYNC_COMPLETE = booleanPreferencesKey("first_run_sync_complete")
        val ENABLED_DICTIONARIES = stringSetPreferencesKey("enabled_dictionaries")
        val SHOW_CONTACTS_IN_HISTORY = booleanPreferencesKey("show_contacts_in_history")
        val LAST_SYNC_TIME = longPreferencesKey("last_sync_time")
        val LAST_MAINTENANCE_TIME = longPreferencesKey("last_maintenance_time")
        val AUTO_MAINTENANCE_ENABLED = booleanPreferencesKey("auto_maintenance_enabled")
        val CACHE_AGE_DAYS = intPreferencesKey("cache_age_days")
        val AUTO_LOCAL_BACKUP_ENABLED = booleanPreferencesKey("auto_local_backup_enabled")
        val LAST_LOCAL_BACKUP_TIME = longPreferencesKey("last_local_backup_time")
        val WHITELIST_ENABLED = booleanPreferencesKey("whitelist_enabled")
        val BLACKLIST_ENABLED = booleanPreferencesKey("blacklist_enabled")
        val DEBUG_ENABLED = booleanPreferencesKey("debug_enabled")
    }

    val settingsFlow: Flow<CallGuardSettings> = context.callGuardDataStore.data.map { preferences ->
        CallGuardSettings(
            isPaused = preferences[PreferencesKeys.IS_PAUSED] ?: false,
            allowOnlyContacts = preferences[PreferencesKeys.ALLOW_ONLY_CONTACTS] ?: false,
            blockUnknown = preferences[PreferencesKeys.BLOCK_UNKNOWN] ?: false,
            blockInternational = preferences[PreferencesKeys.BLOCK_INTERNATIONAL] ?: false,
            firstRunSyncComplete = preferences[PreferencesKeys.FIRST_RUN_SYNC_COMPLETE] ?: false,
            enabledDictionaries = preferences[PreferencesKeys.ENABLED_DICTIONARIES] ?: emptySet(),
            showContactsInHistory = preferences[PreferencesKeys.SHOW_CONTACTS_IN_HISTORY] ?: false,
            lastSyncTime = preferences[PreferencesKeys.LAST_SYNC_TIME] ?: 0L,
            lastMaintenanceTime = preferences[PreferencesKeys.LAST_MAINTENANCE_TIME] ?: 0L,
            autoMaintenanceEnabled = preferences[PreferencesKeys.AUTO_MAINTENANCE_ENABLED] ?: false,
            cacheAgeDays = preferences[PreferencesKeys.CACHE_AGE_DAYS] ?: 30,
            autoLocalBackupEnabled = preferences[PreferencesKeys.AUTO_LOCAL_BACKUP_ENABLED] ?: true,
            lastLocalBackupTime = preferences[PreferencesKeys.LAST_LOCAL_BACKUP_TIME] ?: 0L,
            whitelistEnabled = preferences[PreferencesKeys.WHITELIST_ENABLED] ?: false,
            blacklistEnabled = preferences[PreferencesKeys.BLACKLIST_ENABLED] ?: false,
            debugEnabled = preferences[PreferencesKeys.DEBUG_ENABLED] ?: false
        )
    }

    suspend fun updateIsPaused(paused: Boolean) {
        context.callGuardDataStore.edit { it[PreferencesKeys.IS_PAUSED] = paused }
    }

    suspend fun updateAllowOnlyContacts(allow: Boolean) {
        context.callGuardDataStore.edit { it[PreferencesKeys.ALLOW_ONLY_CONTACTS] = allow }
    }

    suspend fun updateBlockUnknown(block: Boolean) {
        context.callGuardDataStore.edit { it[PreferencesKeys.BLOCK_UNKNOWN] = block }
    }

    suspend fun updateBlockInternational(block: Boolean) {
        context.callGuardDataStore.edit { it[PreferencesKeys.BLOCK_INTERNATIONAL] = block }
    }

    suspend fun setFirstRunSyncComplete(complete: Boolean) {
        context.callGuardDataStore.edit { it[PreferencesKeys.FIRST_RUN_SYNC_COMPLETE] = complete }
    }

    suspend fun updateEnabledDictionaries(dictionaries: Set<String>) {
        context.callGuardDataStore.edit { it[PreferencesKeys.ENABLED_DICTIONARIES] = dictionaries }
    }

    suspend fun updateShowContactsInHistory(show: Boolean) {
        context.callGuardDataStore.edit { it[PreferencesKeys.SHOW_CONTACTS_IN_HISTORY] = show }
    }

    suspend fun updateLastSyncTime(time: Long) {
        context.callGuardDataStore.edit { it[PreferencesKeys.LAST_SYNC_TIME] = time }
    }

    suspend fun updateAutoLocalBackupEnabled(enabled: Boolean) {
        context.callGuardDataStore.edit { it[PreferencesKeys.AUTO_LOCAL_BACKUP_ENABLED] = enabled }
    }

    suspend fun updateLastLocalBackupTime(time: Long) {
        context.callGuardDataStore.edit { it[PreferencesKeys.LAST_LOCAL_BACKUP_TIME] = time }
    }

    suspend fun updateWhitelistEnabled(enabled: Boolean) {
        context.callGuardDataStore.edit { it[PreferencesKeys.WHITELIST_ENABLED] = enabled }
    }

    suspend fun updateBlacklistEnabled(enabled: Boolean) {
        context.callGuardDataStore.edit { it[PreferencesKeys.BLACKLIST_ENABLED] = enabled }
    }

    suspend fun updateDebugEnabled(enabled: Boolean) {
        context.callGuardDataStore.edit { it[PreferencesKeys.DEBUG_ENABLED] = enabled }
    }

    suspend fun restoreAllSettings(s: CallGuardSettings) {
        context.callGuardDataStore.edit {
            it[PreferencesKeys.IS_PAUSED] = s.isPaused
            it[PreferencesKeys.ALLOW_ONLY_CONTACTS] = s.allowOnlyContacts
            it[PreferencesKeys.BLOCK_UNKNOWN] = s.blockUnknown
            it[PreferencesKeys.BLOCK_INTERNATIONAL] = s.blockInternational
            it[PreferencesKeys.ENABLED_DICTIONARIES] = s.enabledDictionaries
            it[PreferencesKeys.SHOW_CONTACTS_IN_HISTORY] = s.showContactsInHistory
            it[PreferencesKeys.AUTO_MAINTENANCE_ENABLED] = s.autoMaintenanceEnabled
            it[PreferencesKeys.CACHE_AGE_DAYS] = s.cacheAgeDays
            it[PreferencesKeys.AUTO_LOCAL_BACKUP_ENABLED] = s.autoLocalBackupEnabled
            it[PreferencesKeys.WHITELIST_ENABLED] = s.whitelistEnabled
            it[PreferencesKeys.BLACKLIST_ENABLED] = s.blacklistEnabled
            it[PreferencesKeys.DEBUG_ENABLED] = s.debugEnabled
        }
    }
}
