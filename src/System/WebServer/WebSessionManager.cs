using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Buffers;
using System.Diagnostics;
using LiteMonitor.src.Core;

namespace LiteMonitor.src.WebServer
{
    public class WebSessionManager
    {
        private readonly ConcurrentDictionary<TcpClient, bool> _wsClients = new();
        private readonly Action<Utf8JsonWriter> _dataProvider;
        private volatile bool _isRunning = false;

        public WebSessionManager(Action<Utf8JsonWriter> dataProvider)
        {
            _dataProvider = dataProvider;
        }

        public void Start()
        {
            if (_isRunning) return;
            _isRunning = true;
            Task.Run(BroadcastLoop);
        }

        public void Stop()
        {
            _isRunning = false;
            foreach (var client in _wsClients.Keys)
            {
                try { client.Close(); } catch { }
            }
            _wsClients.Clear();
        }

        /// <summary>
        /// 统一处理客户端连接（自动识别 WebSocket 或 HTTP）
        /// </summary>
        public async Task HandleClientAsync(TcpClient client)
        {
            byte[] buffer = null;
            try
            {
                var stream = client.GetStream();
                stream.WriteTimeout = 5000;
                stream.ReadTimeout = 5000; // POST 读取请求体时防止半包连接长期占用

                // 1. 读取请求头 (最多 8KB)
                buffer = ArrayPool<byte>.Shared.Rent(8192);
                int bytesRead = await ReadHeaderAsync(stream, buffer);
                
                if (bytesRead == 0) { client.Close(); return; }

                string requestStr = Encoding.UTF8.GetString(buffer, 0, bytesRead);

                // 2. 协议分流
                if (IsWebSocketUpgrade(requestStr))
                {
                    if (Handshake(stream, requestStr))
                    {
                        _wsClients.TryAdd(client, true);
                        await ReceiveLoop(client); // 进入 WS 循环
                    }
                }
                else
                {
                    int headerEnd = FindHeaderEnd(buffer, bytesRead);
                    HandleHttpRequest(stream, requestStr, buffer, bytesRead, headerEnd, client);
                    client.Close(); // HTTP 是短连接
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Client Error: {ex.Message}");
                try { client.Close(); } catch { }
            }
            finally
            {
                if (buffer != null) ArrayPool<byte>.Shared.Return(buffer);
                // 接收循环结束或握手失败时，都释放此连接。
                try { client.Close(); } catch { }
            }
        }

        // --- 内部网络辅助方法 ---

        private async Task<int> ReadHeaderAsync(NetworkStream stream, byte[] buffer)
        {
            // ReadTimeout 对异步读取无效，必须为整段请求头设置取消截止时间。
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            int maxHeaderBytes = Math.Min(8192, buffer.Length);
            int totalBytes = 0;
            while (totalBytes < maxHeaderBytes)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(totalBytes, maxHeaderBytes - totalBytes), deadline.Token);
                if (read == 0) return 0;
                
                totalBytes += read;
                if (FindHeaderEnd(buffer, totalBytes) >= 0) return totalBytes;
            }
            // 超出上限或未收到完整结束符时，不处理任何 HTTP 或 WebSocket 请求。
            return 0;
        }

        private int FindHeaderEnd(byte[] buffer, int length)
        {
            for (int i = 0; i < length - 3; i++)
            {
                if (buffer[i] == 13 && buffer[i+1] == 10 && buffer[i+2] == 13 && buffer[i+3] == 10)
                    return i + 4; // 返回包含结束符的长度
            }
            return -1;
        }

        private bool IsWebSocketUpgrade(string req)
        {
            return req.StartsWith("GET ", StringComparison.OrdinalIgnoreCase) &&
                   TryGetHeaderValue(req, "Upgrade", out var upgrade) &&
                   upgrade.Equals("websocket", StringComparison.OrdinalIgnoreCase);
        }

