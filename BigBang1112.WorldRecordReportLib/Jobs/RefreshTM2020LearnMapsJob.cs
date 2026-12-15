using BigBang1112.WorldRecordReportLib.Services;
using Quartz;

namespace BigBang1112.WorldRecordReportLib.Jobs;

/// <summary>
/// Refreshes the next map of the learn maps cycle, which is set up by <see cref="AcquireLearnCampaignsJob"/>.
/// </summary>
public class RefreshTM2020LearnMapsJob : IJob
{
    private readonly RefreshTM2020Service _refreshService;

    public RefreshTM2020LearnMapsJob(RefreshTM2020Service refreshService)
    {
        _refreshService = refreshService;
    }

    public async Task Execute(IJobExecutionContext context)
    {
        await _refreshService.RefreshLearnMapsAsync(forceUpdate: false);
    }
}
