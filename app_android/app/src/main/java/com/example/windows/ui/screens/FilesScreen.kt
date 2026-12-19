package com.example.windows.ui.screens

import android.net.Uri
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.InsertDriveFile
import androidx.compose.material.icons.automirrored.filled.OpenInNew
import androidx.compose.material.icons.filled.ArrowUpward
import androidx.compose.material.icons.filled.AudioFile
import androidx.compose.material.icons.filled.Clear
import androidx.compose.material.icons.filled.Close
import androidx.compose.material.icons.filled.CloudUpload
import androidx.compose.material.icons.filled.ContentPasteGo
import androidx.compose.material.icons.filled.Description
import androidx.compose.material.icons.filled.Download
import androidx.compose.material.icons.filled.Folder
import androidx.compose.material.icons.filled.FolderZip
import androidx.compose.material.icons.filled.Image
import androidx.compose.material.icons.filled.LaptopWindows
import androidx.compose.material.icons.filled.Movie
import androidx.compose.material.icons.filled.PictureAsPdf
import androidx.compose.material.icons.filled.Public
import androidx.compose.material.icons.filled.Refresh
import androidx.compose.material.icons.filled.Search
import androidx.compose.material.icons.filled.Storage
import androidx.compose.material.icons.filled.SwapVert
import androidx.compose.material.icons.filled.Upload
import androidx.compose.material3.AssistChip
import androidx.compose.material3.AssistChipDefaults
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedCard
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.SegmentedButton
import androidx.compose.material3.SegmentedButtonDefaults
import androidx.compose.material3.SingleChoiceSegmentedButtonRow
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.example.windows.model.BrowseRootItem
import com.example.windows.model.DirectoryListingResponse
import com.example.windows.model.DownloadTaskState
import com.example.windows.model.RemoteFileEntry
import com.example.windows.ui.theme.AmberWarn
import com.example.windows.ui.theme.CoralDanger
import com.example.windows.ui.theme.CyanAccent
import com.example.windows.ui.theme.CyanDim
import com.example.windows.ui.theme.EmeraldOnline
import com.example.windows.ui.theme.SlateBorder
import com.example.windows.ui.theme.SlateSurface
import com.example.windows.ui.theme.SlateSurfaceHigh
import com.example.windows.ui.theme.TextSecondary
import java.util.Locale
import kotlin.math.roundToInt

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun FilesScreen(
    remoteClipboard: String,
    uploadProgress: Float?,
    uploadingFileName: String,
    onSendPhoneClipboard: () -> Unit,
    onPullPcClipboard: () -> Unit,
    onSendCustomClipboard: (String) -> Unit,
    onOpenUrlOnPc: (String) -> Unit,
    onSelectFileToUpload: (Uri) -> Unit,
    browseRoots: List<BrowseRootItem>,
    currentDirectory: DirectoryListingResponse?,
    isLoadingDirectory: Boolean,
    downloadState: DownloadTaskState?,
    onEnsureBrowseInitialized: () -> Unit,
    onOpenRemoteDirectory: (String) -> Unit,
    onReloadDirectory: () -> Unit,
    onDownloadFile: (RemoteFileEntry) -> Unit,
    onCancelDownload: () -> Unit,
    onDismissDownloadBanner: () -> Unit,
    onOpenDownloadedFile: (uriString: String, mimeType: String) -> Unit
) {
    var selectedTab by rememberSaveable { mutableIntStateOf(0) }

    LaunchedEffect(selectedTab) {
        if (selectedTab == 1) {
            onEnsureBrowseInitialized()
        }
    }

    val parentPath = currentDirectory?.parentPath
    BackHandler(enabled = selectedTab == 1 && !parentPath.isNullOrBlank()) {
        if (!parentPath.isNullOrBlank()) {
            onOpenRemoteDirectory(parentPath)
        }
    }

    Column(
        modifier = Modifier
            .fillMaxSize()
            .padding(horizontal = 16.dp, vertical = 10.dp)
    ) {
        SingleChoiceSegmentedButtonRow(
            modifier = Modifier.fillMaxWidth()
        ) {
            SegmentedButton(
                selected = selectedTab == 0,
                onClick = { selectedTab = 0 },
                shape = SegmentedButtonDefaults.itemShape(index = 0, count = 2),
                colors = SegmentedButtonDefaults.colors(
                    activeContainerColor = CyanDim,
                    activeContentColor = CyanAccent,
                    inactiveContainerColor = SlateSurface
                ),
                icon = {
                    Icon(
                        imageVector = Icons.Default.SwapVert,
                        contentDescription = null,
                        modifier = Modifier.size(18.dp)
                    )
                },
                label = { Text("Subir y Clip", fontWeight = FontWeight.SemiBold) }
            )

            SegmentedButton(
                selected = selectedTab == 1,
                onClick = { selectedTab = 1 },
                shape = SegmentedButtonDefaults.itemShape(index = 1, count = 2),
                colors = SegmentedButtonDefaults.colors(
                    activeContainerColor = CyanDim,
                    activeContentColor = CyanAccent,
                    inactiveContainerColor = SlateSurface
                ),
                icon = {
                    Icon(
                        imageVector = Icons.Default.LaptopWindows,
                        contentDescription = null,
                        modifier = Modifier.size(18.dp)
                    )
                },
                label = { Text("Explorar PC", fontWeight = FontWeight.SemiBold) }
            )
        }

        Spacer(modifier = Modifier.height(12.dp))

        if (selectedTab == 0) {
            UploadAndClipboardContent(
                remoteClipboard = remoteClipboard,
                uploadProgress = uploadProgress,
                uploadingFileName = uploadingFileName,
                onSendPhoneClipboard = onSendPhoneClipboard,
                onPullPcClipboard = onPullPcClipboard,
                onSendCustomClipboard = onSendCustomClipboard,
                onOpenUrlOnPc = onOpenUrlOnPc,
                onSelectFileToUpload = onSelectFileToUpload
            )
        } else {
            PcFileExplorerContent(
                browseRoots = browseRoots,
                currentDirectory = currentDirectory,
                isLoadingDirectory = isLoadingDirectory,
                downloadState = downloadState,
                onOpenDirectory = onOpenRemoteDirectory,
                onReload = onReloadDirectory,
                onDownloadFile = onDownloadFile,
                onCancelDownload = onCancelDownload,
                onDismissDownloadBanner = onDismissDownloadBanner,
                onOpenDownloadedFile = onOpenDownloadedFile
            )
        }
    }
}

