using BigBang1112.WorldRecordReportLib.Services;
using Quartz;

namespace BigBang1112.WorldRecordReportLib.Jobs;

/// <summary>
/// Refreshes the next map of the club campaigns cycle. Club campaigns are added with the addclubcampaign command.
/// </summary>
public class RefreshTM2020ClubCampaignsJob : IJob
{
    private readonly RefreshTM2020Service _refreshService;
    private readonly RefreshScheduleService _refreshScheduleService;
    private readonly IWrUnitOfWork _wrUnitOfWork;

    public RefreshTM2020ClubCampaignsJob(RefreshTM2020Service refreshService,
                                         RefreshScheduleService refreshScheduleService,
                                         IWrUnitOfWork wrUnitOfWork)
    {
        _refreshService = refreshService;
        _refreshScheduleService = refreshScheduleService;
        _wrUnitOfWork = wrUnitOfWork;
    }

    public async Task Execute(IJobExecutionContext context)
    {
        if (_refreshScheduleService.TM2020ClubCampaignMapCycle is null)
        {
            _refreshScheduleService.SetupTM2020ClubCampaignMaps(
                await _wrUnitOfWork.Maps.GetAllInClubCampaignsAsync(context.CancellationToken));
        }

        await _refreshService.RefreshClubCampaignsAsync(forceUpdate: false, context.CancellationToken);
    }
}
