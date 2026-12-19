package com.example.windows

import android.content.pm.PackageManager
import android.os.Build
import android.os.Bundle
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
        setContent {
            PcControlHubTheme {
                PcControlApp(vm = viewModel)
            }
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