@Composable
private fun UploadAndClipboardContent(
    remoteClipboard: String,
    uploadProgress: Float?,
    uploadingFileName: String,
    onSendPhoneClipboard: () -> Unit,
    onPullPcClipboard: () -> Unit,
    onSendCustomClipboard: (String) -> Unit,
    onOpenUrlOnPc: (String) -> Unit,
    onSelectFileToUpload: (Uri) -> Unit
) {
    var manualText by remember { mutableStateOf("") }
    var urlInput by remember { mutableStateOf("") }

    val openDocumentLauncher = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.OpenDocument()
    ) { uri: Uri? ->
        if (uri != null) {
            onSelectFileToUpload(uri)
        }
    }

    Column(
        modifier = Modifier
            .fillMaxSize()
            .verticalScroll(rememberScrollState()),
        verticalArrangement = Arrangement.spacedBy(16.dp)
    ) {
        // Tarjeta de Portapapeles Bidireccional
        Card(
            modifier = Modifier.fillMaxWidth(),
            shape = RoundedCornerShape(20.dp),
            colors = CardDefaults.cardColors(containerColor = SlateSurface),
            border = BorderStroke(1.dp, SlateBorder)
        ) {
            Column(
                modifier = Modifier.padding(18.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp)
            ) {
                Text(
                    text = "Portapapeles Bidireccional",
                    style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.Bold
                )
                Text(
                    text = "Sincroniza texto entre tu teléfono y Windows 10 en primer plano.",
                    style = MaterialTheme.typography.labelMedium,
                    color = TextSecondary
                )

                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(10.dp)
                ) {
                    Button(
                        onClick = onSendPhoneClipboard,
                        modifier = Modifier.weight(1f),
                        shape = RoundedCornerShape(14.dp)
                    ) {
                        Icon(
                            imageVector = Icons.Default.Upload,
                            contentDescription = null,
                            modifier = Modifier.size(18.dp)
                        )
                        Spacer(modifier = Modifier.width(6.dp))
                        Text("Enviar portapapeles a PC", fontWeight = FontWeight.SemiBold)
                    }
                }

                FilledTonalButton(
                    onClick = onPullPcClipboard,
                    modifier = Modifier.fillMaxWidth(),
                    shape = RoundedCornerShape(14.dp)
                ) {
                    Icon(
                        imageVector = Icons.Default.Download,
                        contentDescription = null,
                        modifier = Modifier.size(18.dp)
                    )
                    Spacer(modifier = Modifier.width(6.dp))
                    Text("Traer portapapeles de PC", fontWeight = FontWeight.SemiBold)
                }

                Text(
                    text = "Vista previa sincronizada del PC:",
                    style = MaterialTheme.typography.labelMedium,
                    color = CyanAccent
                )

                Box(
                    modifier = Modifier
                        .fillMaxWidth()
                        .heightIn(min = 76.dp, max = 160.dp)
                        .clip(RoundedCornerShape(12.dp))
                        .background(SlateSurfaceHigh)
                        .padding(12.dp)
                ) {
                    Text(
                        text = remoteClipboard.ifEmpty { "(Sin texto sincronizado aún)" },
                        fontFamily = FontFamily.Monospace,
                        style = MaterialTheme.typography.bodyMedium,
                        color = if (remoteClipboard.isEmpty()) TextSecondary else MaterialTheme.colorScheme.onSurface
                    )
                }

                OutlinedTextField(
                    value = manualText,
                    onValueChange = { manualText = it },
                    modifier = Modifier.fillMaxWidth(),
                    label = { Text("O pega/escribe texto directo para el portapapeles PC") },
                    maxLines = 3,
                    shape = RoundedCornerShape(14.dp)
                )

                if (manualText.isNotEmpty()) {
                    FilledTonalButton(
                        onClick = {
                            onSendCustomClipboard(manualText)
                            manualText = ""
                        },
                        modifier = Modifier.align(Alignment.End),
                        shape = RoundedCornerShape(12.dp)
                    ) {
                        Icon(
                            imageVector = Icons.Default.ContentPasteGo,
                            contentDescription = null,
                            modifier = Modifier.size(18.dp)
                        )
                        Spacer(modifier = Modifier.width(6.dp))
                        Text("Copiar este texto en PC")
                    }
                }
            }
        }

        // Tarjeta Nueva: Abrir Enlace en el Navegador del PC + Compartir desde cualquier App
        Card(
            modifier = Modifier.fillMaxWidth(),
            shape = RoundedCornerShape(20.dp),
            colors = CardDefaults.cardColors(containerColor = SlateSurface),
            border = BorderStroke(1.dp, CyanAccent.copy(alpha = 0.45f))
        ) {
            Column(
                modifier = Modifier.padding(18.dp),
                verticalArrangement = Arrangement.spacedBy(10.dp)
            ) {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    Icon(
                        imageVector = Icons.Default.Public,
                        contentDescription = null,
                        tint = CyanAccent
                    )
                    Text(
                        text = "Abrir Enlace en PC y Compartir",
                        style = MaterialTheme.typography.titleMedium,
                        fontWeight = FontWeight.Bold
                    )
                }

                Text(
                    text = "Tip: Desde Chrome, YouTube o tu Galería de fotos, toca 'Compartir -> PC Control Hub' para mandar archivos o abrir links directo en el PC.",
                    style = MaterialTheme.typography.labelMedium,
                    color = TextSecondary
                )

                Row(
                    modifier = Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    OutlinedTextField(
                        value = urlInput,
                        onValueChange = { urlInput = it },
                        modifier = Modifier.weight(1f),
                        singleLine = true,
                        placeholder = { Text("https://youtube.com/...") },
                        shape = RoundedCornerShape(14.dp)
                    )

                    Button(
                        onClick = {
                            val raw = urlInput.trim()
                            if (raw.isNotEmpty()) {
                                val normalized = if (raw.startsWith("http://", true) ||
                                    raw.startsWith("https://", true)
                                ) {
                                    raw
                                } else {
                                    "https://$raw"
                                }
                                onOpenUrlOnPc(normalized)
                                urlInput = ""
                            }
                        },
                        enabled = urlInput.isNotBlank(),
                        modifier = Modifier.height(54.dp),
                        shape = RoundedCornerShape(14.dp)
                    ) {
                        Icon(
                            imageVector = Icons.AutoMirrored.Filled.OpenInNew,
                            contentDescription = "Abrir en PC"
                        )
                    }
                }
            }
        }

        // Tarjeta de Envío de Archivos (Celular -> PC)
        Card(
            modifier = Modifier.fillMaxWidth(),
            shape = RoundedCornerShape(20.dp),
            colors = CardDefaults.cardColors(containerColor = SlateSurface),
            border = BorderStroke(1.dp, SlateBorder)
        ) {
            Column(
                modifier = Modifier.padding(18.dp),
                verticalArrangement = Arrangement.spacedBy(14.dp)
            ) {
                Text(
                    text = "Subir Archivo al PC",
                    style = MaterialTheme.typography.titleMedium,
                    fontWeight = FontWeight.Bold
                )
                Text(
                    text = "Envía fotos, videos, PDFs o documentos directamente a Downloads\\PCControlHub en tu PC.",
                    style = MaterialTheme.typography.labelMedium,
                    color = TextSecondary
                )

                val isUploading = uploadProgress != null

                Button(
                    onClick = {
                        openDocumentLauncher.launch(arrayOf("*/*"))
                    },
                    enabled = !isUploading,
                    modifier = Modifier
                        .fillMaxWidth()
                        .height(52.dp),
                    shape = RoundedCornerShape(14.dp)
                ) {
                    Icon(
                        imageVector = Icons.Default.CloudUpload,
                        contentDescription = null
                    )
                    Spacer(modifier = Modifier.width(8.dp))
                    Text(
                        text = if (isUploading) "Subiendo archivo..." else "Enviar archivo a PC",
                        fontWeight = FontWeight.Bold
                    )
                }

                if (uploadProgress != null) {
                    val percent = (uploadProgress * 100f).roundToInt().coerceIn(0, 100)
                    Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        Row(
                            modifier = Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween
                        ) {
                            Text(
                                text = uploadingFileName.ifBlank { "Transfiriendo..." },
                                style = MaterialTheme.typography.labelMedium,
                                color = MaterialTheme.colorScheme.onSurface,
                                modifier = Modifier.weight(1f)
                            )
                            Text(
                                text = "$percent%",
                                style = MaterialTheme.typography.labelMedium,
                                color = CyanAccent,
                                fontWeight = FontWeight.Bold
                            )
                        }

                        LinearProgressIndicator(
                            progress = { uploadProgress.coerceIn(0f, 1f) },
                            modifier = Modifier
                                .fillMaxWidth()
                                .height(8.dp)
                                .clip(RoundedCornerShape(4.dp)),
                            color = CyanAccent,
                            trackColor = SlateSurfaceHigh
                        )
                    }
                }
            }
        }

        Spacer(modifier = Modifier.height(8.dp))
    }
}

