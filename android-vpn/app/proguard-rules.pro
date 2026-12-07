-keep class org.bouncycastle.** { *; }
-dontwarn org.bouncycastle.**
-keep class com.xconflictionx.xprivacyguard.** { *; }
-dontwarn java.lang.invoke.StringConcatFactory

# Gson & Room serialization safety for Call Guard Shield
-keepattributes Signature
-keepattributes *Annotation*
-keep class com.google.gson.reflect.TypeToken { *; }
-keep class * extends com.google.gson.reflect.TypeToken
-keep class com.xconflictionx.xprivacyguard.callguard.data.** { *; }
