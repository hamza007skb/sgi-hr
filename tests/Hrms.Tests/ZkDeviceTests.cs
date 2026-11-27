using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Hrms.Core.Entities;
using Hrms.Core.Enums;
using Hrms.Web.Data;
using Hrms.Web.Services.Time.Zk;
using Hrms.Web.Tenancy;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hrms.Tests;

public class ZkProtocolTests
{
    [Fact]
    public void Times_unpack_from_the_devices_packed_seconds()
    {
        // 2026-10-21 09:31:29 → ((26*12 + 9)*31 + 20)*86400 + 9*3600 + 31*60 + 29
        var packed = (uint)(((26 * 12 + 9) * 31 + 20) * 86400 + 9 * 3600 + 31 * 60 + 29);
        Assert.Equal(new DateTime(2026, 10, 21, 9, 31, 29), ZkClient.DecodeTime(BitConverter.GetBytes(packed)));
    }

    [Fact]
    public void Comm_key_is_scrambled_with_the_session()
    {
        // Key 0, session 1234 (0x04D2): D2 04 00 00 ^ "ZKSO" = 88 4F 53 4F, halves swapped = 53 4F 88 4F, ^ 50 except the third.
        Assert.Equal(new byte[] { 0x61, 0x7D, 0x32, 0x7D }, ZkClient.MakeCommKey(0, 1234));
    }

    [Fact]
    public void Checksum_matches_the_devices_sum() =>
        // CONNECT with reply id 65534: words 1000 + 65534 fold to 999, complemented to 64535.
        Assert.Equal(64535, ZkClient.Checksum([0xE8, 0x03, 0, 0, 0, 0, 0xFE, 0xFF]));
}

