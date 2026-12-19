package com.example.windows.ui.screens

import android.app.Activity
import android.content.Context
import android.content.ContextWrapper
import android.content.pm.ActivityInfo
import android.graphics.SurfaceTexture
import android.view.Surface
import android.view.TextureView
import android.view.WindowManager
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.Backspace
import androidx.compose.material.icons.automirrored.filled.ExitToApp
import androidx.compose.material.icons.automirrored.filled.KeyboardReturn
import androidx.compose.material.icons.automirrored.filled.Send
import androidx.compose.material.icons.automirrored.filled.VolumeOff
import androidx.compose.material.icons.automirrored.filled.VolumeUp
import androidx.compose.material.icons.filled.CenterFocusStrong
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.ExpandLess
import androidx.compose.material.icons.filled.Keyboard
import androidx.compose.material.icons.filled.OpenWith
import androidx.compose.material.icons.filled.TouchApp
import androidx.compose.material.icons.filled.Tune
import androidx.compose.material3.AssistChip
import androidx.compose.material3.AssistChipDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.TransformOrigin
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.withTransform
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import com.example.windows.model.ActiveStreamMode
import com.example.windows.model.MonitorInfoItem
import com.example.windows.model.StreamQualityPreset
import com.example.windows.ui.theme.AmberWarn
import com.example.windows.ui.theme.CyanAccent
import com.example.windows.ui.theme.CyanDim
import com.example.windows.ui.theme.SlateBorder
import com.example.windows.ui.theme.SlateSurface
import com.example.windows.ui.theme.SlateSurfaceHigh
import com.example.windows.ui.theme.TextSecondary
import java.util.Locale
import kotlin.math.abs
import kotlin.math.hypot
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt

private enum class MirrorGestureResult {
    QUICK_TAP,
    START_DRAG,
    START_MULTI_TOUCH
}

private data class TouchRippleIndicator(
    val screenPos: Offset,
    val isRightClick: Boolean,
    val timestamp: Long
)

