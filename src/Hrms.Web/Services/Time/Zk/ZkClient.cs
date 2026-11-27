using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;

namespace Hrms.Web.Services.Time.Zk;

/// <summary>One record from a device's attendance log, in the device's own (local) time.</summary>
public record ZkAttendance(string UserId, DateTime LocalTime, int Punch, int Verify);

/// <summary>Someone enrolled on the device.</summary>
public record ZkUser(string UserId, string Name);

/// <summary>What the device reports about itself, for "Test connection".</summary>
public record ZkDeviceInfo(string? SerialNumber, string? Platform, string? Firmware, int Users, int Records, DateTime? DeviceTime);

public class ZkException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// ZKTeco's standalone ("pull") protocol over TCP port 4370, for terminals whose firmware can't
/// push to a server (no Cloud Server / ADMS menu). Read-only on purpose: it connects, reads the
/// attendance log and user list, and disconnects. It never clears, changes or disables the device.
/// <para>
/// Every message is a TCP frame (magic 0x5050 0x7D82, then a length) around an 8-byte header:
/// command, checksum, session id, reply id. Large reads go through the device's buffer: prepare
/// (1503), read chunks (1504), free (1502). Byte layouts follow the open-source pyzk library,
/// which is known to work across ZKTeco's TFT and black-and-white terminals.
/// </para>
/// </summary>
public sealed class ZkClient : IAsyncDisposable
{
    private const ushort Connect = 1000, Exit = 1001, Auth = 1102, GetFreeSizes = 50, OptionsRead = 11, GetTime = 201,
        AttLogRead = 13, UserRead = 9, GetVersion = 1100, PrepareBuffer = 1503, ReadBuffer = 1504, FreeData = 1502;
    private const ushort AckOk = 2000, AckError = 2001, AckData = 2002, AckUnauth = 2005, PrepareData = 1500, Data = 1501;
    private const int MaxChunk = 0xFFC0;
    private const byte FctUser = 5;

    private readonly TcpClient _tcp = new();
    private NetworkStream _stream = null!;
    private ushort _session;
    private ushort _replyId = ushort.MaxValue - 1;
    private readonly TimeSpan _timeout;

    private ZkClient(TimeSpan timeout) => _timeout = timeout;

