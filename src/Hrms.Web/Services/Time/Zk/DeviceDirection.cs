using Hrms.Core.Enums;

namespace Hrms.Web.Services.Time.Zk;

/// <summary>ZKTeco punch states: 0 check-in, 1 check-out, 2 break-out, 3 break-in, 4 overtime-in, 5 overtime-out.</summary>
public static class DeviceDirection
{
    public static PunchDirection From(int state) => state switch
    {
        0 or 3 or 4 => PunchDirection.In,
        1 or 2 or 5 => PunchDirection.Out,
        _ => PunchDirection.Unknown
    };

    public static PunchDirection From(string state) => int.TryParse(state, out var n) ? From(n) : PunchDirection.Unknown;
}