@Composable
fun ScreenMirrorScreen(
    frame: ImageBitmap?,
    streamMode: ActiveStreamMode,
    streamVideoSize: IntSize,
    streamEncoderLabel: String,
    isStreaming: Boolean,
    fps: Int,
    monitors: List<MonitorInfoItem>,
    isPcAudioStreaming: Boolean,
    onTogglePcAudio: () -> Unit,
    onStartStream: (monitorIndex: Int, preset: StreamQualityPreset) -> Unit,
    onAttachSurface: (Surface) -> Unit,
    onDetachSurface: () -> Unit,
    onStopStream: () -> Unit,
    onTouchTap: (normX: Float, normY: Float, monitorIndex: Int, button: String, doubleTap: Boolean) -> Unit,
    onTouchDown: (normX: Float, normY: Float, monitorIndex: Int, button: String) -> Unit,
    onTouchMove: (normX: Float, normY: Float, monitorIndex: Int, button: String) -> Unit,
    onTouchUp: (normX: Float, normY: Float, monitorIndex: Int, button: String) -> Unit,
    onTouchScroll: (normX: Float, normY: Float, monitorIndex: Int, rawDx: Float, rawDy: Float) -> Unit,
    onSendText: (String) -> Unit,
    onSendKeyCombo: (List<String>) -> Unit,
    onExit: () -> Unit
) {
    val context = LocalContext.current
    val view = LocalView.current
    val haptics = LocalHapticFeedback.current

    var selectedMonitor by remember { mutableIntStateOf(0) }
    var qualityPreset by remember { mutableStateOf(StreamQualityPreset.HIGH) }
    var isDirectTouchMode by remember { mutableStateOf(true) }
    var zoomScale by remember { mutableFloatStateOf(1f) }
    var panOffset by remember { mutableStateOf(Offset.Zero) }
    var canvasSize by remember { mutableStateOf(IntSize.Zero) }

    var hudExpanded by remember { mutableStateOf(false) }
    var showKeyboardBar by remember { mutableStateOf(false) }
    var keyboardText by remember { mutableStateOf("") }
    var lastSelectedNormPos by remember { mutableStateOf(Offset(0.5f, 0.5f)) }
    var rippleIndicator by remember { mutableStateOf<TouchRippleIndicator?>(null) }

    var prevTapTimeMs by remember { mutableLongStateOf(0L) }
    var prevTapScreenPos by remember { mutableStateOf(Offset.Zero) }
    var prevTapNormPos by remember { mutableStateOf(Offset(0.5f, 0.5f)) }

    BackHandler {
        onExit()
    }

    // Modo inmersivo real + pantalla encendida + rotación libre + liberación total al salir
    DisposableEffect(Unit) {
        val activity = context.findActivity()
        val window = activity?.window
        val prevOrientation = activity?.requestedOrientation ?: ActivityInfo.SCREEN_ORIENTATION_UNSPECIFIED
        var insetsController: WindowInsetsControllerCompat? = null

        activity?.requestedOrientation = ActivityInfo.SCREEN_ORIENTATION_FULL_SENSOR
        if (window != null) {
            window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
            insetsController = WindowCompat.getInsetsController(window, view).apply {
                systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
                hide(WindowInsetsCompat.Type.systemBars())
            }
        }

        onDispose {
            onDetachSurface()
            onStopStream()
            if (window != null) {
                window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
                insetsController?.show(WindowInsetsCompat.Type.systemBars())
            }
            activity?.requestedOrientation = prevOrientation
        }
    }

    LaunchedEffect(selectedMonitor, qualityPreset) {
        onStartStream(selectedMonitor, qualityPreset)
    }

    LaunchedEffect(rippleIndicator) {
        if (rippleIndicator != null) {
            kotlinx.coroutines.delay(260L)
            rippleIndicator = null
        }
    }

    val effectiveVideoSize = remember(streamMode, streamVideoSize, frame) {
        if (streamMode == ActiveStreamMode.JPEG && frame != null) {
            IntSize(frame.width, frame.height)
        } else if (streamVideoSize.width > 0 && streamVideoSize.height > 0) {
            streamVideoSize
        } else {
            IntSize(1920, 1080)
        }
    }

    val latestVideoSize by rememberUpdatedState(effectiveVideoSize)
    val latestCanvasSize by rememberUpdatedState(canvasSize)
    val latestZoom by rememberUpdatedState(zoomScale)
    val latestPan by rememberUpdatedState(panOffset)
    val latestTouchMode by rememberUpdatedState(isDirectTouchMode)
    val latestMonitor by rememberUpdatedState(selectedMonitor)

    Box(
        modifier = Modifier
            .fillMaxSize()
            .background(Color.Black)
            .onSizeChanged { canvasSize = it }
    ) {
        // Capa 1A: Decodificación por Hardware H.264 Low-Latency a 60 FPS sobre TextureView GPU
        if (streamMode != ActiveStreamMode.JPEG) {
            val aspect = (effectiveVideoSize.width.toFloat() / effectiveVideoSize.height.coerceAtLeast(1).toFloat())
                .coerceIn(0.3f, 4.0f)

            Box(
                modifier = Modifier
                    .fillMaxSize()
                    .graphicsLayer {
                        transformOrigin = TransformOrigin.Center
                        scaleX = zoomScale
                        scaleY = zoomScale
                        translationX = panOffset.x
                        translationY = panOffset.y
                    },
                contentAlignment = Alignment.Center
            ) {
                AndroidView(
                    factory = { ctx ->
                        TextureView(ctx).apply {
                            isOpaque = true
                            surfaceTextureListener = object : TextureView.SurfaceTextureListener {
                                private var boundSurface: Surface? = null

                                override fun onSurfaceTextureAvailable(
                                    st: SurfaceTexture,
                                    width: Int,
                                    height: Int
                                ) {
                                    val s = Surface(st)
                                    boundSurface = s
                                    onAttachSurface(s)
                                }

                                override fun onSurfaceTextureSizeChanged(
                                    st: SurfaceTexture,
                                    width: Int,
                                    height: Int
                                ) = Unit

                                override fun onSurfaceTextureDestroyed(st: SurfaceTexture): Boolean {
                                    onDetachSurface()
                                    boundSurface?.release()
                                    boundSurface = null
                                    return true
                                }

                                override fun onSurfaceTextureUpdated(st: SurfaceTexture) = Unit
                            }
                        }
                    },
                    modifier = Modifier.aspectRatio(aspect)
                )
            }
        }

        // Capa 1B (Fallback JPEG para macOS) + Capa 2: Superficie táctil de precisión e indicador visual
        Canvas(
            modifier = Modifier
                .fillMaxSize()
                .pointerInput(Unit) {
                    val touchSlopPx = viewConfiguration.touchSlop * 1.15f
                    val doubleTapRadiusPx = 42.dp.toPx()

                    awaitEachGesture {
                        val firstDown = awaitFirstDown(requireUnconsumed = false)
                        val downPos = firstDown.position
                        firstDown.consume()

                        var latestPos = downPos

                        val outcome = withTimeoutOrNull(430L) {
                            while (true) {
                                val event = awaitPointerEvent()
                                val pressed = event.changes.filter { it.pressed }
                                event.changes.forEach { it.consume() }

                                if (pressed.isEmpty()) {
                                    return@withTimeoutOrNull MirrorGestureResult.QUICK_TAP
                                }

                                if (pressed.size >= 2) {
                                    return@withTimeoutOrNull MirrorGestureResult.START_MULTI_TOUCH
                                }

                                val pos = pressed.first().position
                                latestPos = pos
                                if (hypot(pos.x - downPos.x, pos.y - downPos.y) > touchSlopPx) {
                                    return@withTimeoutOrNull MirrorGestureResult.START_DRAG
                                }
                            }
                            @Suppress("UNREACHABLE_CODE")
                            MirrorGestureResult.QUICK_TAP
                        }

                        when (outcome) {
                            null -> {
                                // Long press (430 ms): Clic Derecho exacto
                                val norm = mapScreenToPcNormalized(
                                    screenPos = latestPos,
                                    viewSize = latestCanvasSize,
                                    videoSize = latestVideoSize,
                                    zoomScale = latestZoom,
                                    panOffset = latestPan
                                )
                                if (norm != null) {
                                    haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                                    lastSelectedNormPos = norm
                                    rippleIndicator = TouchRippleIndicator(
                                        screenPos = latestPos,
                                        isRightClick = true,
                                        timestamp = System.currentTimeMillis()
                                    )
                                    onTouchTap(norm.x, norm.y, latestMonitor, "right", false)
                                }

                                while (true) {
                                    val ev = awaitPointerEvent()
                                    ev.changes.forEach { it.consume() }
                                    if (ev.changes.none { it.pressed }) break
                                }
                            }

                            MirrorGestureResult.QUICK_TAP -> {
                                val norm = mapScreenToPcNormalized(
                                    screenPos = latestPos,
                                    viewSize = latestCanvasSize,
                                    videoSize = latestVideoSize,
                                    zoomScale = latestZoom,
                                    panOffset = latestPan
                                )
                                if (norm != null) {
                                    val now = System.currentTimeMillis()
                                    val isDouble = (now - prevTapTimeMs) <= 300L &&
                                        hypot(
                                            latestPos.x - prevTapScreenPos.x,
                                            latestPos.y - prevTapScreenPos.y
                                        ) <= doubleTapRadiusPx

                                    val targetNorm = if (isDouble) prevTapNormPos else norm
                                    haptics.performHapticFeedback(HapticFeedbackType.TextHandleMove)
                                    lastSelectedNormPos = targetNorm
                                    rippleIndicator = TouchRippleIndicator(
                                        screenPos = latestPos,
                                        isRightClick = false,
                                        timestamp = now
                                    )

                                    onTouchTap(targetNorm.x, targetNorm.y, latestMonitor, "left", false)

                                    prevTapTimeMs = if (isDouble) 0L else now
                                    prevTapScreenPos = latestPos
                                    prevTapNormPos = targetNorm
                                }
                            }

                            MirrorGestureResult.START_DRAG -> {
                                if (latestTouchMode) {
                                    val startNorm = mapScreenToPcNormalized(
                                        screenPos = downPos,
                                        viewSize = latestCanvasSize,
                                        videoSize = latestVideoSize,
                                        zoomScale = latestZoom,
                                        panOffset = latestPan
                                    )
                                    if (startNorm != null) {
                                        var lastDragNorm: Offset = startNorm
                                        var lastSentMs = 0L
                                        onTouchDown(startNorm.x, startNorm.y, latestMonitor, "left")

                                        try {
                                            val currNormInitial = mapScreenToPcNormalized(
                                                screenPos = latestPos,
                                                viewSize = latestCanvasSize,
                                                videoSize = latestVideoSize,
                                                zoomScale = latestZoom,
                                                panOffset = latestPan,
                                                clampToEdges = true
                                            )
                                            if (currNormInitial != null) {
                                                lastDragNorm = currNormInitial
                                                onTouchMove(currNormInitial.x, currNormInitial.y, latestMonitor, "left")
                                            }

                                            while (true) {
                                                val ev = awaitPointerEvent()
                                                val pressed = ev.changes.filter { it.pressed }
                                                ev.changes.forEach { it.consume() }

                                                if (pressed.isEmpty() || pressed.size >= 2) {
                                                    break
                                                }

                                                val p = pressed.first().position
                                                val mapped = mapScreenToPcNormalized(
                                                    screenPos = p,
                                                    viewSize = latestCanvasSize,
                                                    videoSize = latestVideoSize,
                                                    zoomScale = latestZoom,
                                                    panOffset = latestPan,
                                                    clampToEdges = true
                                                )
                                                if (mapped != null) {
                                                    lastDragNorm = mapped
                                                    lastSelectedNormPos = mapped
                                                    val now = System.currentTimeMillis()
                                                    if (now - lastSentMs >= 14L) {
                                                        lastSentMs = now
                                                        onTouchMove(mapped.x, mapped.y, latestMonitor, "left")
                                                    }
                                                }
                                            }
                                        } finally {
                                            onTouchUp(lastDragNorm.x, lastDragNorm.y, latestMonitor, "left")
                                        }
                                    }
                                } else {
                                    var prevPanFinger = latestPos
                                    panOffset = clampPanOffset(
                                        panOffset + (latestPos - downPos),
                                        latestCanvasSize,
                                        latestZoom
                                    )
                                    while (true) {
                                        val ev = awaitPointerEvent()
                                        val pressed = ev.changes.filter { it.pressed }
                                        ev.changes.forEach { it.consume() }
                                        if (pressed.isEmpty()) break
                                        if (pressed.size == 1) {
                                            val curr = pressed.first().position
                                            val delta = curr - prevPanFinger
                                            prevPanFinger = curr
                                            panOffset = clampPanOffset(
                                                panOffset + delta,
                                                latestCanvasSize,
                                                latestZoom
                                            )
                                        }
                                    }
                                }
                            }

                            MirrorGestureResult.START_MULTI_TOUCH -> {
                                var prevPts: List<Offset>? = null
                                var isPinchZooming = false

                                while (true) {
                                    val ev = awaitPointerEvent()
                                    val pressed = ev.changes.filter { it.pressed }.map { it.position }
                                    ev.changes.forEach { it.consume() }

                                    if (pressed.isEmpty()) break
                                    if (pressed.size < 2) {
                                        prevPts = null
                                        continue
                                    }

                                    val p1 = pressed[0]
                                    val p2 = pressed[1]
                                    val centroid = Offset((p1.x + p2.x) / 2f, (p1.y + p2.y) / 2f)
                                    val span = hypot(p2.x - p1.x, p2.y - p1.y).coerceAtLeast(10f)

                                    val oldPts = prevPts
                                    if (oldPts != null && oldPts.size >= 2) {
                                        val oldP1 = oldPts[0]
                                        val oldP2 = oldPts[1]
                                        val oldCentroid = Offset((oldP1.x + oldP2.x) / 2f, (oldP1.y + oldP2.y) / 2f)
                                        val oldSpan = hypot(oldP2.x - oldP1.x, oldP2.y - oldP1.y).coerceAtLeast(10f)

                                        val zoomRatio = span / oldSpan
                                        val centroidDelta = centroid - oldCentroid

                                        if (abs(zoomRatio - 1f) > 0.03f) {
                                            isPinchZooming = true
                                        }

                                        if (isPinchZooming) {
                                            val newScale = (zoomScale * zoomRatio).coerceIn(1f, 4f)
                                            zoomScale = newScale
                                            panOffset = if (newScale <= 1.01f) {
                                                Offset.Zero
                                            } else {
                                                clampPanOffset(
                                                    panOffset + centroidDelta,
                                                    latestCanvasSize,
                                                    newScale
                                                )
                                            }
                                        } else if (hypot(centroidDelta.x, centroidDelta.y) > 1.2f) {
                                            val norm = mapScreenToPcNormalized(
                                                screenPos = centroid,
                                                viewSize = latestCanvasSize,
                                                videoSize = latestVideoSize,
                                                zoomScale = latestZoom,
                                                panOffset = latestPan,
                                                clampToEdges = true
                                            ) ?: lastSelectedNormPos

                                            onTouchScroll(
                                                norm.x,
                                                norm.y,
                                                latestMonitor,
                                                -centroidDelta.x,
                                                centroidDelta.y
                                            )
                                        }
                                    }

                                    prevPts = listOf(p1, p2)
                                }
                            }
                        }
                    }
                }
        ) {
            if (streamMode == ActiveStreamMode.JPEG) {
                val bmp = frame
                if (bmp != null && size.width > 0f && size.height > 0f) {
                    val imgW = bmp.width.toFloat()
                    val imgH = bmp.height.toFloat()
                    val fitScale = min(size.width / imgW, size.height / imgH)
                    val drawW = imgW * fitScale
                    val drawH = imgH * fitScale
                    val left = (size.width - drawW) / 2f
                    val top = (size.height - drawH) / 2f
                    val center = Offset(size.width / 2f, size.height / 2f)

                    withTransform({
                        translate(left = panOffset.x, top = panOffset.y)
                        scale(scaleX = zoomScale, scaleY = zoomScale, pivot = center)
                    }) {
                        drawImage(
                            image = bmp,
                            dstOffset = IntOffset(left.roundToInt(), top.roundToInt()),
                            dstSize = IntSize(drawW.roundToInt(), drawH.roundToInt())
                        )
                    }
                }
            }

            rippleIndicator?.let { ripple ->
                val ringColor = if (ripple.isRightClick) AmberWarn else CyanAccent
                drawCircle(
                    color = ringColor.copy(alpha = 0.85f),
                    radius = 18.dp.toPx(),
                    center = ripple.screenPos,
                    style = Stroke(width = 2.5.dp.toPx())
                )
            }
        }

        // Indicador mientras se establece el stream inicial
        val waitingForFirstVideo = (streamMode == ActiveStreamMode.NONE) ||
            (streamMode == ActiveStreamMode.JPEG && frame == null)

        if (waitingForFirstVideo) {
            Column(
                modifier = Modifier.align(Alignment.Center),
                horizontalAlignment = Alignment.CenterHorizontally,
                verticalArrangement = Arrangement.spacedBy(12.dp)
            ) {
                CircularProgressIndicator(color = CyanAccent)
                Text(
                    text = if (isStreaming) "Iniciando decodificador de hardware..." else "Conectando stream de baja latencia...",
                    color = Color.White,
                    style = MaterialTheme.typography.bodyMedium
                )
            }
        }

        val shortCodecBadge = when {
            streamMode == ActiveStreamMode.H264 && streamEncoderLabel.contains("GPU", ignoreCase = true) -> "H.264 GPU"
            streamMode == ActiveStreamMode.H264 -> "H.264"
            streamMode == ActiveStreamMode.JPEG -> "JPEG"
            else -> "..."
        }

        // Barra flotante colapsable (HUD semitransparente)
        Column(
            modifier = Modifier
                .align(Alignment.TopStart)
                .padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp)
        ) {
            if (!hudExpanded) {
                Row(
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Surface(
                        onClick = { hudExpanded = true },
                        shape = RoundedCornerShape(50),
                        color = SlateSurface.copy(alpha = 0.82f),
                        border = BorderStroke(1.dp, CyanAccent.copy(alpha = 0.5f))
                    ) {
                        Row(
                            modifier = Modifier.padding(horizontal = 12.dp, vertical = 7.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(6.dp)
                        ) {
                            Icon(
                                imageVector = Icons.Default.Tune,
                                contentDescription = "Abrir controles HUD",
                                tint = CyanAccent,
                                modifier = Modifier.size(16.dp)
                            )
                            Text(
                                text = "$fps FPS • $shortCodecBadge • ${String.format(Locale.US, "%.1fx", zoomScale)}",
                                style = MaterialTheme.typography.labelMedium,
                                color = Color.White,
                                fontWeight = FontWeight.SemiBold
                            )
                        }
                    }

                    Surface(
                        onClick = onExit,
                        shape = RoundedCornerShape(50),
                        color = SlateSurface.copy(alpha = 0.82f),
                        border = BorderStroke(1.dp, SlateBorder)
                    ) {
                        Icon(
                            imageVector = Icons.Default.Close,
                            contentDescription = "Salir de pantalla completa",
                            tint = Color.White,
                            modifier = Modifier
                                .padding(7.dp)
                                .size(17.dp)
                        )
                    }
                }
            } else {
                Surface(
                    shape = RoundedCornerShape(18.dp),
                    color = SlateSurface.copy(alpha = 0.90f),
                    border = BorderStroke(1.dp, CyanAccent.copy(alpha = 0.55f))
                ) {
                    Column(
                        modifier = Modifier
                            .padding(12.dp)
                            .width(350.dp),
                        verticalArrangement = Arrangement.spacedBy(8.dp)
                    ) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.SpaceBetween
                        ) {
                            AssistChip(
                                onClick = onExit,
                                label = { Text("Salir", fontWeight = FontWeight.Bold) },
                                leadingIcon = {
                                    Icon(
                                        imageVector = Icons.AutoMirrored.Filled.ExitToApp,
                                        contentDescription = null,
                                        modifier = Modifier.size(16.dp)
                                    )
                                },
                                colors = AssistChipDefaults.assistChipColors(
                                    containerColor = SlateSurfaceHigh
                                )
                            )

                            FilterChip(
                                selected = isDirectTouchMode,
                                onClick = { isDirectTouchMode = !isDirectTouchMode },
                                label = {
                                    Text(if (isDirectTouchMode) "Touch Directo" else "Mover Zoom")
                                },
                                leadingIcon = {
                                    Icon(
                                        imageVector = if (isDirectTouchMode) {
                                            Icons.Default.TouchApp
                                        } else {
                                            Icons.Default.OpenWith
                                        },
                                        contentDescription = null,
                                        modifier = Modifier.size(16.dp)
                                    )
                                },
                                colors = FilterChipDefaults.filterChipColors(
                                    selectedContainerColor = CyanDim,
                                    selectedLabelColor = CyanAccent
                                )
                            )

                            IconButton(onClick = onTogglePcAudio) {
                                Icon(
                                    imageVector = if (isPcAudioStreaming) {
                                        Icons.AutoMirrored.Filled.VolumeUp
                                    } else {
                                        Icons.AutoMirrored.Filled.VolumeOff
                                    },
                                    contentDescription = "Audio del PC en el celular",
                                    tint = if (isPcAudioStreaming) CyanAccent else TextSecondary
                                )
                            }

                            IconButton(onClick = { showKeyboardBar = !showKeyboardBar }) {
                                Icon(
                                    imageVector = Icons.Default.Keyboard,
                                    contentDescription = "Teclado",
                                    tint = if (showKeyboardBar) CyanAccent else Color.White
                                )
                            }

                            IconButton(onClick = { hudExpanded = false }) {
                                Icon(
                                    imageVector = Icons.Default.ExpandLess,
                                    contentDescription = "Colapsar HUD",
                                    tint = TextSecondary
                                )
                            }
                        }

                        if (streamEncoderLabel.isNotBlank()) {
                            Text(
                                text = "Motor: $streamEncoderLabel (${effectiveVideoSize.width}x${effectiveVideoSize.height} @ $fps FPS)",
                                style = MaterialTheme.typography.labelMedium,
                                color = CyanAccent
                            )
                        }

                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .horizontalScroll(rememberScrollState()),
                            horizontalArrangement = Arrangement.spacedBy(6.dp)
                        ) {
                            if (zoomScale > 1.01f) {
                                AssistChip(
                                    onClick = {
                                        zoomScale = 1f
                                        panOffset = Offset.Zero
                                    },
                                    label = { Text("Reset 1x") },
                                    leadingIcon = {
                                        Icon(
                                            imageVector = Icons.Default.CenterFocusStrong,
                                            contentDescription = null,
                                            modifier = Modifier.size(16.dp)
                                        )
                                    }
                                )
                            }

                            AssistChip(
                                onClick = { onSendKeyCombo(listOf("ESC")) },
                                label = { Text("Esc") }
                            )
                            AssistChip(
                                onClick = { onSendKeyCombo(listOf("WIN")) },
                                label = { Text("Win") }
                            )
                            AssistChip(
                                onClick = { onSendKeyCombo(listOf("ALT", "TAB")) },
                                label = { Text("Alt+Tab") }
                            )
                            AssistChip(
                                onClick = {
                                    onTouchTap(
                                        lastSelectedNormPos.x,
                                        lastSelectedNormPos.y,
                                        selectedMonitor,
                                        "left",
                                        true
                                    )
                                },
                                label = { Text("Doble Clic") }
                            )
                            AssistChip(
                                onClick = {
                                    onTouchTap(
                                        lastSelectedNormPos.x,
                                        lastSelectedNormPos.y,
                                        selectedMonitor,
                                        "right",
                                        false
                                    )
                                },
                                label = { Text("Clic Der") }
                            )
                        }

                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .horizontalScroll(rememberScrollState()),
                            horizontalArrangement = Arrangement.spacedBy(6.dp),
                            verticalAlignment = Alignment.CenterVertically
                        ) {
                            Text(
                                text = "Modo:",
                                style = MaterialTheme.typography.labelMedium,
                                color = TextSecondary
                            )
                            StreamQualityPreset.entries.forEach { preset ->
                                FilterChip(
                                    selected = qualityPreset == preset,
                                    onClick = { qualityPreset = preset },
                                    label = { Text(preset.label) },
                                    colors = FilterChipDefaults.filterChipColors(
                                        selectedContainerColor = CyanDim,
                                        selectedLabelColor = CyanAccent
                                    )
                                )
                            }

                            if (monitors.size > 1) {
                                Spacer(modifier = Modifier.width(6.dp))
                                Text(
                                    text = "Monitor:",
                                    style = MaterialTheme.typography.labelMedium,
                                    color = TextSecondary
                                )
                                monitors.forEach { mon ->
                                    FilterChip(
                                        selected = selectedMonitor == mon.index,
                                        onClick = {
                                            selectedMonitor = mon.index
                                            zoomScale = 1f
                                            panOffset = Offset.Zero
                                        },
                                        label = { Text("M${mon.index + 1}") },
                                        colors = FilterChipDefaults.filterChipColors(
                                            selectedContainerColor = CyanDim,
                                            selectedLabelColor = CyanAccent
                                        )
                                    )
                                }
                            }
                        }
                    }
                }
            }

            if (showKeyboardBar) {
                Surface(
                    shape = RoundedCornerShape(16.dp),
                    color = SlateSurface.copy(alpha = 0.92f),
                    border = BorderStroke(1.dp, CyanAccent.copy(alpha = 0.5f))
                ) {
                    Row(
                        modifier = Modifier
                            .padding(horizontal = 10.dp, vertical = 6.dp)
                            .width(350.dp),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(6.dp)
                    ) {
                        OutlinedTextField(
                            value = keyboardText,
                            onValueChange = { keyboardText = it },
                            modifier = Modifier.weight(1f),
                            singleLine = true,
                            placeholder = { Text("Escribir en PC...") },
                            keyboardOptions = KeyboardOptions(imeAction = ImeAction.Send),
                            keyboardActions = KeyboardActions(
                                onSend = {
                                    if (keyboardText.isNotEmpty()) {
                                        onSendText(keyboardText)
                                        keyboardText = ""
                                    }
                                }
                            ),
                            shape = RoundedCornerShape(12.dp)
                        )

                        IconButton(onClick = { onSendKeyCombo(listOf("BACKSPACE")) }) {
                            Icon(
                                imageVector = Icons.AutoMirrored.Filled.Backspace,
                                contentDescription = "Borrar",
                                tint = TextSecondary
                            )
                        }
                        IconButton(onClick = { onSendKeyCombo(listOf("ENTER")) }) {
                            Icon(
                                imageVector = Icons.AutoMirrored.Filled.KeyboardReturn,
                                contentDescription = "Enter",
                                tint = TextSecondary
                            )
                        }
                        IconButton(
                            onClick = {
                                if (keyboardText.isNotEmpty()) {
                                    onSendText(keyboardText)
                                    keyboardText = ""
                                }
                            }
                        ) {
                            Icon(
                                imageVector = Icons.AutoMirrored.Filled.Send,
                                contentDescription = "Enviar",
                                tint = CyanAccent
                            )
                        }
                    }
                }
            }
        }
    }
}