    /// <summary>Connects and, when the device asks for it, authenticates with the comm key (0 when none is set).</summary>
    public static async Task<ZkClient> ConnectAsync(string host, int port, int commKey, TimeSpan timeout, CancellationToken ct = default)
    {
        var client = new ZkClient(timeout);
        try
        {
            using (var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                connectTimeout.CancelAfter(timeout);
                try { await client._tcp.ConnectAsync(host, port, connectTimeout.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new ZkException($"No answer from {host}:{port} within {timeout.TotalSeconds:0} seconds. Check the IP address, the port and that nothing blocks it."); }
                catch (SocketException ex) { throw new ZkException($"Can't connect to {host}:{port}: {ex.Message}", ex); }
            }
            client._stream = client._tcp.GetStream();
            var reply = await client.SendAsync(Connect, [], ct);
            client._session = reply.Session;
            if (reply.Command == AckUnauth)
            {
                reply = await client.SendAsync(Auth, MakeCommKey(commKey, client._session), ct);
                if (reply.Command != AckOk) throw new ZkException("The device refused the comm key. Check Comm. → PC Connection → Comm Key on the device.");
            }
            else if (reply.Command != AckOk) throw new ZkException($"The device didn't accept the connection (reply {reply.Command}).");
            return client;
        }
        catch
        {
            await client.DisposeAsync();
            throw;
        }
    }

    public async Task<ZkDeviceInfo> GetInfoAsync(CancellationToken ct = default)
    {
        var (users, records) = await GetSizesAsync(ct);
        var version = await SendAsync(GetVersion, [], ct);
        return new ZkDeviceInfo(await GetOptionAsync("~SerialNumber", ct), await GetOptionAsync("~Platform", ct),
            version.Command == AckOk ? Encoding.ASCII.GetString(version.Data).TrimEnd('\0').Trim() : null, users, records, await GetTimeAsync(ct));
    }

    /// <summary>Users and attendance records stored on the device.</summary>
    public async Task<(int Users, int Records)> GetSizesAsync(CancellationToken ct = default)
    {
        var reply = await SendAsync(GetFreeSizes, [], ct);
        if (reply.Command != AckOk || reply.Data.Length < 80) throw new ZkException("The device didn't report its record counts.");
        return (BinaryPrimitives.ReadInt32LittleEndian(reply.Data.AsSpan(16)), BinaryPrimitives.ReadInt32LittleEndian(reply.Data.AsSpan(32)));
    }

    public async Task<List<ZkAttendance>> GetAttendanceAsync(CancellationToken ct = default)
    {
        var (_, records) = await GetSizesAsync(ct);
        if (records == 0) return [];
        var data = await ReadWithBufferAsync(AttLogRead, 0, ct);
        if (data.Length < 4) return [];
        var length = Math.Min((int)BinaryPrimitives.ReadUInt32LittleEndian(data), data.Length - 4);
        // Old black-and-white firmware stores the internal uid, mapped to the user id through the user list.
        var users = length / records == 8 ? await GetUsersByUidAsync(ct) : [];
        return ParseAttendance(data.AsSpan(4, length), records, users);
    }

    public static List<ZkAttendance> ParseAttendance(ReadOnlySpan<byte> body, int records, IReadOnlyDictionary<ushort, string> users)
    {
        var size = body.Length / records;
        var list = new List<ZkAttendance>(records);
        switch (size)
        {
            case 40: // TFT terminals: uid, user id (24 chars), verify, time, punch, 8 spare
                for (var o = 0; o + 40 <= body.Length; o += 40)
                    list.Add(new(Text(body.Slice(o + 2, 24)), DecodeTime(body.Slice(o + 27, 4)), body[o + 31], body[o + 26]));
                break;
            case 16: // user id as a number, time, verify, punch, 2 spare, work code
                for (var o = 0; o + 16 <= body.Length; o += 16)
                    list.Add(new(BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(o)).ToString(), DecodeTime(body.Slice(o + 4, 4)), body[o + 9], body[o + 8]));
                break;
            case 8: // uid, verify, time, punch
                for (var o = 0; o + 8 <= body.Length; o += 8)
                {
                    var uid = BinaryPrimitives.ReadUInt16LittleEndian(body.Slice(o));
                    list.Add(new(users.GetValueOrDefault(uid) ?? uid.ToString(), DecodeTime(body.Slice(o + 3, 4)), body[o + 7], body[o + 2]));
                }
                break;
            default:
                throw new ZkException($"Unrecognised attendance record layout ({size} bytes per record).");
        }
        return list;
    }

    public async Task<List<ZkUser>> GetUsersAsync(CancellationToken ct = default) => (await ReadUsersAsync(ct)).Select(u => u.User).ToList();

    private async Task<Dictionary<ushort, string>> GetUsersByUidAsync(CancellationToken ct) =>
        (await ReadUsersAsync(ct)).GroupBy(u => u.Uid).ToDictionary(g => g.Key, g => g.First().User.UserId);

    private async Task<List<(ushort Uid, ZkUser User)>> ReadUsersAsync(CancellationToken ct)
    {
        var (users, _) = await GetSizesAsync(ct);
        if (users == 0) return [];
        var data = await ReadWithBufferAsync(UserRead, FctUser, ct);
        if (data.Length < 4) return [];
        var total = (int)BinaryPrimitives.ReadUInt32LittleEndian(data);
        var body = data.AsSpan(4, Math.Min(total, data.Length - 4));
        var size = body.Length / users;
        var list = new List<(ushort, ZkUser)>(users);
        if (size == 28) // uid, privilege, password(5), name(8), card, spare, group, timezone, user id as a number
            for (var o = 0; o + 28 <= body.Length; o += 28)
                list.Add((BinaryPrimitives.ReadUInt16LittleEndian(body.Slice(o)), new(BinaryPrimitives.ReadUInt32LittleEndian(body.Slice(o + 24)).ToString(), Text(body.Slice(o + 8, 8)))));
        else if (size == 72) // uid, privilege, password(8), name(24), card, spare, group(7), spare, user id(24)
            for (var o = 0; o + 72 <= body.Length; o += 72)
                list.Add((BinaryPrimitives.ReadUInt16LittleEndian(body.Slice(o)), new(Text(body.Slice(o + 48, 24)), Text(body.Slice(o + 11, 24)))));
        else throw new ZkException($"Unrecognised user record layout ({size} bytes per user).");
        return list;
    }

