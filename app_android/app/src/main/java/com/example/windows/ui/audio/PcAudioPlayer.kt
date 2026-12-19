package com.example.windows.ui.audio

import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioTrack
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.channels.BufferOverflow
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch

/**
 * Reproductor PCM de latencia ultrabaja para escuchar el audio de Windows en el Galaxy S25+.
 * Limita la cola a ~80 ms máximo para que el sonido nunca se desfase respecto a la pantalla.
 */
class PcAudioPlayer(
    private val scope: CoroutineScope
) {
    private val lock = Any()
    private var audioTrack: AudioTrack? = null
    private var playJob: Job? = null
    private var pcmQueue: Channel<ByteArray>? = null

    fun configureAndStart(sampleRate: Int, channels: Int) {
        stop()

        val safeRate = sampleRate.coerceIn(8000, 96000)
        val channelMask = if (channels <= 1) {
            AudioFormat.CHANNEL_OUT_MONO
        } else {
            AudioFormat.CHANNEL_OUT_STEREO
        }

        val minBuf = AudioTrack.getMinBufferSize(
            safeRate,
            channelMask,
            AudioFormat.ENCODING_PCM_16BIT
        ).coerceAtLeast(4096)

        val track = AudioTrack.Builder()
            .setAudioAttributes(
                AudioAttributes.Builder()
                    .setUsage(AudioAttributes.USAGE_MEDIA)
                    .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC)
                    .build()
            )
            .setAudioFormat(
                AudioFormat.Builder()
                    .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
                    .setSampleRate(safeRate)
                    .setChannelMask(channelMask)
                    .build()
            )
            .setTransferMode(AudioTrack.MODE_STREAM)
            .setBufferSizeInBytes(minBuf)
            .setPerformanceMode(AudioTrack.PERFORMANCE_MODE_LOW_LATENCY)
            .build()

        // Bounded queue of 4 chunks (~80ms) with DROP_OLDEST prevents audio lag accumulation
        val queue = Channel<ByteArray>(
            capacity = 4,
            onBufferOverflow = BufferOverflow.DROP_OLDEST
        )

        synchronized(lock) {
            audioTrack = track
            pcmQueue = queue
            track.play()

            playJob = scope.launch(Dispatchers.IO) {
                try {
                    for (chunk in queue) {
                        if (!isActive) break
                        val currentTrack = synchronized(lock) { audioTrack } ?: break
                        if (currentTrack.playState == AudioTrack.PLAYSTATE_PLAYING) {
                            currentTrack.write(chunk, 0, chunk.size, AudioTrack.WRITE_BLOCKING)
                        }
                    }
                } catch (_: Exception) {
                    // Track released during shutdown
                }
            }
        }
    }

    fun submitPcmChunk(pcmBytes: ByteArray) {
        if (pcmBytes.isEmpty()) return
        pcmQueue?.trySend(pcmBytes)
    }

    fun stop() {
        val jobToCancel: Job?
        val trackToRelease: AudioTrack?
        val queueToClose: Channel<ByteArray>?

        synchronized(lock) {
            jobToCancel = playJob
            trackToRelease = audioTrack
            queueToClose = pcmQueue
            playJob = null
            audioTrack = null
            pcmQueue = null
        }

        queueToClose?.close()
        jobToCancel?.cancel()

        if (trackToRelease != null) {
            try {
                if (trackToRelease.playState == AudioTrack.PLAYSTATE_PLAYING) {
                    trackToRelease.pause()
                    trackToRelease.flush()
                }
                trackToRelease.stop()
            } catch (_: Exception) {
                // Ignore state transitions
            } finally {
                runCatching { trackToRelease.release() }
            }
        }
    }
}
