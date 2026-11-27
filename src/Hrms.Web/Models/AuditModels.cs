using Hrms.Core.Entities;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace Hrms.Web.Models;

public class AuditQuery
{
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    /// <summary>A key of <see cref="Services.Audit.AuditDisplay.Kinds"/>.</summary>
    public string? Kind { get; set; }
    /// <summary>An entity class name ("Employee"); with <see cref="Record"/>, one record's history.</summary>
    public string? Area { get; set; }
    public string? Record { get; set; }
    /// <summary>A user id, "support" (platform administrators) or "system".</summary>
    public string? Who { get; set; }
    public string? Search { get; set; }
    public int? EmployeeId { get; set; }
    /// <summary>Platform view only; 0 means events that belong to no company.</summary>
    public int? CompanyId { get; set; }
    /// <summary>Paging: show entries older than this id.</summary>
    public long? Before { get; set; }

    public bool IsFiltered => From is not null || To is not null || Kind is not null || Area is not null || Who is not null
                              || !string.IsNullOrWhiteSpace(Search) || EmployeeId is not null || CompanyId is not null;
}

public class AuditPageViewModel
{
    public AuditQuery Query { get; init; } = new();
    public bool Platform { get; init; }
    /// <summary>Consecutive lines from one request by one person, shown as one action.</summary>
    public List<AuditGroup> Groups { get; init; } = [];
    public long? OlderThan { get; init; }
    public string ZoneLabel { get; init; } = "UTC";
    public List<SelectListItem> People { get; init; } = [];
    public List<SelectListItem> Areas { get; init; } = [];
    public List<SelectListItem> Companies { get; init; } = [];
    public string? EmployeeName { get; init; }
    public string? RecordName { get; init; }
}

public class AuditGroup
{
    public AuditEntry Head { get; init; } = null!;
    public DateTime Local { get; init; }
    public string? CompanyName { get; init; }
    public List<AuditLine> Lines { get; init; } = [];
}

public class AuditLine
{
    public AuditEntry Entry { get; init; } = null!;
    /// <summary>"ACM-0003 Sara Khan", or for a row with no name of its own, whose it is.</summary>
    public string? Subject { get; init; }
    public bool CanFilterRecord { get; init; }
    public List<(string Field, string? Old, string? New)> Changes { get; init; } = [];
}
