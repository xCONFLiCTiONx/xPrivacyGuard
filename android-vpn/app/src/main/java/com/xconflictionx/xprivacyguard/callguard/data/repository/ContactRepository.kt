package com.xconflictionx.xprivacyguard.callguard.data.repository

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.provider.ContactsContract

data class ContactDetails(
    val name: String,
    val photoUri: Uri? = null,
    val lookupKey: String? = null,
    val phoneNumber: String? = null
)

class ContactRepository(private val context: Context) {

    fun getContactDetails(phoneNumber: String): ContactDetails? {
        if (phoneNumber.isBlank() || phoneNumber.length < 3 || phoneNumber == "Unknown") {
            return null
        }

        return try {
            val uri = Uri.withAppendedPath(
                ContactsContract.PhoneLookup.CONTENT_FILTER_URI,
                Uri.encode(phoneNumber)
            )

            val projection = arrayOf(
                ContactsContract.PhoneLookup.DISPLAY_NAME,
                ContactsContract.PhoneLookup.PHOTO_THUMBNAIL_URI,
                ContactsContract.PhoneLookup.LOOKUP_KEY
            )

            context.contentResolver.query(uri, projection, null, null, null)?.use { cursor ->
                if (cursor.moveToFirst()) {
                    val name = cursor.getString(cursor.getColumnIndexOrThrow(ContactsContract.PhoneLookup.DISPLAY_NAME))
                    val photoStr = cursor.getString(cursor.getColumnIndexOrThrow(ContactsContract.PhoneLookup.PHOTO_THUMBNAIL_URI))
                    val lookupKey = cursor.getString(cursor.getColumnIndexOrThrow(ContactsContract.PhoneLookup.LOOKUP_KEY))

                    ContactDetails(
                        name = name,
                        photoUri = photoStr?.let { Uri.parse(it) },
                        lookupKey = lookupKey,
                        phoneNumber = phoneNumber
                    )
                } else null
            }
        } catch (_: Exception) {
            null
        }
    }

    fun getAddContactIntent(phoneNumber: String, name: String? = null): Intent {
        return Intent(Intent.ACTION_INSERT).apply {
            type = ContactsContract.Contacts.CONTENT_TYPE
            putExtra(ContactsContract.Intents.Insert.PHONE, phoneNumber)
            name?.let { putExtra(ContactsContract.Intents.Insert.NAME, it) }
        }
    }
}