@Composable
private fun PcFileExplorerContent(
    browseRoots: List<BrowseRootItem>,
    currentDirectory: DirectoryListingResponse?,
    isLoadingDirectory: Boolean,
    downloadState: DownloadTaskState?,
    onOpenDirectory: (String) -> Unit,
    onReload: () -> Unit,
    onDownloadFile: (RemoteFileEntry) -> Unit,
    onCancelDownload: () -> Unit,
    onDismissDownloadBanner: () -> Unit,
    onOpenDownloadedFile: (uriString: String, mimeType: String) -> Unit
) {
    var filterQuery by rememberSaveable(currentDirectory?.currentPath) { mutableStateOf("") }

    val entries = remember(currentDirectory, filterQuery) {
        val raw = currentDirectory?.entries.orEmpty()
        val q = filterQuery.trim()
        if (q.isEmpty()) raw else raw.filter { it.name.contains(q, ignoreCase = true) }
    }

    Column(
        modifier = Modifier.fillMaxSize(),
        verticalArrangement = Arrangement.spacedBy(10.dp)
    ) {
        // Accesos rápidos (Escritorio, Descargas, Documentos, Imágenes, C:\, etc.)
        if (browseRoots.isNotEmpty()) {
            LazyRow(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                items(browseRoots, key = { it.fullPath }) { root ->
                    val isCurrentRoot = currentDirectory?.currentPath
                        ?.equals(root.fullPath, ignoreCase = true) == true

                    AssistChip(
                        onClick = { onOpenDirectory(root.fullPath) },
                        label = {
                            val sub = if (root.kind == "drive" && root.totalBytes > 0L) {
                                " (${formatFileSize(root.freeBytes)} libres)"
                            } else {
                                ""
                            }
                            Text(
                                text = "${root.name}$sub",
                                fontWeight = if (isCurrentRoot) FontWeight.Bold else FontWeight.Medium
                            )
                        },
                        leadingIcon = {
                            Icon(
                                imageVector = if (root.kind == "drive") {
                                    Icons.Default.Storage
                                } else {
                                    Icons.Default.Folder
                                },
                                contentDescription = null,
                                tint = CyanAccent,
                                modifier = Modifier.size(16.dp)
                            )
                        },
                        colors = AssistChipDefaults.assistChipColors(
                            containerColor = if (isCurrentRoot) CyanDim else SlateSurfaceHigh
                        ),
                        border = BorderStroke(
                            1.dp,
                            if (isCurrentRoot) CyanAccent else SlateBorder
                        )
                    )
                }
            }
        }

        // Barra de ruta actual + botón Subir nivel + Recargar
        Card(
            modifier = Modifier.fillMaxWidth(),
            shape = RoundedCornerShape(14.dp),
            colors = CardDefaults.cardColors(containerColor = SlateSurface),
            border = BorderStroke(1.dp, SlateBorder)
        ) {
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 8.dp, vertical = 6.dp),
                verticalAlignment = Alignment.CenterVertically
            ) {
                val parent = currentDirectory?.parentPath
                IconButton(
                    onClick = { if (!parent.isNullOrBlank()) onOpenDirectory(parent) },
                    enabled = !parent.isNullOrBlank() && !isLoadingDirectory
                ) {
                    Icon(
                        imageVector = Icons.Default.ArrowUpward,
                        contentDescription = "Subir carpeta",
                        tint = if (!parent.isNullOrBlank()) CyanAccent else TextSecondary.copy(alpha = 0.35f)
                    )
                }

                Text(
                    text = currentDirectory?.currentPath ?: "Selecciona una unidad o carpeta...",
                    style = MaterialTheme.typography.labelMedium,
                    fontFamily = FontFamily.Monospace,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier
                        .weight(1f)
                        .padding(horizontal = 4.dp)
                )

                IconButton(
                    onClick = onReload,
                    enabled = !isLoadingDirectory
                ) {
                    if (isLoadingDirectory) {
                        CircularProgressIndicator(
                            modifier = Modifier.size(18.dp),
                            strokeWidth = 2.dp,
                            color = CyanAccent
                        )
                    } else {
                        Icon(
                            imageVector = Icons.Default.Refresh,
                            contentDescription = "Recargar carpeta",
                            tint = TextSecondary
                        )
                    }
                }
            }
        }

        // Buscador rápido dentro de la carpeta actual
        OutlinedTextField(
            value = filterQuery,
            onValueChange = { filterQuery = it },
            modifier = Modifier.fillMaxWidth(),
            singleLine = true,
            placeholder = { Text("Filtrar en esta carpeta...") },
            leadingIcon = {
                Icon(
                    imageVector = Icons.Default.Search,
                    contentDescription = null,
                    tint = TextSecondary
                )
            },
            trailingIcon = {
                if (filterQuery.isNotEmpty()) {
                    IconButton(onClick = { filterQuery = "" }) {
                        Icon(
                            imageVector = Icons.Default.Clear,
                            contentDescription = "Limpiar"
                        )
                    }
                }
            },
            shape = RoundedCornerShape(14.dp)
        )

        // Tarjeta de progreso o finalización de descarga hacia Downloads/PCControlHub
        downloadState?.let { dl ->
            Card(
                modifier = Modifier.fillMaxWidth(),
                shape = RoundedCornerShape(16.dp),
                colors = CardDefaults.cardColors(containerColor = SlateSurfaceHigh),
                border = BorderStroke(
                    1.dp,
                    if (dl.isCompleted) EmeraldOnline else CyanAccent
                )
            ) {
                Column(
                    modifier = Modifier.padding(12.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp)
                ) {
                    Row(
                        modifier = Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.SpaceBetween
                    ) {
                        Column(modifier = Modifier.weight(1f)) {
                            Text(
                                text = dl.fileName,
                                style = MaterialTheme.typography.bodyMedium,
                                fontWeight = FontWeight.Bold,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis
                            )
                            val sizeSummary = if (dl.totalBytes > 0L) {
                                "${formatFileSize(dl.downloadedBytes)} / ${formatFileSize(dl.totalBytes)}"
                            } else {
                                formatFileSize(dl.downloadedBytes)
                            }
                            Text(
                                text = if (dl.isCompleted) {
                                    "Guardado en Descargas/PCControlHub ($sizeSummary)"
                                } else {
                                    "Descargando... $sizeSummary"
                                },
                                style = MaterialTheme.typography.labelMedium,
                                color = if (dl.isCompleted) EmeraldOnline else TextSecondary
                            )
                        }

                        if (dl.isInProgress) {
                            TextButton(onClick = onCancelDownload) {
                                Text("Cancelar", color = CoralDanger, fontWeight = FontWeight.Bold)
                            }
                        } else if (dl.isCompleted) {
                            Row(verticalAlignment = Alignment.CenterVertically) {
                                if (!dl.savedUriString.isNullOrBlank()) {
                                    FilledTonalButton(
                                        onClick = {
                                            onOpenDownloadedFile(dl.savedUriString, dl.mimeType)
                                        },
                                        shape = RoundedCornerShape(10.dp)
                                    ) {
                                        Icon(
                                            imageVector = Icons.AutoMirrored.Filled.OpenInNew,
                                            contentDescription = null,
                                            modifier = Modifier.size(16.dp)
                                        )
                                        Spacer(modifier = Modifier.width(4.dp))
                                        Text("Abrir", fontWeight = FontWeight.Bold)
                                    }
                                }
                                IconButton(onClick = onDismissDownloadBanner) {
                                    Icon(
                                        imageVector = Icons.Default.Close,
                                        contentDescription = "Cerrar aviso",
                                        tint = TextSecondary
                                    )
                                }
                            }
                        }
                    }

                    if (dl.isInProgress) {
                        val frac = dl.progressFraction
                        if (frac != null) {
                            LinearProgressIndicator(
                                progress = { frac },
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .height(7.dp)
                                    .clip(RoundedCornerShape(4.dp)),
                                color = CyanAccent,
                                trackColor = SlateSurface
                            )
                        } else {
                            LinearProgressIndicator(
                                modifier = Modifier
                                    .fillMaxWidth()
                                    .height(7.dp)
                                    .clip(RoundedCornerShape(4.dp)),
                                color = CyanAccent,
                                trackColor = SlateSurface
                            )
                        }
                    }
                }
            }
        }

        // Lista de carpetas y archivos del PC
        if (entries.isEmpty()) {
            Box(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f),
                contentAlignment = Alignment.Center
            ) {
                Text(
                    text = when {
                        isLoadingDirectory -> "Leyendo carpeta del PC..."
                        currentDirectory == null -> "Conéctate al PC y toca una carpeta superior."
                        filterQuery.isNotBlank() -> "Sin coincidencias para '$filterQuery'."
                        else -> "Esta carpeta está vacía."
                    },
                    color = TextSecondary
                )
            }
        } else {
            LazyColumn(
                modifier = Modifier
                    .fillMaxWidth()
                    .weight(1f),
                contentPadding = PaddingValues(bottom = 14.dp),
                verticalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                items(entries, key = { it.fullPath }) { item ->
                    RemoteFileRow(
                        entry = item,
                        onClick = {
                            if (item.isDirectory) {
                                onOpenDirectory(item.fullPath)
                            } else {
                                onDownloadFile(item)
                            }
                        }
                    )
                }
            }
        }
    }
}

