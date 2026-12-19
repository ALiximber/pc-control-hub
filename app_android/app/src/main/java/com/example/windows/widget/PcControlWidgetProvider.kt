package com.example.windows.widget

import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.Context
import android.content.Intent
import android.widget.RemoteViews
import android.widget.Toast
import com.example.windows.MainActivity
import com.example.windows.R
import com.example.windows.data.PcControlRepository
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch

class PcControlWidgetProvider : AppWidgetProvider() {

    override fun onUpdate(
        context: Context,
        appWidgetManager: AppWidgetManager,
        appWidgetIds: IntArray
    ) {
        for (widgetId in appWidgetIds) {
            updateWidgetViews(context, appWidgetManager, widgetId)
        }
    }

    override fun onReceive(context: Context, intent: Intent) {
        super.onReceive(context, intent)
        if (intent.action == ACTION_QUICK_COMMAND) {
            val cmd = intent.getStringExtra(EXTRA_COMMAND).orEmpty()
            if (cmd.isNotBlank()) {
                val pendingResult = goAsync()
                val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
                scope.launch {
                    try {
                        val res = PcControlRepository.executeBackgroundQuickAction(context, cmd)
                        res.onFailure { err ->
                            Toast.makeText(
                                context,
                                "PC Control Hub: ${err.message ?: "PC sin conexión"}",
                                Toast.LENGTH_SHORT
                            ).show()
                        }
                    } finally {
                        pendingResult.finish()
                    }
                }
            }
        }
    }

    companion object {
        private const val ACTION_QUICK_COMMAND = "com.example.windows.widget.ACTION_QUICK_COMMAND"
        private const val EXTRA_COMMAND = "extra_command"

        private fun updateWidgetViews(
            context: Context,
            manager: AppWidgetManager,
            widgetId: Int
        ) {
            val views = RemoteViews(context.packageName, R.layout.widget_pc_control)

            val openAppIntent = Intent(context, MainActivity::class.java)
            val openAppPi = PendingIntent.getActivity(
                context,
                100,
                openAppIntent,
                PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
            )
            views.setOnClickPendingIntent(R.id.widget_title, openAppPi)

            views.setOnClickPendingIntent(R.id.btn_widget_mute, buildCommandPendingIntent(context, "mute", 101))
            views.setOnClickPendingIntent(R.id.btn_widget_voldown, buildCommandPendingIntent(context, "vol_down", 102))
            views.setOnClickPendingIntent(R.id.btn_widget_play, buildCommandPendingIntent(context, "play_pause", 103))
            views.setOnClickPendingIntent(R.id.btn_widget_volup, buildCommandPendingIntent(context, "vol_up", 104))
            views.setOnClickPendingIntent(R.id.btn_widget_lock, buildCommandPendingIntent(context, "lock", 105))

            manager.updateAppWidget(widgetId, views)
        }

        private fun buildCommandPendingIntent(
            context: Context,
            command: String,
            requestCode: Int
        ): PendingIntent {
            val intent = Intent(context, PcControlWidgetProvider::class.java).apply {
                action = ACTION_QUICK_COMMAND
                putExtra(EXTRA_COMMAND, command)
            }
            return PendingIntent.getBroadcast(
                context,
                requestCode,
                intent,
                PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
            )
        }
    }
}
