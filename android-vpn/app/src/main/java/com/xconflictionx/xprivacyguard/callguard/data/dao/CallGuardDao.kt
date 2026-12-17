package com.xconflictionx.xprivacyguard.callguard.data.dao

import androidx.room.Dao
import androidx.room.Delete
import androidx.room.Insert
import androidx.room.OnConflictStrategy
import androidx.room.Query
import androidx.room.Transaction
import com.xconflictionx.xprivacyguard.callguard.data.entity.BlacklistEntry
import com.xconflictionx.xprivacyguard.callguard.data.entity.BlockedCall
import com.xconflictionx.xprivacyguard.callguard.data.entity.CallLogEntry
import com.xconflictionx.xprivacyguard.callguard.data.entity.EnrichedBlacklist
import com.xconflictionx.xprivacyguard.callguard.data.entity.EnrichedCallLog
import com.xconflictionx.xprivacyguard.callguard.data.entity.EnrichedWhitelist
import com.xconflictionx.xprivacyguard.callguard.data.entity.GlobalSpamEntry
import com.xconflictionx.xprivacyguard.callguard.data.entity.PhoneLookupResult
import com.xconflictionx.xprivacyguard.callguard.data.entity.PrefixBlock
import com.xconflictionx.xprivacyguard.callguard.data.entity.RawGroupedLog
import com.xconflictionx.xprivacyguard.callguard.data.entity.WhitelistEntry
import kotlinx.coroutines.flow.Flow

@Dao
interface CallGuardDao {
    // Blocked Calls
    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun insertBlockedCall(call: BlockedCall)

    @Query("DELETE FROM call_log")
    suspend fun clearCallLogs()

    @Query("SELECT * FROM blocked_calls ORDER BY timestamp DESC")
    fun getAllBlockedCalls(): Flow<List<BlockedCall>>

    @Query("SELECT * FROM blocked_calls")
    suspend fun getAllBlockedCallsSync(): List<BlockedCall>

    @Delete
    suspend fun deleteBlockedCall(call: BlockedCall)

    @Query("DELETE FROM blocked_calls")
    suspend fun deleteAllBlockedCalls()

    // Blacklist
    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun insertBlacklistEntry(entry: BlacklistEntry)

    @Transaction
    @Query("SELECT * FROM blacklist")
    fun getEnrichedBlacklist(): Flow<List<EnrichedBlacklist>>

    @Query("SELECT * FROM blacklist")
    fun getBlacklist(): Flow<List<BlacklistEntry>>

    @Query("SELECT * FROM blacklist")
    suspend fun getBlacklistSync(): List<BlacklistEntry>

    @Delete
    suspend fun deleteBlacklistEntry(entry: BlacklistEntry)

    @Query("SELECT * FROM blacklist WHERE pattern = :pattern LIMIT 1")
    suspend fun findBlacklistByPattern(pattern: String): BlacklistEntry?

    @Query("DELETE FROM blacklist WHERE pattern = :pattern")
    suspend fun deleteBlacklistByPattern(pattern: String)

    @Query("DELETE FROM blacklist WHERE source = :source")
    suspend fun deleteBlacklistBySource(source: String)

    @Query("DELETE FROM blacklist")
    suspend fun deleteAllBlacklist()

    // Whitelist
    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun insertWhitelistEntry(entry: WhitelistEntry)

    @Transaction
    @Query("SELECT * FROM whitelist")
    fun getEnrichedWhitelist(): Flow<List<EnrichedWhitelist>>

    @Query("SELECT * FROM whitelist")
    fun getWhitelist(): Flow<List<WhitelistEntry>>

    @Query("SELECT * FROM whitelist")
    suspend fun getWhitelistSync(): List<WhitelistEntry>

    @Query("SELECT * FROM whitelist WHERE number = :number LIMIT 1")
    suspend fun findWhitelistByNumber(number: String): WhitelistEntry?

    @Query("DELETE FROM whitelist WHERE number = :number")
    suspend fun deleteWhitelistByNumber(number: String)

    @Delete
    suspend fun deleteWhitelistEntry(entry: WhitelistEntry)

    @Query("DELETE FROM whitelist")
    suspend fun deleteAllWhitelist()

    // Prefix Blocks
    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun insertPrefixBlock(block: PrefixBlock)

    @Query("SELECT * FROM prefix_blocks")
    fun getPrefixBlocks(): Flow<List<PrefixBlock>>

    @Query("SELECT * FROM prefix_blocks")
    suspend fun getPrefixBlocksSync(): List<PrefixBlock>

    @Delete
    suspend fun deletePrefixBlock(block: PrefixBlock)

    @Query("DELETE FROM prefix_blocks")
    suspend fun deleteAllPrefixBlocks()

    @Transaction
    suspend fun replaceAllFromBackup(
        blacklist: List<BlacklistEntry>,
        whitelist: List<WhitelistEntry>,
        callLogs: List<CallLogEntry>,
        blockedCalls: List<BlockedCall>,
        prefixBlocks: List<PrefixBlock>,
        lookupCache: List<PhoneLookupResult>
    ) {
        deleteAllBlacklist()
        deleteAllWhitelist()
        deleteAllCallLogs()
        deleteAllBlockedCalls()
        deleteAllPrefixBlocks()
        clearLookupCache()

        blacklist.forEach { insertBlacklistEntry(it) }
        whitelist.forEach { insertWhitelistEntry(it) }
        callLogs.forEach { insertCallLogEntry(it) }
        blockedCalls.forEach { insertBlockedCall(it) }
        prefixBlocks.forEach { insertPrefixBlock(it) }
        lookupCache.forEach { insertLookupResult(it) }
    }

