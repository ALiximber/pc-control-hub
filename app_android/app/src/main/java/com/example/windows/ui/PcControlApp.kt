package com.example.windows.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBars
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Apps
import androidx.compose.material.icons.filled.FolderOpen
import androidx.compose.material.icons.filled.MonitorHeart
import androidx.compose.material.icons.filled.TouchApp
import androidx.compose.material.icons.filled.Tune
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.NavigationBarItemDefaults
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewmodel.compose.viewModel
import androidx.navigation.NavGraph.Companion.findStartDestination
import androidx.navigation.compose.NavHost
import androidx.navigation.compose.composable
import androidx.navigation.compose.currentBackStackEntryAsState
import androidx.navigation.compose.rememberNavController
import com.example.windows.model.ConnectionStatus
import com.example.windows.ui.screens.AppsScreen
import com.example.windows.ui.screens.ControlScreen
import com.example.windows.ui.screens.FilesScreen
import com.example.windows.ui.screens.MediaScreen
import com.example.windows.ui.screens.MonitorScreen
import com.example.windows.ui.screens.PhoneWebcamScreen
import com.example.windows.ui.screens.ScreenMirrorScreen
import com.example.windows.ui.theme.AmberWarn
import com.example.windows.ui.theme.CoralDanger
import com.example.windows.ui.theme.CyanAccent
import com.example.windows.ui.theme.CyanDim
import com.example.windows.ui.theme.EmeraldOnline
import com.example.windows.ui.theme.ObsidianBg
import com.example.windows.ui.theme.SlateSurface
import com.example.windows.ui.theme.SlateSurfaceHigh
import com.example.windows.ui.theme.TextSecondary

private data class BottomDestination(
    val route: String,
    val label: String,
    val icon: ImageVector
)

private val NavDestinations = listOf(
    BottomDestination("control", "Control", Icons.Default.TouchApp),
    BottomDestination("media", "Media", Icons.Default.Tune),
    BottomDestination("apps", "Apps", Icons.Default.Apps),
    BottomDestination("files", "Archivos", Icons.Default.FolderOpen),
    BottomDestination("monitor", "Monitor", Icons.Default.MonitorHeart)
)

