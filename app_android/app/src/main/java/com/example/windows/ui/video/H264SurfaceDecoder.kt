package com.example.windows.ui.video

import android.media.MediaCodec
import android.media.MediaFormat
import android.os.Build
import android.view.Surface
import java.util.concurrent.Executors
import java.util.concurrent.LinkedBlockingDeque
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean

class H264SurfaceDecoder(
    private val onFrameRendered: () -> Unit,
    private val onRequestKeyframe: () -> Unit
) {
    private val stateLock = Any()
    private val packetQueue = LinkedBlockingDeque<ByteArray>(24)
    private val cachedBootstrapPackets = ArrayList<ByteArray>(6)

    @Volatile
    private var activeSurface: Surface? = null

    @Volatile
    private var videoWidth: Int = 1920

    @Volatile
    private var videoHeight: Int = 1080

    private var codec: MediaCodec? = null
    private val workerRunning = AtomicBoolean(false)
    private var workerExecutor = Executors.newSingleThreadExecutor()
    private var presentationUs: Long = 0L

    fun configureStreamDimensions(width: Int, height: Int) {
        val safeW = width.coerceAtLeast(16)
        val safeH = height.coerceAtLeast(16)
        synchronized(stateLock) {
            val sizeChanged = safeW != videoWidth || safeH != videoHeight
            videoWidth = safeW
            videoHeight = safeH
            if (sizeChanged) {
                cachedBootstrapPackets.clear()
                packetQueue.clear()
                recreateCodecLocked()
            } else if (codec == null && activeSurface?.isValid == true) {
                recreateCodecLocked()
            }
        }
    }

    fun attachSurface(surface: Surface) {
        synchronized(stateLock) {
            if (activeSurface === surface && codec != null) {
                return
            }
            activeSurface = surface
            recreateCodecLocked()

            // Replay cached SPS/PPS/IDR immediately if packets arrived before TextureView finished layout
            if (cachedBootstrapPackets.isNotEmpty()) {
                packetQueue.clear()
                for (pkt in cachedBootstrapPackets) {
                    packetQueue.offerLast(pkt)
                }
            }
        }
        onRequestKeyframe()
    }

    fun detachSurface() {
        synchronized(stateLock) {
            activeSurface = null
            releaseCodecLocked()
        }
    }

    fun submitPacket(nalBytes: ByteArray) {
        if (nalBytes.isEmpty()) return

        synchronized(stateLock) {
            if (containsParameterSetOrIdr(nalBytes)) {
                cachedBootstrapPackets.clear()
                cachedBootstrapPackets.add(nalBytes)
            } else if (cachedBootstrapPackets.size in 1..3) {
                cachedBootstrapPackets.add(nalBytes)
            }
        }

        if (!packetQueue.offerLast(nalBytes)) {
            // Queue overflow due to transient Wi-Fi burst -> clear stale P-frames and request fresh IDR
            packetQueue.clear()
            packetQueue.offerLast(nalBytes)
            onRequestKeyframe()
        }
    }

    fun stopAndRelease() {
        synchronized(stateLock) {
            workerRunning.set(false)
            packetQueue.clear()
            cachedBootstrapPackets.clear()
            releaseCodecLocked()
        }
    }

    private fun recreateCodecLocked() {
        releaseCodecLocked()
        val surface = activeSurface
        if (surface == null || !surface.isValid) {
            return
        }

        try {
            val format = MediaFormat.createVideoFormat(
                MediaFormat.MIMETYPE_VIDEO_AVC,
                videoWidth,
                videoHeight
            ).apply {
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
                    setInteger(MediaFormat.KEY_LOW_LATENCY, 1)
                }
                setInteger(MediaFormat.KEY_PRIORITY, 0)
                // Vendor low-latency hints for Qualcomm Snapdragon & Samsung Exynos
                setInteger("vendor.qti-ext-dec-low-latency.enable", 1)
                setInteger("vendor.rtc-ext-dec-low-latency.enable", 1)
                setInteger("vendor.sec-dec-output-control.low-latency", 1)
            }

            val newCodec = MediaCodec.createDecoderByType(MediaFormat.MIMETYPE_VIDEO_AVC)
            newCodec.configure(format, surface, null, 0)
            newCodec.start()
            codec = newCodec
            presentationUs = 0L

            ensureWorkerLoopLocked()
        } catch (_: Exception) {
            releaseCodecLocked()
        }
    }

    private fun ensureWorkerLoopLocked() {
        if (workerRunning.getAndSet(true)) {
            return
        }

        if (workerExecutor.isShutdown) {
            workerExecutor = Executors.newSingleThreadExecutor()
        }

        workerExecutor.execute {
            val bufferInfo = MediaCodec.BufferInfo()

            while (workerRunning.get()) {
                val packet = try {
                    packetQueue.pollFirst(15, TimeUnit.MILLISECONDS)
                } catch (_: InterruptedException) {
                    break
                }

                synchronized(stateLock) {
                    val activeCodec = codec
                    if (activeCodec != null) {
                        try {
                            if (packet != null) {
                                val inIndex = activeCodec.dequeueInputBuffer(8_000L)
                                if (inIndex >= 0) {
                                    val inputBuffer = activeCodec.getInputBuffer(inIndex)
                                    if (inputBuffer != null) {
                                        inputBuffer.clear()
                                        if (packet.size <= inputBuffer.remaining()) {
                                            inputBuffer.put(packet)
                                            presentationUs += 16_666L
                                            activeCodec.queueInputBuffer(
                                                inIndex,
                                                0,
                                                packet.size,
                                                presentationUs,
                                                0
                                            )
                                        } else {
                                            activeCodec.queueInputBuffer(inIndex, 0, 0, 0, 0)
                                        }
                                    }
                                } else {
                                    onRequestKeyframe()
                                }
                            }

                            // Drain all decoded frames immediately to Surface
                            while (true) {
                                val outIndex = activeCodec.dequeueOutputBuffer(bufferInfo, 0L)
                                if (outIndex >= 0) {
                                    activeCodec.releaseOutputBuffer(outIndex, true)
                                    onFrameRendered()
                                } else if (outIndex == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED) {
                                    continue
                                } else {
                                    break
                                }
                            }
                        } catch (_: IllegalStateException) {
                            recreateCodecLocked()
                            onRequestKeyframe()
                        } catch (_: Exception) {
                            // Ignore transient codec error during surface resize
                        }
                    }
                }
            }
        }
    }

    private fun releaseCodecLocked() {
        val existing = codec
        codec = null
        if (existing != null) {
            try {
                existing.stop()
            } catch (_: Exception) {
            }
            try {
                existing.release()
            } catch (_: Exception) {
            }
        }
    }

    private fun containsParameterSetOrIdr(data: ByteArray): Boolean {
        var i = 0
        val limit = data.size - 4
        while (i < limit) {
            if (data[i].toInt() == 0 && data[i + 1].toInt() == 0) {
                val nalHeaderIndex = when {
                    data[i + 2].toInt() == 1 -> i + 3
                    data[i + 2].toInt() == 0 && data[i + 3].toInt() == 1 && i + 4 < data.size -> i + 4
                    else -> -1
                }
                if (nalHeaderIndex >= 0) {
                    val nalType = data[nalHeaderIndex].toInt() and 0x1F
                    // 7 = SPS, 8 = PPS, 5 = IDR
                    if (nalType == 7 || nalType == 5) {
                        return true
                    }
                    i = nalHeaderIndex
                    continue
                }
            }
            i++
        }
        return false
    }
}
