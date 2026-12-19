package com.example.windows.ui.audio

import android.annotation.SuppressLint
import android.media.AudioFormat
import android.media.AudioRecord
import android.media.MediaRecorder
import android.media.audiofx.AcousticEchoCanceler
import android.media.audiofx.NoiseSuppressor
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlin.math.sqrt

/**
 * Captura el micrófono del teléfono a 48 kHz Mono 16-bit PCM con cancelación de eco
 * y supresión de ruido por hardware para enviarlo al PC por WebSocket (/ws/mic).
 */
class PhoneMicStreamer(
    private val scope: CoroutineScope
) {
    private val lock = Any()
    private var captureJob: Job? = null
    private var audioRecord: AudioRecord? = null
    private var echoCanceler: AcousticEchoCanceler? = null
    private var noiseSuppressor: NoiseSuppressor? = null

    @SuppressLint("MissingPermission")
    fun start(
        sampleRate: Int = 48000,
        onPcmChunk: (ByteArray) -> Unit,
        onLevelChanged: (Float) -> Unit
    ): Boolean {
        stop()

        val channelConfig = AudioFormat.CHANNEL_IN_MONO
        val encoding = AudioFormat.ENCODING_PCM_16BIT
        val minBuf = AudioRecord.getMinBufferSize(sampleRate, channelConfig, encoding)
        if (minBuf <= 0) return false

        // 20 ms chunk at 48 kHz mono 16-bit = 960 samples = 1920 bytes
        val chunkBytes = (sampleRate / 50) * 2
        val recordBufSize = maxOf(minBuf * 2, chunkBytes * 4)

        val record = try {
            AudioRecord(
                MediaRecorder.AudioSource.VOICE_COMMUNICATION,
                sampleRate,
                channelConfig,
                encoding,
                recordBufSize
            )
        } catch (_: Exception) {
            return false
        }

        if (record.state != AudioRecord.STATE_INITIALIZED) {
            runCatching { record.release() }
            return false
        }

        val sessionId = record.audioSessionId
        val aec = if (AcousticEchoCanceler.isAvailable()) {
            runCatching {
                AcousticEchoCanceler.create(sessionId)?.apply { enabled = true }
            }.getOrNull()
        } else {
            null
        }

        val ns = if (NoiseSuppressor.isAvailable()) {
            runCatching {
                NoiseSuppressor.create(sessionId)?.apply { enabled = true }
            }.getOrNull()
        } else {
            null
        }

        synchronized(lock) {
            audioRecord = record
            echoCanceler = aec
            noiseSuppressor = ns
            record.startRecording()

            captureJob = scope.launch(Dispatchers.IO) {
                val readBuf = ByteArray(chunkBytes)
                try {
                    while (isActive) {
                        val read = record.read(readBuf, 0, readBuf.size)
                        if (read > 0) {
                            val packet = if (read == readBuf.size) {
                                readBuf.copyOf()
                            } else {
                                readBuf.copyOf(read)
                            }
                            onPcmChunk(packet)
                            onLevelChanged(computeRmsLevel(packet))
                        } else if (read < 0) {
                            break
                        }
                    }
                } catch (_: Exception) {
                    // Stopped
                } finally {
                    onLevelChanged(0f)
                }
            }
        }
        return true
    }

    fun stop() {
        val job: Job?
        val rec: AudioRecord?
        val aec: AcousticEchoCanceler?
        val ns: NoiseSuppressor?

        synchronized(lock) {
            job = captureJob
            rec = audioRecord
            aec = echoCanceler
            ns = noiseSuppressor
            captureJob = null
            audioRecord = null
            echoCanceler = null
            noiseSuppressor = null
        }

        job?.cancel()
        runCatching { aec?.release() }
        runCatching { ns?.release() }
        if (rec != null) {
            runCatching {
                if (rec.recordingState == AudioRecord.RECORDSTATE_RECORDING) {
                    rec.stop()
                }
            }
            runCatching { rec.release() }
        }
    }

    private fun computeRmsLevel(pcm16Le: ByteArray): Float {
        val samples = pcm16Le.size / 2
        if (samples <= 0) return 0f
        var sumSq = 0.0
        var i = 0
        while (i + 1 < pcm16Le.size) {
            val lo = pcm16Le[i].toInt() and 0xFF
            val hi = pcm16Le[i + 1].toInt()
            val sample = ((hi shl 8) or lo).toShort().toDouble() / 32768.0
            sumSq += sample * sample
            i += 2
        }
        val rms = sqrt(sumSq / samples)
        return (rms * 3.2).toFloat().coerceIn(0f, 1f)
    }
}