private fun mapScreenToPcNormalized(
    screenPos: Offset,
    viewSize: IntSize,
    videoSize: IntSize,
    zoomScale: Float,
    panOffset: Offset,
    clampToEdges: Boolean = false
): Offset? {
    if (viewSize.width <= 0 || viewSize.height <= 0 || videoSize.width <= 0 || videoSize.height <= 0) {
        return null
    }

    val viewW = viewSize.width.toFloat()
    val viewH = viewSize.height.toFloat()
    val imgW = videoSize.width.toFloat()
    val imgH = videoSize.height.toFloat()

    val fitScale = min(viewW / imgW, viewH / imgH)
    val baseDrawW = imgW * fitScale
    val baseDrawH = imgH * fitScale
    val baseLeft = (viewW - baseDrawW) / 2f
    val baseTop = (viewH - baseDrawH) / 2f

    val cx = viewW / 2f
    val cy = viewH / 2f

    val unzoomedX = (screenPos.x - panOffset.x - cx) / zoomScale + cx
    val unzoomedY = (screenPos.y - panOffset.y - cy) / zoomScale + cy

    val rawNx = (unzoomedX - baseLeft) / baseDrawW
    val rawNy = (unzoomedY - baseTop) / baseDrawH

    if (!clampToEdges) {
        if (rawNx < -0.015f || rawNx > 1.015f || rawNy < -0.015f || rawNy > 1.015f) {
            return null
        }
    }

    return Offset(
        x = rawNx.coerceIn(0f, 1f),
        y = rawNy.coerceIn(0f, 1f)
    )
}

private fun clampPanOffset(
    candidate: Offset,
    viewSize: IntSize,
    zoomScale: Float
): Offset {
    if (zoomScale <= 1.01f || viewSize.width <= 0 || viewSize.height <= 0) {
        return Offset.Zero
    }
    val maxX = max(0f, (viewSize.width * (zoomScale - 1f)) / 2f)
    val maxY = max(0f, (viewSize.height * (zoomScale - 1f)) / 2f)
    return Offset(
        x = candidate.x.coerceIn(-maxX, maxX),
        y = candidate.y.coerceIn(-maxY, maxY)
    )
}

private tailrec fun Context.findActivity(): Activity? = when (this) {
    is Activity -> this
    is ContextWrapper -> baseContext.findActivity()
    else -> null
}
