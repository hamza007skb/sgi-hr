namespace Hrms.Web.Services.Email;

public enum EmailMode
{
    /// <summary>Nothing is sent; messages stay in the outbox marked failed with an explanation.</summary>
    Disabled,
    /// <summary>Each message is written as an .eml file to a folder. For development and demos.</summary>
    Pickup,
    Smtp,
}

public enum SmtpSecurity
{
    /// <summary>Negotiate: implicit TLS on port 465, STARTTLS when the server offers it elsewhere.</summary>
    Auto,
    /// <summary>Implicit TLS from the first byte. Port 465. STARTTLS on this port hangs until timeout.</summary>
    SslOnConnect,
    /// <summary>Plain connection upgraded with STARTTLS. Usually port 587.</summary>
    StartTls,
    None,
}

public class EmailOptions
{
    public EmailMode Mode { get; set; } = EmailMode.Disabled;
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public SmtpSecurity Security { get; set; } = SmtpSecurity.Auto;
    public string Username { get; set; } = "";
    /// <summary>Supplied by environment variable or user secrets; never committed.</summary>
    public string Password { get; set; } = "";
    public string FromAddress { get; set; } = "";
    /// <summary>The platform's sender name; each company's own is saved under Platform → Email settings.</summary>
    public string FromName { get; set; } = "HRMS";
    /// <summary>
    /// Development safety net: every message goes here instead of to the real recipient, so test
    /// data with real-looking addresses never mails a real person. Must be set explicitly EMPTY in
    /// production configuration; omitting the key inherits whatever the base file says.
    /// </summary>
    public string RedirectAllTo { get; set; } = "";
    /// <summary>Folder for <see cref="EmailMode.Pickup"/>. Defaults to %LOCALAPPDATA%\Hrms\mail.</summary>
    public string PickupDirectory { get; set; } = "";
    public int MaxAttempts { get; set; } = 5;

    /// <summary>Set by <see cref="IEmailSettings"/>: a company with no mail server of its own yet. Never in the configuration file.</summary>
    public bool NotSetUp { get; set; }

    public EmailOptions Copy() => (EmailOptions)MemberwiseClone();
}

public class AppOptions
{
    /// <summary>Public address of the web app, used for links in emails, e.g. https://hr.example.com.</summary>
    public string BaseUrl { get; set; } = "";
}
