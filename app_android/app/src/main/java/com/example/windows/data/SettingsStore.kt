package com.example.windows.data

import android.content.Context
import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.booleanPreferencesKey
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.emptyPreferences
import androidx.datastore.preferences.core.floatPreferencesKey
import androidx.datastore.preferences.core.intPreferencesKey
import androidx.datastore.preferences.core.stringPreferencesKey
import androidx.datastore.preferences.preferencesDataStore
import com.example.windows.model.ConnectionSettings
import com.example.windows.model.SavedComputerProfile
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.catch
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import java.io.IOException
import java.util.UUID

private val Context.pcControlDataStore: DataStore<Preferences> by preferencesDataStore(
    name = "pc_control_hub_settings"
)

class SettingsStore(private val context: Context) {

    private val json = Json {
        ignoreUnknownKeys = true
        encodeDefaults = true
    }

    private object Keys {
        val DEVICE_ID = stringPreferencesKey("device_id")
        val SERVER_IP = stringPreferencesKey("server_ip")
        val SERVER_PORT = intPreferencesKey("server_port")
        val AUTH_TOKEN = stringPreferencesKey("auth_token")
        val USE_TLS = booleanPreferencesKey("use_tls")
        val CERT_FINGERPRINT = stringPreferencesKey("cert_fingerprint")
        val TRACKPAD_SENSITIVITY = floatPreferencesKey("trackpad_sensitivity")
        val BIOMETRIC_LOCK = booleanPreferencesKey("biometric_lock_enabled")
        val HARDWARE_VOLUME_CONTROL = booleanPreferencesKey("hardware_volume_control_enabled")
        val SAVED_PROFILES_JSON = stringPreferencesKey("saved_profiles_json")
    }

    val settingsFlow: Flow<ConnectionSettings> = context.pcControlDataStore.data
        .catch { exception ->
            if (exception is IOException) {
                emit(emptyPreferences())
            } else {
                throw exception
            }
        }
        .map { prefs ->
            val rawProfiles = prefs[Keys.SAVED_PROFILES_JSON].orEmpty()
            val profiles = if (rawProfiles.isNotBlank()) {
                runCatching { json.decodeFromString<List<SavedComputerProfile>>(rawProfiles) }
                    .getOrDefault(emptyList())
            } else {
                emptyList()
            }

            val storedToken = prefs[Keys.AUTH_TOKEN].orEmpty()
            val cleanToken = if (storedToken == "pccontrol-s21-secret-2026") "" else storedToken

            ConnectionSettings(
                deviceId = prefs[Keys.DEVICE_ID].orEmpty(),
                serverIp = prefs[Keys.SERVER_IP] ?: "",
                serverPort = (prefs[Keys.SERVER_PORT] ?: 5050).coerceIn(1, 65535),
                authToken = cleanToken,
                useTls = prefs[Keys.USE_TLS] ?: true,
                certFingerprint = prefs[Keys.CERT_FINGERPRINT].orEmpty(),
                trackpadSensitivity = (prefs[Keys.TRACKPAD_SENSITIVITY] ?: 1.8f).coerceIn(0.5f, 4.5f),
                biometricLockEnabled = prefs[Keys.BIOMETRIC_LOCK] ?: false,
                hardwareVolumeControlEnabled = prefs[Keys.HARDWARE_VOLUME_CONTROL] ?: true,
                savedProfiles = profiles
            )
        }

    suspend fun getOrCreateDeviceId(): String {
        val current = settingsFlow.first().deviceId
        if (current.isNotBlank()) return current

        val generated = UUID.randomUUID().toString()
        context.pcControlDataStore.edit { prefs ->
            val existing = prefs[Keys.DEVICE_ID]
            if (existing.isNullOrBlank()) {
                prefs[Keys.DEVICE_ID] = generated
            }
        }
        return settingsFlow.first().deviceId.ifBlank { generated }
    }

    suspend fun readSnapshot(): ConnectionSettings = settingsFlow.first()