@Composable
private fun RemoteFileRow(
    entry: RemoteFileEntry,
    onClick: () -> Unit
) {
    val (icon, tint) = resolveFileIconAndColor(entry)
    val formattedDate = remember(entry.lastModifiedUtc) {
        entry.lastModifiedUtc
            .replace('T', ' ')
            .take(16)
    }

    OutlinedCard(
        onClick = onClick,
        modifier = Modifier.fillMaxWidth(),
        shape = RoundedCornerShape(14.dp),
        colors = CardDefaults.outlinedCardColors(containerColor = SlateSurface),
        border = BorderStroke(1.dp, SlateBorder)
    ) {
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .padding(horizontal = 14.dp, vertical = 12.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            Icon(
                imageVector = icon,
                contentDescription = null,
                tint = tint,
                modifier = Modifier.size(28.dp)
            )

            Spacer(modifier = Modifier.width(12.dp))

            Column(modifier = Modifier.weight(1f)) {
                Text(
                    text = entry.name,
                    style = MaterialTheme.typography.bodyMedium,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis
                )

                val metaText = if (entry.isDirectory) {
                    "Carpeta • $formattedDate"
                } else {
                    "${formatFileSize(entry.sizeBytes)} • $formattedDate"
                }
                Text(
                    text = metaText,
                    style = MaterialTheme.typography.labelMedium,
                    color = TextSecondary
                )
            }

            if (!entry.isDirectory) {
                Icon(
                    imageVector = Icons.Default.Download,
                    contentDescription = "Descargar al teléfono",
                    tint = CyanAccent,
                    modifier = Modifier.size(20.dp)
                )
            }
        }
    }
}

