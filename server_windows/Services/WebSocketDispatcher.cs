using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using PcControlServer.Models;

namespace PcControlServer.Services;

public sealed class WebSocketDispatcher
{
    private const int MaxFrameBytes = 256 * 1024;

    private readonly WebSocketConnectionManager _wsManager;
    private readonly InputService _inputService;
    private readonly AudioService _audioService;
    private readonly PowerService _powerService;
    private readonly ClipboardService _clipboardService;

    public WebSocketDispatcher(
        WebSocketConnectionManager wsManager,
        InputService inputService,
        AudioService audioService,
        PowerService powerService,
        ClipboardService clipboardService)
    {
        _wsManager = wsManager;
        _inputService = inputService;
        _audioService = audioService;
        _powerService = powerService;
        _clipboardService = clipboardService;
    }

    public async Task HandleConnectionAsync(WebSocket socket, CancellationToken appStoppingToken)
    {
        string connectionId = _wsManager.Register(socket);

        try
        {
            VolumeStateMessage initialVolume = _audioService.GetVolumeState();
            await _wsManager.SendToClientAsync(connectionId, initialVolume, appStoppingToken);

            string currentClipboard = await _clipboardService.GetTextAsync();
            await _wsManager.SendToClientAsync(
                connectionId,
                new ClipboardUpdateMessage { Text = currentClipboard },
                appStoppingToken);

            byte[] buffer = new byte[8192];
            using var messageBuffer = new MemoryStream();

            while (socket.State == WebSocketState.Open && !appStoppingToken.IsCancellationRequested)
            {
                messageBuffer.SetLength(0);
                WebSocketReceiveResult result;

                do
                {
                    result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), appStoppingToken);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        return;
                    }

                    if (messageBuffer.Length + result.Count > MaxFrameBytes)
                    {
                        await SendErrorAsync(connectionId, "FRAME_TOO_LARGE", "El mensaje WebSocket excede 256 KB.", appStoppingToken);
                        return;
                    }

                    messageBuffer.Write(buffer, 0, result.Count);
                }
                while (!result.EndOfMessage);

