using BigBang1112.WorldRecordReportLib.Attributes.ReportScope;

namespace BigBang1112.WorldRecordReportLib.Models.ReportScopes;

public record ReportScopeTM2020NadeoClubCampaigns : ReportScope
{
    [ReportScopeExplanation("Reports Top 10 leaderboard changes on added Nadeo club campaigns of TM2020")]
    public ReportScopeChanges? Changes { get; init; }

    [ReportScopeExplanation("Reports world records on added Nadeo club campaigns of TM2020")]
    public ReportScopeWorldRecord? WR { get; init; }
}
