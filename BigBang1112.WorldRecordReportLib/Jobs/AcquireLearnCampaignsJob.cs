using BigBang1112.WorldRecordReportLib.Enums;
using BigBang1112.WorldRecordReportLib.Services;
using BigBang1112.WorldRecordReportLib.Services.Wrappers;
using ManiaAPI.NadeoAPI;
using Microsoft.Extensions.Logging;
using Quartz;
using TmEssentials;

namespace BigBang1112.WorldRecordReportLib.Jobs;

/// <summary>
/// Acquires the official Learn campaigns (and their maps) from Nadeo and applies them to the learn maps refresh cycle.
/// </summary>
[DisallowConcurrentExecution]
public class AcquireLearnCampaignsJob : IJob
{
    private const int CampaignPageLength = 50;
    private const int MapInfoChunkSize = 50;

    private readonly IWrUnitOfWork _wrUnitOfWork;
    private readonly INadeoApiService _nadeoApiService;
    private readonly ITrackmaniaApiService _trackmaniaApiService;
    private readonly IHttpClientFactory _httpFactory;
    private readonly RefreshScheduleService _refreshScheduleService;
    private readonly ILogger<AcquireLearnCampaignsJob> _logger;

    public AcquireLearnCampaignsJob(IWrUnitOfWork wrUnitOfWork,
                                    INadeoApiService nadeoApiService,
                                    ITrackmaniaApiService trackmaniaApiService,
                                    IHttpClientFactory httpFactory,
                                    RefreshScheduleService refreshScheduleService,
                                    ILogger<AcquireLearnCampaignsJob> logger)
    {
        _wrUnitOfWork = wrUnitOfWork;
        _nadeoApiService = nadeoApiService;
        _trackmaniaApiService = trackmaniaApiService;
        _httpFactory = httpFactory;
        _refreshScheduleService = refreshScheduleService;
        _logger = logger;
    }

    public async Task Execute(IJobExecutionContext context)
    {
        await AcquireLearnCampaignsAsync(cancellationToken: context.CancellationToken);
    }

    internal async Task AcquireLearnCampaignsAsync(int delay = 500, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Acquiring map data about learn campaigns...");

        var campaigns = await GetAllLearnCampaignsAsync(cancellationToken);

        _logger.LogInformation("{count} learn campaigns found.", campaigns.Count);

        if (campaigns.Count == 0)
        {
            return;
        }

        var game = await _wrUnitOfWork.Games.GetAsync(Game.TM2020, cancellationToken);
        var env = await _wrUnitOfWork.Envs.GetAsync(Env.Stadium2020, cancellationToken);
        var mode = await _wrUnitOfWork.MapModes.GetAsync(MapMode.Race, cancellationToken);

        var learnMaps = new List<MapModel>();

        foreach (var campaign in campaigns)
        {
            var maps = await ProcessLearnCampaignAsync(campaign, game, env, mode, delay, cancellationToken);
            learnMaps.AddRange(maps);
        }

        _refreshScheduleService.SetupTM2020LearnMaps(learnMaps);

        _logger.LogInformation("{count} learn maps applied to the refresh cycle.", learnMaps.Count);
    }

    private async Task<List<Campaign>> GetAllLearnCampaignsAsync(CancellationToken cancellationToken)
    {
        var campaigns = new List<Campaign>();

        while (true)
        {
            var collection = await _nadeoApiService.GetLearnCampaignsAsync(CampaignPageLength, campaigns.Count, cancellationToken);

            campaigns.AddRange(collection.CampaignList);

            if (collection.CampaignList.Count == 0 || campaigns.Count >= collection.ItemCount)
            {
                return campaigns;
            }
        }
    }

