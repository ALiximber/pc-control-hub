package com.example.windows.data

import okhttp3.OkHttpClient
import java.security.MessageDigest
import java.security.SecureRandom
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import java.util.concurrent.TimeUnit
import javax.net.ssl.HostnameVerifier
import javax.net.ssl.SSLContext
import javax.net.ssl.X509TrustManager

/**
 * Construye clientes OkHttp para LAN privada verificando criptográficamente el SHA-256
 * del certificado TLS autofirmado del servidor (Certificate Fingerprint Pinning + TOFU).
 */
object PinnedTlsClientFactory {

    fun normalizeFingerprint(raw: String): String =
        raw.replace(":", "").replace(" ", "").trim().uppercase()

    fun computeSha256Hex(cert: X509Certificate): String {
        val digest = MessageDigest.getInstance("SHA-256").digest(cert.encoded)
        val sb = StringBuilder(digest.size * 2)
        for (b in digest) {
            sb.append(String.format("%02X", b))
        }
        return sb.toString()
    }

    fun createClient(
        expectedSha256Fingerprint: String,
        connectTimeoutSeconds: Long,
        readTimeoutMillis: Long,
        writeTimeoutSeconds: Long = 300L,
        pingIntervalSeconds: Long = 0L,
        onTrustOnFirstUse: ((String) -> Unit)? = null
    ): OkHttpClient {
        val normalizedExpected = normalizeFingerprint(expectedSha256Fingerprint)

        val trustManager = object : X509TrustManager {
            override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?) = Unit

            override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?) {
                if (chain.isNullOrEmpty()) {
                    throw CertificateException("El servidor no presentó ningún certificado TLS.")
                }
                val leaf = chain[0]
                val actualFp = computeSha256Hex(leaf)

                if (normalizedExpected.isNotEmpty()) {
                    if (!actualFp.equals(normalizedExpected, ignoreCase = true)) {
                        throw CertificateException(
                            "Alerta de seguridad: La huella TLS del servidor no coincide con el equipo vinculado. Vuelve a escanear el código QR."
                        )
                    }
                } else {
                    onTrustOnFirstUse?.invoke(actualFp)
                }
            }

            override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
        }

        val sslContext = SSLContext.getInstance("TLS")
        sslContext.init(null, arrayOf(trustManager), SecureRandom())

        // Hostname verification is replaced by exact SHA-256 certificate fingerprint pinning on dynamic LAN IPs
        val lanHostnameVerifier = HostnameVerifier { _, session ->
            session.peerCertificates.isNotEmpty()
        }

        val builder = OkHttpClient.Builder()
            .sslSocketFactory(sslContext.socketFactory, trustManager)
            .hostnameVerifier(lanHostnameVerifier)
            .connectTimeout(connectTimeoutSeconds, TimeUnit.SECONDS)
            .readTimeout(readTimeoutMillis, TimeUnit.MILLISECONDS)
            .writeTimeout(writeTimeoutSeconds, TimeUnit.SECONDS)

        if (pingIntervalSeconds > 0L) {
            builder.pingInterval(pingIntervalSeconds, TimeUnit.SECONDS)
        }

        return builder.build()
    }
}
