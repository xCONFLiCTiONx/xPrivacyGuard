package com.xconflictionx.xprivacyguard.callguard.data

import android.content.Context
import androidx.room.Database
import androidx.room.Room
import androidx.room.RoomDatabase
import androidx.room.TypeConverters
import com.xconflictionx.xprivacyguard.callguard.data.dao.CallGuardDao
import com.xconflictionx.xprivacyguard.callguard.data.entity.BlacklistEntry
import com.xconflictionx.xprivacyguard.callguard.data.entity.BlockedCall
import com.xconflictionx.xprivacyguard.callguard.data.entity.CallGuardConverters
import com.xconflictionx.xprivacyguard.callguard.data.entity.CallLogEntry
import com.xconflictionx.xprivacyguard.callguard.data.entity.GlobalSpamEntry
import com.xconflictionx.xprivacyguard.callguard.data.entity.PhoneLookupResult
import com.xconflictionx.xprivacyguard.callguard.data.entity.PrefixBlock
import com.xconflictionx.xprivacyguard.callguard.data.entity.WhitelistEntry

@Database(
    entities = [
        BlockedCall::class,
        BlacklistEntry::class,
        WhitelistEntry::class,
        CallLogEntry::class,
        PrefixBlock::class,
        GlobalSpamEntry::class,
        PhoneLookupResult::class
    ],
    version = 1,
    exportSchema = true
)
@TypeConverters(CallGuardConverters::class)
abstract class CallGuardDatabase : RoomDatabase() {
    abstract fun callGuardDao(): CallGuardDao

    companion object {
        @Volatile
        private var INSTANCE: CallGuardDatabase? = null

        fun getDatabase(context: Context): CallGuardDatabase {
            return INSTANCE ?: synchronized(this) {
                val instance = Room.databaseBuilder(
                    context.applicationContext,
                    CallGuardDatabase::class.java,
                    "call_guard_shield_database"
                ).build()
                INSTANCE = instance
                instance
            }
        }
    }
}