/// <summary>A pretend ZKTeco terminal on localhost, speaking the TCP protocol the way real ones do.</summary>
public sealed class FakeZkDevice : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;
    public List<(string UserId, DateTime Time, byte Punch)> Records { get; } = [];
    public List<(string UserId, string Name)> Users { get; } = [];
    public int? CommKey { get; init; }
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public int Connections;

    public FakeZkDevice()
    {
        _listener.Start();
        _loop = Task.Run(AcceptLoopAsync);
    }

    private async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_stop.Token); } catch { return; }
            Interlocked.Increment(ref Connections);
            _ = Task.Run(() => ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var _ = client;
        var s = client.GetStream();
        const ushort session = 4321;
        byte[]? buffer = null;
        try
        {
            while (true)
            {
                var top = new byte[8];
                await s.ReadExactlyAsync(top);
                var packet = new byte[BinaryPrimitives.ReadUInt32LittleEndian(top.AsSpan(4))];
                await s.ReadExactlyAsync(packet);
                var command = BinaryPrimitives.ReadUInt16LittleEndian(packet);
                var replyId = BinaryPrimitives.ReadUInt16LittleEndian(packet.AsSpan(6));
                var data = packet[8..];
                switch (command)
                {
                    case 1000: await Send(s, CommKey is null ? (ushort)2000 : (ushort)2005, session, replyId, []); break;
                    case 1102: await Send(s, data.SequenceEqual(ZkClient.MakeCommKey(CommKey ?? 0, session)) ? (ushort)2000 : (ushort)2005, session, replyId, []); break;
                    case 50:
                        var sizes = new byte[80];
                        BinaryPrimitives.WriteInt32LittleEndian(sizes.AsSpan(16), Users.Count);
                        BinaryPrimitives.WriteInt32LittleEndian(sizes.AsSpan(32), Records.Count);
                        await Send(s, 2000, session, replyId, sizes);
                        break;
                    case 1503: // prepare a data set; reply with its size
                        var what = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(1));
                        buffer = what == 13 ? AttendanceBytes() : UserBytes();
                        var ack = new byte[9];
                        BinaryPrimitives.WriteUInt32LittleEndian(ack.AsSpan(1), (uint)buffer.Length);
                        await Send(s, 2000, session, replyId, ack);
                        break;
                    case 1504: // read a chunk: PREPARE_DATA, the bytes in two DATA frames, ACK_OK
                        var start = BinaryPrimitives.ReadInt32LittleEndian(data);
                        var size = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
                        var chunk = buffer!.AsSpan(start, size).ToArray();
                        var head = new byte[4];
                        BinaryPrimitives.WriteUInt32LittleEndian(head, (uint)size);
                        await Send(s, 1500, session, replyId, head);
                        var half = chunk.Length / 2;
                        await Send(s, 1501, session, replyId, chunk[..half]);
                        await Send(s, 1501, session, replyId, chunk[half..]);
                        await Send(s, 2000, session, replyId, []);
                        break;
                    case 11: await Send(s, 2000, session, replyId, Encoding.ASCII.GetBytes("~SerialNumber=FAKE-ZK-1\0")); break;
                    case 1100: await Send(s, 2000, session, replyId, Encoding.ASCII.GetBytes("Ver 6.60 Fake\0")); break;
                    case 201: await Send(s, 2000, session, replyId, Pack(new DateTime(2026, 10, 21, 10, 0, 0))); break;
                    case 1001: await Send(s, 2000, session, replyId, []); return;
                    default: await Send(s, 2000, session, replyId, []); break;
                }
            }
        }
        catch (Exception) { /* client went away */ }
    }

    private byte[] AttendanceBytes()
    {
        var body = new byte[4 + Records.Count * 40];
        BinaryPrimitives.WriteUInt32LittleEndian(body, (uint)(Records.Count * 40));
        for (var i = 0; i < Records.Count; i++)
        {
            var o = 4 + i * 40;
            Encoding.ASCII.GetBytes(Records[i].UserId).CopyTo(body, o + 2);
            body[o + 26] = 1; // fingerprint
            Pack(Records[i].Time).CopyTo(body, o + 27);
            body[o + 31] = Records[i].Punch;
        }
        return body;
    }

    private byte[] UserBytes()
    {
        var body = new byte[4 + Users.Count * 72];
        BinaryPrimitives.WriteUInt32LittleEndian(body, (uint)(Users.Count * 72));
        for (var i = 0; i < Users.Count; i++)
        {
            var o = 4 + i * 72;
            BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(o), (ushort)(i + 1));
            Encoding.ASCII.GetBytes(Users[i].Name).CopyTo(body, o + 11);
            Encoding.ASCII.GetBytes(Users[i].UserId).CopyTo(body, o + 48);
        }
        return body;
    }

    private static byte[] Pack(DateTime t) =>
        BitConverter.GetBytes((uint)((((t.Year - 2000) * 12 + t.Month - 1) * 31 + t.Day - 1) * 86400 + t.Hour * 3600 + t.Minute * 60 + t.Second));

    private static async Task Send(NetworkStream s, ushort command, ushort session, ushort replyId, byte[] data)
    {
        var frame = new byte[16 + data.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(frame, 0x5050);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(2), 0x7D82);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4), (uint)(8 + data.Length));
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(8), command);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(12), session);
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(14), replyId);
        data.CopyTo(frame, 16);
        await s.WriteAsync(frame);
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _listener.Stop();
        try { await _loop; } catch { }
    }
}

