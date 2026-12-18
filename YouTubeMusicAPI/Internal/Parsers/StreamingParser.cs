using Newtonsoft.Json.Linq;
using System.Web;
using YouTubeMusicAPI.Models.Streaming;

namespace YouTubeMusicAPI.Internal.Parsers;

/// <summary>
/// Contains methods to parse streams from json tokens
/// </summary>
internal static class StreamingParser
{
    /// <summary>
    /// Parses streaming data from the json token
    /// </summary>
    /// <param name="jsonToken">The json token containing the item data</param>
    /// <returns>The streaming data</returns>
    /// <exception cref="ArgumentNullException">Occurs when some parsed info is null</exception>
    public static StreamingData GetData(
        JObject jsonToken)
    {
        if (jsonToken.SelectObject<string>("playabilityStatus.status") != "OK")
            throw new InvalidOperationException($"This media stream is not playable: {jsonToken.SelectObjectOptional<string>("playabilityStatus.reason") ?? "Unknown reason"}");
        return new(
            streamInfo: jsonToken.SelectStreamInfo(content => content.SelectObject<string>("url")),
            isLiveContent: jsonToken.SelectObject<bool>("videoDetails.isLiveContent"),
            expiresIn: TimeSpan.FromSeconds(jsonToken.SelectObject<int>("streamingData.expiresInSeconds")),
            hlsManifestUrl: jsonToken.SelectObjectOptional<string>("streamingData.hlsManifestUrl"));
    }

    /// <summary>
    /// Parses the time until the streams become available (YouTube only serves them after the pre-roll ads)
    /// </summary>
    /// <param name="jsonToken">The json token containing the item data</param>
    /// <returns>The time to wait before the streams become available</returns>
    public static TimeSpan GetPreRollAdsDuration(
        JObject jsonToken)
    {
        IEnumerable<JToken?> placementRenderers = jsonToken
            .SelectTokens("adPlacements[*].adPlacementRenderer")
            .Where(renderer => renderer.SelectToken("config.adPlacementConfig.kind")?.ToString() == "AD_PLACEMENT_KIND_START")
            .Select(renderer => renderer.SelectToken("renderer.instreamVideoAdRenderer"));

        IEnumerable<JToken?> slotRenderers = jsonToken
            .SelectTokens("adSlots[*].adSlotRenderer")
            .Where(renderer => renderer.SelectToken("adSlotMetadata.triggerEvent")?.ToString() == "SLOT_TRIGGER_EVENT_BEFORE_CONTENT")
            .Select(renderer => renderer.SelectToken("fulfillmentContent.fulfilledLayout.playerBytesAdLayoutRenderer.renderingContent"))
            .SelectMany(content => content is null ? Enumerable.Empty<JToken?>() : content
                .SelectTokens("playerBytesSequentialLayoutRenderer.sequentialLayouts[*].playerBytesAdLayoutRenderer.renderingContent.instreamVideoAdRenderer")
                .Prepend(content.SelectToken("instreamVideoAdRenderer")));

        TimeSpan duration = TimeSpan.Zero;
        foreach (JToken? renderer in placementRenderers.Concat(slotRenderers))
        {
            if (renderer is null)
                continue;

            if (renderer.SelectToken("skipOffsetMilliseconds")?.Value<double>() is double skipOffset)
                duration += TimeSpan.FromMilliseconds(skipOffset);
            else if (int.TryParse(HttpUtility.ParseQueryString(renderer.SelectToken("playerVars")?.ToString() ?? "")["length_seconds"], out int length))
                duration += TimeSpan.FromSeconds(length);
        }

        return duration;
    }

    /// <summary>
    /// Parses streaming data from the json token and decipher urls
    /// </summary>
    /// <param name="jsonToken">The json token containing the item data</param>
    /// <param name="player">The player for deciphering</param>
    /// <param name="poToken">The optional Proof of Origin Token</param>
    /// <returns>The streaming data</returns>
    /// <exception cref="ArgumentNullException">Occurs when some parsed info is null</exception>
    public static StreamingData GetData(
        JObject jsonToken,
        Player player,
        string? poToken = null)
    {
        if (jsonToken.SelectObject<string>("playabilityStatus.status") != "OK")
            throw new InvalidOperationException($"This media stream is not playable: {jsonToken.SelectObjectOptional<string>("playabilityStatus.reason") ?? "Unknown reason"}");

        return new(
            streamInfo: jsonToken.SelectStreamInfo(content =>
            {
                string? url = content.SelectObjectOptional<string>("url");
                string? signatureCipher = content.SelectObjectOptional<string>("signatureCipher");
                string? cipher = content.SelectObjectOptional<string>("cipher");

                return player.Decipher(url, signatureCipher, cipher, poToken);
            }),
            isLiveContent: jsonToken.SelectObject<bool>("videoDetails.isLiveContent"),
            expiresIn: TimeSpan.FromSeconds(jsonToken.SelectObject<int>("streamingData.expiresInSeconds")),
            hlsManifestUrl: jsonToken.SelectObjectOptional<string>("streamingData.hlsManifestUrl"));
    }
}