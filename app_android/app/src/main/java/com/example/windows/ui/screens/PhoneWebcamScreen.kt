package com.example.windows.ui.screens

import android.Manifest
import android.app.Activity
import android.content.pm.PackageManager
import android.graphics.ImageFormat
import android.graphics.Rect
import android.graphics.YuvImage
import android.util.Size
import android.view.WindowManager
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.camera.core.Camera
import androidx.camera.core.CameraSelector
import androidx.camera.core.ImageAnalysis
import androidx.camera.core.ImageProxy
import androidx.camera.core.Preview
import androidx.camera.core.resolutionselector.ResolutionSelector
import androidx.camera.core.resolutionselector.ResolutionStrategy
import androidx.camera.lifecycle.ProcessCameraProvider
import androidx.camera.view.PreviewView
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBars
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ExitToApp
import androidx.compose.material.icons.filled.Cameraswitch
import androidx.compose.material.icons.filled.FlashOff
import androidx.compose.material.icons.filled.FlashOn
import androidx.compose.material.icons.filled.Mic
import androidx.compose.material.icons.filled.MicOff
import androidx.compose.material.icons.filled.Videocam
import androidx.compose.material.icons.filled.VideocamOff
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.FilledIconButton
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButtonDefaults
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.ContextCompat
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.example.windows.ui.audio.PhoneMicStreamer
import com.example.windows.ui.theme.CoralDanger
import com.example.windows.ui.theme.CyanAccent
import com.example.windows.ui.theme.CyanDim
import com.example.windows.ui.theme.EmeraldOnline
import com.example.windows.ui.theme.ObsidianBg
import com.example.windows.ui.theme.SlateBorder
import com.example.windows.ui.theme.SlateSurface
import com.example.windows.ui.theme.SlateSurfaceHigh
import com.example.windows.ui.theme.TextSecondary
import java.io.ByteArrayOutputStream
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger

