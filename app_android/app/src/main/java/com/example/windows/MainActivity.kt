package com.example.windows

import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.view.HapticFeedbackConstants
import android.view.KeyEvent
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.viewModels
import androidx.biometric.BiometricManager
import androidx.biometric.BiometricPrompt
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Fingerprint
import androidx.compose.material3.Button
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.fragment.app.FragmentActivity
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.example.windows.ui.PcControlApp
import com.example.windows.ui.PcControlViewModel
import com.example.windows.ui.theme.CyanAccent
import com.example.windows.ui.theme.ObsidianBg
import com.example.windows.ui.theme.PcControlHubTheme
import com.example.windows.ui.theme.TextSecondary

class MainActivity : FragmentActivity() {

    private val viewModel: PcControlViewModel by viewModels()
    private var sessionUnlocked by mutableStateOf(false)
    private var initialPromptShown = false

    private val localNetworkPermissionLauncher = registerForActivityResult(
        ActivityResultContracts.RequestPermission()
    ) { granted ->
        if (granted) {
            viewModel.reconnectNow()
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        requestLocalNetworkPermissionIfNeeded()

        enableEdgeToEdge(
            statusBarStyle = SystemBarStyle.dark(android.graphics.Color.TRANSPARENT),
            navigationBarStyle = SystemBarStyle.dark(android.graphics.Color.rgb(19, 24, 34))
        )

        handleShareIntentIfPresent(intent)

        setContent {
            PcControlHubTheme {
                val settings by viewModel.settings.collectAsStateWithLifecycle()
                val requiresUnlock = settings.biometricLockEnabled && !sessionUnlocked

                LaunchedEffect(requiresUnlock) {
                    if (requiresUnlock && !initialPromptShown) {
                        initialPromptShown = true
                        promptBiometricVerification(
                            title = "Desbloquear PC Control Hub",
                            subtitle = "Autentícate con tu huella o rostro para controlar tu PC"
                        ) {
                            sessionUnlocked = true
                        }
                    }
                }

                if (requiresUnlock) {
                    Column(
                        modifier = Modifier
                            .fillMaxSize()
                            .background(ObsidianBg)
                            .padding(32.dp),
                        horizontalAlignment = Alignment.CenterHorizontally,
                        verticalArrangement = Arrangement.Center
                    ) {
                        Icon(
                            imageVector = Icons.Default.Fingerprint,
                            contentDescription = null,
                            tint = CyanAccent,
                            modifier = Modifier.size(72.dp)
                        )
                        Spacer(modifier = Modifier.height(16.dp))
                        Text(
                            text = "PC Control Hub Protegido",
                            style = MaterialTheme.typography.headlineSmall,
                            fontWeight = FontWeight.Bold
                        )
                        Spacer(modifier = Modifier.height(8.dp))
                        Text(
                            text = "Verifica tu identidad para acceder al control remoto de tu equipo.",
                            color = TextSecondary,
                            textAlign = TextAlign.Center
                        )
                        Spacer(modifier = Modifier.height(24.dp))
                        Button(
                            onClick = {
                                promptBiometricVerification(
                                    title = "Desbloquear PC Control Hub",
                                    subtitle = "Autentícate para continuar"
                                ) {
                                    sessionUnlocked = true
                                }
                            },
                            shape = RoundedCornerShape(14.dp)
                        ) {
                            Text("Desbloquear con Huella / PIN", fontWeight = FontWeight.Bold)
                        }
                    }
                } else {
                    PcControlApp(
                        vm = viewModel,
                        onRequireBiometricForAction = { onAuthorized ->
                            promptBiometricVerification(
                                title = "Confirmar Acción Crítica en el PC",
                                subtitle = "Verifica tu huella para apagar o reiniciar el equipo",
                                onSuccess = onAuthorized
                            )
                        }
                    )
                }
            }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        handleShareIntentIfPresent(intent)
    }

    override fun onKeyDown(keyCode: Int, event: KeyEvent?): Boolean {
        val unlocked = !viewModel.settings.value.biometricLockEnabled || sessionUnlocked
        if (unlocked) {
            when (keyCode) {
                KeyEvent.KEYCODE_VOLUME_UP -> {
                    if (viewModel.adjustPcVolumeFromHardwareButton(+5)) {
                        window.decorView.performHapticFeedback(HapticFeedbackConstants.CLOCK_TICK)
                        return true
                    }
                }
                KeyEvent.KEYCODE_VOLUME_DOWN -> {
                    if (viewModel.adjustPcVolumeFromHardwareButton(-5)) {
                        window.decorView.performHapticFeedback(HapticFeedbackConstants.CLOCK_TICK)
                        return true
                    }
                }
            }
        }
        return super.onKeyDown(keyCode, event)
    }

    private fun handleShareIntentIfPresent(incoming: Intent?) {
        if (incoming == null) return

        when (incoming.action) {
            Intent.ACTION_SEND -> {
                val type = incoming.type.orEmpty()
                val streamUri = readParcelableUri(incoming, Intent.EXTRA_STREAM)
                if (streamUri != null) {
                    viewModel.handleIncomingShareFiles(this, listOf(streamUri))
                } else if (type.startsWith("text/")) {
                    val sharedText = incoming.getStringExtra(Intent.EXTRA_TEXT).orEmpty()
                    if (sharedText.isNotBlank()) {
                        viewModel.handleIncomingShareText(sharedText)
                    }
                }
                incoming.action = Intent.ACTION_MAIN
            }

            Intent.ACTION_SEND_MULTIPLE -> {
                val uris = readParcelableUriList(incoming, Intent.EXTRA_STREAM)
                if (uris.isNotEmpty()) {
                    viewModel.handleIncomingShareFiles(this, uris)
                }
                incoming.action = Intent.ACTION_MAIN
            }
        }
    }

    private fun readParcelableUri(intent: Intent, key: String): Uri? {
        return if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            intent.getParcelableExtra(key, Uri::class.java)
        } else {
            @Suppress("DEPRECATION")
            intent.getParcelableExtra(key)
        }
    }

    private fun readParcelableUriList(intent: Intent, key: String): List<Uri> {
        return if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            intent.getParcelableArrayListExtra(key, Uri::class.java).orEmpty()
        } else {
            @Suppress("DEPRECATION")
            intent.getParcelableArrayListExtra<Uri>(key).orEmpty()
        }
    }

