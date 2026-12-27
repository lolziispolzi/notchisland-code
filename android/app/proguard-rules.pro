# kotlinx.serialization: keep generated serializers.
-keepattributes *Annotation*, InnerClasses
-dontnote kotlinx.serialization.**
-keepclassmembers class kotlinx.serialization.json.** { *** Companion; }
-keep,includedescriptorclasses class io.github.notchisland.**$$serializer { *; }
-keepclassmembers class io.github.notchisland.** { *** Companion; }
-keepclasseswithmembers class io.github.notchisland.** { kotlinx.serialization.KSerializer serializer(...); }

# Anthropic SDK (Ask Claude, lyrics translation): Jackson reads its models by reflection.
-keep class com.anthropic.** { *; }
-keep class com.fasterxml.jackson.** { *; }
-keepattributes Signature, EnclosingMethod, RuntimeVisibleAnnotations, RuntimeVisibleParameterAnnotations
-dontwarn com.anthropic.**
-dontwarn com.fasterxml.jackson.**
-dontwarn kotlin.reflect.**
-dontwarn java.beans.**
-dontwarn org.slf4j.**
-dontwarn javax.annotation.**
-dontwarn org.conscrypt.**
-dontwarn org.bouncycastle.**
-dontwarn org.openjsse.**
# The SDK's JSON-schema helper (unused here) references Java reflection types Android lacks.
-dontwarn java.lang.reflect.AnnotatedType
-dontwarn java.lang.reflect.AnnotatedParameterizedType
-dontwarn java.lang.reflect.AnnotatedArrayType
-dontwarn java.lang.reflect.AnnotatedWildcardType
-dontwarn java.lang.reflect.AnnotatedTypeVariable
-dontwarn com.github.victools.**
-dontwarn com.fasterxml.classmate.**
-dontwarn com.google.errorprone.annotations.**
