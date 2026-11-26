using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace NetPreflight.Core.Net;

public sealed record StunRequest(byte[] Bytes, byte[] TransactionId);

public sealed record StunQueryResult(string Server, string? Ip, int ElapsedMs, string? Error);

public static class Stun
{
    public static StunRequest NewRequest()
    {
        var txId = new byte[12];
        RandomNumberGenerator.Fill(txId);

        var bytes = new byte[20];
        bytes[0] = 0x00;
        bytes[1] = 0x01;
        bytes[2] = 0x00;
        bytes[3] = 0x00;
        bytes[4] = 0x21;
        bytes[5] = 0x12;
        bytes[6] = 0xA4;
        bytes[7] = 0x42;
        Buffer.BlockCopy(txId, 0, bytes, 8, 12);

        return new StunRequest(bytes, txId);
    }

    public static string? ParseResponse(byte[]? bytes, byte[]? transactionId)
    {
        try
        {
            if (bytes is null || bytes.Length < 20) return null;
            if (transactionId is null || transactionId.Length != 12) return null;
            if (bytes[0] != 0x01 || bytes[1] != 0x01) return null;
            if (bytes[4] != 0x21 || bytes[5] != 0x12 || bytes[6] != 0xA4 || bytes[7] != 0x42) return null;

            for (var i = 0; i < 12; i++)
            {
                if (bytes[8 + i] != transactionId[i]) return null;
            }

            var msgLen = (bytes[2] << 8) | bytes[3];
            var endOffset = Math.Min(bytes.Length, 20 + msgLen);
            byte[] cookie = [0x21, 0x12, 0xA4, 0x42];
            string? mappedFallback = null;
            var offset = 20;

            while (offset + 4 <= endOffset)
            {
                var attrType = (bytes[offset] << 8) | bytes[offset + 1];
                var attrLen = (bytes[offset + 2] << 8) | bytes[offset + 3];
                var valStart = offset + 4;
                if (valStart + attrLen > endOffset) break;

                if (attrType == 0x0020 && attrLen >= 8 && bytes[valStart + 1] == 0x01)
                {
                    var b0 = (byte)(bytes[valStart + 4] ^ cookie[0]);
                    var b1 = (byte)(bytes[valStart + 5] ^ cookie[1]);
                    var b2 = (byte)(bytes[valStart + 6] ^ cookie[2]);
                    var b3 = (byte)(bytes[valStart + 7] ^ cookie[3]);
                    return $"{b0}.{b1}.{b2}.{b3}";
                }

                if (attrType == 0x0001 && attrLen >= 8 && bytes[valStart + 1] == 0x01 && mappedFallback is null)
                {
                    mappedFallback = $"{bytes[valStart + 4]}.{bytes[valStart + 5]}.{bytes[valStart + 6]}.{bytes[valStart + 7]}";
                }

                var pad = (4 - (attrLen % 4)) % 4;
                offset = valStart + attrLen + pad;
            }

            return mappedFallback;
        }
        catch
        {
            return null;
        }
    }

    public static async Task<StunQueryResult> QueryAsync(
        string server,
        int timeoutMs = 3000,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var idx = server.LastIndexOf(':');
            if (idx <= 0 || idx >= server.Length - 1)
            {
                sw.Stop();
                return new StunQueryResult(server, null, (int)sw.ElapsedMilliseconds, "STUN 地址格式无效");
            }

            var hostName = server[..idx].Trim();
            if (!int.TryParse(server[(idx + 1)..].Trim(), out var port) || port <= 0 || port > 65535)
            {
                sw.Stop();
                return new StunQueryResult(server, null, (int)sw.ElapsedMilliseconds, "STUN 端口无效");
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromMilliseconds(timeoutMs > 0 ? timeoutMs : 3000));

            var addrs = await Dns.GetHostAddressesAsync(hostName, cts.Token).ConfigureAwait(false);
            var ipv4 = addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
            if (ipv4 is null)
            {
                sw.Stop();
                return new StunQueryResult(server, null, (int)sw.ElapsedMilliseconds, "未解析到 IPv4 地址");
            }

            using var udp = new UdpClient(AddressFamily.InterNetwork);
            var req = NewRequest();
            var ep = new IPEndPoint(ipv4, port);
            await udp.SendAsync(req.Bytes, ep, cts.Token).ConfigureAwait(false);
            var res = await udp.ReceiveAsync(cts.Token).ConfigureAwait(false);
            var ip = ParseResponse(res.Buffer, req.TransactionId);
            sw.Stop();

            return string.IsNullOrWhiteSpace(ip)
                ? new StunQueryResult(server, null, (int)sw.ElapsedMilliseconds, "STUN 响应解析失败")
                : new StunQueryResult(server, ip, (int)sw.ElapsedMilliseconds, null);
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            return new StunQueryResult(server, null, (int)sw.ElapsedMilliseconds, "UDP 超时或被拦截");
        }
        catch (SocketException)
        {
            sw.Stop();
            return new StunQueryResult(server, null, (int)sw.ElapsedMilliseconds, "UDP 超时或被拦截");
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new StunQueryResult(server, null, (int)sw.ElapsedMilliseconds, ex.Message);
        }
    }
}