    private fun promptBiometricVerification(
        title: String,
        subtitle: String,
        onSuccess: () -> Unit
    ) {
        val authenticators = BiometricManager.Authenticators.BIOMETRIC_STRONG or
            BiometricManager.Authenticators.BIOMETRIC_WEAK or
            BiometricManager.Authenticators.DEVICE_CREDENTIAL

        val canAuth = BiometricManager.from(this).canAuthenticate(authenticators)
        if (canAuth != BiometricManager.BIOMETRIC_SUCCESS) {
            // Device has no fingerprint/PIN enrolled; allow gracefully
            onSuccess()
            return
        }

        val executor = ContextCompat.getMainExecutor(this)
        val prompt = BiometricPrompt(
            this,
            executor,
            object : BiometricPrompt.AuthenticationCallback() {
                override fun onAuthenticationSucceeded(result: BiometricPrompt.AuthenticationResult) {
                    super.onAuthenticationSucceeded(result)
                    onSuccess()
                }
            }
        )

        val info = BiometricPrompt.PromptInfo.Builder()
            .setTitle(title)
            .setSubtitle(subtitle)
            .setAllowedAuthenticators(authenticators)
            .build()

        prompt.authenticate(info)
    }

    private fun requestLocalNetworkPermissionIfNeeded() {
        if (Build.VERSION.SDK_INT >= 36) {
            val permission = "android.permission.ACCESS_LOCAL_NETWORK"
            val status = ContextCompat.checkSelfPermission(this, permission)
            if (status != PackageManager.PERMISSION_GRANTED) {
                try {
                    localNetworkPermissionLauncher.launch(permission)
                } catch (_: Exception) {
                    // Older Android builds ignore unknown permission strings gracefully
                }
            }
        }
    }
}
