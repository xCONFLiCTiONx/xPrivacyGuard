package com.xconflictionx.xprivacyguard.callguard.service

import android.telecom.Call
import android.telecom.CallScreeningService
import com.xconflictionx.xprivacyguard.callguard.data.CallGuardDatabase
import com.xconflictionx.xprivacyguard.callguard.data.entity.CallLogEntry
import com.xconflictionx.xprivacyguard.callguard.data.repository.CallGuardSettingsRepository
import com.xconflictionx.xprivacyguard.callguard.logic.BlockResult
import com.xconflictionx.xprivacyguard.callguard.logic.CallGuardConsoleLogger
import com.xconflictionx.xprivacyguard.callguard.logic.CallGuardEngine
import com.xconflictionx.xprivacyguard.callguard.logic.CallGuardLogLevel
import com.xconflictionx.xprivacyguard.callguard.logic.PhoneHelper
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch

class CallGuardShieldService : CallScreeningService() {

    private val serviceScope = CoroutineScope(Dispatchers.IO)

    private val db by lazy { CallGuardDatabase.getDatabase(applicationContext) }
    private val dao by lazy { db.callGuardDao() }
    private val settingsRepo by lazy { CallGuardSettingsRepository(applicationContext) }
    private val engine by lazy { CallGuardEngine(applicationContext, dao) }

    override fun onScreenCall(callDetails: Call.Details) {
        val phoneNumber = callDetails.handle?.schemeSpecificPart
        val systemName = callDetails.callerDisplayName

        serviceScope.launch {
            try {
                val settings = settingsRepo.settingsFlow.first()
                val result = engine.shouldBlock(phoneNumber, settings)

                val responseBuilder = CallResponse.Builder()

                val isBlocked = result is BlockResult.Block
                val reason = if (result is BlockResult.Block) result.reason else null
                val isContact = when (result) {
                    is BlockResult.Allow -> result.isContact
                    is BlockResult.Block -> result.isContact
                }

                val normalizedNumber = phoneNumber?.let { PhoneHelper.normalizeToE164(it) } ?: "Unknown"
                val logEntry = CallLogEntry(
                    number = normalizedNumber,
                    isBlocked = isBlocked,
                    reason = reason,
                    isContact = isContact,
                    callerId = systemName
                )

                dao.insertAndTrimCallLog(logEntry)

                if (settings.debugEnabled) {
                    CallGuardConsoleLogger.log(
                        "SCREEN",
                        if (isBlocked) "BLOCKED $normalizedNumber ($reason)" else "ALLOWED $normalizedNumber",
                        if (isBlocked) CallGuardLogLevel.WARN else CallGuardLogLevel.INFO
                    )
                }

                if (isBlocked) {
                    responseBuilder.apply {
                        setDisallowCall(true)
                        setRejectCall(true)
                        setSkipNotification(true)
                        setSkipCallLog(true)
                    }
                } else {
                    responseBuilder.apply {
                        setDisallowCall(false)
                        setRejectCall(false)
                        setSkipNotification(false)
                        setSkipCallLog(false)
                    }
                }

                respondToCall(callDetails, responseBuilder.build())
            } catch (e: Exception) {
                CallGuardConsoleLogger.log("SCREEN", "Error screening call: ${e.message}", CallGuardLogLevel.ERROR)
                respondToCall(callDetails, CallResponse.Builder().setDisallowCall(false).build())
            }
        }
    }
}