        // 只读取完整请求头中的独立字段，忽略头名大小写及值两侧的空格、制表符。
        private static bool TryGetHeaderValue(string request, string name, out string value)
        {
            value = "";
            int headerEnd = request.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            int lineStart = request.IndexOf("\r\n", StringComparison.Ordinal);
            if (headerEnd < 0 || lineStart < 0) return false;

            bool found = false;
            lineStart += 2;
            while (lineStart < headerEnd)
            {
                int lineEnd = request.IndexOf("\r\n", lineStart, StringComparison.Ordinal);
                string line = request.Substring(lineStart, lineEnd - lineStart);
                int colon = line.IndexOf(':');
                if (colon > 0 && line.Substring(0, colon).Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    // 拒绝重复字段，避免握手时产生歧义。
                    if (found) return false;
                    value = line.Substring(colon + 1).Trim(' ', '\t');
                    found = true;
                }
                lineStart = lineEnd + 2;
            }
            return found;
        }

        private void HandleHttpRequest(NetworkStream stream, string request, byte[] rawBuffer, int rawCount, int headerEnd, TcpClient client)
        {
            string[] lines = request.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0) return;
            
            string rawTarget = lines[0].Split(' ').Length > 1 ? lines[0].Split(' ')[1] : "/";
            string path = rawTarget;
            int queryStart = path.IndexOf('?');
            if (queryStart >= 0) path = path.Substring(0, queryStart);
            
