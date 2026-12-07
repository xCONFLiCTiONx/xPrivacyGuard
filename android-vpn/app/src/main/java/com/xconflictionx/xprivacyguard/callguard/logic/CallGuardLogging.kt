package com.xconflictionx.xprivacyguard.callguard.logic

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.asStateFlow
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

sealed class BlockResult {
    data class Allow(val isContact: Boolean) : BlockResult()
    data class Block(val reason: String, val isContact: Boolean) : BlockResult()
}

enum class CallGuardLogLevel {
    INFO, WARN, ERROR
}

data class CallGuardConsoleEntry(
    val timestamp: Long = System.currentTimeMillis(),
    val tag: String,
    val message: String,
    val level: CallGuardLogLevel = CallGuardLogLevel.INFO
) {
    val formattedTime: String
        get() = SimpleDateFormat("HH:mm:ss.SSS", Locale.getDefault()).format(Date(timestamp))
}

object CallGuardConsoleLogger {
    private val _logs = MutableStateFlow<List<CallGuardConsoleEntry>>(emptyList())
    val logs = _logs.asStateFlow()

    fun log(tag: String, message: String, level: CallGuardLogLevel = CallGuardLogLevel.INFO) {
        val current = _logs.value.toMutableList()
        current.add(CallGuardConsoleEntry(System.currentTimeMillis(), tag, message, level))
        if (current.size > 200) current.removeAt(0)
        _logs.value = current
    }

    fun clear() {
        _logs.value = emptyList()
    }
}
