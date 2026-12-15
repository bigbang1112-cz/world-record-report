using BigBang1112.WorldRecordReportLib.Enums;
using BigBang1112.WorldRecordReportLib.Services.Wrappers;
using Microsoft.Extensions.Logging;
using TmEssentials;

namespace BigBang1112.WorldRecordReportLib.Services;

public record CustomCampaignImportResult(CampaignModel Campaign, int MapCount, int MapsInOtherCampaigns);

/// <summary>
/// Imports club (custom) campaigns and their maps from Trackmania.io.
/// </summary>
public class CustomCampaignImportService
{
    private readonly IWrUnitOfWork _wrUnitOfWork;
    private readonly ITrackmaniaIoApiService _trackmaniaIoApiService;
    private readonly IHttpClientFactory _httpFactory;
    private readonly RefreshScheduleService _refreshScheduleService;
    private readonly ILogger<CustomCampaignImportService> _logger;

    public CustomCampaignImportService(IWrUnitOfWork wrUnitOfWork,
                                       ITrackmaniaIoApiService trackmaniaIoApiService,
                                       IHttpClientFactory httpFactory,
                                       RefreshScheduleService refreshScheduleService,
                                       ILogger<CustomCampaignImportService> logger)
    {
        _wrUnitOfWork = wrUnitOfWork;
        _trackmaniaIoApiService = trackmaniaIoApiService;
        _httpFactory = httpFactory;
        _refreshScheduleService = refreshScheduleService;
        _logger = logger;
    }

    /// <summary>
    /// Adds the campaign and its maps to the database, or updates them if they're already there.
    /// </summary>
    /// <param name="clubId">Club ID.</param>
    /// <param name="campaignId">Campaign ID within the club.</param>
    /// <param name="asClubCampaign">Mark the campaign as a club campaign, so that its maps are refreshed in the club campaigns cycle.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<CustomCampaignImportResult> ImportAsync(int clubId, int campaignId, bool asClubCampaign, CancellationToken cancellationToken = default)
    {
        var campaign = await _trackmaniaIoApiService.GetCustomCampaignAsync(clubId, campaignId, cancellationToken);

        var game = await _wrUnitOfWork.Games.GetAsync(Game.TM2020, cancellationToken);
        var env = await _wrUnitOfWork.Envs.GetAsync(Env.Stadium2020, cancellationToken);
        var mode = await _wrUnitOfWork.MapModes.GetAsync(MapMode.Race, cancellationToken);

        var campaignModel = await _wrUnitOfWork.Campaigns.GetOrAddAsync(x => x.LeaderboardUid == campaign.LeaderboardUid, () => new CampaignModel
        {
            Game = game,
            LeaderboardUid = campaign.LeaderboardUid,
            Name = campaign.Name,
            PublishedOn = campaign.PublishTime.UtcDateTime
        }, cancellationToken);

        if (asClubCampaign)
        {
            campaignModel.ClubId = clubId;
        }

        var loginDictionary = new Dictionary<Guid, LoginModel>();
        var mapsInOtherCampaigns = 0;

        foreach (var map in campaign.Playlist)
        {
            if (!loginDictionary.TryGetValue(map.Author, out LoginModel? loginModel))
            {
                loginModel = await _wrUnitOfWork.Logins.GetOrAddAsync(game, map.Author.ToString(), map.AuthorPlayer.Name, cancellationToken);
                loginDictionary.Add(map.Author, loginModel);

                _logger.LogInformation("Login model of '{nickname}' ({name}) received.", loginModel.Nickname, loginModel.Name);
            }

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
                ThumbnailGuid = TM2020MapFileHelper.ParseGuidFromUrl(map.ThumbnailUrl),
                DownloadGuid = TM2020MapFileHelper.ParseGuidFromUrl(map.FileUrl),
                Campaign = campaignModel,
                AddedOn = DateTime.UtcNow,
                UpdatedOn = DateTime.UtcNow,
                MapId = map.MapId
            }, cancellationToken);

            // A map belongs to a single campaign, so it stays refreshed (and reported) by the cycle of the campaign that added it first
            if (mapModel.Campaign != campaignModel)
            {
                mapsInOtherCampaigns++;
                _logger.LogInformation("{name} map already belongs to the {campaign} campaign.", mapModel.DeformattedName, mapModel.Campaign?.Name);
            }

            _logger.LogInformation("{name} map model retrieved/created. Checking the map file...", mapModel.DeformattedName);

            var http = _httpFactory.CreateClient("resilient");
            await TM2020MapFileHelper.CheckMapDataAsync(http, _logger, map.FileUrl, map.MapId, mapModel, cancellationToken);

            // Saves the map model when it's new, as well as its updated map file data
            await _wrUnitOfWork.SaveAsync(cancellationToken);

            await Task.Delay(500, cancellationToken);
        }

        await _wrUnitOfWork.SaveAsync(cancellationToken);

        if (asClubCampaign)
        {
            _refreshScheduleService.SetupTM2020ClubCampaignMaps(await _wrUnitOfWork.Maps.GetAllInClubCampaignsAsync(cancellationToken));
        }

        return new CustomCampaignImportResult(campaignModel, campaign.Playlist.Count, mapsInOtherCampaigns);
    }
}