private fun resolveFileIconAndColor(entry: RemoteFileEntry): Pair<ImageVector, Color> {
    if (entry.isDirectory) {
        return Icons.Default.Folder to AmberWarn
    }

    return when (entry.extension.lowercase()) {
        ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp", ".heic" ->
            Icons.Default.Image to Color(0xFF69F0AE)
        ".mp4", ".mkv", ".mov", ".avi", ".webm", ".wmv" ->
            Icons.Default.Movie to Color(0xFFB388FF)
        ".mp3", ".wav", ".flac", ".m4a", ".ogg", ".aac" ->
            Icons.Default.AudioFile to Color(0xFFFF80AB)
        ".pdf" ->
            Icons.Default.PictureAsPdf to CoralDanger
        ".zip", ".rar", ".7z", ".tar", ".gz" ->
            Icons.Default.FolderZip to AmberWarn
        ".doc", ".docx", ".txt", ".md", ".xls", ".xlsx", ".ppt", ".pptx", ".csv", ".json" ->
            Icons.Default.Description to CyanAccent
        else ->
            Icons.AutoMirrored.Filled.InsertDriveFile to TextSecondary
    }
}

private fun formatFileSize(bytes: Long): String {
    if (bytes < 1024L) return "$bytes B"
    val kb = bytes / 1024.0
    if (kb < 1024.0) return String.format(Locale.US, "%.1f KB", kb)
    val mb = kb / 1024.0
    if (mb < 1024.0) return String.format(Locale.US, "%.2f MB", mb)
    val gb = mb / 1024.0
    return String.format(Locale.US, "%.2f GB", gb)
}
