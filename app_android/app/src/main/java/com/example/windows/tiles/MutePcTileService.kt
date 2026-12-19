package com.example.windows.tiles

import android.service.quicksettings.Tile
import android.service.quicksettings.TileService
import android.widget.Toast
import com.example.windows.data.PcControlRepository
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch

class MutePcTileService : TileService() {

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

    override fun onStartListening() {
        super.onStartListening()
        qsTile?.apply {
            label = "Silenciar PC"
            updateTile()
        }
    }

    override fun onClick() {
        super.onClick()
        scope.launch {
            val res = PcControlRepository.executeBackgroundQuickAction(applicationContext, "mute")
            res.fold(
                onSuccess = { dto ->
                    qsTile?.apply {
                        state = if (dto.isMuted) Tile.STATE_ACTIVE else Tile.STATE_INACTIVE
                        label = if (dto.isMuted) "PC Silenciado" else "Silenciar PC"
                        updateTile()
                    }
                    Toast.makeText(
                        applicationContext,
                        if (dto.isMuted) "PC silenciado" else "Audio del PC activado (${dto.volumeLevel}%)",
                        Toast.LENGTH_SHORT
                    ).show()
                },
                onFailure = { err ->
                    Toast.makeText(
                        applicationContext,
                        "Error al silenciar PC: ${err.message ?: "Sin conexión"}",
                        Toast.LENGTH_SHORT
                    ).show()
                }
            )
        }
    }

    override fun onDestroy() {
        scope.cancel()
        super.onDestroy()
    }
}
