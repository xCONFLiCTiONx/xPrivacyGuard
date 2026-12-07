package com.xconflictionx.xprivacyguard.callguard.logic

object PhoneHelper {
    /**
     * Normalizes a phone number to strict E.164 format (+CountryCodeDigits).
     * Primarily focuses on US (+1) but handles other countries if provided with +.
     */
    fun normalizeToE164(number: String?): String {
        if (number.isNullOrEmpty()) return ""

        // Check if this is an alphanumeric Sender ID (e.g., "GOOGLE", "BANK")
        if (number.any { it.isLetter() }) {
            return number.trim()
        }

        val clean = number.filter { it.isDigit() || it == '+' }

        return if (clean.startsWith("+")) {
            clean
        } else if (clean.length == 10) {
            "+1$clean"
        } else if (clean.length == 11 && clean.startsWith("1")) {
            "+$clean"
        } else {
            if (clean.isEmpty()) "" else if (clean.startsWith("+")) clean else "+$clean"
        }
    }

    fun cleanForStorage(pattern: String?): String {
        if (pattern.isNullOrEmpty()) return ""
        return pattern.filter { it.isDigit() || it == '+' || it == '*' }
    }

    fun isMatch(number: String, pattern: String): Boolean {
        val n = cleanForComparison(number)
        val p = cleanForComparison(pattern).removeSuffix("*").removeSuffix("%")
        if (n.isEmpty() || p.isEmpty()) return false
        return n.startsWith(p)
    }

    fun isExactMatch(number: String, pattern: String): Boolean {
        val n = cleanForComparison(number)
        val p = cleanForComparison(pattern).removeSuffix("*").removeSuffix("%")
        return n == p
    }

    private fun cleanForComparison(input: String): String {
        val digits = input.filter { it.isDigit() }
        return if (digits.startsWith("1") && digits.length >= 4) {
            digits.substring(1)
        } else {
            digits
        }
    }
}
