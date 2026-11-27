using Hrms.Mobile.Pages;

namespace Hrms.Mobile;

public partial class AppShell : Shell
{
    public AppShell()
    {
        InitializeComponent();
        // Pages pushed on top of a tab.
        Routing.RegisterRoute("correction", typeof(CorrectionPage));
        Routing.RegisterRoute("applyleave", typeof(ApplyLeavePage));
        Routing.RegisterRoute("payslips", typeof(PayslipsPage)); // under More since Home took its tab
        Routing.RegisterRoute("payslip", typeof(PayslipPage));
        Routing.RegisterRoute("approvals", typeof(ApprovalsPage));
        Routing.RegisterRoute("performance", typeof(PerformancePage));
        Routing.RegisterRoute("goaledit", typeof(GoalEditPage));
        Routing.RegisterRoute("appraisal", typeof(AppraisalPage));
        Routing.RegisterRoute("team", typeof(TeamPage));
        Routing.RegisterRoute("teammember", typeof(TeamMemberPage));
        Routing.RegisterRoute("feedback", typeof(FeedbackPage));
        Routing.RegisterRoute("peer", typeof(PeerPage));
        Routing.RegisterRoute("expenses", typeof(ExpensesPage));
        Routing.RegisterRoute("providentfund", typeof(ProvidentFundPage));
        Routing.RegisterRoute("loans", typeof(LoansPage));
    }
}
