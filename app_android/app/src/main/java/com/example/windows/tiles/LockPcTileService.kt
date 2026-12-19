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

class LockPcTileService : TileService() {

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

    override fun onStartListening() {
        super.onStartListening()
        qsTile?.apply {
            label = "Bloquear PC"
            state = Tile.STATE_INACTIVE
            updateTile()
        }
    }

    override fun onClick() {
        super.onClick()
        qsTile?.apply {
            state = Tile.STATE_ACTIVE
            updateTile()
        }

        scope.launch {
            val res = PcControlRepository.executeBackgroundQuickAction(applicationContext, "lock")
            res.fold(
                onSuccess = {
                    Toast.makeText(applicationContext, "PC bloqueado", Toast.LENGTH_SHORT).show()
                },
                onFailure = { err ->
                    Toast.makeText(
                        applicationContext,
                        "No se pudo bloquear PC: ${err.message ?: "Sin conexión"}",
                        Toast.LENGTH_SHORT
                    ).show()
                }
            )
            qsTile?.apply {
                state = Tile.STATE_INACTIVE
                updateTile()
            }
        }
    }

    override fun onDestroy() {
        scope.cancel()
        super.onDestroy()
    }
}