@Composable
fun PhoneWebcamScreen(
    isCameraStreaming: Boolean,
    isMicStreaming: Boolean,
    mjpegUrl: String,
    onStartCameraStream: (width: Int, height: Int, fps: Int, facing: String) -> Unit,
    onUpdateCameraMetadata: (width: Int, height: Int, facing: String, rotation: Int) -> Unit,
    onSendCameraFrame: (ByteArray) -> Unit,
    onStopCameraStream: () -> Unit,
    onStartMicStream: (sampleRate: Int, channels: Int) -> Unit,
    onSendMicChunk: (ByteArray) -> Unit,
    onStopMicStream: () -> Unit,
    onExit: () -> Unit
) {
    val context = LocalContext.current
    val lifecycleOwner = LocalLifecycleOwner.current
    val scope = rememberCoroutineScope()

    var hasCameraPerm by remember {
        mutableStateOf(
            ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) ==
                PackageManager.PERMISSION_GRANTED
        )
    }
    var hasMicPerm by remember {
        mutableStateOf(
            ContextCompat.checkSelfPermission(context, Manifest.permission.RECORD_AUDIO) ==
                PackageManager.PERMISSION_GRANTED
        )
    }

    val permLauncher = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.RequestMultiplePermissions()
    ) { results ->
        hasCameraPerm = results[Manifest.permission.CAMERA] ?: hasCameraPerm
        hasMicPerm = results[Manifest.permission.RECORD_AUDIO] ?: hasMicPerm
    }

    LaunchedEffect(Unit) {
        val needed = buildList {
            if (!hasCameraPerm) add(Manifest.permission.CAMERA)
            if (!hasMicPerm) add(Manifest.permission.RECORD_AUDIO)
        }
        if (needed.isNotEmpty()) {
            permLauncher.launch(needed.toTypedArray())
        }
    }

    var isStreamingActive by remember { mutableStateOf(false) }
    var useFrontCamera by remember { mutableStateOf(false) }
    var torchEnabled by remember { mutableStateOf(false) }
    var micEnabled by remember { mutableStateOf(true) }
    var isHd720p by remember { mutableStateOf(true) }
    var micLevel by remember { mutableFloatStateOf(0f) }
    var sentFps by remember { mutableIntStateOf(0) }
    var boundCamera by remember { mutableStateOf<Camera?>(null) }

    val streamingFlag = remember { AtomicBoolean(false) }
    val lastSentRotation = remember { AtomicInteger(-1) }
    val micStreamer = remember { PhoneMicStreamer(scope) }
    val analysisExecutor = remember { Executors.newSingleThreadExecutor() }

    // Reusable zero-allocation frame encoder buffers on the single CameraX analysis thread
    val frameEncoder = remember { FastYuvJpegEncoder() }

    fun stopAllStreaming() {
        streamingFlag.set(false)
        lastSentRotation.set(-1)
        isStreamingActive = false
        sentFps = 0
        micLevel = 0f
        micStreamer.stop()
        onStopCameraStream()
        onStopMicStream()
    }

    fun startAllStreaming() {
        val targetW = if (isHd720p) 1280 else 640
        val targetH = if (isHd720p) 720 else 480
        val facing = if (useFrontCamera) "front" else "back"

        lastSentRotation.set(-1)
        onStartCameraStream(targetW, targetH, 30, facing)
        streamingFlag.set(true)
        isStreamingActive = true

        if (micEnabled && hasMicPerm) {
            onStartMicStream(48000, 1)
            micStreamer.start(
                sampleRate = 48000,
                onPcmChunk = { chunk -> onSendMicChunk(chunk) },
                onLevelChanged = { level -> micLevel = level }
            )
        }
    }

    LaunchedEffect(micEnabled, isStreamingActive, hasMicPerm) {
        if (!isStreamingActive) return@LaunchedEffect
        if (micEnabled && hasMicPerm) {
            onStartMicStream(48000, 1)
            micStreamer.start(
                sampleRate = 48000,
                onPcmChunk = { chunk -> onSendMicChunk(chunk) },
                onLevelChanged = { level -> micLevel = level }
            )
        } else {
            micStreamer.stop()
            onStopMicStream()
            micLevel = 0f
        }
    }

    LaunchedEffect(torchEnabled, boundCamera, useFrontCamera) {
        val cam = boundCamera
        if (cam != null && cam.cameraInfo.hasFlashUnit() && !useFrontCamera) {
            runCatching { cam.cameraControl.enableTorch(torchEnabled) }
        }
    }

    BackHandler {
        stopAllStreaming()
        onExit()
    }

    DisposableEffect(Unit) {
        val activity = context as? Activity
        activity?.window?.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        onDispose {
            stopAllStreaming()
            analysisExecutor.shutdown()
            activity?.window?.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        }
    }

    Box(
        modifier = Modifier
            .fillMaxSize()
            .background(ObsidianBg)
    ) {
        if (!hasCameraPerm) {
            Card(
                modifier = Modifier
                    .align(Alignment.Center)
                    .padding(24.dp),
                shape = RoundedCornerShape(22.dp),
                colors = CardDefaults.cardColors(containerColor = SlateSurface),
                border = BorderStroke(1.dp, SlateBorder)
            ) {
                Column(
                    modifier = Modifier.padding(24.dp),
                    horizontalAlignment = Alignment.CenterHorizontally,
                    verticalArrangement = Arrangement.spacedBy(14.dp)
                ) {
                    Icon(
                        imageVector = Icons.Default.Videocam,
                        contentDescription = null,
                        tint = CyanAccent,
                        modifier = Modifier.size(44.dp)
                    )
                    Text(
                        text = "Permiso de Cámara y Micrófono",
                        style = MaterialTheme.typography.titleMedium,
                        fontWeight = FontWeight.Bold
                    )
                    Text(
                        text = "Concede acceso a la cámara y al micrófono para usar tu celular como cámara virtual de tu PC Windows.",
                        textAlign = TextAlign.Center,
                        color = TextSecondary
                    )
                    Button(
                        onClick = {
                            permLauncher.launch(
                                arrayOf(Manifest.permission.CAMERA, Manifest.permission.RECORD_AUDIO)
                            )
                        }
                    ) {
                        Text("Conceder Permisos", fontWeight = FontWeight.Bold)
                    }
                }
            }
        } else {
            var previewViewRef by remember { mutableStateOf<PreviewView?>(null) }

            AndroidView(
                modifier = Modifier.fillMaxSize(),
                factory = { ctx ->
                    PreviewView(ctx).apply {
                        implementationMode = PreviewView.ImplementationMode.COMPATIBLE
                        scaleType = PreviewView.ScaleType.FILL_CENTER
                        previewViewRef = this
                    }
                }
            )

            LaunchedEffect(previewViewRef, useFrontCamera, isHd720p) {
                val pv = previewViewRef ?: return@LaunchedEffect
                lastSentRotation.set(-1)

                val cameraProviderFuture = ProcessCameraProvider.getInstance(context)
                cameraProviderFuture.addListener({
                    val provider = runCatching { cameraProviderFuture.get() }.getOrNull()
                        ?: return@addListener

                    val selector = if (useFrontCamera) {
                        CameraSelector.DEFAULT_FRONT_CAMERA
                    } else {
                        CameraSelector.DEFAULT_BACK_CAMERA
                    }

                    val preview = Preview.Builder().build().also {
                        it.surfaceProvider = pv.surfaceProvider
                    }

                    val targetSize = if (isHd720p) Size(1280, 720) else Size(640, 480)
                    val resSelector = ResolutionSelector.Builder()
                        .setResolutionStrategy(
                            ResolutionStrategy(
                                targetSize,
                                ResolutionStrategy.FALLBACK_RULE_CLOSEST_HIGHER_THEN_LOWER
                            )
                        )
                        .build()

                    val analysis = ImageAnalysis.Builder()
                        .setResolutionSelector(resSelector)
                        .setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST)
                        .setOutputImageFormat(ImageAnalysis.OUTPUT_IMAGE_FORMAT_YUV_420_888)
                        .build()

                    val facingStr = if (useFrontCamera) "front" else "back"
                    val jpegQuality = if (isHd720p) 62 else 68
                    var fpsCount = 0
                    var fpsWindowStart = System.currentTimeMillis()

                    analysis.setAnalyzer(analysisExecutor) { imageProxy ->
                        try {
                            if (streamingFlag.get()) {
                                val rot = imageProxy.imageInfo.rotationDegrees
                                if (lastSentRotation.getAndSet(rot) != rot) {
                                    onUpdateCameraMetadata(imageProxy.width, imageProxy.height, facingStr, rot)
                                }

                                // Single-pass fast NV21 -> JPEG encode (zero Bitmap decode/re-encode delay!)
                                val jpeg = frameEncoder.encodeSinglePassJpeg(imageProxy, jpegQuality)
                                if (jpeg != null && jpeg.isNotEmpty()) {
                                    onSendCameraFrame(jpeg)
                                    fpsCount++
                                    val now = System.currentTimeMillis()
                                    if (now - fpsWindowStart >= 1000L) {
                                        sentFps = fpsCount
                                        fpsCount = 0
                                        fpsWindowStart = now
                                    }
                                }
                            }
                        } finally {
                            imageProxy.close()
                        }
                    }

                    try {
                        provider.unbindAll()
                        boundCamera = provider.bindToLifecycle(
                            lifecycleOwner,
                            selector,
                            preview,
                            analysis
                        )
                    } catch (_: Exception) {
                        // Ignore bind error
                    }
                }, ContextCompat.getMainExecutor(context))
            }
        }

        // Barra Superior Flotante: Estado LIVE + Resolución + Salir
        Row(
            modifier = Modifier
                .align(Alignment.TopCenter)
                .fillMaxWidth()
                .windowInsetsPadding(WindowInsets.statusBars)
                .padding(horizontal = 14.dp, vertical = 10.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween
        ) {
            Surface(
                shape = RoundedCornerShape(50),
                color = SlateSurface.copy(alpha = 0.84f),
                border = BorderStroke(
                    1.dp,
                    if (isCameraStreaming) EmeraldOnline else SlateBorder
                )
            ) {
                Row(
                    modifier = Modifier.padding(horizontal = 12.dp, vertical = 7.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    Box(
                        modifier = Modifier
                            .size(9.dp)
                            .clip(CircleShape)
                            .background(if (isCameraStreaming) EmeraldOnline else TextSecondary)
                    )
                    Text(
                        text = if (isCameraStreaming) {
                            "EN VIVO • $sentFps FPS" + if (isMicStreaming) " • MIC" else ""
                        } else {
                            "Cámara Virtual PC lista"
                        },
                        style = MaterialTheme.typography.labelMedium,
                        fontWeight = FontWeight.Bold,
                        color = Color.White
                    )
                }
            }

            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                FilterChip(
                    selected = isHd720p,
                    onClick = {
                        if (!isStreamingActive) isHd720p = !isHd720p
                    },
                    label = { Text(if (isHd720p) "720p HD" else "480p", fontWeight = FontWeight.Bold) },
                    colors = FilterChipDefaults.filterChipColors(
                        selectedContainerColor = CyanDim,
                        selectedLabelColor = CyanAccent,
                        containerColor = SlateSurface.copy(alpha = 0.84f)
                    )
                )

                Surface(
                    onClick = {
                        stopAllStreaming()
                        onExit()
                    },
                    shape = RoundedCornerShape(50),
                    color = SlateSurface.copy(alpha = 0.84f),
                    border = BorderStroke(1.dp, CoralDanger.copy(alpha = 0.6f))
                ) {
                    Row(
                        modifier = Modifier.padding(horizontal = 10.dp, vertical = 7.dp),
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Icon(
                            imageVector = Icons.AutoMirrored.Filled.ExitToApp,
                            contentDescription = "Salir",
                            tint = CoralDanger,
                            modifier = Modifier.size(18.dp)
                        )
                    }
                }
            }
        }

        // Panel Inferior Flotante
        Surface(
            modifier = Modifier
                .align(Alignment.BottomCenter)
                .fillMaxWidth()
                .windowInsetsPadding(WindowInsets.navigationBars)
                .padding(14.dp),
            shape = RoundedCornerShape(22.dp),
            color = SlateSurface.copy(alpha = 0.90f),
            border = BorderStroke(1.dp, SlateBorder)
        ) {
            Column(
                modifier = Modifier.padding(14.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp)
            ) {
                Text(
                    text = if (isCameraStreaming) {
                        "Activa como 'PC Control Hub Camera' en segundo plano (sin ventana en PC)"
                    } else {
                        "Aparece como cámara real 'PC Control Hub Camera' en Chrome, Meet, Zoom, Discord y OBS"
                    },
                    style = MaterialTheme.typography.labelSmall,
                    color = if (isCameraStreaming) EmeraldOnline else CyanAccent
                )

                // Medidor de nivel de micrófono en tiempo real
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(10.dp)
                ) {
                    Icon(
                        imageVector = if (micEnabled) Icons.Default.Mic else Icons.Default.MicOff,
                        contentDescription = null,
                        tint = if (micEnabled && isMicStreaming) EmeraldOnline else TextSecondary,
                        modifier = Modifier.size(18.dp)
                    )
                    LinearProgressIndicator(
                        progress = { micLevel.coerceIn(0f, 1f) },
                        modifier = Modifier
                            .weight(1f)
                            .height(7.dp)
                            .clip(RoundedCornerShape(4.dp)),
                        color = if (micLevel > 0.85f) CoralDanger else EmeraldOnline,
                        trackColor = SlateSurfaceHigh
                    )
                }

                Row(
                    modifier = Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.SpaceBetween
                ) {
                    FilledIconButton(
                        onClick = {
                            useFrontCamera = !useFrontCamera
                            if (useFrontCamera) torchEnabled = false
                        },
                        modifier = Modifier.size(48.dp),
                        colors = IconButtonDefaults.filledIconButtonColors(containerColor = SlateSurfaceHigh)
                    ) {
                        Icon(
                            imageVector = Icons.Default.Cameraswitch,
                            contentDescription = "Cambiar cámara",
                            tint = Color.White
                        )
                    }

                    FilledIconButton(
                        onClick = { micEnabled = !micEnabled },
                        modifier = Modifier.size(48.dp),
                        colors = IconButtonDefaults.filledIconButtonColors(
                            containerColor = if (micEnabled) CyanDim else CoralDanger.copy(alpha = 0.22f)
                        )
                    ) {
                        Icon(
                            imageVector = if (micEnabled) Icons.Default.Mic else Icons.Default.MicOff,
                            contentDescription = "Micrófono",
                            tint = if (micEnabled) CyanAccent else CoralDanger
                        )
                    }

                    Button(
                        onClick = {
                            if (isStreamingActive) {
                                stopAllStreaming()
                            } else {
                                startAllStreaming()
                            }
                        },
                        modifier = Modifier
                            .weight(1f)
                            .padding(horizontal = 10.dp)
                            .height(50.dp),
                        shape = RoundedCornerShape(16.dp),
                        colors = ButtonDefaults.buttonColors(
                            containerColor = if (isStreamingActive) CoralDanger else CyanAccent,
                            contentColor = if (isStreamingActive) Color.White else Color(0xFF04171D)
                        )
                    ) {
                        Icon(
                            imageVector = if (isStreamingActive) Icons.Default.VideocamOff else Icons.Default.Videocam,
                            contentDescription = null
                        )
                        Spacer(modifier = Modifier.width(6.dp))
                        Text(
                            text = if (isStreamingActive) "Detener" else "Iniciar Webcam",
                            fontWeight = FontWeight.ExtraBold
                        )
                    }

                    FilledIconButton(
                        onClick = {
                            if (!useFrontCamera) torchEnabled = !torchEnabled
                        },
                        enabled = !useFrontCamera,
                        modifier = Modifier.size(48.dp),
                        colors = IconButtonDefaults.filledIconButtonColors(
                            containerColor = if (torchEnabled) CyanDim else SlateSurfaceHigh
                        )
                    ) {
                        Icon(
                            imageVector = if (torchEnabled) Icons.Default.FlashOn else Icons.Default.FlashOff,
                            contentDescription = "Flash",
                            tint = if (torchEnabled) CyanAccent else TextSecondary
                        )
                    }
                }
            }
        }
    }
}

