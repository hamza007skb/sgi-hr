using Hrms.Mobile.Pages;
using Hrms.Mobile.Services;
using Microsoft.Extensions.Logging;

namespace Hrms.Mobile;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
            });

        builder.Services.AddSingleton<Session>();
        builder.Services.AddSingleton<ApiCache>();
        builder.Services.AddSingleton<ApiClient>();
        builder.Services.AddSingleton<PushService>();
        builder.Services.AddSingleton<ProfilePhoto>();

        // Shell builds registered pages through DI, so their constructors can take services.
        builder.Services.AddTransient<LoginPage>();
        builder.Services.AddTransient<HomePage>();
        builder.Services.AddTransient<TodayPage>();
        builder.Services.AddTransient<AttendancePage>();
        builder.Services.AddTransient<CorrectionPage>();
        builder.Services.AddTransient<LeavePage>();
        builder.Services.AddTransient<ApplyLeavePage>();
        builder.Services.AddTransient<PayslipsPage>();
        builder.Services.AddTransient<PayslipPage>();
        builder.Services.AddTransient<ApprovalsPage>();
        builder.Services.AddTransient<MorePage>();
        builder.Services.AddTransient<PerformancePage>();
        builder.Services.AddTransient<GoalEditPage>();
        builder.Services.AddTransient<AppraisalPage>();
        builder.Services.AddTransient<TeamPage>();
        builder.Services.AddTransient<TeamMemberPage>();
        builder.Services.AddTransient<FeedbackPage>();
        builder.Services.AddTransient<PeerPage>();
        builder.Services.AddTransient<ExpensesPage>();
        builder.Services.AddTransient<ProvidentFundPage>();
        builder.Services.AddTransient<LoansPage>();

#if DEBUG
        builder.Logging.AddDebug();
#endif
        return builder.Build();
    }
}