@Composable
fun PcControlApp(
    vm: PcControlViewModel = viewModel(),
    onRequireBiometricForAction: ((onAuthorized: () -> Unit) -> Unit)? = null
) {
    val context = LocalContext.current
    val navController = rememberNavController()
    val snackbarHostState = remember { SnackbarHostState() }

    val settings by vm.settings.collectAsStateWithLifecycle()
    val connectionStatus by vm.connectionStatus.collectAsStateWithLifecycle()
    val statusDetail by vm.statusDetail.collectAsStateWithLifecycle()
    val connectedHostname by vm.connectedHostname.collectAsStateWithLifecycle()
    val isPairing by vm.isPairing.collectAsStateWithLifecycle()
    val telemetry by vm.telemetry.collectAsStateWithLifecycle()
    val volumeState by vm.volumeState.collectAsStateWithLifecycle()
    val remoteClipboard by vm.remoteClipboard.collectAsStateWithLifecycle()
    val installedApps by vm.installedApps.collectAsStateWithLifecycle()
    val isLoadingApps by vm.isLoadingApps.collectAsStateWithLifecycle()
    val monitors by vm.monitors.collectAsStateWithLifecycle()
    val screenFrame by vm.screenFrame.collectAsStateWithLifecycle()
    val streamMode by vm.streamMode.collectAsStateWithLifecycle()
    val streamVideoSize by vm.streamVideoSize.collectAsStateWithLifecycle()
    val streamEncoderLabel by vm.streamEncoderLabel.collectAsStateWithLifecycle()
    val isScreenStreaming by vm.isScreenStreaming.collectAsStateWithLifecycle()
    val screenFps by vm.screenFps.collectAsStateWithLifecycle()
    val isPcAudioStreaming by vm.isPcAudioStreaming.collectAsStateWithLifecycle()
    val pcAudioStatus by vm.pcAudioStatus.collectAsStateWithLifecycle()
    val isPhoneCameraStreaming by vm.isPhoneCameraStreaming.collectAsStateWithLifecycle()
    val isPhoneMicStreaming by vm.isPhoneMicStreaming.collectAsStateWithLifecycle()
    val phoneCameraMjpegUrl by vm.phoneCameraMjpegUrl.collectAsStateWithLifecycle()
    val uploadProgress by vm.uploadProgress.collectAsStateWithLifecycle()
    val uploadingFileName by vm.uploadingFileName.collectAsStateWithLifecycle()
    val browseRoots by vm.browseRoots.collectAsStateWithLifecycle()
    val currentDirectory by vm.currentDirectory.collectAsStateWithLifecycle()
    val isLoadingDirectory by vm.isLoadingDirectory.collectAsStateWithLifecycle()
    val downloadState by vm.downloadState.collectAsStateWithLifecycle()

    LaunchedEffect(Unit) {
        vm.events.collect { message ->
            snackbarHostState.showSnackbar(message)
        }
    }

    val navBackStackEntry by navController.currentBackStackEntryAsState()
    val currentRoute = navBackStackEntry?.destination?.route ?: "control"
    val isImmersiveRoute = currentRoute == "screen_mirror" || currentRoute == "phone_webcam"

    Scaffold(
        modifier = Modifier.fillMaxSize(),
        containerColor = ObsidianBg,
        snackbarHost = { SnackbarHost(hostState = snackbarHostState) },
        topBar = {
            if (!isImmersiveRoute) {
                TopStatusHeader(
                    hostname = connectedHostname,
                    serverIp = settings.serverIp,
                    status = connectionStatus,
                    onTapStatus = {
                        if (currentRoute != "monitor") {
                            navController.navigate("monitor") {
                                popUpTo(navController.graph.findStartDestination().id) {
                                    saveState = true
                                }
                                launchSingleTop = true
                                restoreState = true
                            }
                        } else {
                            vm.reconnectNow()
                        }
                    }
                )
            }
        },
        bottomBar = {
            if (!isImmersiveRoute) {
                NavigationBar(
                    containerColor = SlateSurface,
                    tonalElevation = 0.dp
                ) {
                    NavDestinations.forEach { dest ->
                        val selected = currentRoute == dest.route
                        NavigationBarItem(
                            selected = selected,
                            onClick = {
                                if (!selected) {
                                    navController.navigate(dest.route) {
                                        popUpTo(navController.graph.findStartDestination().id) {
                                            saveState = true
                                        }
                                        launchSingleTop = true
                                        restoreState = true
                                    }
                                }
                            },
                            icon = {
                                Icon(
                                    imageVector = dest.icon,
                                    contentDescription = dest.label
                                )
                            },
                            label = {
                                Text(
                                    text = dest.label,
                                    fontWeight = if (selected) FontWeight.Bold else FontWeight.Normal
                                )
                            },
                            colors = NavigationBarItemDefaults.colors(
                                selectedIconColor = CyanAccent,
                                selectedTextColor = CyanAccent,
                                indicatorColor = CyanDim,
                                unselectedIconColor = TextSecondary,
                                unselectedTextColor = TextSecondary
                            )
                        )
                    }
                }
            }
        }
    ) { innerPadding ->
        NavHost(
            navController = navController,
            startDestination = "control",
            modifier = if (isImmersiveRoute) {
                Modifier.fillMaxSize()
            } else {
                Modifier
                    .fillMaxSize()
                    .padding(innerPadding)
            }
        ) {
            composable("control") {
                ControlScreen(
                    sensitivity = settings.trackpadSensitivity,
                    onOpenFullScreenMirror = {
                        navController.navigate("screen_mirror") {
                            launchSingleTop = true
                        }
                    },
                    onOpenPhoneWebcam = {
                        navController.navigate("phone_webcam") {
                            launchSingleTop = true
                        }
                    },
                    onMove = vm::onTrackpadMove,
                    onClick = vm::onMouseClick,
                    onScroll = vm::onTrackpadScroll,
                    onSendText = vm::sendText,
                    onSendKeyCombo = { keys -> vm.sendKeyCombo(*keys.toTypedArray()) }
                )
            }

            composable("phone_webcam") {
                PhoneWebcamScreen(
                    isCameraStreaming = isPhoneCameraStreaming,
                    isMicStreaming = isPhoneMicStreaming,
                    mjpegUrl = phoneCameraMjpegUrl,
                    onStartCameraStream = vm::startPhoneCameraStream,
                    onUpdateCameraMetadata = vm::updatePhoneCameraMetadata,
                    onSendCameraFrame = vm::sendPhoneCameraFrame,
                    onStopCameraStream = vm::stopPhoneCameraStream,
                    onStartMicStream = vm::startPhoneMicStream,
                    onSendMicChunk = vm::sendPhoneMicChunk,
                    onStopMicStream = vm::stopPhoneMicStream,
                    onExit = { navController.popBackStack() }
                )
            }

            composable("screen_mirror") {
                ScreenMirrorScreen(
                    frame = screenFrame,
                    streamMode = streamMode,
                    streamVideoSize = streamVideoSize,
                    streamEncoderLabel = streamEncoderLabel,
                    isStreaming = isScreenStreaming,
                    fps = screenFps,
                    monitors = monitors,
                    isPcAudioStreaming = isPcAudioStreaming,
                    onTogglePcAudio = vm::togglePcAudioStream,
                    onStartStream = vm::refreshMonitorsAndStartStream,
                    onAttachSurface = vm::attachScreenSurface,
                    onDetachSurface = vm::detachScreenSurface,
                    onStopStream = vm::stopScreenStream,
                    onTouchTap = vm::onMirrorTouchTap,
                    onTouchDown = vm::onMirrorTouchDown,
                    onTouchMove = vm::onMirrorTouchMove,
                    onTouchUp = vm::onMirrorTouchUp,
                    onTouchScroll = vm::onMirrorTouchScroll,
                    onSendText = vm::sendText,
                    onSendKeyCombo = { keys -> vm.sendKeyCombo(*keys.toTypedArray()) },
                    onExit = { navController.popBackStack() }
                )
            }

            composable("media") {
                MediaScreen(
                    volumeState = volumeState,
                    isPcAudioStreaming = isPcAudioStreaming,
                    pcAudioStatus = pcAudioStatus,
                    onTogglePcAudioStream = vm::togglePcAudioStream,
                    onVolumeChange = vm::setVolume,
                    onMediaAction = vm::sendMediaAction,
                    onPowerAction = { action ->
                        if (action != "lock" &&
                            settings.biometricLockEnabled &&
                            onRequireBiometricForAction != null
                        ) {
                            onRequireBiometricForAction {
                                vm.executePowerAction(action)
                            }
                        } else {
                            vm.executePowerAction(action)
                        }
                    }
                )
            }

            composable("apps") {
                AppsScreen(
                    installedApps = installedApps,
                    isLoadingApps = isLoadingApps,
                    onEnsureAppsLoaded = vm::loadInstalledAppsIfNeeded,
                    onReloadApps = { vm.reloadInstalledApps(forceRefresh = true) },
                    getCachedAppIcon = vm::getCachedAppIcon,
                    loadAppIcon = vm::fetchAppIcon,
                    onLaunchApp = vm::launchWindowsApp
                )
            }

            composable("files") {
                FilesScreen(
                    remoteClipboard = remoteClipboard,
                    uploadProgress = uploadProgress,
                    uploadingFileName = uploadingFileName,
                    onSendPhoneClipboard = { vm.sendPhoneClipboardToPc(context) },
                    onPullPcClipboard = { vm.pullPcClipboardToPhone(context) },
                    onSendCustomClipboard = vm::sendCustomClipboardTextToPc,
                    onOpenUrlOnPc = vm::openUrlOnPc,
                    onSelectFileToUpload = { uri -> vm.uploadDocument(context, uri) },
                    browseRoots = browseRoots,
                    currentDirectory = currentDirectory,
                    isLoadingDirectory = isLoadingDirectory,
                    downloadState = downloadState,
                    onEnsureBrowseInitialized = vm::ensureBrowseInitialized,
                    onOpenRemoteDirectory = vm::openRemoteDirectory,
                    onReloadDirectory = vm::reloadCurrentDirectory,
                    onDownloadFile = { entry -> vm.downloadRemoteFile(context, entry) },
                    onCancelDownload = vm::cancelDownload,
                    onDismissDownloadBanner = vm::dismissDownloadBanner,
                    onOpenDownloadedFile = { uriStr, mime ->
                        vm.openDownloadedFile(context, uriStr, mime)
                    }
                )
            }

            composable("monitor") {
                MonitorScreen(
                    telemetry = telemetry,
                    connectionStatus = connectionStatus,
                    statusDetail = statusDetail,
                    connectedHostname = connectedHostname,
                    isPairing = isPairing,
                    settings = settings,
                    onQrCodeScanned = vm::handleScannedQrCode,
                    onRequestManualApproval = vm::requestManualApproval,
                    onSaveAndConnect = vm::saveAndConnect,
                    onSelectProfile = vm::selectSavedProfile,
                    onDeleteProfile = vm::deleteSavedProfile,
                    onSensitivityChanged = vm::updateSensitivity,
                    onBiometricToggle = vm::setBiometricLockEnabled,
                    onHardwareVolumeToggle = vm::setHardwareVolumeControlEnabled,
                    onVerifyHealth = vm::verifyHealth
                )
            }
        }
    }
}