    private async Task<List<MapModel>> ProcessLearnCampaignAsync(Campaign campaign,
                                                                 GameModel game,
                                                                 EnvModel env,
                                                                 MapModeModel mode,
                                                                 int delay,
                                                                 CancellationToken cancellationToken)
    {
        // Learn campaigns may come without a leaderboard group, the season UID identifies them then.
        // A null key must never be used, as it would match any other campaign without a leaderboard UID.
        var leaderboardUid = string.IsNullOrEmpty(campaign.LeaderboardGroupUid) ? campaign.SeasonUid : campaign.LeaderboardGroupUid;

        if (string.IsNullOrEmpty(leaderboardUid))
        {
            _logger.LogWarning("{name} learn campaign (ID {id}) has no leaderboard group or season UID, skipping.", campaign.Name, campaign.Id);
            return [];
        }

        var campaignModel = await _wrUnitOfWork.Campaigns.GetOrAddAsync(x => x.LeaderboardUid == leaderboardUid, () => new CampaignModel
        {
            Game = game,
            LeaderboardUid = leaderboardUid,
            Name = campaign.Name,
            PublishedOn = (campaign.PublicationTimestamp ?? campaign.StartTimestamp).UtcDateTime
        }, cancellationToken);

        var mapUids = campaign.Playlist
            .OrderBy(x => x.Position)
            .Select(x => x.MapUid)
            .ToList();

        _logger.LogInformation("{name} learn campaign has {count} maps.", campaign.Name, mapUids.Count);

        var mapInfos = new Dictionary<string, MapInfo>();

        foreach (var chunk in mapUids.Chunk(MapInfoChunkSize))
        {
            foreach (var mapInfo in await _nadeoApiService.GetMapInfosAsync(chunk, cancellationToken))
            {
                mapInfos[mapInfo.MapUid] = mapInfo;
            }
        }

        var loginModels = await GetAuthorLoginsAsync(game, mapInfos.Values.Select(x => x.Author).Distinct().ToList(), cancellationToken);

        var mapModels = new List<MapModel>();

        foreach (var mapUid in mapUids)
        {
            if (!mapInfos.TryGetValue(mapUid, out var map))
            {
                _logger.LogWarning("{mapUid} map from the {name} learn campaign has no map info, skipping.", mapUid, campaign.Name);
                continue;
            }

            var mapModel = await _wrUnitOfWork.Maps.GetOrAddAsync(x => string.Equals(x.MapUid, map.MapUid), () => new MapModel
            {
                MapUid = map.MapUid,
                Game = game,
                Environment = env,
                Name = map.Name,
                DeformattedName = TextFormatter.Deformat(map.Name),
                Author = loginModels[map.Author],
                Mode = mode,
                MapType = map.MapType,
                MapStyle = map.MapStyle,
                ThumbnailGuid = TM2020MapFileHelper.ParseGuidFromUrl(map.ThumbnailUrl),
                DownloadGuid = TM2020MapFileHelper.ParseGuidFromUrl(map.FileUrl),
                Campaign = campaignModel,
                AddedOn = DateTime.UtcNow,
                UpdatedOn = DateTime.UtcNow,
                MapId = map.MapId
            }, cancellationToken);

            // Repair maps that were stored without a properly identified campaign
            if (mapModel.Campaign?.LeaderboardUid is null)
            {
                mapModel.Campaign = campaignModel;
            }

            _logger.LogInformation("{name} map model retrieved/created. Checking the map file...", mapModel.DeformattedName);

            var http = _httpFactory.CreateClient("resilient");
            await TM2020MapFileHelper.CheckMapDataAsync(http, _logger, map.FileUrl, map.MapId, mapModel, cancellationToken);

            // Saves the map model when it's new, as well as its updated map file data
            await _wrUnitOfWork.SaveAsync(cancellationToken);

            mapModels.Add(mapModel);

            await Task.Delay(delay, cancellationToken);
        }

        return mapModels;
    }

    private async Task<Dictionary<Guid, LoginModel>> GetAuthorLoginsAsync(GameModel game, List<Guid> authorIds, CancellationToken cancellationToken)
    {
        var loginModels = await _wrUnitOfWork.Logins.GetByNamesAsync(Game.TM2020, authorIds, cancellationToken);

        var missingAuthorIds = authorIds.Where(x => !loginModels.ContainsKey(x)).ToList();

        if (missingAuthorIds.Count == 0)
        {
            return loginModels;
        }

        var displayNames = await _trackmaniaApiService.GetDisplayNamesAsync(missingAuthorIds, cancellationToken);

        foreach (var authorId in missingAuthorIds)
        {
            var displayName = displayNames.TryGetValue(authorId, out var name) ? name : authorId.ToString();

            var loginModel = await _wrUnitOfWork.Logins.GetOrAddAsync(game, authorId.ToString(), displayName, cancellationToken);
            loginModels[authorId] = loginModel;

            _logger.LogInformation("Login model of '{nickname}' ({name}) received.", loginModel.Nickname, loginModel.Name);
        }

        return loginModels;
    }
}