    suspend fun saveConnectionSettings(
        ip: String,
        port: Int,
        token: String,
        useTls: Boolean,
        certFingerprint: String,
        sensitivity: Float,
        profileName: String? = null
    ) {
        val cleanIp = ip.trim()
        val cleanPort = port.coerceIn(1, 65535)
        val cleanToken = token.trim()
        val cleanFp = certFingerprint.replace(":", "").trim().uppercase()
        val cleanName = profileName?.trim().orEmpty()

        context.pcControlDataStore.edit { prefs ->
            if (prefs[Keys.DEVICE_ID].isNullOrBlank()) {
                prefs[Keys.DEVICE_ID] = UUID.randomUUID().toString()
            }
            prefs[Keys.SERVER_IP] = cleanIp
            prefs[Keys.SERVER_PORT] = cleanPort
            prefs[Keys.AUTH_TOKEN] = cleanToken
            prefs[Keys.USE_TLS] = useTls
            prefs[Keys.CERT_FINGERPRINT] = cleanFp
            prefs[Keys.TRACKPAD_SENSITIVITY] = sensitivity.coerceIn(0.5f, 4.5f)

            if (cleanName.isNotEmpty() && cleanIp.isNotEmpty()) {
                val existing = prefs[Keys.SAVED_PROFILES_JSON].orEmpty().let { raw ->
                    if (raw.isNotBlank()) {
                        runCatching { json.decodeFromString<List<SavedComputerProfile>>(raw) }
                            .getOrDefault(emptyList())
                    } else {
                        emptyList()
                    }
                }.toMutableList()

                val updatedItem = SavedComputerProfile(
                    name = cleanName,
                    ip = cleanIp,
                    port = cleanPort,
                    token = cleanToken,
                    useTls = useTls,
                    certFingerprint = cleanFp
                )

                val idx = existing.indexOfFirst {
                    it.name.equals(cleanName, ignoreCase = true) ||
                        (it.ip == cleanIp && it.port == cleanPort)
                }
                if (idx >= 0) {
                    existing[idx] = updatedItem
                } else {
                    existing.add(updatedItem)
                }
                prefs[Keys.SAVED_PROFILES_JSON] = json.encodeToString(existing)
            }
        }
    }

    suspend fun updatePinnedFingerprint(fingerprint: String) {
        val cleanFp = fingerprint.replace(":", "").trim().uppercase()
        if (cleanFp.isEmpty()) return
        context.pcControlDataStore.edit { prefs ->
            prefs[Keys.CERT_FINGERPRINT] = cleanFp
        }
    }

    suspend fun setBiometricLockEnabled(enabled: Boolean) {
        context.pcControlDataStore.edit { prefs ->
            prefs[Keys.BIOMETRIC_LOCK] = enabled
        }
    }

    suspend fun setHardwareVolumeControlEnabled(enabled: Boolean) {
        context.pcControlDataStore.edit { prefs ->
            prefs[Keys.HARDWARE_VOLUME_CONTROL] = enabled
        }
    }

    suspend fun deleteSavedProfile(profile: SavedComputerProfile) {
        context.pcControlDataStore.edit { prefs ->
            val raw = prefs[Keys.SAVED_PROFILES_JSON].orEmpty()
            if (raw.isNotBlank()) {
                val list = runCatching { json.decodeFromString<List<SavedComputerProfile>>(raw) }
                    .getOrDefault(emptyList())
                    .filterNot {
                        it.name.equals(profile.name, ignoreCase = true) && it.ip == profile.ip
                    }
                prefs[Keys.SAVED_PROFILES_JSON] = json.encodeToString(list)
            }
        }
    }

    suspend fun saveSensitivity(sensitivity: Float) {
        context.pcControlDataStore.edit { prefs ->
            prefs[Keys.TRACKPAD_SENSITIVITY] = sensitivity.coerceIn(0.5f, 4.5f)
        }
    }
}
