using BigBang1112.DiscordBot;
using BigBang1112.DiscordBot.Attributes;
using BigBang1112.DiscordBot.Models;
using BigBang1112.WorldRecordReportLib.Services;
using Discord;
using Discord.WebSocket;

namespace BigBang1112.WorldRecordReport.DiscordBot.Commands;

[DiscordBotCommand("addclubcampaign", "Adds TM2020 club campaign to the club campaigns refresh cycle.")]
public class AddClubCampaignCommand : DiscordBotCommand
{
    private readonly CustomCampaignImportService _importService;

    [DiscordBotCommandOption("clubid", ApplicationCommandOptionType.Integer, "Club ID.", IsRequired = true)]
    public long ClubId { get; set; }

    [DiscordBotCommandOption("campaignid", ApplicationCommandOptionType.Integer, "Campaign ID.", IsRequired = true)]
    public long CampaignId { get; set; }

    public AddClubCampaignCommand(DiscordBotService discordBotService, CustomCampaignImportService importService) : base(discordBotService)
    {
        _importService = importService;
    }

    public override async Task<DiscordBotMessage> ExecuteAsync(SocketInteraction slashCommand, Deferer deferer)
    {
        await deferer.DeferAsync(ephemeral: true);

        var result = await _importService.ImportAsync((int)ClubId, (int)CampaignId, asClubCampaign: true);

        var message = $"Club campaign **{result.Campaign.Name}** added ({result.MapCount} maps).";

        if (result.MapsInOtherCampaigns > 0)
        {
            message += $" {result.MapsInOtherCampaigns} of the maps already belong to another campaign and stay refreshed there.";
        }

        return new DiscordBotMessage(message);
    }
}