public sealed class ZkDeviceTests : IAsyncLifetime
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private DbContextOptions<HrmsDbContext> _options = null!;
    private int _company, _device, _alice;
    private readonly FakeZkDevice _zk = new() { CommKey = 1234 };

    public async Task InitializeAsync()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<HrmsDbContext>().UseSqlite(_connection).Options;
        await using (var platform = new HrmsDbContext(_options, new FixedTenantContext(null)))
        {
            await platform.Database.EnsureCreatedAsync();
            var c = new Company { Name = "Acme", Code = "acme", TimeZoneId = "Asia/Karachi" };
            platform.Companies.Add(c);
            await platform.SaveChangesAsync();
            _company = c.Id;
        }
        await using var db = new HrmsDbContext(_options, new FixedTenantContext(_company));
        db.Shifts.Add(new Shift { Name = "General", IsDefault = true });
        var alice = new Employee { EmployeeCode = "A-1", FirstName = "Alice", BiometricId = "1001", DateOfJoining = new DateOnly(2026, 1, 1) };
        var device = new BiometricDevice { Name = "Main door", SerialNumber = "FAKE-ZK-1", Connection = DeviceConnection.Pull, IpAddress = "127.0.0.1", Port = _zk.Port, CommKey = 1234, PullFrom = new DateOnly(2026, 10, 1) };
        db.AddRange(alice, device);
        await db.SaveChangesAsync();
        (_alice, _device) = (alice.Id, device.Id);
    }

    public async Task DisposeAsync()
    {
        await _zk.DisposeAsync();
        _connection.Dispose();
    }

    private DevicePuller Puller() => new(_options, TimeProvider.System, NullLogger<DevicePuller>.Instance);

    [Fact]
    public async Task Reads_a_large_log_in_chunks_with_the_comm_key()
    {
        // Over 0xFFC0 bytes of records, so the read takes two chunks, each split over two frames.
        var day = new DateTime(2026, 9, 1, 9, 0, 0);
        for (var i = 0; i < 2100; i++) _zk.Records.Add(((1000 + i % 50).ToString(), day.AddMinutes(i * 17), 0));
        await using var zk = await ZkClient.ConnectAsync("127.0.0.1", _zk.Port, 1234, TimeSpan.FromSeconds(5));
        var log = await zk.GetAttendanceAsync();
        Assert.Equal(2100, log.Count);
        Assert.Equal(_zk.Records.Select(r => (r.UserId, r.Time)), log.Select(r => (r.UserId, r.LocalTime)));
        var info = await zk.GetInfoAsync();
        Assert.Equal(("FAKE-ZK-1", "Ver 6.60 Fake", 2100), (info.SerialNumber, info.Firmware, info.Records));
    }

    [Fact]
    public async Task A_wrong_comm_key_is_explained()
    {
        var ex = await Assert.ThrowsAsync<ZkException>(() => ZkClient.ConnectAsync("127.0.0.1", _zk.Port, 99, TimeSpan.FromSeconds(5)));
        Assert.Contains("comm key", ex.Message);
    }

    [Fact]
    public async Task Pulling_records_matched_punches_keeps_the_rest_and_never_doubles()
    {
        _zk.Users.AddRange([("1001", "Alice"), ("2002", "Bilal Khan")]);
        _zk.Records.AddRange([
            ("1001", new DateTime(2026, 9, 30, 9, 0, 0), 0),   // before "take punches from": left alone
            ("1001", new DateTime(2026, 10, 20, 8, 59, 0), 0),
            ("1001", new DateTime(2026, 10, 20, 17, 31, 0), 0),
            ("2002", new DateTime(2026, 10, 20, 9, 5, 0), 0),
        ]);

        var first = await Puller().PullAsync(_device);
        Assert.True(first.Ok, first.Message);
        Assert.Equal((4, 2, 1), (first.Read, first.Added, first.Kept));
        var again = await Puller().PullAsync(_device);
        Assert.Equal((0, 0), (again.Added, again.Kept));

        await using var db = new HrmsDbContext(_options, new FixedTenantContext(_company));
        var punches = await db.AttendancePunches.OrderBy(p => p.PunchTimeUtc).ToListAsync();
        Assert.Equal([new DateTime(2026, 10, 20, 3, 59, 0), new DateTime(2026, 10, 20, 12, 31, 0)], punches.Select(p => p.PunchTimeUtc)); // Karachi is UTC+5
        Assert.All(punches, p => Assert.Equal((PunchDirection.Unknown, _alice), (p.Direction, p.EmployeeId))); // every record said "check-in": no information
        var kept = await db.UnmatchedPunches.SingleAsync();
        Assert.Equal(("2002", "Bilal Khan"), (kept.DeviceUserId, kept.DeviceUserName));
        var device = await db.BiometricDevices.SingleAsync();
        Assert.Null(device.LastError);
        Assert.NotNull(device.LastSeenUtc);
    }

    [Fact]
    public async Task An_unreachable_device_records_why()
    {
        await using (var db = new HrmsDbContext(_options, new FixedTenantContext(_company)))
        {
            var d = await db.BiometricDevices.SingleAsync();
            d.Port = 1; // nothing listens there
            await db.SaveChangesAsync();
        }
        var result = await Puller().PullAsync(_device);
        Assert.False(result.Ok);
        await using var check = new HrmsDbContext(_options, new FixedTenantContext(_company));
        Assert.NotNull((await check.BiometricDevices.SingleAsync()).LastError);
    }
}
