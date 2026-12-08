using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

// WebSocket client for the streaming endpoint.
// Mirrors the UE client protocol: start JSON, then frame_meta + binary JPEG per frame,
// downlink is binary JPEG messages.
public class JMStreamClient
{
    public readonly ConcurrentQueue<byte[]> Frames = new ConcurrentQueue<byte[]>();
    public readonly ConcurrentQueue<string> Events = new ConcurrentQueue<string>();

    public volatile bool Connected;
    public volatile bool Live;
    public volatile int Backlog;

    const int MaxMessageBytes = 16 * 1024 * 1024;

    ClientWebSocket _ws;
    CancellationTokenSource _cts;
    Task _supervisor;
    readonly SemaphoreSlim _sendSignal = new SemaphoreSlim(0);
    readonly ConcurrentQueue<OutMessage> _outbox = new ConcurrentQueue<OutMessage>();
    string _startJson;
    string _url;

    struct OutMessage
    {
        public bool Binary;
        public byte[] Data;
    }

    public void Connect(string host, int port, string path)
    {
        Close();
        if (string.IsNullOrEmpty(path))
        {
            path = "/ws";
        }
        if (!path.StartsWith("/"))
        {
            path = "/" + path;
        }
        _url = "ws://" + host + ":" + port + path;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _supervisor = Task.Run(() => SuperviseAsync(ct));
        Debug.Log("[JM] connecting " + _url);
    }

    public void StartSession(string prompt, string refDataUrl, int width, int height,
                             int quality, int steps, int maxTemporalIds, int fps)
    {
        var sb = new StringBuilder(4096);
        sb.Append("{\"type\":\"start\",\"session_id\":\"").Append(Guid.NewGuid().ToString("D")).Append("\",");
        sb.Append("\"prompt\":\"").Append(Escape(prompt)).Append("\",");
        sb.Append("\"width\":").Append(width).Append(",\"height\":").Append(height).Append(',');
        sb.Append("\"num_inference_steps\":").Append(steps).Append(",\"use_pe\":false,");
        sb.Append("\"detection_mode\":\"off\",\"seed\":42,\"kv_reset_frames\":0,");
        sb.Append("\"output_quality\":").Append(quality).Append(",\"fps\":").Append(fps).Append(',');
        sb.Append("\"output_codec\":\"mjpeg\",\"input_codec\":\"mjpeg\",");
        sb.Append("\"max_temporal_ids\":").Append(maxTemporalIds).Append(',');
        sb.Append("\"freeze_kv_on_static\":true,\"static_diff_thresh\":0.5,");
        sb.Append("\"profile_timings\":false");
        if (!string.IsNullOrEmpty(refDataUrl))
        {
            sb.Append(",\"ref_image\":\"").Append(refDataUrl).Append("\",\"task_type\":\"rv2v\"");
        }
        else
        {
            sb.Append(",\"task_type\":\"v2v\"");
        }
        sb.Append('}');
        _startJson = sb.ToString();
        Live = false;
        Debug.Log("[JM] start session prompt=" + prompt);
        EnqueueStart();
    }

    public void SendFrame(byte[] jpeg, int seq)
    {
        if (jpeg == null || jpeg.Length == 0 || !Connected || !Live || Backlog > 12)
        {
            return;
        }
        _outbox.Enqueue(new OutMessage
        {
            Binary = false,
            Data = Encoding.UTF8.GetBytes("{\"type\":\"frame_meta\",\"seq\":" + seq + "}")
        });
        _outbox.Enqueue(new OutMessage { Binary = true, Data = jpeg });
        _sendSignal.Release();
    }

    public void StopSession()
    {
        if (Connected)
        {
            _outbox.Enqueue(new OutMessage
            {
                Binary = false,
                Data = Encoding.UTF8.GetBytes("{\"type\":\"stop\"}")
            });
            _sendSignal.Release();
        }
        Live = false;
        Backlog = 0;
        _startJson = null;
        while (Frames.TryDequeue(out _))
        {
        }
    }