/**
 * Codificador NV21 -> JPEG de una sola pasada con búferes reutilizables (sin decodificar ni rotar Bitmap en Android).
 * La rotación se envía como metadato para que el servidor Windows la ejecute en < 1 ms al decodificar para DirectShow.
 */
private class FastYuvJpegEncoder {
    private var nv21Buffer: ByteArray = ByteArray(0)
    private var rowTemp: ByteArray = ByteArray(0)
    private val jpegOut = ByteArrayOutputStream(64 * 1024)

    fun encodeSinglePassJpeg(image: ImageProxy, quality: Int): ByteArray? {
        return try {
            val planes = image.planes
            if (planes.size < 3) return null

            val width = image.width
            val height = image.height
            val ySize = width * height
            val neededSize = ySize + (ySize / 2)
            if (nv21Buffer.size != neededSize) {
                nv21Buffer = ByteArray(neededSize)
            }

            // 1. Copy Y plane with bulk row transfers
            val yPlane = planes[0]
            val yBuf = yPlane.buffer
            val yRowStride = yPlane.rowStride
            val yPixelStride = yPlane.pixelStride
            var pos = 0

            if (yPixelStride == 1) {
                if (yRowStride == width) {
                    yBuf.position(0)
                    yBuf.get(nv21Buffer, 0, ySize)
                    pos = ySize
                } else {
                    for (row in 0 until height) {
                        yBuf.position(row * yRowStride)
                        yBuf.get(nv21Buffer, pos, width)
                        pos += width
                    }
                }
            } else {
                for (row in 0 until height) {
                    val rowOff = row * yRowStride
                    for (col in 0 until width) {
                        nv21Buffer[pos++] = yBuf.get(rowOff + col * yPixelStride)
                    }
                }
            }

            // 2. Copy VU interleaved chroma plane (bulk fast path for semi-planar NV21 on Snapdragon/Exynos)
            val uPlane = planes[1]
            val vPlane = planes[2]
            val uBuf = uPlane.buffer
            val vBuf = vPlane.buffer
            val uRowStride = uPlane.rowStride
            val vRowStride = vPlane.rowStride
            val uPixelStride = uPlane.pixelStride
            val vPixelStride = vPlane.pixelStride
            val chromaH = height / 2
            val chromaW = width / 2

            if (vPixelStride == 2 && uPixelStride == 2 && vRowStride == uRowStride) {
                // Fast row-by-row copy: read V and U buffers into temporary byte rows once
                if (rowTemp.size < vRowStride) {
                    rowTemp = ByteArray(vRowStride)
                }
                val vLimit = vBuf.limit()
                val uLimit = uBuf.limit()
                val rowBytes = (chromaW - 1) * 2 + 1
                for (row in 0 until chromaH) {
                    val vOff = row * vRowStride
                    val uOff = row * uRowStride
                    if (vOff + rowBytes <= vLimit && uOff + rowBytes <= uLimit) {
                        vBuf.position(vOff)
                        vBuf.get(rowTemp, 0, rowBytes)
                        var dst = pos
                        var c = 0
                        while (c < rowBytes) {
                            nv21Buffer[dst] = rowTemp[c]
                            dst += 2
                            c += 2
                        }
                        uBuf.position(uOff)
                        uBuf.get(rowTemp, 0, rowBytes)
                        dst = pos + 1
                        c = 0
                        while (c < rowBytes) {
                            nv21Buffer[dst] = rowTemp[c]
                            dst += 2
                            c += 2
                        }
                        pos += chromaW * 2
                    } else {
                        for (col in 0 until chromaW) {
                            nv21Buffer[pos++] = vBuf.get(vOff + col * 2)
                            nv21Buffer[pos++] = uBuf.get(uOff + col * 2)
                        }
                    }
                }
            } else {
                for (row in 0 until chromaH) {
                    val uOff = row * uRowStride
                    val vOff = row * vRowStride
                    for (col in 0 until chromaW) {
                        nv21Buffer[pos++] = vBuf.get(vOff + col * vPixelStride)
                        nv21Buffer[pos++] = uBuf.get(uOff + col * uPixelStride)
                    }
                }
            }

            jpegOut.reset()
            val yuvImage = YuvImage(nv21Buffer, ImageFormat.NV21, width, height, null)
            yuvImage.compressToJpeg(Rect(0, 0, width, height), quality, jpegOut)
            jpegOut.toByteArray()
        } catch (_: Exception) {
            null
        }
    }
}
