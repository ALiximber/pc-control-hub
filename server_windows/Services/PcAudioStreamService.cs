using System.Buffers.Binary;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using NAudio.Wave;
using PcControlServer.Models;

namespace PcControlServer.Services;

public sealed class PcAudioStreamService
{
    public async Task StreamSystemAudioAsync(WebSocket socket, CancellationToken appStoppingToken)
    {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(appStoppingToken);
        CancellationToken ct = linkedCts.Token;

        WasapiLoopbackCapture? capture = null;
        try
        {
            capture = new WasapiLoopbackCapture();
        }
        catch (Exception ex)
        {
            await SendInitMessageAsync(socket, new AudioStreamInitMessage
            {
                SampleRate = 48000,
                Channels = 2,
                Supported = false,
                Message = $"No se pudo abrir WASAPI Loopback: {ex.Message}"
            }, ct);
            return;
        }

        using (capture)
        {
            WaveFormat fmt = capture.WaveFormat;
            int outSampleRate = fmt.SampleRate > 0 ? fmt.SampleRate : 48000;
            const int outChannels = 2;

            await SendInitMessageAsync(socket, new AudioStreamInitMessage
            {
                SampleRate = outSampleRate,
                Channels = outChannels,
                BitsPerSample = 16,
                Encoding = "pcm_s16le",
                Supported = true,
                Message = $"WASAPI Loopback ({outSampleRate} Hz Estéreo)"
            }, ct);

            // Bounded channel of 3 chunks (~60 ms max queue) prevents latency accumulation
            var pcmChannel = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(3)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false
            });

            capture.DataAvailable += (_, args) =>
            {
                if (args.BytesRecorded <= 0 || ct.IsCancellationRequested)
                {
                    return;
                }

                byte[]? pcm16 = ConvertWasapiBufferToStereoPcm16(args.Buffer, args.BytesRecorded, fmt);
                if (pcm16 is { Length: > 0 })
                {
                    pcmChannel.Writer.TryWrite(pcm16);
                }
            };

            capture.RecordingStopped += (_, _) =>
            {
                pcmChannel.Writer.TryComplete();
            };

            Task monitorCloseTask = MonitorClientCloseAsync(socket, linkedCts);

            capture.StartRecording();
            try
            {
                await foreach (byte[] chunk in pcmChannel.Reader.ReadAllAsync(ct))
                {
                    if (socket.State != WebSocketState.Open)
                    {
                        break;
                    }

                    await socket.SendAsync(
                        new ArraySegment<byte>(chunk),
                        WebSocketMessageType.Binary,
                        endOfMessage: true,
                        cancellationToken: ct);
                }
            }
            catch (OperationCanceledException)
            {
                // Expected when client closes audio stream
            }
            catch (WebSocketException)
            {
                // Client disconnected
            }
            finally
            {
                try
                {
                    capture.StopRecording();
                }
                catch
                {
                    // Ignore stop exceptions
                }
                linkedCts.Cancel();
                try
                {
                    await monitorCloseTask;
                }
                catch
                {
                    // Ignore
                }
            }
        }
    }

    private static async Task SendInitMessageAsync(
        WebSocket socket,
        AudioStreamInitMessage msg,
        CancellationToken ct)
    {
        if (socket.State != WebSocketState.Open)
        {
            return;
        }

        string json = JsonSerializer.Serialize(msg);
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        await socket.SendAsync(
            new ArraySegment<byte>(bytes),
            WebSocketMessageType.Text,
            endOfMessage: true,
            cancellationToken: ct);
    }

    private static async Task MonitorClientCloseAsync(WebSocket socket, CancellationTokenSource cts)
    {
        byte[] buf = new byte[256];
        try
        {
            while (socket.State == WebSocketState.Open && !cts.IsCancellationRequested)
            {
                WebSocketReceiveResult res = await socket.ReceiveAsync(new ArraySegment<byte>(buf), cts.Token);
                if (res.MessageType == WebSocketMessageType.Close)
                {
                    cts.Cancel();
                    return;
                }
            }
        }
        catch
        {
            cts.Cancel();
        }
    }

    private static byte[]? ConvertWasapiBufferToStereoPcm16(byte[] buffer, int bytesRecorded, WaveFormat fmt)
    {
        int srcChannels = Math.Max(1, fmt.Channels);
        bool isFloat = fmt.Encoding == WaveFormatEncoding.IeeeFloat ||
                       (fmt is WaveFormatExtensible ext && ext.SubFormat == NAudio.Dmo.AudioMediaSubtypes.MEDIASUBTYPE_IEEE_FLOAT);

        if (isFloat && fmt.BitsPerSample == 32)
        {
            int bytesPerFrame = 4 * srcChannels;
            int frames = bytesRecorded / bytesPerFrame;
            if (frames <= 0) return null;

            byte[] dst = new byte[frames * 4]; // 2 channels * 2 bytes (16-bit)
            ReadOnlySpan<byte> srcSpan = buffer.AsSpan(0, frames * bytesPerFrame);
            Span<byte> dstSpan = dst.AsSpan();

            for (int f = 0; f < frames; f++)
            {
                int frameOffset = f * bytesPerFrame;
                float left = BitConverter.ToSingle(srcSpan.Slice(frameOffset, 4));
                float right = srcChannels >= 2
                    ? BitConverter.ToSingle(srcSpan.Slice(frameOffset + 4, 4))
                    : left;

                short sLeft = FloatToInt16(left);
                short sRight = FloatToInt16(right);

                int outOffset = f * 4;
                BinaryPrimitives.WriteInt16LittleEndian(dstSpan.Slice(outOffset, 2), sLeft);
                BinaryPrimitives.WriteInt16LittleEndian(dstSpan.Slice(outOffset + 2, 2), sRight);
            }

            return dst;
        }

        if (fmt.BitsPerSample == 16)
        {
            if (srcChannels == 2)
            {
                int aligned = bytesRecorded - (bytesRecorded % 4);
                if (aligned <= 0) return null;
                byte[] copy = new byte[aligned];
                Buffer.BlockCopy(buffer, 0, copy, 0, aligned);
                return copy;
            }

            int bytesPerFrame = 2 * srcChannels;
            int frames = bytesRecorded / bytesPerFrame;
            if (frames <= 0) return null;

            byte[] dst = new byte[frames * 4];
            ReadOnlySpan<byte> srcSpan = buffer.AsSpan(0, frames * bytesPerFrame);
            Span<byte> dstSpan = dst.AsSpan();

            for (int f = 0; f < frames; f++)
            {
                int frameOffset = f * bytesPerFrame;
                short left = BinaryPrimitives.ReadInt16LittleEndian(srcSpan.Slice(frameOffset, 2));
                short right = srcChannels >= 2
                    ? BinaryPrimitives.ReadInt16LittleEndian(srcSpan.Slice(frameOffset + 2, 2))
                    : left;

                int outOffset = f * 4;
                BinaryPrimitives.WriteInt16LittleEndian(dstSpan.Slice(outOffset, 2), left);
                BinaryPrimitives.WriteInt16LittleEndian(dstSpan.Slice(outOffset + 2, 2), right);
            }

            return dst;
        }

        return null;
    }

    private static short FloatToInt16(float sample)
    {
        if (float.IsNaN(sample)) return 0;
        float clamped = Math.Clamp(sample, -1.0f, 1.0f);
        return (short)Math.Round(clamped * 32767.0f);
    }
}