@Composable
private fun TopStatusHeader(
    hostname: String,
    serverIp: String,
    status: ConnectionStatus,
    onTapStatus: () -> Unit
) {
    val dotColor = when (status) {
        ConnectionStatus.CONNECTED -> EmeraldOnline
        ConnectionStatus.CONNECTING, ConnectionStatus.RECONNECTING -> AmberWarn
        ConnectionStatus.AUTH_ERROR -> CoralDanger
        ConnectionStatus.DISCONNECTED -> TextSecondary
    }

    val badgeText = when (status) {
        ConnectionStatus.CONNECTED -> hostname.ifBlank { serverIp.ifBlank { "Conectado" } }
        ConnectionStatus.CONNECTING -> "Conectando..."
        ConnectionStatus.RECONNECTING -> "Reconectando..."
        ConnectionStatus.AUTH_ERROR -> "Escanear QR"
        ConnectionStatus.DISCONNECTED -> "Escanear QR"
    }

    Row(
        modifier = Modifier
            .fillMaxWidth()
            .background(SlateSurface)
            .windowInsetsPadding(WindowInsets.statusBars)
            .padding(horizontal = 16.dp, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.SpaceBetween
    ) {
        Text(
            text = "PC Control Hub",
            style = MaterialTheme.typography.titleMedium,
            fontWeight = FontWeight.Bold
        )

        Surface(
            onClick = onTapStatus,
            shape = RoundedCornerShape(50),
            color = SlateSurfaceHigh
        ) {
            Row(
                modifier = Modifier.padding(horizontal = 12.dp, vertical = 6.dp),
                verticalAlignment = Alignment.CenterVertically
            ) {
                Box(
                    modifier = Modifier
                        .size(8.dp)
                        .clip(CircleShape)
                        .background(dotColor)
                )
                Spacer(modifier = Modifier.width(6.dp))
                Text(
                    text = badgeText,
                    style = MaterialTheme.typography.labelMedium,
                    color = dotColor,
                    fontWeight = FontWeight.SemiBold
                )
            }
        }
    }
}
