package com.xconflictionx.xprivacyguard.callguard.data.entity

import androidx.room.Embedded
import androidx.room.Entity
import androidx.room.Index
import androidx.room.PrimaryKey
import androidx.room.Relation
import androidx.room.TypeConverter
import com.google.gson.Gson
import com.google.gson.reflect.TypeToken
import com.xconflictionx.xprivacyguard.callguard.data.repository.CallGuardSettings

@Entity(tableName = "blacklist")
data class BlacklistEntry(
    @PrimaryKey val pattern: String,
    val label: String? = null,
    val source: String = "manual"
)

@Entity(tableName = "whitelist")
data class WhitelistEntry(
    @PrimaryKey val number: String,
    val label: String? = null
)

@Entity(tableName = "blocked_calls")
data class BlockedCall(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val number: String,
    val timestamp: Long = System.currentTimeMillis(),
    val reason: String,
    val callerName: String? = null,
    val callerInfo: String? = null
)

@Entity(tableName = "call_log")
data class CallLogEntry(
    @PrimaryKey(autoGenerate = true) val id: Long = 0L,
    val number: String,
    val timestamp: Long = System.currentTimeMillis(),
    val isBlocked: Boolean,
    val reason: String? = null,
    val isContact: Boolean,
    val callerId: String? = null,
    val callerName: String? = null,
    val ownerName: String? = null,
    val companyName: String? = null,
    val callerInfo: String? = null
)

@Entity(tableName = "prefix_blocks")
data class PrefixBlock(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val prefix: String
)

@Entity(
    tableName = "global_spam",
    indices = [Index(value = ["pattern"])]
)
data class GlobalSpamEntry(
    @PrimaryKey(autoGenerate = true) val id: Long = 0,
    val pattern: String,
    val label: String,
    val dictionaryId: String
)

@Entity(tableName = "phone_lookup_cache")
data class PhoneLookupResult(
    @PrimaryKey val phoneNumber: String,
    val ownerName: String? = null,
    val companyName: String? = null,
    val category: String? = "Unknown",
    val accuracy: Int = 0,
    val spam: Boolean = false,
    val scam: Boolean = false,
    val debtCollector: Boolean = false,
    val telemarketer: Boolean = false,
    val summary: String? = null,
    val evidence: List<String>? = emptyList(),
    val sources: List<String>? = emptyList(),
    val manualLabel: String? = null,
    val lastVerified: String? = null,
    val lookupDate: Long = System.currentTimeMillis(),
    val isCached: Boolean = false
)

class CallGuardConverters {
    @TypeConverter
    fun fromStringList(value: List<String>?): String {
        return Gson().toJson(value ?: emptyList<String>())
    }

    @TypeConverter
    fun toStringList(value: String?): List<String> {
        if (value == null) return emptyList()
        val listType = object : TypeToken<List<String>>() {}.type
        return try {
            Gson().fromJson(value, listType)
        } catch (_: Exception) {
            emptyList()
        }
    }
}

data class RawGroupedLog(
    val number: String,
    val count: Int,
    val lastTimestamp: Long,
    val csvTimestamps: String,
    val isBlocked: Boolean
)

data class GroupedEnrichedCallLog(
    val number: String,
    val label: String?,
    val count: Int,
    val lastTimestamp: Long,
    val allTimestamps: List<Long>,
    val headline: String,
    val formattedInfo: String?,
    val isBlocked: Boolean,
    val isContact: Boolean,
    val isInBlacklist: Boolean,
    val isPrefixMatch: Boolean,
    val isGlobalSpamMatch: Boolean,
    val isInWhitelist: Boolean,
    val intel: PhoneLookupResult?
)

interface EnrichedEntity {
    val number: String
    val label: String?
    val intel: PhoneLookupResult?

    val headline: String
        get() = intel?.manualLabel
            ?: label
            ?: intel?.companyName
            ?: intel?.ownerName
            ?: when {
                intel?.scam == true -> "Confirmed Scam"
                intel?.spam == true -> "Potential Spam"
                intel?.debtCollector == true -> "Debt Collector"
                intel?.telemarketer == true -> "Telemarketer"
                else -> number
            }

    val formattedInfo: String?
        get() = intel?.let { res ->
            buildString {
                append("Risk: ${if (res.scam) "HIGH" else if (res.spam) "MEDIUM" else "LOW"} • ")
                append("Accuracy: ${res.accuracy}% • ")
                append(res.summary?.take(60) ?: "")
            }
        }
}

data class EnrichedCallLog(
    @Embedded val log: CallLogEntry,
    @Relation(
        parentColumn = "number",
        entityColumn = "phoneNumber"
    )
    override val intel: PhoneLookupResult?
) : EnrichedEntity {
    override val number: String get() = log.number
    override val label: String? get() = log.callerName
}

data class EnrichedBlacklist(
    @Embedded val entry: BlacklistEntry,
    @Relation(
        parentColumn = "pattern",
        entityColumn = "phoneNumber"
    )
    override val intel: PhoneLookupResult?
) : EnrichedEntity {
    override val number: String get() = entry.pattern
    override val label: String? get() = entry.label
}

data class EnrichedWhitelist(
    @Embedded val entry: WhitelistEntry,
    @Relation(
        parentColumn = "number",
        entityColumn = "phoneNumber"
    )
    override val intel: PhoneLookupResult?
) : EnrichedEntity {
    override val number: String get() = entry.number
    override val label: String? get() = entry.label
}

/**
 * Backup container compatible with Call Guard Shield .bak JSON backups.
 */
data class BackupContainer(
    val blacklist: List<BlacklistEntry> = emptyList(),
    val whitelist: List<WhitelistEntry> = emptyList(),
    val callLogs: List<CallLogEntry> = emptyList(),
    val blockedCalls: List<BlockedCall> = emptyList(),
    val prefixBlocks: List<PrefixBlock> = emptyList(),
    val lookupCache: List<PhoneLookupResult> = emptyList(),
    val settings: CallGuardSettings? = null,
    val exportDate: Long = System.currentTimeMillis(),
    val version: Int = 2
)