    public async Task<DateTime?> GetTimeAsync(CancellationToken ct = default)
    {
        var reply = await SendAsync(GetTime, [], ct);
        return reply.Command == AckOk && reply.Data.Length >= 4 ? DecodeTime(reply.Data.AsSpan(0, 4)) : null;
    }

    private async Task<string?> GetOptionAsync(string name, CancellationToken ct)
    {
        var reply = await SendAsync(OptionsRead, Encoding.ASCII.GetBytes(name + "\0"), ct);
        if (reply.Command != AckOk) return null;
        var text = Encoding.ASCII.GetString(reply.Data).TrimEnd('\0');
        var eq = text.IndexOf('=');
        return eq < 0 ? null : text[(eq + 1)..].Trim() is { Length: > 0 } v ? v : null;
    }

    /// <summary>Reads a whole data set through the device's buffer: prepare, read in chunks, free.</summary>
    private async Task<byte[]> ReadWithBufferAsync(ushort command, byte fct, CancellationToken ct)
    {
        var request = new byte[11];
        request[0] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(request.AsSpan(1), command);
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(3), fct);
        var reply = await SendAsync(PrepareBuffer, request, ct);
        if (reply.Command == Data) return reply.Data; // small enough to come back directly
        if (reply.Command != AckOk || reply.Data.Length < 5) throw new ZkException($"The device wouldn't prepare its data (reply {reply.Command}).");

