package com.example.windows

import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.view.HapticFeedbackConstants
import android.view.KeyEvent
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.viewModels
import androidx.core.content.ContextCompat
import com.example.windows.ui.PcControlApp
import com.example.windows.ui.PcControlViewModel
import com.example.windows.ui.theme.PcControlHubTheme

class MainActivity : ComponentActivity() {

    private val viewModel: PcControlViewModel by viewModels()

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
                PcControlApp(vm = viewModel)
            }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        handleShareIntentIfPresent(intent)
    }

    override fun onKeyDown(keyCode: Int, event: KeyEvent?): Boolean {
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
