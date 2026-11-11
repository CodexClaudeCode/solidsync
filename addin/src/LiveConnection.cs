using System;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;

namespace SolidSync
{
    // WebSocket to the server's /ws. Reconnects forever with backoff (1s .. 30s). Events fire on its own thread.
    public class LiveConnection
    {
        public event Action<Dictionary<string, object>> Message;
        public event Action<bool> ConnectedChanged;

        readonly Config cfg;
        readonly CancellationTokenSource cts = new CancellationTokenSource();

        public LiveConnection(Config cfg) { this.cfg = cfg; }

        public void Start()
        {
            new Thread(Run) { IsBackground = true, Name = "SolidSync live" }.Start();
        }

        public void Stop() { cts.Cancel(); }

        void Run()
        {
            var ct = cts.Token;
            int delay = 1000;
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using (var ws = new ClientWebSocket())
                    {
                        ws.Options.SetRequestHeader("X-Team-Key", cfg.TeamKey);
                        ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
                        var url = cfg.ServerUrl.TrimEnd('/');
                        url = (url.StartsWith("https:", StringComparison.OrdinalIgnoreCase) ? "wss:" + url.Substring(6) : "ws:" + url.Substring(5))
                            + "/ws?user=" + Uri.EscapeDataString(cfg.UserName) + "&project=" + Uri.EscapeDataString(cfg.ProjectId);
                        ws.ConnectAsync(new Uri(url), ct).Wait();
                        delay = 1000;
                        Fire(true);
                        var buf = new byte[64 * 1024];
                        var msg = new MemoryStream();
                        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                        {
                            var r = ws.ReceiveAsync(new ArraySegment<byte>(buf), ct).Result;
                            if (r.MessageType == WebSocketMessageType.Close) break;
                            msg.Write(buf, 0, r.Count);
                            if (!r.EndOfMessage) continue;
                            var text = Encoding.UTF8.GetString(msg.ToArray());
                            msg.SetLength(0);
                            try
                            {
                                var h = Message;
                                if (h != null) h(Util.Json.Deserialize<Dictionary<string, object>>(text));
                            }
                            catch (Exception e) { Util.Log("live message handler: " + e); }
                        }
                    }
                }
                catch (Exception e)
                {
                    if (!ct.IsCancellationRequested) Util.Log("live connection: " + (e.InnerException ?? e).Message);
                }
                Fire(false);
                ct.WaitHandle.WaitOne(delay);
                delay = Math.Min(delay * 2, 30000);
            }
        }

        void Fire(bool connected)
        {
            var h = ConnectedChanged;
            if (h != null) h(connected);
        }
    }
}