        var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(reply.Data.AsSpan(1));
        using var all = new MemoryStream(size);
        for (var start = 0; start < size; start += MaxChunk)
            all.Write(await ReadChunkAsync(start, Math.Min(MaxChunk, size - start), ct));
        await SendAsync(FreeData, [], ct);
        return all.ToArray();
    }

    private async Task<byte[]> ReadChunkAsync(int start, int size, CancellationToken ct)
    {
        var request = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(request, start);
        BinaryPrimitives.WriteInt32LittleEndian(request.AsSpan(4), size);
        var reply = await SendAsync(ReadBuffer, request, ct);
        if (reply.Command == Data) return reply.Data;
        if (reply.Command != PrepareData) throw new ZkException($"Unexpected reply {reply.Command} while reading data.");

        // The data follows in one or more DATA frames, then an ACK_OK.
        var expected = (int)BinaryPrimitives.ReadUInt32LittleEndian(reply.Data);
        using var chunk = new MemoryStream(expected);
        while (chunk.Length < expected)
        {
            var frame = await ReceiveAsync(ct);
            if (frame.Command != Data) throw new ZkException($"Unexpected reply {frame.Command} in the middle of the data.");
            chunk.Write(frame.Data);
        }
        var done = await ReceiveAsync(ct);
        if (done.Command != AckOk) throw new ZkException($"The device didn't confirm the end of the data (reply {done.Command}).");
        return chunk.ToArray();
    }

    private readonly record struct Reply(ushort Command, ushort Session, ushort ReplyId, byte[] Data);

    private async Task<Reply> SendAsync(ushort command, byte[] data, CancellationToken ct)
    {
        // As pyzk does: the checksum covers the current reply id, the packet carries the next one.
        var packet = new byte[8 + data.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(packet, command);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4), _session);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(6), _replyId);
        data.CopyTo(packet, 8);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(2), Checksum(packet));
        _replyId = (ushort)(_replyId + 1 >= ushort.MaxValue ? _replyId + 1 - ushort.MaxValue : _replyId + 1);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(6), _replyId);

        var frame = new byte[8 + packet.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(frame, 0x5050);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(2), 0x7D82);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4), (uint)packet.Length);
        packet.CopyTo(frame, 8);
        using (var timeout = Timeout(ct)) await _stream.WriteAsync(frame, timeout.Token);
        var reply = await ReceiveAsync(ct);
        _replyId = reply.ReplyId;
        return reply;
    }

    private async Task<Reply> ReceiveAsync(CancellationToken ct)
    {
        var top = await ReadExactlyAsync(8, ct);
        if (BinaryPrimitives.ReadUInt16LittleEndian(top) != 0x5050 || BinaryPrimitives.ReadUInt16LittleEndian(top.AsSpan(2)) != 0x7D82)
            throw new ZkException("The device answered with something that isn't the ZKTeco protocol. Is this the right port (usually 4370)?");
        var length = (int)BinaryPrimitives.ReadUInt32LittleEndian(top.AsSpan(4));
        if (length < 8 || length > 64 * 1024 * 1024) throw new ZkException($"Implausible message length {length} from the device.");
        var packet = await ReadExactlyAsync(length, ct);
        return new Reply(BinaryPrimitives.ReadUInt16LittleEndian(packet), BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(4)),
            BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(6)), packet[8..]);
    }

    private async Task<byte[]> ReadExactlyAsync(int count, CancellationToken ct)
    {
        var buffer = new byte[count];
        using var timeout = Timeout(ct);
        try { await _stream.ReadExactlyAsync(buffer, timeout.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new ZkException($"The device stopped answering (no reply within {_timeout.TotalSeconds:0} seconds)."); }
        catch (EndOfStreamException ex) { throw new ZkException("The device closed the connection. Another program may be connected to it at the same time.", ex); }
        catch (IOException ex) { throw new ZkException($"The connection to the device failed: {ex.Message}", ex); }
        return buffer;
    }

    private CancellationTokenSource Timeout(CancellationToken ct)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_timeout);
        return cts;
    }

    /// <summary>Ones'-complement style sum of 16-bit little-endian words, as the device computes it.</summary>
    public static ushort Checksum(ReadOnlySpan<byte> p)
    {
        long sum = 0;
        var i = 0;
        for (; i + 1 < p.Length; i += 2)
        {
            sum += BinaryPrimitives.ReadUInt16LittleEndian(p[i..]);
            if (sum > ushort.MaxValue) sum -= ushort.MaxValue;
        }
        if (i < p.Length) sum += p[^1];
        while (sum > ushort.MaxValue) sum -= ushort.MaxValue;
        sum = ~sum;
        while (sum < 0) sum += ushort.MaxValue;
        return (ushort)sum;
    }

    /// <summary>The scrambled comm key the device expects in reply to "unauthorised".</summary>
    public static byte[] MakeCommKey(int key, ushort session, byte ticks = 50)
    {
        uint k = 0;
        for (var i = 0; i < 32; i++) k = (key & (1 << i)) != 0 ? (k << 1) | 1 : k << 1;
        k = unchecked(k + session);
        var b = BitConverter.GetBytes(k); // little-endian, as pack('I') on the devices' platforms
        if (!BitConverter.IsLittleEndian) Array.Reverse(b);
        b = [(byte)(b[0] ^ 'Z'), (byte)(b[1] ^ 'K'), (byte)(b[2] ^ 'S'), (byte)(b[3] ^ 'O')];
        b = [b[2], b[3], b[0], b[1]]; // swap the two 16-bit halves
        return [(byte)(b[0] ^ ticks), (byte)(b[1] ^ ticks), ticks, (byte)(b[3] ^ ticks)];
    }

    /// <summary>Seconds packed into one number with 31-day months and 12-month years from 2000.</summary>
    public static DateTime DecodeTime(ReadOnlySpan<byte> raw)
    {
        var t = BinaryPrimitives.ReadUInt32LittleEndian(raw);
        var second = (int)(t % 60); t /= 60;
        var minute = (int)(t % 60); t /= 60;
        var hour = (int)(t % 24); t /= 24;
        var day = (int)(t % 31) + 1; t /= 31;
        var month = (int)(t % 12) + 1; t /= 12;
        var year = (int)t + 2000;
        try { return new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified); }
        catch (ArgumentOutOfRangeException) { return DateTime.MinValue; } // e.g. 31 Feb from a corrupt record: skipped by the caller
    }

    private static string Text(ReadOnlySpan<byte> raw)
    {
        var end = raw.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? raw : raw[..end]).Trim();
    }

    public async ValueTask DisposeAsync()
    {
        if (_tcp.Connected)
        {
            try { await SendAsync(Exit, [], CancellationToken.None); } catch { /* closing anyway */ }
        }
        _tcp.Dispose();
    }
}
