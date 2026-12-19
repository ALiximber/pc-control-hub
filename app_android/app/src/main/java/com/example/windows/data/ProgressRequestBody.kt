package com.example.windows.data

import android.content.ContentResolver
import android.net.Uri
import okhttp3.MediaType
import okhttp3.MediaType.Companion.toMediaTypeOrNull
import okhttp3.RequestBody
import okio.BufferedSink
import java.io.IOException

class ProgressRequestBody(
    private val contentResolver: ContentResolver,
    private val uri: Uri,
    private val contentTypeString: String?,
    private val totalBytes: Long,
    private val onProgress: (fraction: Float) -> Unit
) : RequestBody() {

    override fun contentType(): MediaType? =
        (contentTypeString ?: "application/octet-stream").toMediaTypeOrNull()

    override fun contentLength(): Long = if (totalBytes > 0L) totalBytes else -1L

    @Throws(IOException::class)
    override fun writeTo(sink: BufferedSink) {
        val inputStream = contentResolver.openInputStream(uri)
            ?: throw IOException("No se pudo abrir el archivo seleccionado.")

        inputStream.use { stream ->
            val buffer = ByteArray(16 * 1024)
            var uploaded = 0L
            var lastReportedPercent = -1
            var read: Int

            onProgress(0f)

            while (stream.read(buffer).also { read = it } != -1) {
                sink.write(buffer, 0, read)
                uploaded += read

                if (totalBytes > 0L) {
                    val fraction = (uploaded.toFloat() / totalBytes.toFloat()).coerceIn(0f, 1f)
                    val percentInt = (fraction * 100f).toInt()
                    if (percentInt != lastReportedPercent) {
                        lastReportedPercent = percentInt
                        onProgress(fraction)
                    }
                }
            }

            sink.flush()
            onProgress(1f)
        }
    }
}
