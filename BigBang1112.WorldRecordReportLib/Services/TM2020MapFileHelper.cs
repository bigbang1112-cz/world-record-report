using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using TmEssentials;

namespace BigBang1112.WorldRecordReportLib.Services;

/// <summary>
/// Shared handling of TM2020 map files when acquiring campaign maps.
/// </summary>
internal static class TM2020MapFileHelper
{
    /// <summary>
    /// Finds the last GUID in the URL path (thumbnail and file URLs keep it as the last segment, sometimes with an extension).
    /// </summary>
    public static Guid ParseGuidFromUrl(string url)
    {
        foreach (var segment in new Uri(url).Segments.Reverse())
        {
            if (Guid.TryParse(segment.Length > 36 ? segment[..36] : segment, out var guid))
            {
                return guid;
            }
        }

        return default;
    }

    /// <summary>
    /// Downloads the map file when it hasn't been processed yet or when it has changed since, to update its checksum.
    /// </summary>
    /// <returns>True if <paramref name="mapModel"/> has changed.</returns>
    public static async Task<bool> CheckMapDataAsync(HttpClient http, ILogger logger, string fileUrl, Guid mapId, MapModel mapModel, CancellationToken cancellationToken)
    {
        if (mapModel.FileLastModifiedOn is null || mapModel.MapId is null)
        {
            return await ProcessMapDataAsync(http, logger, fileUrl, mapId, mapModel, cancellationToken);
        }

        using var headResponse = await http.HeadAsync(fileUrl, cancellationToken);

        if (!headResponse.IsSuccessStatusCode)
        {
            logger.LogWarning("{name} map file head check failed ({code}, {url}).", mapModel.DeformattedName, headResponse.StatusCode, fileUrl);
            return false;
        }

        logger.LogInformation("{name} map file head check successful.", mapModel.DeformattedName);

        if (headResponse.Content.Headers.LastModified.HasValue)
        {
            var lastModified = headResponse.Content.Headers.LastModified.Value;

            if (lastModified.UtcDateTime > mapModel.FileLastModifiedOn)
            {
                return await ProcessMapDataAsync(http, logger, fileUrl, mapId, mapModel, cancellationToken);
            }
        }

        return false;
    }

    public static async Task<bool> ProcessMapDataAsync(HttpClient http, ILogger logger, string fileUrl, Guid mapId, MapModel mapModel, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(fileUrl, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("{name} map file download failed ({code}, {url}).", mapModel.DeformattedName, response.StatusCode, fileUrl);
            return false;
        }

        logger.LogInformation("{name} map file download successful. Calculating checksum...", mapModel.DeformattedName);

        using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var sha256 = SHA256.Create();

        mapModel.Checksum = sha256.ComputeHash(stream);

        logger.LogInformation("{name} map file checksum: {checksum}", mapModel.DeformattedName, BitConverter.ToString(mapModel.Checksum));

        if (response.Content.Headers.LastModified.HasValue)
        {
            mapModel.FileLastModifiedOn = response.Content.Headers.LastModified.Value.UtcDateTime;
            logger.LogInformation("{name} map file last modified on: {lastModified}", mapModel.DeformattedName, mapModel.FileLastModifiedOn);
        }
        else
        {
            logger.LogWarning("{name} map file last modified on not found.", mapModel.DeformattedName);
        }

        mapModel.MapId = mapId;

        return true;
    }
}