            if (path == "/api/snapshot")
            {
                if (!CheckAuth(request))
                {
                    SendHttpResponse(stream, 401, "text/plain", Encoding.UTF8.GetBytes("Unauthorized"), 12);
                    return;
                }

                using var ms = new MemoryStream();
                using var writer = new Utf8JsonWriter(ms);
                _dataProvider(writer);
                writer.Flush();
                SendHttpResponse(stream, 200, "application/json", ms.GetBuffer(), (int)ms.Length);
            }
            else if (path == "/api/webui")
            {
                HandleWebUiRequest(stream, request, lines[0], rawBuffer, rawCount, headerEnd, client);
            }
            else if (path == "/api/webui/template")
            {
                // 内置模板原文：与首页同级公开（首页本身就能看到完整 HTML），供自定义模板作为编辑起点。
                byte[] template = Encoding.UTF8.GetBytes(WebPageContent.IndexHtml);
                SendHttpResponse(stream, 200, "text/plain; charset=utf-8", template, template.Length);
            }
            else if (path == "/favicon.ico")
            {
                SendHttpResponse(stream, 404, "text/html", Array.Empty<byte>(), 0);
            }
            else
            {
                // 默认返回首页；整页模板为空时沿用内置页面，占位符在两套模板上都生效
                string iconBase64 = WebPageContent.GetAppIconBase64();
                var settings = Settings.Load();
                bool authRequired = !string.IsNullOrEmpty(settings.WebServerPassword);
                var ui = settings.WebUi ?? new WebUiConfig();
                string template = string.IsNullOrWhiteSpace(ui.CustomHtml) ? WebPageContent.IndexHtml : ui.CustomHtml;

                // 注入客户端的配置不包含整页模板：模板自身的占位符会被原样回显进页面，
                // 也会让首页体积翻倍。面板打开时通过 GET /api/webui 读取完整模板。
                var uiForClient = ui.DeepClone();
                uiForClient.CustomHtml = "";

                // 内嵌 JSON 转义 < > &，避免自定义 CSS/HTML 里的内容提前闭合 <script> 或 HTML 注释
                string uiJson = JsonSerializer.Serialize(uiForClient, WebUiConfig.ApiJsonOptions)
                    .Replace("<", "\\u003c")
                    .Replace(">", "\\u003e")
                    .Replace("&", "\\u0026");
                
                string html = template
                    .Replace("{{FAVICON}}", !string.IsNullOrEmpty(iconBase64) ? $"<link rel='icon' type='image/png' href='data:image/png;base64,{iconBase64}'>" : "")
                    .Replace("{{AUTH_REQUIRED}}", authRequired.ToString().ToLowerInvariant())
                    .Replace("{{WEBUI_JSON}}", uiJson);
                
                byte[] data = Encoding.UTF8.GetBytes(html);
                SendHttpResponse(stream, 200, "text/html; charset=utf-8", data, data.Length);
            }
        }

        /// <summary>
        /// /api/webui：GET 读取当前配置；POST 校验、规整并保存。
        /// 有密码时必须带 pwd；未设密码时 POST 只允许本机回环地址，
        /// 除非用户打开了「允许局域网修改网页外观」（Settings.WebUiAllowRemoteEdit，默认关闭）。
        /// GET 分支不受该开关影响，仍只受密码约束。
        /// </summary>
        private void HandleWebUiRequest(NetworkStream stream, string request, string requestLine, byte[] rawBuffer, int rawCount, int headerEnd, TcpClient client)
        {
            if (!requestLine.StartsWith("POST ", StringComparison.OrdinalIgnoreCase))
            {
                if (!CheckAuth(request))
                {
                    SendJson(stream, 401, new { ok = false, error = "unauthorized" });
                    return;
                }
                var current = (Settings.Load().WebUi ?? new WebUiConfig()).DeepClone();
                SendJson(stream, 200, new { ok = true, ui = current });
                return;
            }

            var cfg = Settings.Load();
            string password = cfg.WebServerPassword;
            if (!string.IsNullOrEmpty(password))
            {
                if (!CheckAuth(request))
                {
                    SendJson(stream, 401, new { ok = false, error = "unauthorized" });
                    return;
                }
            }
            // 未设密码时的保存权限：本机回环地址照旧放行；
            // 非本机来源只在用户显式打开 WebUiAllowRemoteEdit 后才允许保存外观（默认关闭）。
            // 设了密码的分支仍只看密码，本开关不参与。
            else if (!IsLoopbackClient(client) && !cfg.WebUiAllowRemoteEdit)
            {
                SendJson(stream, 403, new { ok = false, error = "loopback_only" });
                return;
            }

            if (!TryGetHeaderValue(request, "Content-Length", out string lengthText) ||
                !int.TryParse(lengthText, out int contentLength) || contentLength <= 0)
            {
                SendJson(stream, 411, new { ok = false, error = "content_length_required" });
                return;
            }
            if (contentLength > WebUiConfig.MaxRequestBodyBytes)
            {
                SendJson(stream, 413, new { ok = false, error = "payload_too_large" });
                return;
            }

            byte[]? body = ReadRequestBody(stream, rawBuffer, rawCount, headerEnd, contentLength);
            if (body == null)
            {
                SendJson(stream, 400, new { ok = false, error = "incomplete_body" });
                return;
            }

            WebUiConfig? incoming;
            try
            {
                incoming = JsonSerializer.Deserialize<WebUiConfig>(body, WebUiConfig.ApiJsonOptions);
            }
            catch (JsonException)
            {
                SendJson(stream, 400, new { ok = false, error = "invalid_json" });
                return;
            }
            if (incoming == null)
            {
                SendJson(stream, 400, new { ok = false, error = "empty_body" });
                return;
            }
            if (!incoming.Normalize(out string normalizeError))
            {
                SendJson(stream, 400, new { ok = false, error = normalizeError });
                return;
            }

            cfg.WebUi = incoming;
            cfg.Save();
            SendJson(stream, 200, new { ok = true, ui = incoming });
        }

        // 请求体可能一部分已经在请求头缓冲区里，先拷出来再继续读剩余字节。
        private static byte[]? ReadRequestBody(NetworkStream stream, byte[] rawBuffer, int rawCount, int headerEnd, int contentLength)
        {
            byte[] body = new byte[contentLength];
            int copied = Math.Max(0, Math.Min(contentLength, rawCount - headerEnd));
            if (copied > 0) Buffer.BlockCopy(rawBuffer, headerEnd, body, 0, copied);

            int offset = copied;
            try
            {
                while (offset < contentLength)
                {
                    int read = stream.Read(body, offset, contentLength - offset);
                    if (read <= 0) return null;
                    offset += read;
                }
            }
            catch
            {
                return null;
            }
            return body;
        }

        private static bool IsLoopbackClient(TcpClient client)
        {
            try
            {
                if (client.Client.RemoteEndPoint is not System.Net.IPEndPoint endPoint) return false;
                System.Net.IPAddress address = endPoint.Address;
                if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
                return System.Net.IPAddress.IsLoopback(address);
            }
            catch { return false; }
        }

        private void SendJson<T>(NetworkStream stream, int code, T payload)
        {
            byte[] data = JsonSerializer.SerializeToUtf8Bytes(payload, WebUiConfig.ApiJsonOptions);
            SendHttpResponse(stream, code, "application/json; charset=utf-8", data, data.Length);
        }

        private bool CheckAuth(string requestHeader)
        {
            var pwd = Settings.Load().WebServerPassword;
            if (string.IsNullOrEmpty(pwd)) return true;

            string firstLine = requestHeader.Split('\n')[0];
            string[] parts = firstLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) return false;
            int queryStart = parts[1].IndexOf('?');
            if (queryStart < 0) return false;

            string? suppliedPassword = null;
            foreach (string parameter in parts[1].Substring(queryStart + 1).Split('&'))
            {
                int equals = parameter.IndexOf('=');
                if (equals < 0 || parameter.Substring(0, equals) != "pwd") continue;
                // 浏览器使用 encodeURIComponent 编码密码；拒绝重复参数，避免认证歧义。
                if (suppliedPassword != null) return false;
                suppliedPassword = System.Net.WebUtility.UrlDecode(parameter.Substring(equals + 1));
            }
            return suppliedPassword == pwd;
        }

        private void SendHttpResponse(NetworkStream stream, int code, string type, byte[] body, int len)
        {
            // 页面/配置接口一律不缓存：升级后浏览器必须重新拿到最新的整页（JS/CSS 全内联），
            // 否则 WebSocket 只在推数据，旧页面会一直显示旧版（用户看到新版圆环/背景不生效多半是这个原因）。
            string headers = $"HTTP/1.1 {code} OK\r\nContent-Type: {type}\r\nContent-Length: {len}\r\nCache-Control: no-store, no-cache, must-revalidate\r\nPragma: no-cache\r\nExpires: 0\r\nAccess-Control-Allow-Origin: *\r\nConnection: close\r\n\r\n";
            byte[] hBytes = Encoding.UTF8.GetBytes(headers);
            stream.Write(hBytes, 0, hBytes.Length);
            if (len > 0) stream.Write(body, 0, len);
        }

        // --- WebSocket 核心逻辑 ---

        private async Task BroadcastLoop()
        {
            while (_isRunning)
            {
                // [Optimization] 如果没有任何客户端连接，降低循环频率以节省资源
                if (_wsClients.IsEmpty)
                {
                    await Task.Delay(2000);
                    continue;
                }

                byte[] buffer = null;
                try
                {

                    buffer = ArrayPool<byte>.Shared.Rent(32 * 1024); 
                    
                    int payloadLen;
                    using (var ms = new System.IO.MemoryStream(buffer))
                    using (var writer = new Utf8JsonWriter(ms))
                    {
                        _dataProvider(writer);
                        writer.Flush();
                        payloadLen = (int)ms.Position;
                    }

                    int headerLen = 2;
                    if (payloadLen >= 65536) headerLen += 8;
                    else if (payloadLen >= 126) headerLen += 2;
                    int totalLen = headerLen + payloadLen;

                    // Rent a target buffer for the frame
                    byte[] frameBuffer = ArrayPool<byte>.Shared.Rent(totalLen);
                    try
                    {
                        int payloadOffset = EncodeFrameHeader(payloadLen, frameBuffer);
                        Buffer.BlockCopy(buffer, 0, frameBuffer, payloadOffset, payloadLen);

                        // Now we can return the "JSON Scratchpad" buffer IMMEDIATELY!
                        ArrayPool<byte>.Shared.Return(buffer);
                        buffer = null; // Prevent double return in finally

                        // Broadcast using frameBuffer
                        var tasks = new List<Task>();
                        // Capture the buffer and length for the closure
                        var bufToSend = frameBuffer; 
                        var lenToSend = totalLen;

                        foreach (var client in _wsClients.Keys)
                        {
                            if (!client.Connected)
                            {
                                _wsClients.TryRemove(client, out _);
                                continue;
                            }
                            // We must NOT return frameBuffer until ALL sends are done.
                            // But since we await Task.WhenAll, it's fine.
                            tasks.Add(SendFrameSafeAsync(client, bufToSend, lenToSend));
                        }

                        if (tasks.Count > 0)
                        {
                            await Task.WhenAll(tasks);
                        }
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(frameBuffer);
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Broadcast Error: {ex.Message}");
                }
                finally
                {
                    if (buffer != null) ArrayPool<byte>.Shared.Return(buffer);
                }

                // 广播间隔跟随设置页的刷新率（设置是单例，保存后下一轮即生效，无需重启服务）
                await Task.Delay(RefreshRate.ForWebBroadcast(Settings.Load().RefreshMs));
            }
        }

        private int EncodeFrameHeader(int payloadLen, byte[] buffer)
        {
            int offset = 0;

            // FIN(1) + RSV(000) + OpCode(1=Text) => 10000001 => 0x81
            buffer[offset++] = 0x81;

            // Mask(0) + Length
            if (payloadLen < 126)
            {
                buffer[offset++] = (byte)payloadLen;
            }
            else if (payloadLen <= 65535)
            {
                buffer[offset++] = 126;
                buffer[offset++] = (byte)((payloadLen >> 8) & 0xFF);
                buffer[offset++] = (byte)(payloadLen & 0xFF);
            }
            else
            {
                buffer[offset++] = 127;
                // 64-bit length
                buffer[offset++] = 0; buffer[offset++] = 0; buffer[offset++] = 0; buffer[offset++] = 0;
                buffer[offset++] = (byte)((payloadLen >> 24) & 0xFF);
                buffer[offset++] = (byte)((payloadLen >> 16) & 0xFF);
                buffer[offset++] = (byte)((payloadLen >> 8) & 0xFF);
                buffer[offset++] = (byte)(payloadLen & 0xFF);
            }
            return offset;
        }

        private async Task SendFrameSafeAsync(TcpClient client, byte[] buffer, int length)
        {
            try
            {
                var stream = client.GetStream();
                // [Fix] Add timeout to prevent memory leak from stuck tasks
                using var cts = new CancellationTokenSource(2000); // 2s timeout
                await stream.WriteAsync(buffer, 0, length, cts.Token);
            }
            catch
            {
                // Remove dead client
                _wsClients.TryRemove(client, out _);
                try { client.Close(); } catch { }
            }
        }


        private async Task ReceiveLoop(TcpClient client)
        {
            byte[] buffer = null;
            try
            {
                var stream = client.GetStream();
                // [Optimization] Use ArrayPool for receive buffer
                buffer = ArrayPool<byte>.Shared.Rent(1024);

                while (client.Connected && _wsClients.ContainsKey(client))
                {
                    // 阻塞读取，如果断开会抛出异常或返回0
                    int bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length);
                    if (bytesRead == 0) break; // 客户端关闭连接

                    // 解析帧头判断是否为 Close 帧 (OpCode = 8)
                    // 0x88 = 1000 1000 = FIN + Close
                    if ((buffer[0] & 0x0F) == 0x08)
                    {
                        break; // 收到关闭帧
                    }
                }
            }
            catch { }
            finally
            {
                if (buffer != null) ArrayPool<byte>.Shared.Return(buffer);
                _wsClients.TryRemove(client, out _);
                try { client.Close(); } catch { }
            }
        }

        private bool Handshake(NetworkStream stream, string request)
        {
            try
            {
                if (!CheckAuth(request))
                {
                    SendHttpResponse(stream, 401, "text/plain", Encoding.UTF8.GetBytes("Unauthorized"), 12);
                    return false;
                }

                // 1. 提取并校验握手键，标准要求其为 16 字节随机值的 Base64 编码。
                if (!TryGetHeaderValue(request, "Sec-WebSocket-Key", out var key)) return false;
                if (Convert.FromBase64String(key).Length != 16) return false;

                // 2. 生成 Accept Key (Magic String: 258EAFA5-E914-47DA-95CA-C5AB0DC85B11)
                string magic = key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
                byte[] hash = SHA1.HashData(Encoding.UTF8.GetBytes(magic));
                string acceptKey = Convert.ToBase64String(hash);

                // 3. 发送握手响应
                var response = new StringBuilder();
                response.Append("HTTP/1.1 101 Switching Protocols\r\n");
                response.Append("Connection: Upgrade\r\n");
                response.Append("Upgrade: websocket\r\n");
                response.Append($"Sec-WebSocket-Accept: {acceptKey}\r\n");
                response.Append("\r\n");

                byte[] respBytes = Encoding.UTF8.GetBytes(response.ToString());
                stream.Write(respBytes, 0, respBytes.Length);
                return true;
            }
            catch { return false; }
        }
    }
}