    public void Close()
    {
        try
        {
            _cts?.Cancel();
        }
        catch
        {
        }
        try
        {
            _ws?.Abort();
        }
        catch
        {
        }
        _ws = null;
        _cts = null;
        Connected = false;
        Live = false;
        _startJson = null;
        while (_outbox.TryDequeue(out _))
        {
        }
        while (Frames.TryDequeue(out _))
        {
        }
    }

    void EnqueueStart()
    {
        if (string.IsNullOrEmpty(_startJson))
        {
            return;
        }
        _outbox.Enqueue(new OutMessage
        {
            Binary = false,
            Data = Encoding.UTF8.GetBytes(_startJson)
        });
        _sendSignal.Release();
    }

    async Task SuperviseAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using (var ws = new ClientWebSocket())
                {
                    _ws = ws;
                    ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(10);
                    await ws.ConnectAsync(new Uri(_url), ct).ConfigureAwait(false);
                    Connected = true;
                    Events.Enqueue("{\"type\":\"socket_open\"}");
                    Debug.Log("[JM] ws connected");
                    EnqueueStart();
                    var receive = ReceiveLoop(ws, ct);
                    var send = SendLoop(ws, ct);
                    await Task.WhenAny(receive, send).ConfigureAwait(false);
                    try { await Task.WhenAll(receive, send).ConfigureAwait(false); } catch { }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[JM] ws error: " + e.Message);
            }
            Connected = false;
            Live = false;
            _ws = null;
            if (ct.IsCancellationRequested)
            {
                break;
            }
            Events.Enqueue("{\"type\":\"socket_closed\"}");
            try
            {
                await Task.Delay(1000, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            EnqueueStart();
        }
    }

    async Task ReceiveLoop(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[256 * 1024];
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            using (var ms = new MemoryStream())
            {
                WebSocketReceiveResult result;
                do
                {
                    result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        try { await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", ct).ConfigureAwait(false); }
                        catch { }
                        return;
                    }
                    ms.Write(buffer, 0, result.Count);
                    if (ms.Length > MaxMessageBytes)
                    {
                        throw new InvalidOperationException("ws message too large");
                    }
                }
                while (!result.EndOfMessage);

                byte[] payload = ms.ToArray();
                if (result.MessageType == WebSocketMessageType.Binary)
                {
                    Frames.Enqueue(payload);
                }
                else
                {
                    string text = Encoding.UTF8.GetString(payload);
                    Events.Enqueue(text);
                    if (text.Contains("frames_in"))
                    {
                        int fin = ExtractInt(text, "frames_in", 0);
                        int fout = ExtractInt(text, "frames_out", 0);
                        Backlog = Math.Max(0, fin - fout);
                    }
                    if (text.Contains("started"))
                    {
                        Live = true;
                    }
                    else if (text.Contains("session_timeout") || text.Contains("session_closed"))
                    {
                        Live = false;
                    }
                }
            }
        }
    }

    async Task SendLoop(ClientWebSocket ws, CancellationToken ct)
    {
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            await _sendSignal.WaitAsync(ct).ConfigureAwait(false);
            while (_outbox.TryDequeue(out var msg))
            {
                if (msg.Data == null || msg.Data.Length == 0)
                {
                    continue;
                }
                var type = msg.Binary ? WebSocketMessageType.Binary : WebSocketMessageType.Text;
                await ws.SendAsync(new ArraySegment<byte>(msg.Data), type, true, ct).ConfigureAwait(false);
            }
        }
    }

    static int ExtractInt(string json, string key, int fallback)
    {
        int i = json.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
        if (i < 0)
        {
            return fallback;
        }
        i = json.IndexOf(':', i);
        if (i < 0)
        {
            return fallback;
        }
        i++;
        while (i < json.Length && json[i] == ' ')
        {
            i++;
        }
        int start = i;
        while (i < json.Length && (char.IsDigit(json[i]) || json[i] == '-'))
        {
            i++;
        }
        int value;
        return int.TryParse(json.Substring(start, i - start), out value) ? value : fallback;
    }

    static string Escape(string s)
    {
        var sb = new StringBuilder(s.Length + 8);
        foreach (char c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 32)
                    {
                        sb.Append("\\u").Append(((int)c).ToString("x4"));
                    }
                    else
                    {
                        sb.Append(c);
                    }
                    break;
            }
        }
        return sb.ToString();
    }
}