                if (result.MessageType == WebSocketMessageType.Text && messageBuffer.Length > 0)
                {
                    string jsonText = Encoding.UTF8.GetString(messageBuffer.GetBuffer(), 0, (int)messageBuffer.Length);
                    await ProcessJsonMessageAsync(connectionId, jsonText, appStoppingToken);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal server shutdown
        }
        catch (WebSocketException)
        {
            // Client disconnected abruptly
        }
        finally
        {
            _inputService.ReleaseAllHeldKeys();
            await _wsManager.UnregisterAsync(connectionId);
        }
    }

    private async Task ProcessJsonMessageAsync(string connectionId, string jsonText, CancellationToken ct)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(jsonText);
        }
        catch
        {
            await SendErrorAsync(connectionId, "INVALID_JSON", "Formato JSON inválido.", ct);
            return;
        }

        using (doc)
        {
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("type", out JsonElement typeEl) ||
                typeEl.ValueKind != JsonValueKind.String)
            {
                await SendErrorAsync(connectionId, "INVALID_PAYLOAD", "Falta el campo discriminador 'type'.", ct);
                return;
            }

            string messageType = typeEl.GetString() ?? string.Empty;

            try
            {
                switch (messageType)
                {
                    case "mouse_move":
                        if (TryGetDouble(root, "dx", out double dx) && TryGetDouble(root, "dy", out double dy))
                        {
                            _inputService.MoveMouseRelative(dx, dy);
                        }
                        else
                        {
                            await SendErrorAsync(connectionId, "INVALID_PAYLOAD", "mouse_move requiere 'dx' y 'dy' numéricos.", ct);
                        }
                        break;

                    case "mouse_click":
                        if (TryGetString(root, "button", out string button) &&
                            TryGetString(root, "action", out string clickAction))
                        {
                            if (!_inputService.MouseClick(button, clickAction))
                            {
                                await SendErrorAsync(connectionId, "INVALID_PAYLOAD", "Parámetros inválidos en mouse_click.", ct);
                            }
                        }
                        else
                        {
                            await SendErrorAsync(connectionId, "INVALID_PAYLOAD", "mouse_click requiere 'button' y 'action'.", ct);
                        }
                        break;

                    case "mouse_scroll":
                        double sdx = TryGetDouble(root, "dx", out double parsedSdx) ? parsedSdx : 0.0;
                        double sdy = TryGetDouble(root, "dy", out double parsedSdy) ? parsedSdy : 0.0;
                        _inputService.MouseScroll(sdx, sdy);
                        break;

                    case "key_text":
                        if (TryGetString(root, "text", out string textToType))
                        {
                            _inputService.SendTextUnicode(textToType);
                        }
                        else
                        {
                            await SendErrorAsync(connectionId, "INVALID_PAYLOAD", "key_text requiere el campo 'text'.", ct);
                        }
                        break;

                    case "key_combo":
                        if (root.TryGetProperty("keys", out JsonElement keysEl) && keysEl.ValueKind == JsonValueKind.Array)
                        {
                            List<string> keys = [];
                            foreach (JsonElement item in keysEl.EnumerateArray())
                            {
                                if (item.ValueKind == JsonValueKind.String)
                                {
                                    string? k = item.GetString();
                                    if (!string.IsNullOrWhiteSpace(k))
                                    {
                                        keys.Add(k);
                                    }
                                }
                            }

                            if (!_inputService.SendKeyCombo(keys))
                            {
                                await SendErrorAsync(connectionId, "INVALID_PAYLOAD", "Combinación de teclas inválida o no soportada.", ct);
                            }
                        }
                        else
                        {
                            await SendErrorAsync(connectionId, "INVALID_PAYLOAD", "key_combo requiere un arreglo 'keys'.", ct);
                        }
                        break;

                    case "key_event":
                        if (TryGetString(root, "key", out string singleKey))
                        {
                            string keyAct = TryGetString(root, "action", out string pKeyAct) ? pKeyAct : "press";
                            if (!_inputService.SendKeyAction(singleKey, keyAct))
                            {
                                await SendErrorAsync(connectionId, "INVALID_PAYLOAD", $"Tecla o acción inválida: '{singleKey}' ({keyAct}).", ct);
                            }
                        }
                        else
                        {
                            await SendErrorAsync(connectionId, "INVALID_PAYLOAD", "key_event requiere el campo 'key'.", ct);
                        }
                        break;

                    case "media_control":
                        if (TryGetString(root, "action", out string mediaAction))
                        {
                            if (!_audioService.HandleMediaAction(mediaAction))
                            {
                                await SendErrorAsync(connectionId, "INVALID_PAYLOAD", $"Acción multimedia no soportada: '{mediaAction}'.", ct);
                            }
                        }
                        else
                        {
                            await SendErrorAsync(connectionId, "INVALID_PAYLOAD", "media_control requiere el campo 'action'.", ct);
                        }
                        break;

                    case "volume_set":
                        if (TryGetInt(root, "level", out int level))
                        {
                            VolumeStateMessage updated = _audioService.SetMasterVolume(level);
                            await _wsManager.BroadcastAsync(updated, ct);
                        }
                        else
                        {
                            await SendErrorAsync(connectionId, "INVALID_PAYLOAD", "volume_set requiere un entero 'level' (0-100).", ct);
                        }
                        break;

                    case "power_action":
                        if (TryGetString(root, "action", out string powerAction))
                        {
                            if (!_powerService.ExecutePowerAction(powerAction, out string powerErr))
                            {
                                await SendErrorAsync(connectionId, "POWER_ACTION_FAILED", powerErr, ct);
                            }
                        }
                        else
                        {
                            await SendErrorAsync(connectionId, "INVALID_PAYLOAD", "power_action requiere el campo 'action'.", ct);
                        }
                        break;

                    case "clipboard_set":
                        if (TryGetString(root, "text", out string clipText))
                        {
                            bool clipOk = await _clipboardService.SetTextAsync(clipText);
                            if (!clipOk)
                            {
                                await SendErrorAsync(connectionId, "CLIPBOARD_ERROR", "No se pudo actualizar el portapapeles de Windows.", ct);
                            }
                        }
                        else
                        {
                            await SendErrorAsync(connectionId, "INVALID_PAYLOAD", "clipboard_set requiere el campo 'text'.", ct);
                        }
                        break;

                    case "clipboard_get":
                        string currentClip = await _clipboardService.GetTextAsync();
                        await _wsManager.SendToClientAsync(
                            connectionId,
                            new ClipboardUpdateMessage { Text = currentClip },
                            ct);
                        break;

                    case "touch_tap":
                        if (TryGetDouble(root, "x", out double tapX) && TryGetDouble(root, "y", out double tapY))
                        {
                            int monIdx = TryGetInt(root, "monitorIndex", out int parsedMon) ? parsedMon : 0;
                            string btn = TryGetString(root, "button", out string parsedBtn) ? parsedBtn : "left";
                            bool dbl = TryGetBool(root, "doubleTap", out bool parsedDbl) && parsedDbl;
                            if (!_inputService.TouchTap(tapX, tapY, monIdx, btn, dbl))
                            {
                                await SendErrorAsync(connectionId, "INVALID_PAYLOAD", "Botón inválido en touch_tap.", ct);
                            }
                        }
                        else
                        {
                            await SendErrorAsync(connectionId, "INVALID_PAYLOAD", "touch_tap requiere 'x' e 'y' normalizados.", ct);
                        }
                        break;

                    case "touch_down":
                        if (TryGetDouble(root, "x", out double downX) && TryGetDouble(root, "y", out double downY))
                        {
                            int monIdx = TryGetInt(root, "monitorIndex", out int parsedMon) ? parsedMon : 0;
                            string btn = TryGetString(root, "button", out string parsedBtn) ? parsedBtn : "left";
                            if (!_inputService.TouchDown(downX, downY, monIdx, btn))
                            {
                                await SendErrorAsync(connectionId, "INVALID_PAYLOAD", "Botón inválido en touch_down.", ct);
                            }
                        }
                        else
                        {
                            await SendErrorAsync(connectionId, "INVALID_PAYLOAD", "touch_down requiere 'x' e 'y'.", ct);
                        }
                        break;

                    case "touch_move":
                        if (TryGetDouble(root, "x", out double moveX) && TryGetDouble(root, "y", out double moveY))
                        {
                            int monIdx = TryGetInt(root, "monitorIndex", out int parsedMon) ? parsedMon : 0;
                            _inputService.TouchMove(moveX, moveY, monIdx);
                        }
                        else
                        {
                            await SendErrorAsync(connectionId, "INVALID_PAYLOAD", "touch_move requiere 'x' e 'y'.", ct);
                        }
                        break;

                    case "touch_up":
                        if (TryGetDouble(root, "x", out double upX) && TryGetDouble(root, "y", out double upY))
                        {
                            int monIdx = TryGetInt(root, "monitorIndex", out int parsedMon) ? parsedMon : 0;
                            string btn = TryGetString(root, "button", out string parsedBtn) ? parsedBtn : "left";
                            if (!_inputService.TouchUp(upX, upY, monIdx, btn))
                            {
                                await SendErrorAsync(connectionId, "INVALID_PAYLOAD", "Botón inválido en touch_up.", ct);
                            }
                        }
                        else
                        {
                            await SendErrorAsync(connectionId, "INVALID_PAYLOAD", "touch_up requiere 'x' e 'y'.", ct);
                        }
                        break;

                    case "touch_scroll":
                        if (TryGetDouble(root, "x", out double scrX) && TryGetDouble(root, "y", out double scrY))
                        {
                            int monIdx = TryGetInt(root, "monitorIndex", out int parsedMon) ? parsedMon : 0;
                            double tdx = TryGetDouble(root, "dx", out double pTdx) ? pTdx : 0.0;
                            double tdy = TryGetDouble(root, "dy", out double pTdy) ? pTdy : 0.0;
                            _inputService.TouchScroll(scrX, scrY, monIdx, tdx, tdy);
                        }
                        else
                        {
                            await SendErrorAsync(connectionId, "INVALID_PAYLOAD", "touch_scroll requiere 'x' e 'y'.", ct);
                        }
                        break;

                    default:
                        await SendErrorAsync(connectionId, "UNKNOWN_TYPE", $"Tipo de mensaje no reconocido: '{messageType}'.", ct);
                        break;
                }
            }
            catch (Exception ex)
            {
                await SendErrorAsync(connectionId, "INTERNAL_ERROR", ex.Message, ct);
            }
        }
    }

    private Task SendErrorAsync(string connectionId, string code, string message, CancellationToken ct) =>
        _wsManager.SendToClientAsync(
            connectionId,
            new WsErrorMessage { Code = code, Message = message },
            ct);

    private static bool TryGetString(JsonElement obj, string propName, out string value)
    {
        if (obj.TryGetProperty(propName, out JsonElement prop) && prop.ValueKind == JsonValueKind.String)
        {
            value = prop.GetString() ?? string.Empty;
            return true;
        }
        value = string.Empty;
        return false;
    }

    private static bool TryGetDouble(JsonElement obj, string propName, out double value)
    {
        if (obj.TryGetProperty(propName, out JsonElement prop) && prop.ValueKind == JsonValueKind.Number)
        {
            return prop.TryGetDouble(out value);
        }
        value = 0;
        return false;
    }

    private static bool TryGetInt(JsonElement obj, string propName, out int value)
    {
        if (obj.TryGetProperty(propName, out JsonElement prop) && prop.ValueKind == JsonValueKind.Number)
        {
            if (prop.TryGetInt32(out value))
            {
                return true;
            }
            if (prop.TryGetDouble(out double d))
            {
                value = (int)Math.Round(d);
                return true;
            }
        }
        value = 0;
        return false;
    }

    private static bool TryGetBool(JsonElement obj, string propName, out bool value)
    {
        if (obj.TryGetProperty(propName, out JsonElement prop))
        {
            if (prop.ValueKind == JsonValueKind.True)
            {
                value = true;
                return true;
            }
            if (prop.ValueKind == JsonValueKind.False)
            {
                value = false;
                return true;
            }
        }
        value = false;
        return false;
    }
}