    // Global Spam
    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun insertGlobalSpamEntry(entry: GlobalSpamEntry)

    @Query("SELECT * FROM global_spam")
    suspend fun getGlobalSpamSync(): List<GlobalSpamEntry>

    @Query("SELECT COUNT(*) FROM global_spam")
    fun getGlobalSpamCount(): Flow<Int>

    @Query("DELETE FROM global_spam WHERE dictionaryId = :id")
    suspend fun deleteGlobalSpamByDictionary(id: String)

    @Query("SELECT * FROM global_spam WHERE :incomingNumber LIKE pattern || '%' LIMIT 1")
    suspend fun findGlobalSpamByPattern(incomingNumber: String): GlobalSpamEntry?

    @Query("SELECT * FROM global_spam WHERE dictionaryId = :id")
    fun getGlobalSpamByDictionaryFlow(id: String): Flow<List<GlobalSpamEntry>>

    @Query("SELECT * FROM global_spam ORDER BY pattern ASC")
    fun getAllGlobalSpamEntries(): Flow<List<GlobalSpamEntry>>

    @Query("SELECT * FROM blacklist WHERE :incomingNumber LIKE pattern || '%' LIMIT 1")
    suspend fun findBlacklistMatch(incomingNumber: String): BlacklistEntry?

    @Query("SELECT * FROM whitelist WHERE number = :number LIMIT 1")
    suspend fun findWhitelistMatch(number: String): WhitelistEntry?

    // Call Log
    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun insertCallLogEntry(entry: CallLogEntry): Long

    @Transaction
    suspend fun insertAndTrimCallLog(entry: CallLogEntry) {
        insertCallLogEntry(entry)
        trimCallLog(100)
    }

    @Transaction
    @Query("SELECT * FROM call_log ORDER BY timestamp DESC")
    fun getAllEnrichedCallLogs(): Flow<List<EnrichedCallLog>>

    @Query("SELECT * FROM call_log ORDER BY timestamp DESC")
    fun getAllCallLogs(): Flow<List<CallLogEntry>>

    @Query("SELECT * FROM call_log")
    suspend fun getAllCallLogsSync(): List<CallLogEntry>

    @Query(
        "SELECT number, COUNT(*) as count, MAX(timestamp) as lastTimestamp, " +
            "GROUP_CONCAT(timestamp) as csvTimestamps, " +
            "(SELECT isBlocked FROM call_log WHERE number = main.number ORDER BY timestamp DESC LIMIT 1) as isBlocked " +
            "FROM call_log as main GROUP BY number ORDER BY lastTimestamp DESC"
    )
    fun getRawGroupedLogs(): Flow<List<RawGroupedLog>>

    @Query("SELECT COUNT(*) FROM call_log WHERE number = :number")
    suspend fun getCallLogCountSync(number: String): Int

    @Query("UPDATE call_log SET isBlocked = :blocked WHERE number = :number")
    suspend fun updateCallLogBlockedStatus(number: String, blocked: Boolean)

    @Query("DELETE FROM call_log WHERE id = :id")
    suspend fun deleteCallLogById(id: Long)

    @Delete
    suspend fun deleteCallLogEntry(entry: CallLogEntry)

    @Query("DELETE FROM call_log")
    suspend fun deleteAllCallLogs()

    @Query("DELETE FROM call_log WHERE number = :number")
    suspend fun deleteCallLogByNumber(number: String)

    @Query("DELETE FROM call_log WHERE id NOT IN (SELECT id FROM call_log ORDER BY timestamp DESC LIMIT :limit)")
    suspend fun trimCallLog(limit: Int)

    @Query("UPDATE call_log SET callerInfo = :info WHERE id = :id")
    suspend fun updateCallLogInfo(id: Long, info: String)

    @Query("UPDATE call_log SET callerName = :name, ownerName = :owner, companyName = :company, callerInfo = :info WHERE id = :id")
    suspend fun updateCallLogDetailed(id: Long, name: String, owner: String?, company: String?, info: String)

    @Query("UPDATE call_log SET callerName = :name, ownerName = :owner, companyName = :company, callerInfo = :info WHERE number = :number")
    suspend fun updateCallLogByNumber(number: String, name: String, owner: String?, company: String?, info: String)

    @Query("UPDATE blacklist SET label = :label WHERE pattern = :number")
    suspend fun updateBlacklistLabelByNumber(number: String, label: String)

    @Query("UPDATE whitelist SET label = :label WHERE number = :number")
    suspend fun updateWhitelistLabelByNumber(number: String, label: String)

    // Phone Lookup Cache
    @Insert(onConflict = OnConflictStrategy.REPLACE)
    suspend fun insertLookupResult(result: PhoneLookupResult)

    @Query("SELECT * FROM phone_lookup_cache WHERE phoneNumber = :number")
    suspend fun getLookupResult(number: String): PhoneLookupResult?

    @Query("DELETE FROM phone_lookup_cache WHERE phoneNumber = :number")
    suspend fun deleteLookupResult(number: String)

    @Query("SELECT * FROM phone_lookup_cache")
    fun getAllLookupResultsFlow(): Flow<List<PhoneLookupResult>>

    @Query("SELECT * FROM phone_lookup_cache")
    suspend fun getAllLookupResultsSync(): List<PhoneLookupResult>

    @Query("DELETE FROM phone_lookup_cache")
    suspend fun clearLookupCache()
}
