using BigBang1112.WorldRecordReportLib.Enums;
using Microsoft.Extensions.Logging;
using Quartz;
using TmEssentials;
using ManiaAPI.TrackmaniaIO;
using BigBang1112.WorldRecordReportLib.Services.Wrappers;
using BigBang1112.WorldRecordReportLib.Services;

namespace BigBang1112.WorldRecordReportLib.Jobs;

[DisallowConcurrentExecution]
public class AcquireNewOfficialCampaignsJob : IJob
{
    private readonly IWrUnitOfWork _wrUnitOfWork;
    private readonly ITrackmaniaIoApiService _tmIo;
    private readonly IHttpClientFactory _httpFactory;
    private readonly RefreshScheduleService _refreshScheduleService;
    private readonly ILogger<AcquireNewOfficialCampaignsJob> _logger;

    public AcquireNewOfficialCampaignsJob(IWrUnitOfWork wrUnitOfWork,
                                          ITrackmaniaIoApiService tmIo,
                                          IHttpClientFactory httpFactory,
                                          RefreshScheduleService refreshScheduleService,
                                          ILogger<AcquireNewOfficialCampaignsJob> logger)
    {
        _wrUnitOfWork = wrUnitOfWork;
        _tmIo = tmIo;
        _httpFactory = httpFactory;
        _refreshScheduleService = refreshScheduleService;
        _logger = logger;
    }

    public async Task Execute(IJobExecutionContext context)
    {
        await AcquireNewOfficialCampaignsAsync();
    }

    internal async Task AcquireNewOfficialCampaignsAsync(int delay = 500, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Acquiring map data about official campaigns...");

        var campaignCollection = await _tmIo.GetCampaignsAsync(cancellationToken: cancellationToken);

        _logger.LogInformation("{count} campaigns found.", campaignCollection.Campaigns.Count);

        if (campaignCollection.Campaigns.Count == 0)
        {
            return;
        }

        var game = await _wrUnitOfWork.Games.GetAsync(Game.TM2020, cancellationToken);
        var env = await _wrUnitOfWork.Envs.GetAsync(Env.Stadium2020, cancellationToken);
        var mode = await _wrUnitOfWork.MapModes.GetAsync(MapMode.Race, cancellationToken);

        var campaignModels = new List<CampaignModel>();

        var isOver = false;

        foreach (var campaign in campaignCollection.Campaigns)
        {
            var campaignModel = await ProcessOfficialCampaignAsync(campaign, game, env, mode, delay, isOver, cancellationToken);

            isOver = true;

            campaignModels.Add(campaignModel);
        }

        // Apply the current campaign maps to the official TM2020 refresh cycle

        await ApplyCurrentCampaignToRefreshCycleAsync(campaignModels, cancellationToken);
    }

    private async Task ApplyCurrentCampaignToRefreshCycleAsync(List<CampaignModel> campaignModels, CancellationToken cancellationToken)
    {
        var currentOfficialCampaign = campaignModels.OrderByDescending(x => x.PublishedOn).First();

        if (currentOfficialCampaign.LeaderboardUid is null)
        {
            return;
        }

        var maps = await _wrUnitOfWork.Maps.GetByCampaignAsync(currentOfficialCampaign, cancellationToken);

        _refreshScheduleService.SetupTM2020CurrentCampaign(maps);
    }

    internal async Task<CampaignModel> ProcessOfficialCampaignAsync(CampaignItem officialCampaign,
                                                                    GameModel game,
                                                                    EnvModel env,
                                                                    MapModeModel mode,
                                                                    int delay,
                                                                    bool isOver,
                                                                    CancellationToken cancellationToken)
    {
        var details = await _tmIo.GetOfficialCampaignAsync(officialCampaign.Id, cancellationToken);
        
        _logger.LogInformation("{name} campaign details fetched.", details.Name);

        var campaignModel = await _wrUnitOfWork.Campaigns.GetOrAddAsync(x => x.LeaderboardUid == details.LeaderboardUid, () => new CampaignModel
        {
            Game = game,
            LeaderboardUid = details.LeaderboardUid,
            Name = details.Name,
            PublishedOn = details.PublishTime.UtcDateTime
        }, cancellationToken);

        var wasOver = campaignModel.IsOver;

        if (campaignModel.IsOver != isOver)
        {
            campaignModel.IsOver = isOver;
            await _wrUnitOfWork.SaveAsync(cancellationToken);
        }

        if (campaignModel.IsOver)
        {
            _logger.LogInformation("{name} campaign no longer receives updates.", details.Name);
            return campaignModel;
        }

        var loginDictionary = new Dictionary<Guid, LoginModel>();

        foreach (var map in details.Playlist)
        {
            if (!loginDictionary.TryGetValue(map.Author, out LoginModel? loginModel))
            {
                loginModel = await _wrUnitOfWork.Logins.GetOrAddAsync(game, map.Author.ToString(), map.AuthorPlayer.Name, cancellationToken);
                loginDictionary.Add(map.Author, loginModel);

                _logger.LogInformation("Login model of '{nickname}' ({name}) received.", loginModel.Nickname, loginModel.Name);
            }

            var thumbnailGuid = TM2020MapFileHelper.ParseGuidFromUrl(map.ThumbnailUrl);
            var downloadGuid = TM2020MapFileHelper.ParseGuidFromUrl(map.FileUrl);

            var mapModel = await _wrUnitOfWork.Maps.GetOrAddAsync(x => string.Equals(x.MapUid, map.MapUid), () => new MapModel
            {
                MapUid = map.MapUid,
                Game = game,
                Environment = env,
                Name = map.Name,
                DeformattedName = TextFormatter.Deformat(map.Name),
                Author = loginModel,
                MxId = map.ExchangeId,
                Mode = mode,
                MapType = map.MapType,
                MapStyle = map.MapStyle,
                ThumbnailGuid = thumbnailGuid,
                DownloadGuid = downloadGuid,
                Campaign = campaignModel,
                AddedOn = DateTime.UtcNow,
                UpdatedOn = DateTime.UtcNow,
                MapId = map.MapId
            }, cancellationToken);

            _logger.LogInformation("{name} map model retrieved/created. Checking the map file...", mapModel.DeformattedName);
            
            var mapModelChanged = await CheckMapDataAsync(map, mapModel, cancellationToken);

            if (mapModelChanged)
            {
                await _wrUnitOfWork.SaveAsync(cancellationToken);
            }

            await Task.Delay(delay, cancellationToken);
        }

        return campaignModel;
    }

    internal async Task<bool> CheckMapDataAsync(Map map, MapModel mapModel, CancellationToken cancellationToken)
    {
        var http = _httpFactory.CreateClient("resilient");
        return await TM2020MapFileHelper.CheckMapDataAsync(http, _logger, map.FileUrl, map.MapId, mapModel, cancellationToken);
    }
}
